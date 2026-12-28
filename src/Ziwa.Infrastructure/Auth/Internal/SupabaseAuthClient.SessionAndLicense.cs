using System.Net;
using System.Text.Json;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Auth;

namespace Ziwa.Infrastructure.Auth;

public sealed partial class SupabaseAuthClient
{
    public async Task<UserAccountProfile> ActivateLicenseKeyAsync(
        string licenseKey,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Uri baseUri = RequireConfiguredBaseUri();

        string trimmedKey = (licenseKey ?? string.Empty).Trim();
        if (trimmedKey.Length == 0)
        {
            throw new AuthException(AuthErrorCode.ValidationFailed, "مفتاح الترخيص لا يمكن أن يكون فارغاً");
        }

        await _sessionMutex.WaitAsync(cancellationToken);
        try
        {
            long generationSnapshot = Interlocked.Read(ref _transitionGeneration);
            PersistedAuthSession? local = await _localStore.LoadAsync(cancellationToken);
            if (local is null || string.IsNullOrWhiteSpace(local.AccessToken) || !local.Profile.IsAuthenticated)
            {
                throw new AuthException(AuthErrorCode.SessionExpired, "يرجى تسجيل الدخول أولاً قبل تفعيل الترخيص");
            }

            string deviceId = ComputeDeviceHash();
            var activatePayload = new { p_key = trimmedKey, p_device_id = deviceId };
            Uri activateUri = new(baseUri, "/rest/v1/rpc/activate_license");
            (HttpStatusCode status, byte[] respBytes) = await SendAuthJsonAsync(
                HttpMethod.Post,
                activateUri,
                activatePayload,
                bearerToken: local.AccessToken,
                retryTransport: false,
                cancellationToken);

            if (status == HttpStatusCode.Unauthorized)
            {
                RefreshOutcome refreshOutcome = await RefreshAccessTokenLockedAsync(baseUri, local, generationSnapshot, cancellationToken);
                if (refreshOutcome.Status is RefreshStatus.Succeeded or RefreshStatus.AdoptedConcurrentRotation &&
                    refreshOutcome.UpdatedSession is not null)
                {
                    local = refreshOutcome.UpdatedSession;
                    (status, respBytes) = await SendAuthJsonAsync(
                        HttpMethod.Post,
                        activateUri,
                        activatePayload,
                        bearerToken: local.AccessToken,
                        retryTransport: false,
                        cancellationToken);
                }
                else if (refreshOutcome.Status == RefreshStatus.InvalidOrRevoked)
                {
                    await ClearSessionStateLockedAsync(cancellationToken);
                    throw new AuthException(AuthErrorCode.SessionExpired, "انتهت صلاحية الجلسة — يرجى تسجيل الدخول مجدداً");
                }
            }

            if (status != HttpStatusCode.OK)
            {
                string? msg = TryExtractErrorMessage(respBytes);
                throw new AuthException(
                    AuthErrorCode.LicenseInvalidOrUsed,
                    string.IsNullOrWhiteSpace(msg) ? "مفتاح الترخيص غير صالح أو تم استخدامه مسبقاً" : msg);
            }

            UserAccountProfile refreshedProfile = await FetchProfileWithFallbackAsync(
                baseUri,
                local.AccessToken,
                local.Profile.UserId,
                local.Profile.Email,
                local.Profile.DisplayName,
                keepPendingOnNetworkError: false,
                cancellationToken);

            if (Interlocked.Read(ref _transitionGeneration) != generationSnapshot)
            {
                throw new AuthException(AuthErrorCode.SessionTransitionStale, "تم تسجيل الخروج أثناء تفعيل الترخيص");
            }

            PersistedAuthSession updated = local with { Profile = refreshedProfile };
            await _localStore.SaveAsync(updated, cancellationToken);
            SetProfileAndCloudSession(refreshedProfile, updated.AccessToken);
            return refreshedProfile;
        }
        finally
        {
            _sessionMutex.Release();
        }
    }

    public async Task<UserAccountProfile> CheckSessionStatusAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _sessionMutex.WaitAsync(cancellationToken);
        try
        {
            long generationSnapshot = Interlocked.Read(ref _transitionGeneration);
            PersistedAuthSession? local = await _localStore.LoadAsync(cancellationToken);
            if (local is null || string.IsNullOrWhiteSpace(local.AccessToken) || !local.Profile.IsAuthenticated)
            {
                if (Interlocked.Read(ref _transitionGeneration) != generationSnapshot)
                {
                    throw new AuthException(AuthErrorCode.SessionTransitionStale, "تم تغيير حالة الجلسة أثناء المزامنة");
                }

                SetProfileAndCloudSession(UserAccountProfile.Anonymous, accessToken: null);
                return _currentProfile;
            }

            DateTimeOffset nowUtc = _clock();
            UserAccountProfile locallyChecked = ApplyLocalExpiryCheck(local.Profile, nowUtc);
            bool locallyExpired = !Equals(locallyChecked, local.Profile);
            PersistedAuthSession fallbackSession = locallyExpired ? local with { Profile = locallyChecked } : local;

            Uri? baseUri = _options.ResolveValidatedBaseUri();
            if (baseUri is null)
            {
                if (Interlocked.Read(ref _transitionGeneration) != generationSnapshot)
                {
                    throw new AuthException(AuthErrorCode.SessionTransitionStale, "تم تغيير حالة الجلسة أثناء المزامنة");
                }

                if (locallyExpired)
                {
                    await _localStore.SaveAsync(fallbackSession, cancellationToken);
                }

                SetProfileAndCloudSession(fallbackSession.Profile, fallbackSession.AccessToken);
                return fallbackSession.Profile;
            }

            (ProfileFetchOutcome fetchOutcome, SupabaseProfileDto? profileDto) = await TryFetchProfileOnceAsync(
                baseUri,
                local.AccessToken,
                local.Profile.UserId,
                cancellationToken);

            if (fetchOutcome == ProfileFetchOutcome.Unauthorized)
            {
                RefreshOutcome refreshOutcome = await RefreshAccessTokenLockedAsync(baseUri, local, generationSnapshot, cancellationToken);
                if (refreshOutcome.Status is RefreshStatus.Succeeded or RefreshStatus.AdoptedConcurrentRotation &&
                    refreshOutcome.UpdatedSession is not null)
                {
                    local = refreshOutcome.UpdatedSession;
                    fallbackSession = locallyExpired ? local with { Profile = locallyChecked } : local;
                    (fetchOutcome, profileDto) = await TryFetchProfileOnceAsync(baseUri, local.AccessToken, local.Profile.UserId, cancellationToken);
                }
                else if (refreshOutcome.Status == RefreshStatus.InvalidOrRevoked)
                {
                    await ClearSessionStateLockedAsync(cancellationToken);
                    return UserAccountProfile.Anonymous;
                }
                else
                {
                    if (Interlocked.Read(ref _transitionGeneration) != generationSnapshot)
                    {
                        throw new AuthException(AuthErrorCode.SessionTransitionStale, "تم تغيير حالة الجلسة أثناء المزامنة");
                    }

                    if (locallyExpired)
                    {
                        await _localStore.SaveAsync(fallbackSession, cancellationToken);
                    }

                    SetProfileAndCloudSession(fallbackSession.Profile, fallbackSession.AccessToken);
                    return fallbackSession.Profile;
                }
            }

            if (Interlocked.Read(ref _transitionGeneration) != generationSnapshot)
            {
                throw new AuthException(AuthErrorCode.SessionTransitionStale, "تم تغيير حالة الجلسة أثناء المزامنة");
            }

            if (fetchOutcome != ProfileFetchOutcome.Succeeded || profileDto is null)
            {
                if (locallyExpired)
                {
                    await _localStore.SaveAsync(fallbackSession, cancellationToken);
                }

                SetProfileAndCloudSession(fallbackSession.Profile, fallbackSession.AccessToken);
                return fallbackSession.Profile;
            }

            UserAccountProfile syncedProfile = local.Profile with
            {
                Plan = string.IsNullOrWhiteSpace(profileDto.Plan) ? "free" : profileDto.Plan.Trim().ToLowerInvariant(),
                Status = string.IsNullOrWhiteSpace(profileDto.Status) ? "none" : profileDto.Status.Trim().ToLowerInvariant(),
                ExpiresAtUtc = profileDto.ExpiresAtUtc,
                LicenseKey = profileDto.LicenseKey,
                UpdatedAtUtc = _clock(),
            };

            string? activeSessionId = local.ActiveSessionId;
            if (string.IsNullOrWhiteSpace(activeSessionId))
            {
                activeSessionId = await TryClaimSessionAsync(baseUri, local.AccessToken, cancellationToken);
            }
            else
            {
                SessionCheckOutcome sessionCheck = await VerifyActiveSessionAsync(baseUri, local.AccessToken, activeSessionId, cancellationToken);
                if (sessionCheck == SessionCheckOutcome.Superseded)
                {
                    await ClearSessionStateLockedAsync(cancellationToken);
                    throw new AuthException(
                        AuthErrorCode.SessionSuperseded,
                        $"{SupabaseAuthErrorMapper.SessionSupersededMarker}: تم تسجيل الدخول إلى حسابك من جهاز آخر — هذه الجلسة لم تعد نشطة");
                }
            }

            if (Interlocked.Read(ref _transitionGeneration) != generationSnapshot)
            {
                throw new AuthException(AuthErrorCode.SessionTransitionStale, "تم تسجيل الخروج أثناء مزامنة الجلسة");
            }

            PersistedAuthSession finalSession = local with { Profile = syncedProfile, ActiveSessionId = activeSessionId };
            await _localStore.SaveAsync(finalSession, cancellationToken);
            SetProfileAndCloudSession(syncedProfile, finalSession.AccessToken);
            return syncedProfile;
        }
        finally
        {
            _sessionMutex.Release();
        }
    }

    public async Task<CloudAiQuotaSnapshot?> FetchServerDailyQuotaAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        Uri? baseUri = _options.ResolveValidatedBaseUri();
        CloudAuthSessionSnapshot? cloudSession = _cloudSessionStore.GetCurrentSession();
        if (baseUri is null || cloudSession is null || string.IsNullOrWhiteSpace(cloudSession.AccessToken) ||
            !Guid.TryParse(cloudSession.UserId, out Guid userGuid))
        {
            return null;
        }

        try
        {
            (HttpStatusCode status, byte[] respBytes) = await SendAuthJsonAsync(
                HttpMethod.Post,
                new Uri(baseUri, "/rest/v1/rpc/check_and_record_ai_usage"),
                new
                {
                    p_user_id = userGuid.ToString("D"),
                    p_daily_limit = 0,
                    p_image_bytes = 0L,
                    p_exec_seconds = 0,
                    p_cost_usd = 0,
                    p_check_only = true,
                },
                bearerToken: cloudSession.AccessToken,
                retryTransport: false,
                cancellationToken);

            if (status != HttpStatusCode.OK)
            {
                return null;
            }

            using JsonDocument doc = JsonDocument.Parse(respBytes);
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("used_today", out JsonElement usedEl) &&
                root.TryGetProperty("daily_limit", out JsonElement limitEl) &&
                usedEl.TryGetInt32(out int usedToday) &&
                limitEl.TryGetInt32(out int dailyLimit) &&
                dailyLimit > 0 &&
                usedToday >= 0)
            {
                return new CloudAiQuotaSnapshot(usedToday, dailyLimit, _clock(), cloudSession.UserIdentifier);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
        }

        return null;
    }

    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        BeginTransition();
        SetProfileAndCloudSession(UserAccountProfile.Anonymous, accessToken: null);

        await _sessionMutex.WaitAsync(CancellationToken.None);
        try
        {
            PersistedAuthSession? local = await _localStore.LoadAsync(CancellationToken.None);
            Uri? baseUri = _options.ResolveValidatedBaseUri();
            if (baseUri is not null && local is not null && !string.IsNullOrWhiteSpace(local.AccessToken))
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                    await SendAuthJsonAsync(
                        HttpMethod.Post,
                        new Uri(baseUri, "/auth/v1/logout"),
                        bodyPayload: null,
                        bearerToken: local.AccessToken,
                        retryTransport: false,
                        cts.Token);
                }
                catch
                {
                }
            }

            await ClearSessionStateLockedAsync(CancellationToken.None);
        }
        finally
        {
            _sessionMutex.Release();
        }
    }

    private async Task<ParsedAuthResponse> VerifyOtpAcrossTypesAsync(
        Uri baseUri,
        string email,
        string otpToken,
        IReadOnlyList<string> verifyTypes,
        bool requireAccessToken,
        string fallbackErrorAr,
        CancellationToken ct)
    {
        AuthException? lastError = null;
        foreach (string verifyType in verifyTypes)
        {
            (HttpStatusCode status, byte[] respBytes) = await SendAuthJsonAsync(
                HttpMethod.Post,
                new Uri(baseUri, "/auth/v1/verify"),
                new { type = verifyType, email, token = otpToken },
                bearerToken: null,
                retryTransport: false,
                ct);

            if (status == HttpStatusCode.OK)
            {
                ParsedAuthResponse parsed = ParseAuthResponse(respBytes);
                bool hasIdentity = !string.IsNullOrWhiteSpace(parsed.UserId);
                bool hasToken = !requireAccessToken || !string.IsNullOrWhiteSpace(parsed.AccessToken);
                if (hasIdentity && hasToken)
                {
                    return parsed;
                }
            }

            lastError = MapRawAuthHttpFailure(status, respBytes, fallbackErrorAr);
        }

        throw lastError ?? new AuthException(AuthErrorCode.OtpInvalidOrExpired, fallbackErrorAr);
    }

    private async Task<UserAccountProfile> FetchProfileWithFallbackAsync(
        Uri baseUri,
        string accessToken,
        string userId,
        string email,
        string displayName,
        bool keepPendingOnNetworkError,
        CancellationToken ct)
    {
        (ProfileFetchOutcome outcome, SupabaseProfileDto? dto) = await TryFetchProfileOnceAsync(baseUri, accessToken, userId, ct);
        if (outcome == ProfileFetchOutcome.Succeeded && dto is not null)
        {
            return new UserAccountProfile(
                UserId: userId,
                Email: email,
                DisplayName: displayName,
                Plan: string.IsNullOrWhiteSpace(dto.Plan) ? "free" : dto.Plan.Trim().ToLowerInvariant(),
                Status: string.IsNullOrWhiteSpace(dto.Status) ? "none" : dto.Status.Trim().ToLowerInvariant(),
                ExpiresAtUtc: dto.ExpiresAtUtc,
                LicenseKey: dto.LicenseKey,
                UpdatedAtUtc: _clock());
        }

        if (keepPendingOnNetworkError)
        {
            return new UserAccountProfile(userId, email, displayName, "free", "pending", null, null, _clock());
        }

        if (outcome == ProfileFetchOutcome.Unauthorized)
        {
            throw new AuthException(AuthErrorCode.SessionExpired, "الجلسة منتهية أو غير مصرح بها");
        }

        throw new AuthException(AuthErrorCode.NetworkUnavailable, "فشل جلب بيانات الحساب الشخصي من السيرفر");
    }

    private async Task<(ProfileFetchOutcome Outcome, SupabaseProfileDto? Profile)> TryFetchProfileOnceAsync(
        Uri baseUri,
        string accessToken,
        string userId,
        CancellationToken ct)
    {
        try
        {
            string encodedUserId = Uri.EscapeDataString(userId);
            Uri profileUri = new(baseUri, $"/rest/v1/profiles?select=plan,expires_at,license_key,status&id=eq.{encodedUserId}");

            (HttpStatusCode status, byte[] respBytes) = await SendAuthJsonAsync(HttpMethod.Get, profileUri, null, accessToken, retryTransport: true, ct);
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) { return (ProfileFetchOutcome.Unauthorized, null); }
            if (status != HttpStatusCode.OK) { return (ProfileFetchOutcome.TransientError, null); }

            using JsonDocument doc = JsonDocument.Parse(respBytes);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
            {
                return (ProfileFetchOutcome.Succeeded, ParseProfileDto(doc.RootElement[0]));
            }

            (HttpStatusCode rpcStatus, byte[] rpcBytes) = await SendAuthJsonAsync(
                HttpMethod.Post,
                new Uri(baseUri, "/rest/v1/rpc/ensure_profile_exists"),
                new { },
                accessToken,
                retryTransport: false,
                ct);

            if (rpcStatus == HttpStatusCode.OK)
            {
                using JsonDocument rpcDoc = JsonDocument.Parse(rpcBytes);
                if (rpcDoc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    return (ProfileFetchOutcome.Succeeded, ParseProfileDto(rpcDoc.RootElement));
                }
            }

            return (ProfileFetchOutcome.TransientError, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return (ProfileFetchOutcome.TransientError, null);
        }
    }
}
