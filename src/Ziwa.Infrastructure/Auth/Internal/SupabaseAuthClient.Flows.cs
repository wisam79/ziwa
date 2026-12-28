using System.Net;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Auth;

namespace Ziwa.Infrastructure.Auth;

public sealed partial class SupabaseAuthClient
{
    public async Task<UserAccountProfile> RegisterAsync(
        string name,
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Uri baseUri = RequireConfiguredBaseUri();

        string normalizedEmail = PasswordPolicyValidator.NormalizeEmail(email);
        string cleanName = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(normalizedEmail) || !normalizedEmail.Contains('@', StringComparison.Ordinal) || string.IsNullOrEmpty(password))
        {
            throw new AuthException(AuthErrorCode.ValidationFailed, "البريد الإلكتروني وكلمة المرور مطلوبة");
        }

        (bool strongOk, string? strongErr) = PasswordPolicyValidator.ValidateStrongPassword(password);
        if (!strongOk)
        {
            throw new AuthException(AuthErrorCode.ValidationFailed, strongErr!);
        }

        long generation = BeginTransition();
        var body = new Dictionary<string, object?>
        {
            ["email"] = normalizedEmail,
            ["password"] = password,
            ["data"] = new Dictionary<string, string> { ["name"] = cleanName },
        };

        (HttpStatusCode status, byte[] respBytes) = await SendAuthJsonAsync(
            HttpMethod.Post,
            new Uri(baseUri, "/auth/v1/signup"),
            body,
            bearerToken: null,
            retryTransport: false,
            cancellationToken);

        if (status is not (HttpStatusCode.OK or HttpStatusCode.Created))
        {
            throw MapRawAuthHttpFailure(status, respBytes, "فشل إنشاء الحساب");
        }

        ParsedAuthResponse auth = ParseAuthResponse(respBytes);
        if (string.IsNullOrWhiteSpace(auth.UserId) || string.IsNullOrWhiteSpace(auth.AccessToken))
        {
            UserAccountProfile pending = UserAccountProfile.Anonymous with
            {
                Email = normalizedEmail,
                DisplayName = string.IsNullOrWhiteSpace(cleanName) ? normalizedEmail : cleanName,
                Status = "pending_otp",
                UpdatedAtUtc = _clock(),
            };
            SetProfileAndCloudSession(pending, accessToken: null);
            return pending;
        }

        UserAccountProfile fetched = await FetchProfileWithFallbackAsync(
            baseUri,
            auth.AccessToken,
            auth.UserId,
            normalizedEmail,
            ResolveDisplayName(auth.DisplayName, cleanName, normalizedEmail),
            keepPendingOnNetworkError: true,
            cancellationToken);

        await CommitAuthenticatedSessionAsync(generation, baseUri, fetched, auth.AccessToken, auth.RefreshToken, cancellationToken);
        return _currentProfile;
    }

    public async Task<UserAccountProfile> VerifySignupOtpAsync(
        string email,
        string otpToken,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Uri baseUri = RequireConfiguredBaseUri();

        string normalizedEmail = PasswordPolicyValidator.NormalizeEmail(email);
        string cleanToken = PasswordPolicyValidator.ExtractOtpToken(otpToken);
        if (string.IsNullOrEmpty(normalizedEmail) || string.IsNullOrEmpty(cleanToken))
        {
            throw new AuthException(AuthErrorCode.ValidationFailed, "البريد الإلكتروني ورمز التحقق مطلوبان");
        }

        long generation = BeginTransition();
        ParsedAuthResponse auth = await VerifyOtpAcrossTypesAsync(
            baseUri,
            normalizedEmail,
            cleanToken,
            ["signup", "email", "magiclink"],
            requireAccessToken: true,
            "رمز التحقق غير صحيح أو منتهي الصلاحية",
            cancellationToken);

        UserAccountProfile fetched = await FetchProfileWithFallbackAsync(
            baseUri,
            auth.AccessToken,
            auth.UserId,
            normalizedEmail,
            ResolveDisplayName(auth.DisplayName, string.Empty, normalizedEmail),
            keepPendingOnNetworkError: false,
            cancellationToken);

        await CommitAuthenticatedSessionAsync(generation, baseUri, fetched, auth.AccessToken, auth.RefreshToken, cancellationToken);
        return _currentProfile;
    }

    public async Task ResendSignupOtpAsync(string email, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Uri baseUri = RequireConfiguredBaseUri();

        string normalizedEmail = PasswordPolicyValidator.NormalizeEmail(email);
        if (string.IsNullOrEmpty(normalizedEmail))
        {
            throw new AuthException(AuthErrorCode.ValidationFailed, "البريد الإلكتروني مطلوب لإعادة الإرسال");
        }

        (HttpStatusCode status, byte[] respBytes) = await SendAuthJsonAsync(
            HttpMethod.Post,
            new Uri(baseUri, "/auth/v1/resend"),
            new { type = "signup", email = normalizedEmail },
            bearerToken: null,
            retryTransport: false,
            cancellationToken);

        if (status != HttpStatusCode.OK)
        {
            throw MapRawAuthHttpFailure(status, respBytes, "فشل إعادة إرسال رمز التحقق");
        }
    }

    public async Task<UserAccountProfile> LoginWithPasswordAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Uri baseUri = RequireConfiguredBaseUri();

        (bool valid, string normalizedEmail, string? errMsg) = PasswordPolicyValidator.ValidateLoginInput(email, password);
        if (!valid)
        {
            throw new AuthException(AuthErrorCode.ValidationFailed, errMsg!);
        }

        long generation = BeginTransition();
        (HttpStatusCode status, byte[] respBytes) = await SendAuthJsonAsync(
            HttpMethod.Post,
            new Uri(baseUri, "/auth/v1/token?grant_type=password"),
            new { email = normalizedEmail, password },
            bearerToken: null,
            retryTransport: false,
            cancellationToken);

        if (status != HttpStatusCode.OK)
        {
            throw MapRawAuthHttpFailure(status, respBytes, "البريد الإلكتروني أو كلمة المرور غير صحيحة");
        }

        ParsedAuthResponse auth = ParseAuthResponse(respBytes);
        if (string.IsNullOrWhiteSpace(auth.UserId) || string.IsNullOrWhiteSpace(auth.AccessToken))
        {
            throw new AuthException(AuthErrorCode.ServerError, "استجابة تسجيل الدخول تفتقر لبيانات الجلسة");
        }

        UserAccountProfile fetched = await FetchProfileWithFallbackAsync(
            baseUri,
            auth.AccessToken,
            auth.UserId,
            string.IsNullOrWhiteSpace(auth.Email) ? normalizedEmail : auth.Email,
            ResolveDisplayName(auth.DisplayName, string.Empty, normalizedEmail),
            keepPendingOnNetworkError: false,
            cancellationToken);

        await CommitAuthenticatedSessionAsync(generation, baseUri, fetched, auth.AccessToken, auth.RefreshToken, cancellationToken);
        return _currentProfile;
    }

    public async Task<UserAccountProfile> LoginWithGoogleAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Uri baseUri = RequireConfiguredBaseUri();

        long generation = BeginTransition();
        await using var receiver = new LoopbackOAuthReceiver();
        Uri authorizeUri = LoopbackOAuthReceiver.BuildSupabaseGoogleAuthorizeUri(baseUri, receiver.CallbackUri, receiver.CodeChallenge);
        await _browserLauncher.OpenUrlAsync(authorizeUri, cancellationToken);

        OAuthCodeResult authorization = await receiver.WaitForCodeAsync(_options.OAuthCallbackTimeout, cancellationToken);
        ParsedAuthResponse tokens = await ExchangeOAuthCodeAsync(baseUri, authorization.AuthorizationCode, receiver.CodeVerifier, cancellationToken);
        ParsedAuthUserInfo userInfo = await FetchAuthUserAsync(baseUri, tokens.AccessToken, cancellationToken);

        UserAccountProfile fetched = await FetchProfileWithFallbackAsync(
            baseUri,
            tokens.AccessToken,
            userInfo.UserId,
            userInfo.Email,
            ResolveDisplayName(userInfo.FullName, string.Empty, userInfo.Email),
            keepPendingOnNetworkError: false,
            cancellationToken);

        await CommitAuthenticatedSessionAsync(generation, baseUri, fetched, tokens.AccessToken, tokens.RefreshToken, cancellationToken);
        return _currentProfile;
    }

    private async Task<ParsedAuthResponse> ExchangeOAuthCodeAsync(
        Uri baseUri,
        string authorizationCode,
        string codeVerifier,
        CancellationToken cancellationToken)
    {
        (HttpStatusCode status, byte[] respBytes) = await SendAuthJsonAsync(
            HttpMethod.Post,
            new Uri(baseUri, "/auth/v1/token?grant_type=pkce"),
            new { auth_code = authorizationCode, code_verifier = codeVerifier },
            bearerToken: null,
            retryTransport: false,
            cancellationToken);

        if (status != HttpStatusCode.OK)
        {
            throw MapRawAuthHttpFailure(status, respBytes, "تعذر تبادل رمز الدخول مع خادم المصادقة");
        }

        ParsedAuthResponse auth = ParseAuthResponse(respBytes);
        if (string.IsNullOrWhiteSpace(auth.AccessToken))
        {
            throw new AuthException(AuthErrorCode.OAuthFailed, "لم يتضمن رد المصادقة رمز دخول صالحاً");
        }

        return auth;
    }

    public async Task RequestPasswordRecoveryAsync(string email, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Uri baseUri = RequireConfiguredBaseUri();

        string normalizedEmail = PasswordPolicyValidator.NormalizeEmail(email);
        if (string.IsNullOrEmpty(normalizedEmail))
        {
            throw new AuthException(AuthErrorCode.ValidationFailed, "البريد الإلكتروني مطلوب لاستعادة كلمة المرور");
        }

        (HttpStatusCode status, byte[] respBytes) = await SendAuthJsonAsync(
            HttpMethod.Post,
            new Uri(baseUri, "/auth/v1/recover"),
            new { email = normalizedEmail },
            bearerToken: null,
            retryTransport: false,
            cancellationToken);

        if (status != HttpStatusCode.OK)
        {
            throw MapRawAuthHttpFailure(status, respBytes, "فشل إرسال رمز استعادة كلمة المرور");
        }
    }

    public async Task<UserAccountProfile> CompletePasswordRecoveryAsync(
        string email,
        string recoveryOtp,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Uri baseUri = RequireConfiguredBaseUri();

        string normalizedEmail = PasswordPolicyValidator.NormalizeEmail(email);
        string cleanOtp = PasswordPolicyValidator.ExtractOtpToken(recoveryOtp);
        string cleanPassword = (newPassword ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(normalizedEmail) || string.IsNullOrEmpty(cleanOtp) || string.IsNullOrEmpty(cleanPassword))
        {
            throw new AuthException(AuthErrorCode.ValidationFailed, "جميع حقول استعادة كلمة المرور مطلوبة");
        }

        (bool strongOk, string? strongErr) = PasswordPolicyValidator.ValidateStrongPassword(cleanPassword);
        if (!strongOk)
        {
            throw new AuthException(AuthErrorCode.ValidationFailed, strongErr!);
        }

        long generation = BeginTransition();
        ParsedAuthResponse auth = await VerifyOtpAcrossTypesAsync(
            baseUri,
            normalizedEmail,
            cleanOtp,
            ["recovery", "magiclink", "signup", "email"],
            requireAccessToken: true,
            "رمز الاستعادة غير صحيح أو منتهي الصلاحية",
            cancellationToken);

        (HttpStatusCode updateStatus, byte[] updateBytes) = await SendAuthJsonAsync(
            HttpMethod.Put,
            new Uri(baseUri, "/auth/v1/user"),
            new { password = cleanPassword },
            bearerToken: auth.AccessToken,
            retryTransport: false,
            cancellationToken);

        if (updateStatus != HttpStatusCode.OK)
        {
            throw MapRawAuthHttpFailure(updateStatus, updateBytes, "تعذر تحديث كلمة المرور الجديدة");
        }

        UserAccountProfile fetched = await FetchProfileWithFallbackAsync(
            baseUri,
            auth.AccessToken,
            auth.UserId,
            normalizedEmail,
            ResolveDisplayName(auth.DisplayName, string.Empty, normalizedEmail),
            keepPendingOnNetworkError: true,
            cancellationToken);

        await CommitAuthenticatedSessionAsync(generation, baseUri, fetched, auth.AccessToken, auth.RefreshToken, cancellationToken);
        return _currentProfile;
    }
}
