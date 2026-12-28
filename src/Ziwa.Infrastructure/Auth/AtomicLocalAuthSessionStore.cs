using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Auth;

namespace Ziwa.Infrastructure.Auth;

public sealed class AtomicLocalAuthSessionStore : ILocalAuthSessionStore
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int MasterKeySize = 32;
    private const int CryptProtectUiForbidden = 0x1;
    private static readonly byte[] KeyFileMagic = "ZKEY2"u8.ToArray();
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> KeyGates = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _authDirectory;
    private readonly string _sessionFilePath;
    private readonly string _signatureFilePath;
    private readonly string _masterKeyFilePath;
    private readonly IAtomicFileWriter _atomicWriter;
    private byte[]? _encryptionKey;
    private byte[]? _signingKey;

    public AtomicLocalAuthSessionStore(
        ProjectStorageOptions storageOptions,
        IAtomicFileWriter atomicWriter)
    {
        ArgumentNullException.ThrowIfNull(storageOptions);
        _atomicWriter = atomicWriter;
        _authDirectory = Path.Combine(storageOptions.RootDirectory, "Auth");
        _sessionFilePath = Path.Combine(_authDirectory, "session.bin");
        _signatureFilePath = Path.Combine(_authDirectory, "license.sig");
        _masterKeyFilePath = Path.Combine(_authDirectory, "storage.key");
    }

    public async Task<PersistedAuthSession?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_sessionFilePath))
        {
            return null;
        }

        byte[] envelope;
        try
        {
            envelope = await File.ReadAllBytesAsync(_sessionFilePath, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }

        if (envelope.Length <= NonceSize + TagSize)
        {
            return null;
        }

        byte[] plain = new byte[envelope.Length - NonceSize - TagSize];

        try
        {
            await EnsureKeysAsync(cancellationToken).ConfigureAwait(false);
            ReadOnlySpan<byte> nonce = envelope.AsSpan(0, NonceSize);
            ReadOnlySpan<byte> tag = envelope.AsSpan(NonceSize, TagSize);
            ReadOnlySpan<byte> cipher = envelope.AsSpan(NonceSize + TagSize);
            using var aes = new AesGcm(_encryptionKey!, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain);
            PersistedAuthSession? loaded = JsonSerializer.Deserialize<PersistedAuthSession>(plain, JsonOptions);
            if (loaded is null || loaded.Profile is null || string.IsNullOrWhiteSpace(loaded.Profile.UserId))
            {
                return null;
            }

            if (!string.Equals(loaded.Profile.Plan, "free", StringComparison.OrdinalIgnoreCase) &&
                !await VerifyLicenseSignatureAsync(loaded.Profile, cancellationToken).ConfigureAwait(false))
            {
                UserAccountProfile downgraded = loaded.Profile with
                {
                    Plan = "free",
                    Status = "none",
                    LicenseKey = null,
                    ExpiresAtUtc = null,
                };
                return loaded with { Profile = downgraded };
            }

            return loaded;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public async Task SaveAsync(PersistedAuthSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        await EnsureKeysAsync(cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(_authDirectory);

        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(session, JsonOptions);
        byte[] envelope = new byte[NonceSize + TagSize + plain.Length];
        Span<byte> nonce = envelope.AsSpan(0, NonceSize);
        Span<byte> tag = envelope.AsSpan(NonceSize, TagSize);
        Span<byte> cipher = envelope.AsSpan(NonceSize + TagSize);

        try
        {
            RandomNumberGenerator.Fill(nonce);
            using var aes = new AesGcm(_encryptionKey!, TagSize);
            aes.Encrypt(nonce, plain, cipher, tag);

            await _atomicWriter.WriteAtomicallyAsync(
                _sessionFilePath,
                (stream, ct) => stream.WriteAsync(envelope, ct).AsTask(),
                cancellationToken).ConfigureAwait(false);

            if (!string.Equals(session.Profile.Plan, "free", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(session.Profile.UserId))
            {
                byte[] sigBytes = Encoding.UTF8.GetBytes(ComputeProfileSignature(session.Profile));
                await _atomicWriter.WriteAtomicallyAsync(
                    _signatureFilePath,
                    (stream, ct) => stream.WriteAsync(sigBytes, ct).AsTask(),
                    cancellationToken).ConfigureAwait(false);
            }
            else if (File.Exists(_signatureFilePath))
            {
                File.Delete(_signatureFilePath);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        TryDeleteFile(_sessionFilePath);
        TryDeleteFile(_signatureFilePath);
        return Task.CompletedTask;
    }

    private async Task EnsureKeysAsync(CancellationToken ct)
    {
        if (_encryptionKey is not null && _signingKey is not null)
        {
            return;
        }

        SemaphoreSlim gate = KeyGates.GetOrAdd(_masterKeyFilePath, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_encryptionKey is not null && _signingKey is not null)
            {
                return;
            }

            byte[] master = await LoadOrCreateMasterKeyAsync(ct).ConfigureAwait(false);
            try
            {
                _encryptionKey = HMACSHA256.HashData(master, "ziwa-auth-enc-v1"u8);
                _signingKey = HMACSHA256.HashData(master, "ziwa-auth-sig-v1"u8);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(master);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<byte[]> LoadOrCreateMasterKeyAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(_authDirectory);
        if (File.Exists(_masterKeyFilePath))
        {
            byte[] storedExisting = await File.ReadAllBytesAsync(_masterKeyFilePath, ct).ConfigureAwait(false);
            return UnprotectMasterKey(storedExisting);
        }

        byte[] master = RandomNumberGenerator.GetBytes(MasterKeySize);
        byte[] stored = ProtectMasterKey(master);
        try
        {
            await using var fs = new FileStream(
                _masterKeyFilePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                useAsync: true);
            await fs.WriteAsync(stored, ct).ConfigureAwait(false);
            await fs.FlushAsync(ct).ConfigureAwait(false);
            fs.Flush(flushToDisk: true);
            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    File.SetUnixFileMode(_masterKeyFilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                catch (PlatformNotSupportedException)
                {
                }
            }

            return master;
        }
        catch (IOException) when (File.Exists(_masterKeyFilePath))
        {
            CryptographicOperations.ZeroMemory(master);
            byte[] storedExisting = await File.ReadAllBytesAsync(_masterKeyFilePath, ct).ConfigureAwait(false);
            return UnprotectMasterKey(storedExisting);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(master);
            throw;
        }
    }

    private static byte[] ProtectMasterKey(byte[] masterKey)
    {
        bool windows = OperatingSystem.IsWindows();
        byte[] payload = windows ? DpapiProtect(masterKey) : masterKey;
        byte[] result = new byte[KeyFileMagic.Length + 1 + payload.Length];
        KeyFileMagic.CopyTo(result, 0);
        result[KeyFileMagic.Length] = windows ? (byte)'D' : (byte)'R';
        payload.CopyTo(result, KeyFileMagic.Length + 1);
        return result;
    }

    private static byte[] UnprotectMasterKey(byte[] stored)
    {
        if (stored.Length <= KeyFileMagic.Length + 1)
        {
            throw new CryptographicException("Stored auth key is invalid.");
        }

        for (int i = 0; i < KeyFileMagic.Length; i++)
        {
            if (stored[i] != KeyFileMagic[i])
            {
                throw new CryptographicException("Stored auth key header is invalid.");
            }
        }

        bool windows = OperatingSystem.IsWindows();
        byte expectedKind = windows ? (byte)'D' : (byte)'R';
        if (stored[KeyFileMagic.Length] != expectedKind)
        {
            throw new CryptographicException("Stored auth key protection kind does not match this platform.");
        }

        byte[] payload = stored[(KeyFileMagic.Length + 1)..];
        byte[] master = windows ? DpapiUnprotect(payload) : payload;
        if (master.Length != MasterKeySize)
        {
            CryptographicOperations.ZeroMemory(master);
            throw new CryptographicException("Stored auth key has an invalid length.");
        }

        return master;
    }

    private static byte[] DpapiProtect(byte[] plain)
    {
        GCHandle pinned = GCHandle.Alloc(plain, GCHandleType.Pinned);
        try
        {
            var input = new DataBlob
            {
                cbData = plain.Length,
                pbData = pinned.AddrOfPinnedObject(),
            };

            if (!CryptProtectData(
                    ref input,
                    "ZiwaStudio.AuthKey.v2",
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out DataBlob output))
            {
                throw new CryptographicException(Marshal.GetLastWin32Error());
            }

            try
            {
                byte[] result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, output.cbData);
                return result;
            }
            finally
            {
                if (output.pbData != IntPtr.Zero)
                {
                    LocalFree(output.pbData);
                }
            }
        }
        finally
        {
            pinned.Free();
        }
    }

    private static byte[] DpapiUnprotect(byte[] protectedBytes)
    {
        GCHandle pinned = GCHandle.Alloc(protectedBytes, GCHandleType.Pinned);
        try
        {
            var input = new DataBlob
            {
                cbData = protectedBytes.Length,
                pbData = pinned.AddrOfPinnedObject(),
            };

            if (!CryptUnprotectData(
                    ref input,
                    out IntPtr description,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out DataBlob output))
            {
                throw new CryptographicException(Marshal.GetLastWin32Error());
            }

            try
            {
                byte[] result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, output.cbData);
                return result;
            }
            finally
            {
                if (description != IntPtr.Zero)
                {
                    LocalFree(description);
                }

                if (output.pbData != IntPtr.Zero)
                {
                    LocalFree(output.pbData);
                }
            }
        }
        finally
        {
            pinned.Free();
        }
    }

    private async Task<bool> VerifyLicenseSignatureAsync(UserAccountProfile profile, CancellationToken ct)
    {
        if (!File.Exists(_signatureFilePath))
        {
            return false;
        }

        try
        {
            string storedHex = (await File.ReadAllTextAsync(_signatureFilePath, ct).ConfigureAwait(false)).Trim();
            string expectedHex = ComputeProfileSignature(profile);
            byte[] storedBytes = Encoding.UTF8.GetBytes(storedHex);
            byte[] expectedBytes = Encoding.UTF8.GetBytes(expectedHex);
            return storedBytes.Length == expectedBytes.Length &&
                   CryptographicOperations.FixedTimeEquals(storedBytes, expectedBytes);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private string ComputeProfileSignature(UserAccountProfile profile)
    {
        long expUnix = profile.ExpiresAtUtc?.ToUnixTimeSeconds() ?? 0;
        string canonical = $"{profile.UserId}|{profile.Plan}|{profile.Status}|{expUnix}";
        byte[] mac = HMACSHA256.HashData(_signingKey!, Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(mac);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        out IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
