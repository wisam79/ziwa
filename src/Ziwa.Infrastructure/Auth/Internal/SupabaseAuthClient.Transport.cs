using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Auth;
using Ziwa.Infrastructure.Ai;

namespace Ziwa.Infrastructure.Auth;

public sealed partial class SupabaseAuthClient
{
    private async Task CommitAuthenticatedSessionAsync(
        long generation,
        Uri baseUri,
        UserAccountProfile profile,
        string accessToken,
        string refreshToken,
        CancellationToken cancellationToken)
    {
        await _sessionMutex.WaitAsync(cancellationToken);
        try
        {
            if (Interlocked.Read(ref _transitionGeneration) != generation)
            {
                throw new AuthException(AuthErrorCode.SessionTransitionStale, "تم إلغاء الجلسة بسبب تسجيل خروج أو دخول أحدث");
            }

            await _localStore.ClearAsync(cancellationToken);
            var pendingSession = new PersistedAuthSession(profile, accessToken, refreshToken, ActiveSessionId: null);
            await _localStore.SaveAsync(pendingSession, cancellationToken);

            string? claimedSessionId = await TryClaimSessionAsync(baseUri, accessToken, cancellationToken);
            if (Interlocked.Read(ref _transitionGeneration) != generation)
            {
                await ClearSessionStateLockedAsync(CancellationToken.None);
                throw new AuthException(AuthErrorCode.SessionTransitionStale, "تم إلغاء الجلسة بسبب تسجيل خروج أو دخول أحدث");
            }

            if (!string.IsNullOrWhiteSpace(claimedSessionId))
            {
                await _localStore.SaveAsync(pendingSession with { ActiveSessionId = claimedSessionId }, cancellationToken);
            }

            SetProfileAndCloudSession(profile, accessToken);
        }
        finally
        {
            _sessionMutex.Release();
        }
    }

    private async Task<RefreshOutcome> RefreshAccessTokenLockedAsync(
        Uri baseUri,
        PersistedAuthSession local,
        long generationSnapshot,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(local.RefreshToken))
        {
            return new RefreshOutcome(RefreshStatus.InvalidOrRevoked, null);
        }

        string usedRefreshToken = local.RefreshToken;
        try
        {
            (HttpStatusCode status, byte[] respBytes) = await SendAuthJsonAsync(
                HttpMethod.Post,
                new Uri(baseUri, "/auth/v1/token?grant_type=refresh_token"),
                new { refresh_token = usedRefreshToken },
                bearerToken: null,
                retryTransport: false,
                ct);

            if (status != HttpStatusCode.OK)
            {
                if (status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    PersistedAuthSession? stored = await _localStore.LoadAsync(ct);
                    if (stored is not null &&
                        !string.IsNullOrWhiteSpace(stored.RefreshToken) &&
                        !string.Equals(stored.RefreshToken, usedRefreshToken, StringComparison.Ordinal))
                    {
                        return new RefreshOutcome(RefreshStatus.AdoptedConcurrentRotation, stored);
                    }

                    return new RefreshOutcome(RefreshStatus.InvalidOrRevoked, null);
                }

                return new RefreshOutcome(RefreshStatus.TransientError, null);
            }

            if (Interlocked.Read(ref _transitionGeneration) != generationSnapshot)
            {
                return new RefreshOutcome(RefreshStatus.InvalidOrRevoked, null);
            }

            ParsedAuthResponse auth = ParseAuthResponse(respBytes);
            if (string.IsNullOrWhiteSpace(auth.AccessToken))
            {
                return new RefreshOutcome(RefreshStatus.TransientError, null);
            }

            string nextRefresh = !string.IsNullOrWhiteSpace(auth.RefreshToken) ? auth.RefreshToken : usedRefreshToken;
            PersistedAuthSession rotated = local with { AccessToken = auth.AccessToken, RefreshToken = nextRefresh };
            await _localStore.SaveAsync(rotated, ct);
            return new RefreshOutcome(RefreshStatus.Succeeded, rotated);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return new RefreshOutcome(RefreshStatus.TransientError, null);
        }
    }

    private async Task<string?> TryClaimSessionAsync(Uri baseUri, string accessToken, CancellationToken ct)
    {
        try
        {
            string sid = ModalAiUpscaler.GenerateCryptographicUuidV4();
            (HttpStatusCode status, _) = await SendAuthJsonAsync(
                HttpMethod.Post,
                new Uri(baseUri, "/rest/v1/rpc/claim_session"),
                new { p_session_id = sid, p_app_version = _options.AppVersion },
                bearerToken: accessToken,
                retryTransport: true,
                ct);

            return status == HttpStatusCode.OK ? sid : null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<SessionCheckOutcome> VerifyActiveSessionAsync(
        Uri baseUri,
        string accessToken,
        string activeSessionId,
        CancellationToken ct)
    {
        try
        {
            (HttpStatusCode status, byte[] respBytes) = await SendAuthJsonAsync(
                HttpMethod.Post,
                new Uri(baseUri, "/rest/v1/rpc/check_session"),
                new { p_session_id = activeSessionId },
                bearerToken: accessToken,
                retryTransport: true,
                ct);

            if (status != HttpStatusCode.OK)
            {
                return SessionCheckOutcome.ActiveOrNetworkUnknown;
            }

            using JsonDocument doc = JsonDocument.Parse(respBytes);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return SessionCheckOutcome.ActiveOrNetworkUnknown;
            }

            bool superseded = root.TryGetProperty("superseded", out JsonElement supEl) && supEl.ValueKind == JsonValueKind.True;
            bool active = !root.TryGetProperty("active", out JsonElement actEl) || actEl.ValueKind != JsonValueKind.False;
            return (superseded || !active) ? SessionCheckOutcome.Superseded : SessionCheckOutcome.ActiveOrNetworkUnknown;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return SessionCheckOutcome.ActiveOrNetworkUnknown;
        }
    }

    private async Task<ParsedAuthUserInfo> FetchAuthUserAsync(Uri baseUri, string accessToken, CancellationToken ct)
    {
        (HttpStatusCode status, byte[] respBytes) = await SendAuthJsonAsync(
            HttpMethod.Get,
            new Uri(baseUri, "/auth/v1/user"),
            bodyPayload: null,
            bearerToken: accessToken,
            retryTransport: true,
            ct);

        if (status != HttpStatusCode.OK)
        {
            throw new AuthException(AuthErrorCode.OAuthFailed, "تعذر قراءة بيانات الحساب بعد تسجيل الدخول عبر Google");
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(respBytes);
            JsonElement root = doc.RootElement;
            string userId = GetJsonString(root, "id") ?? string.Empty;
            string email = GetJsonString(root, "email") ?? string.Empty;
            string fullName = string.Empty;
            if (root.TryGetProperty("user_metadata", out JsonElement meta) && meta.ValueKind == JsonValueKind.Object)
            {
                fullName = GetJsonString(meta, "full_name") ?? GetJsonString(meta, "name") ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(userId))
            {
                throw new AuthException(AuthErrorCode.OAuthFailed, "لم يتضمن رد المصادقة معرّف المستخدم");
            }

            return new ParsedAuthUserInfo(userId, email, fullName);
        }
        catch (JsonException ex)
        {
            throw new AuthException(AuthErrorCode.OAuthFailed, "استجابة بيانات المستخدم غير صالحة", ex);
        }
    }

    private async Task<(HttpStatusCode StatusCode, byte[] Body)> SendAuthJsonAsync(
        HttpMethod method,
        Uri uri,
        object? bodyPayload,
        string? bearerToken,
        bool retryTransport,
        CancellationToken ct)
    {
        string? jsonBody = bodyPayload is null ? null : JsonSerializer.Serialize(bodyPayload);
        string publishableKey = _options.SupabasePublishableKey ?? string.Empty;
        int maxAttempts = retryTransport ? TransportRetryDelays.Length + 1 : 1;

        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            using var req = new HttpRequestMessage(method, uri);
            req.Headers.TryAddWithoutValidation("apikey", publishableKey);
            if (!string.IsNullOrWhiteSpace(bearerToken))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken.Trim());
            }

            if (jsonBody is not null)
            {
                req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            }

            try
            {
                using HttpResponseMessage resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                byte[] bytes = await ReadBoundedBytesAsync(resp, ct);
                return (resp.StatusCode, bytes);
            }
            catch (HttpRequestException) when (attempt < maxAttempts - 1)
            {
                await Task.Delay(TransportRetryDelays[attempt], ct);
            }
            catch (HttpRequestException ex)
            {
                throw new AuthException(AuthErrorCode.NetworkUnavailable, "تعذر الاتصال بخوادم المصادقة. يرجى التحقق من اتصال الإنترنت", ex);
            }
        }

        throw new AuthException(AuthErrorCode.NetworkUnavailable, "تعذر الاتصال بخوادم المصادقة");
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        await using Stream stream = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[8192];
        int total = 0;
        while (true)
        {
            int n = await stream.ReadAsync(buffer, ct);
            if (n == 0) { break; }
            int take = Math.Min(n, MaxResponseBytes - total);
            if (take > 0)
            {
                ms.Write(buffer, 0, take);
                total += take;
            }

            if (total >= MaxResponseBytes) { break; }
        }

        return ms.ToArray();
    }

    private async Task ClearSessionStateLockedAsync(CancellationToken ct)
    {
        await _localStore.ClearAsync(ct);
        SetProfileAndCloudSession(UserAccountProfile.Anonymous, accessToken: null);
    }
}
