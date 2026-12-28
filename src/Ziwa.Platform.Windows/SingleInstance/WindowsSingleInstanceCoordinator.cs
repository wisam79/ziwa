using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Platform;

namespace Ziwa.Platform.Windows.SingleInstance;

[SupportedOSPlatform("windows")]
public sealed class WindowsSingleInstanceCoordinator : ISingleInstanceCoordinator
{
    private const string DefaultMutexName = @"Local\ZiwaStudio_SingleInstance_v1";
    private const int MaxActivationPayloadBytes = 8192;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    private readonly string _mutexName;
    private readonly string _pipeName;
    private Mutex? _ownedMutex;
    private CancellationTokenSource? _listenCts;
    private Task? _listenTask;
    private bool _disposed;

    public WindowsSingleInstanceCoordinator(string? mutexName = null, string? pipeName = null)
    {
        _mutexName = string.IsNullOrWhiteSpace(mutexName) ? DefaultMutexName : mutexName.Trim();
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? BuildScopedDefaultPipeName() : pipeName.Trim();
    }

    private static string BuildScopedDefaultPipeName()
    {
        string userScope;
        try
        {
            userScope = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        }
        catch
        {
            userScope = Environment.UserName;
        }

        string sidHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(userScope)))[..16];
        int sessionId = Process.GetCurrentProcess().SessionId;
        return $"ZiwaStudio_ActivationPipe_v1_{sidHash}_{sessionId}";
    }

    public event Action<string?>? SecondaryInstanceActivated;

    public bool TryAcquireOrForward(string[] args, out bool forwardedToPrimary)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var mutex = new Mutex(initiallyOwned: true, _mutexName, out bool createdNew);
        if (createdNew)
        {
            _ownedMutex = mutex;
            forwardedToPrimary = false;
            return true;
        }

        mutex.Dispose();
        string? projectPath = StartupArgumentParser.TryExtractZiwaProjectPath(args);
        forwardedToPrimary = TryForwardActivationToPrimary(projectPath);
        return false;
    }

    public void StartListening()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_listenCts is not null)
        {
            return;
        }

        _listenCts = new CancellationTokenSource();
        CancellationToken ct = _listenCts.Token;
        NamedPipeServerStream? initialServer = null;
        try
        {
            initialServer = CreatePipeServer();
        }
        catch
        {
            // Keep startup non-fatal if another process temporarily blocks pipe creation.
        }

        _listenTask = Task.Run(() => ListenLoopAsync(initialServer, ct), CancellationToken.None);
    }

    private NamedPipeServerStream CreatePipeServer() =>
        new(
            _pipeName,
            PipeDirection.In,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private bool TryForwardActivationToPrimary(string? projectPath)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(timeout: 2000);

            string payload = JsonSerializer.Serialize(new ActivationEnvelope(projectPath)) + "\n";
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task ListenLoopAsync(NamedPipeServerStream? pendingServer, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = pendingServer;
            pendingServer = null;
            try
            {
                server ??= CreatePipeServer();
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                readCts.CancelAfter(ReadTimeout);
                string? line = await ReadBoundedLineAsync(server, MaxActivationPayloadBytes, readCts.Token).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    try
                    {
                        ActivationEnvelope? env = JsonSerializer.Deserialize<ActivationEnvelope>(line);
                        string? openPath = IsSafeLocalActivationPath(env?.OpenPath) ? env?.OpenPath : null;
                        SecondaryInstanceActivated?.Invoke(openPath);
                    }
                    catch (JsonException)
                    {
                        SecondaryInstanceActivated?.Invoke(null);
                    }
                }
                else
                {
                    SecondaryInstanceActivated?.Invoke(null);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                try
                {
                    await Task.Delay(100, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
            finally
            {
                if (server is not null)
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task<string?> ReadBoundedLineAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        byte[] buffer = new byte[Math.Min(512, maxBytes)];
        using var ms = new MemoryStream();
        while (ms.Length < maxBytes)
        {
            int remaining = maxBytes - (int)ms.Length;
            int read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), ct).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            int newlineIdx = Array.IndexOf(buffer, (byte)'\n', 0, read);
            if (newlineIdx >= 0)
            {
                ms.Write(buffer, 0, newlineIdx);
                break;
            }

            ms.Write(buffer, 0, read);
        }

        return ms.Length == 0 ? null : Encoding.UTF8.GetString(ms.ToArray()).TrimEnd('\r');
    }

    private static bool IsSafeLocalActivationPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string trimmed = path.Trim();
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) && !uri.IsFile)
        {
            return false;
        }

        return uri is null || !uri.IsUnc;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_listenCts is not null)
        {
            try
            {
                _listenCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                _listenCts.Dispose();
                _listenCts = null;
            }
        }

        if (_ownedMutex is not null)
        {
            try
            {
                _ownedMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }
            finally
            {
                _ownedMutex.Dispose();
                _ownedMutex = null;
            }
        }
    }

    private sealed record ActivationEnvelope(string? OpenPath);
}
