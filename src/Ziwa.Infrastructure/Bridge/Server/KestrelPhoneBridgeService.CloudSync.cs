using System.Net.WebSockets;
using System.Text.Json;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Bridge;

namespace Ziwa.Infrastructure.Bridge;

public sealed partial class KestrelPhoneBridgeService
{
    private void ApplyCloudIdentityLocked(CloudAuthSessionSnapshot? session)
    {
        if (!_options.EnableCloudSync)
        {
            _cloudUserId = string.Empty;
            _cloudAccessToken = string.Empty;
            _cloudUrl = string.Empty;
            _cloudErrorMessage = string.Empty;
            return;
        }

        Uri? supabaseBaseUri = _authOptions.ResolveValidatedBaseUri();
        if (supabaseBaseUri is null || string.IsNullOrWhiteSpace(_authOptions.SupabasePublishableKey))
        {
            _cloudUserId = string.Empty;
            _cloudAccessToken = string.Empty;
            _cloudUrl = string.Empty;
            _cloudErrorMessage = SignInRequiredMessageAr;
            return;
        }

        if (session is null || string.IsNullOrWhiteSpace(session.UserId) || string.IsNullOrWhiteSpace(session.AccessToken))
        {
            _cloudUserId = string.Empty;
            _cloudAccessToken = string.Empty;
            _cloudUrl = string.Empty;
            _cloudErrorMessage = SignInRequiredMessageAr;
            return;
        }

        _cloudUserId = session.UserId.Trim();
        _cloudAccessToken = session.AccessToken.Trim();
        _cloudUrl = PhoneBridgeUrlPolicy.FormatCloudPairingUrl(_options.CloudCameraBaseUrl, _cloudUserId, _sessionToken);
        _cloudErrorMessage = string.Empty;
    }

    private void EnsureCloudSyncStartedLocked(out string? errorToEmit)
    {
        errorToEmit = null;
        if (!_options.EnableCloudSync || _cloudCts is not null)
        {
            return;
        }

        if (!PhoneBridgeUrlPolicy.TryBuildCloudObjectPrefix(_cloudUserId, _sessionToken, out string prefix) ||
            string.IsNullOrWhiteSpace(_cloudAccessToken))
        {
            if (!string.IsNullOrWhiteSpace(_cloudErrorMessage))
            {
                errorToEmit = _cloudErrorMessage;
            }

            return;
        }

        Uri? supabaseUri = _authOptions.ResolveValidatedBaseUri();
        string publishableKey = _authOptions.SupabasePublishableKey ?? string.Empty;
        if (supabaseUri is null || string.IsNullOrWhiteSpace(publishableKey))
        {
            return;
        }

        _cloudCts = new CancellationTokenSource();
        CancellationToken ct = _cloudCts.Token;
        long capturedGeneration = Interlocked.Read(ref _generation);
        string sessionToken = _sessionToken;
        string accessToken = _cloudAccessToken;

        StartBackgroundLoop(
            () => RunRealtimeSyncLoopAsync(supabaseUri, publishableKey, sessionToken, prefix, accessToken, capturedGeneration, ct),
            "realtime-sync");

        StartBackgroundLoop(
            () => RunCloudFallbackPollLoopAsync(supabaseUri, publishableKey, sessionToken, prefix, accessToken, capturedGeneration, ct),
            "cloud-poll");
    }

    private void DisableCloudSync(long expectedGeneration, string message)
    {
        CancellationTokenSource? ctsToCancel = null;
        bool shouldEmit = false;

        lock (_stateSync)
        {
            if (Interlocked.Read(ref _generation) != expectedGeneration)
            {
                return;
            }

            ctsToCancel = _cloudCts;
            _cloudCts = null;
            _cloudAccessToken = string.Empty;
            _cloudUrl = string.Empty;
            if (!string.Equals(_cloudErrorMessage, message, StringComparison.Ordinal))
            {
                _cloudErrorMessage = message;
                shouldEmit = true;
            }
        }

        if (ctsToCancel is not null)
        {
            try
            {
                ctsToCancel.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (shouldEmit && !string.IsNullOrWhiteSpace(message))
        {
            CloudErrorOccurred?.Invoke(message);
        }

        RaiseStatusChanged();
    }

    /// <summary>حلقة خلفية مُراقَبة: استثناء غير متوقع يُسجَّل بدل أن يضيع في "أطلق وانسَ".</summary>
    private void StartBackgroundLoop(Func<Task> loop, string name)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await loop().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                _logger?.LogError(
                    "PhoneBridge",
                    $"Background loop '{name}' stopped: {exception.GetType().Name}: {exception.Message}",
                    exception);
            }
        }, CancellationToken.None);
    }

    private async Task RunRealtimeSyncLoopAsync(
        Uri supabaseUri,
        string publishableKey,
        string sessionToken,
        string objectPrefix,
        string userJwt,
        long capturedGeneration,
        CancellationToken ct)
    {
        string wsScheme = string.Equals(supabaseUri.Scheme, "https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
        var wsUriBuilder = new UriBuilder(supabaseUri)
        {
            Scheme = wsScheme,
            Port = supabaseUri.IsDefaultPort ? -1 : supabaseUri.Port,
            Path = "/realtime/v1/websocket",
            Query = $"apikey={Uri.EscapeDataString(publishableKey)}&vsn=1.0.0",
        };
        Uri wsUri = wsUriBuilder.Uri;
        string topic = $"realtime:phone-bridge:{sessionToken}";
        TimeSpan backoff = TimeSpan.FromSeconds(1);

        while (!ct.IsCancellationRequested && GenerationMatches(capturedGeneration))
        {
            WebSocket? socket = null;
            using var hbCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            try
            {
                using var dialCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                dialCts.CancelAfter(TimeSpan.FromSeconds(10));
                socket = await _webSocketFactory(wsUri, dialCts.Token).ConfigureAwait(false);
                backoff = TimeSpan.FromSeconds(1);

                using var sendLock = new SemaphoreSlim(1, 1);
                string joinJson = JsonSerializer.Serialize(new
                {
                    topic,
                    @event = "phx_join",
                    payload = new
                    {
                        config = new
                        {
                            broadcast = new { self = false, ack = false },
                        },
                    },
                    @ref = "1",
                    join_ref = "1",
                });
                await SendWebSocketTextAsync(socket, sendLock, joinJson, ct).ConfigureAwait(false);

                var pendingAcks = new List<Task>();
                Task heartbeatTask = RunRealtimeHeartbeatAsync(socket, sendLock, _options.RealtimeHeartbeatInterval, hbCts.Token);
                try
                {
                    await ReadRealtimeFramesAsync(socket, sendLock, pendingAcks, topic, objectPrefix, userJwt, capturedGeneration, ct).ConfigureAwait(false);
                }
                finally
                {
                    await hbCts.CancelAsync().ConfigureAwait(false);
                    try
                    {
                        await heartbeatTask.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception exception)
                    {
                        _logger?.LogWarning("PhoneBridge", $"Realtime heartbeat failed: {exception.GetType().Name}: {exception.Message}");
                    }

                    if (pendingAcks.Count > 0)
                    {
                        try
                        {
                            await Task.WhenAll(pendingAcks).ConfigureAwait(false);
                        }
                        catch (Exception exception)
                        {
                            _logger?.LogWarning("PhoneBridge", $"Pending paired-ack tasks failed: {exception.GetType().Name}");
                        }
                    }

                    if (socket.State == WebSocketState.Open)
                    {
                        await sendLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                        try
                        {
                            if (socket.State == WebSocketState.Open)
                            {
                                using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "closing", closeCts.Token).ConfigureAwait(false);
                            }
                        }
                        catch (Exception exception)
                        {
                            _logger?.LogWarning("PhoneBridge", $"WebSocket close failed: {exception.GetType().Name}");
                        }
                        finally
                        {
                            sendLock.Release();
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger?.LogWarning("PhoneBridge", $"Realtime sync attempt failed: {exception.GetType().Name}: {exception.Message}");
                try
                {
                    await Task.Delay(backoff, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (backoff < TimeSpan.FromSeconds(10))
                {
                    backoff = TimeSpan.FromTicks(Math.Min(TimeSpan.FromSeconds(10).Ticks, backoff.Ticks * 2));
                }
            }
            finally
            {
                socket?.Dispose();
            }
        }
    }

    private async Task ReadRealtimeFramesAsync(
        WebSocket socket,
        SemaphoreSlim sendLock,
        List<Task> pendingAcks,
        string topic,
        string objectPrefix,
        string userJwt,
        long capturedGeneration,
        CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var frameBuffer = new MemoryStream();

        while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open && GenerationMatches(capturedGeneration))
        {
            frameBuffer.SetLength(0);
            ValueWebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close) { return; }
                if (frameBuffer.Length + result.Count > 256 * 1024) { return; }
                frameBuffer.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text || frameBuffer.Length == 0)
            {
                continue;
            }

            pendingAcks.RemoveAll(static t => t.IsCompleted);
            HandleRealtimeEnvelope(socket, sendLock, pendingAcks, topic, frameBuffer.GetBuffer().AsSpan(0, (int)frameBuffer.Length), objectPrefix, userJwt, capturedGeneration, ct);
        }
    }

    private void HandleRealtimeEnvelope(
        WebSocket socket,
        SemaphoreSlim sendLock,
        List<Task> pendingAcks,
        string topic,
        ReadOnlySpan<byte> jsonUtf8,
        string objectPrefix,
        string userJwt,
        long capturedGeneration,
        CancellationToken ct)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(jsonUtf8.ToArray());
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("event", out JsonElement outerEvent) || !string.Equals(outerEvent.GetString(), "broadcast", StringComparison.Ordinal)) { return; }
            if (!root.TryGetProperty("payload", out JsonElement outerPayload) || outerPayload.ValueKind != JsonValueKind.Object) { return; }
            if (!outerPayload.TryGetProperty("event", out JsonElement innerEventEl) || !outerPayload.TryGetProperty("payload", out JsonElement innerPayloadEl) || innerPayloadEl.ValueKind != JsonValueKind.Object) { return; }

            string? broadcastEvent = innerEventEl.GetString();
            if (string.Equals(broadcastEvent, "paired", StringComparison.Ordinal))
            {
                string? device = innerPayloadEl.TryGetProperty("device", out JsonElement devEl) ? devEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(device))
                {
                    RecordDevicePaired(capturedGeneration, device.Trim());
                    pendingAcks.Add(TrySendPairedAckAsync(socket, sendLock, topic, ct));
                }
            }
            else if (string.Equals(broadcastEvent, "photo-ready", StringComparison.Ordinal))
            {
                string? path = innerPayloadEl.TryGetProperty("path", out JsonElement pathEl) ? pathEl.GetString() : null;
                if (PhoneBridgeUrlPolicy.IsSafeCloudObjectPath(path, objectPrefix))
                {
                    StartBackgroundLoop(() => DownloadAndCommitCloudPhotoAsync(path!, objectPrefix, userJwt, capturedGeneration, ct), "cloud-download");
                }
            }
        }
        catch (JsonException)
        {
        }
    }

    private async Task TrySendPairedAckAsync(WebSocket socket, SemaphoreSlim sendLock, string topic, CancellationToken ct)
    {
        if (socket.State != WebSocketState.Open || ct.IsCancellationRequested) { return; }
        try
        {
            string ackJson = JsonSerializer.Serialize(new
            {
                topic,
                @event = "broadcast",
                payload = new { type = "broadcast", @event = "paired-ack", payload = new { device = "Ziwa Studio" } },
                @ref = "ack",
            });
            await SendWebSocketTextAsync(socket, sendLock, ackJson, ct).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger?.LogWarning("PhoneBridge", $"Paired acknowledgement failed: {exception.GetType().Name}: {exception.Message}");
        }
    }

    private async Task RunRealtimeHeartbeatAsync(WebSocket socket, SemaphoreSlim sendLock, TimeSpan interval, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            if (socket.State != WebSocketState.Open) { break; }
            string hbJson = JsonSerializer.Serialize(new { topic = "phoenix", @event = "heartbeat", payload = new { }, @ref = "hb" });
            await SendWebSocketTextAsync(socket, sendLock, hbJson, ct).ConfigureAwait(false);
        }
    }
}
