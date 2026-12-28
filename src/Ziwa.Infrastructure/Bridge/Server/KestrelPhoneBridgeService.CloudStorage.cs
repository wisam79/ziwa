using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Bridge;
using Ziwa.Domain.Primitives;

namespace Ziwa.Infrastructure.Bridge;

public sealed partial class KestrelPhoneBridgeService
{
    private async Task RunCloudFallbackPollLoopAsync(
        Uri supabaseUri,
        string publishableKey,
        string sessionToken,
        string objectPrefix,
        string userJwt,
        long capturedGeneration,
        CancellationToken ct)
    {
        Uri listUri = new(supabaseUri, "/storage/v1/object/list/phone-bridge");
        TimeSpan normalInterval = _options.CloudPollInterval > TimeSpan.Zero
            ? _options.CloudPollInterval
            : TimeSpan.FromSeconds(4);

        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(400), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!ct.IsCancellationRequested && GenerationMatches(capturedGeneration))
        {
            TimeSpan nextDelay = normalInterval;
            try
            {
                PruneProcessedCloudCache();

                using var req = new HttpRequestMessage(HttpMethod.Post, listUri);
                string activeJwt = ResolveCurrentCloudJwt(userJwt);
                req.Headers.TryAddWithoutValidation("apikey", publishableKey);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeJwt);
                req.Content = new StringContent(
                    JsonSerializer.Serialize(new { prefix = objectPrefix + "/", limit = 10 }),
                    Encoding.UTF8,
                    "application/json");

                using HttpResponseMessage resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    nextDelay = TimeSpan.FromSeconds(15);
                }
                else if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
                {
                    DisableCloudSync(capturedGeneration, SessionInvalidMessageAr);
                    return;
                }
                else if (resp.IsSuccessStatusCode)
                {
                    string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using JsonDocument doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in doc.RootElement.EnumerateArray())
                        {
                            if (ct.IsCancellationRequested || !GenerationMatches(capturedGeneration)) { break; }
                            string? name = item.TryGetProperty("name", out JsonElement nameEl) ? nameEl.GetString() : null;
                            if (string.IsNullOrWhiteSpace(name)) { continue; }
                            string objectPath = $"{objectPrefix}/{name}";
                            if (!PhoneBridgeUrlPolicy.IsSafeCloudObjectPath(objectPath, objectPrefix)) { continue; }

                            if (name.EndsWith(".handshake.json", StringComparison.OrdinalIgnoreCase) ||
                                name.EndsWith(".handshake", StringComparison.OrdinalIgnoreCase))
                            {
                                if (_processedCloudObjects.TryAdd(objectPath, DateTimeOffset.UtcNow))
                                {
                                    await HandleCloudHandshakeObjectAsync(supabaseUri, publishableKey, objectPath, objectPrefix, activeJwt, capturedGeneration, ct).ConfigureAwait(false);
                                }

                                continue;
                            }

                            if (name.StartsWith('.'))
                            {
                                await TryDeleteCloudObjectsAsync(supabaseUri, publishableKey, [objectPath], activeJwt).ConfigureAwait(false);
                                continue;
                            }

                            await DownloadAndCommitCloudPhotoAsync(objectPath, objectPrefix, activeJwt, capturedGeneration, ct).ConfigureAwait(false);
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
                _logger?.LogWarning("PhoneBridge", $"Cloud poll attempt failed: {exception.GetType().Name}: {exception.Message}");
            }

            try
            {
                await Task.Delay(nextDelay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private string ResolveCurrentCloudJwt(string fallbackJwt)
    {
        CloudAuthSessionSnapshot? snapshot = ResolveValidCloudSession();
        if (snapshot is not null && !string.IsNullOrWhiteSpace(snapshot.AccessToken))
        {
            return snapshot.AccessToken;
        }

        lock (_stateSync)
        {
            if (!string.IsNullOrWhiteSpace(_cloudAccessToken))
            {
                return _cloudAccessToken;
            }
        }

        return fallbackJwt;
    }

    private static bool TryBuildValidatedStorageUri(Uri supabaseUri, string objectPath, string expectedPrefix, out Uri validatedUri)
    {
        validatedUri = default!;
        if (!PhoneBridgeUrlPolicy.IsSafeCloudObjectPath(objectPath, expectedPrefix))
        {
            return false;
        }

        string normalizedPrefix = expectedPrefix.TrimEnd('/');
        string relative = objectPath.Trim()[(normalizedPrefix.Length + 1)..];
        string encodedPath = string.Join(
            '/',
            normalizedPrefix.Split('/').Concat(relative.Split('/')).Select(Uri.EscapeDataString));

        Uri candidate = new(supabaseUri, $"/storage/v1/object/phone-bridge/{encodedPath}");
        string expectedAbsolutePrefix = $"/storage/v1/object/phone-bridge/{normalizedPrefix}/";
        if (!string.IsNullOrEmpty(candidate.Query) ||
            !string.IsNullOrEmpty(candidate.Fragment) ||
            !candidate.AbsolutePath.StartsWith(expectedAbsolutePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        validatedUri = candidate;
        return true;
    }

    private async Task HandleCloudHandshakeObjectAsync(
        Uri supabaseUri,
        string publishableKey,
        string objectPath,
        string expectedPrefix,
        string userJwt,
        long capturedGeneration,
        CancellationToken ct)
    {
        string activeJwt = ResolveCurrentCloudJwt(userJwt);
        if (!TryBuildValidatedStorageUri(supabaseUri, objectPath, expectedPrefix, out Uri downUri))
        {
            return;
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, downUri);
            req.Headers.TryAddWithoutValidation("apikey", publishableKey);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeJwt);

            using HttpResponseMessage resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("device", out JsonElement devEl))
                {
                    string? device = devEl.GetString();
                    if (!string.IsNullOrWhiteSpace(device))
                    {
                        RecordDevicePaired(capturedGeneration, device.Trim());
                    }
                }
            }
        }
        catch (Exception exception)
        {
            _logger?.LogWarning("PhoneBridge", $"Cloud handshake failed: {exception.GetType().Name}: {exception.Message}");
        }
        finally
        {
            await TryDeleteCloudObjectsAsync(supabaseUri, publishableKey, [objectPath], activeJwt).ConfigureAwait(false);
        }
    }

    private async Task DownloadAndCommitCloudPhotoAsync(
        string objectPath,
        string expectedPrefix,
        string userJwt,
        long capturedGeneration,
        CancellationToken ct)
    {
        Uri? supabaseUri = _authOptions.ResolveValidatedBaseUri();
        string publishableKey = _authOptions.SupabasePublishableKey ?? string.Empty;
        if (supabaseUri is null || string.IsNullOrWhiteSpace(publishableKey)) { return; }
        if (!TryBuildValidatedStorageUri(supabaseUri, objectPath, expectedPrefix, out Uri downUri)) { return; }
        if (!_processedCloudObjects.TryAdd(objectPath, DateTimeOffset.UtcNow)) { return; }

        string activeJwt = ResolveCurrentCloudJwt(userJwt);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, downUri);
            req.Headers.TryAddWithoutValidation("apikey", publishableKey);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeJwt);

            using HttpResponseMessage resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                _processedCloudObjects.TryRemove(objectPath, out _);
                return;
            }

            if (resp.Content.Headers.ContentLength is long cl && cl > _options.MaxUploadBytes)
            {
                await TryDeleteCloudObjectsAsync(supabaseUri, publishableKey, [objectPath], activeJwt).ConfigureAwait(false);
                return;
            }

            await using Stream bodyStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            (bool withinLimit, byte[]? bytes) = await ReadBoundedBytesAsync(bodyStream, _options.MaxUploadBytes, ct).ConfigureAwait(false);
            if (!withinLimit)
            {
                await TryDeleteCloudObjectsAsync(supabaseUri, publishableKey, [objectPath], activeJwt).ConfigureAwait(false);
                return;
            }

            if (bytes is null || bytes.Length == 0 || (resp.Content.Headers.ContentLength is long expectedLength && bytes.Length < expectedLength))
            {
                _processedCloudObjects.TryRemove(objectPath, out _);
                return;
            }

            if (!IsSupportedImageMagicBytes(bytes) || !TryDecodeImageBounds(bytes, out int widthPx, out int heightPx))
            {
                await TryDeleteCloudObjectsAsync(supabaseUri, publishableKey, [objectPath], activeJwt).ConfigureAwait(false);
                return;
            }

            if (!GenerationMatches(capturedGeneration)) { return; }

            AssetId assetId;
            try
            {
                assetId = _assetStore.RegisterAsset(bytes);
            }
            catch (InvalidDataException)
            {
                await TryDeleteCloudObjectsAsync(supabaseUri, publishableKey, [objectPath], activeJwt).ConfigureAwait(false);
                return;
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            string? displayName = Path.GetFileNameWithoutExtension(objectPath);

            bool committed = TryRecordPhotoArrival(
                capturedGeneration,
                new PhoneBridgeReceivedPhoto(assetId, widthPx, heightPx, PhoneBridgePhotoSource.CloudRelay, now, displayName),
                now,
                out PhoneBridgeStatus? updatedStatus);

            if (committed && updatedStatus is not null)
            {
                StatusChanged?.Invoke(updatedStatus);
            }

            await TryDeleteCloudObjectsAsync(supabaseUri, publishableKey, [objectPath], activeJwt).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _processedCloudObjects.TryRemove(objectPath, out _);
        }
        catch (Exception exception)
        {
            _logger?.LogWarning("PhoneBridge", $"Cloud photo download failed: {exception.GetType().Name}: {exception.Message}");
            _processedCloudObjects.TryRemove(objectPath, out _);
        }
    }

    private async Task TryDeleteCloudPrefixAsync(string objectPrefix, string userJwt)
    {
        Uri? supabaseUri = _authOptions.ResolveValidatedBaseUri();
        string publishableKey = _authOptions.SupabasePublishableKey ?? string.Empty;
        if (supabaseUri is null || string.IsNullOrWhiteSpace(publishableKey)) { return; }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            Uri listUri = new(supabaseUri, "/storage/v1/object/list/phone-bridge");
            using var listReq = new HttpRequestMessage(HttpMethod.Post, listUri);
            listReq.Headers.TryAddWithoutValidation("apikey", publishableKey);
            listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userJwt);
            listReq.Content = new StringContent(
                JsonSerializer.Serialize(new { prefix = objectPrefix + "/", limit = 100 }),
                Encoding.UTF8,
                "application/json");

            using HttpResponseMessage listResp = await _httpClient.SendAsync(listReq, cts.Token).ConfigureAwait(false);
            if (!listResp.IsSuccessStatusCode) { return; }

            string json = await listResp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { return; }

            var prefixes = new List<string>();
            foreach (JsonElement item in doc.RootElement.EnumerateArray())
            {
                string? name = item.TryGetProperty("name", out JsonElement nameEl) ? nameEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    string path = $"{objectPrefix}/{name}";
                    if (PhoneBridgeUrlPolicy.IsSafeCloudObjectPath(path, objectPrefix))
                    {
                        prefixes.Add(path);
                    }
                }
            }

            if (prefixes.Count > 0)
            {
                await TryDeleteCloudObjectsAsync(supabaseUri, publishableKey, prefixes, userJwt).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            _logger?.LogWarning("PhoneBridge", $"Cloud prefix cleanup failed: {exception.GetType().Name}: {exception.Message}");
        }
    }

    private async Task TryDeleteCloudObjectsAsync(
        Uri supabaseUri,
        string publishableKey,
        IReadOnlyList<string> objectPaths,
        string userJwt)
    {
        if (objectPaths.Count == 0 || string.IsNullOrWhiteSpace(userJwt)) { return; }
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Uri deleteUri = new(supabaseUri, "/storage/v1/object/phone-bridge");
            using var req = new HttpRequestMessage(HttpMethod.Delete, deleteUri);
            req.Headers.TryAddWithoutValidation("apikey", publishableKey);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userJwt);
            req.Content = new StringContent(
                JsonSerializer.Serialize(new { prefixes = objectPaths }),
                Encoding.UTF8,
                "application/json");

            using HttpResponseMessage _ = await _httpClient.SendAsync(req, cts.Token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger?.LogWarning("PhoneBridge", $"Cloud object delete failed: {exception.GetType().Name}: {exception.Message}");
        }
    }

    private void PruneProcessedCloudCache()
    {
        DateTimeOffset cutoff = DateTimeOffset.UtcNow.AddMinutes(-5);
        foreach (KeyValuePair<string, DateTimeOffset> entry in _processedCloudObjects)
        {
            if (entry.Value < cutoff)
            {
                _processedCloudObjects.TryRemove(entry.Key, out _);
            }
        }
    }
}
