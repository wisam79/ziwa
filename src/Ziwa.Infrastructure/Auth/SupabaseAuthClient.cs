using Ziwa.Application.Abstractions;
using Ziwa.Domain.Auth;

namespace Ziwa.Infrastructure.Auth;

public sealed partial class SupabaseAuthClient : ISupabaseAuthClient, IDisposable
{
    private const int MaxResponseBytes = 64 * 1024;
    private static readonly TimeSpan[] TransportRetryDelays =
    [
        TimeSpan.FromMilliseconds(250),
        TimeSpan.FromMilliseconds(600),
    ];

    private readonly SupabaseAuthOptions _options;
    private readonly ILocalAuthSessionStore _localStore;
    private readonly ICloudAuthSessionStore _cloudSessionStore;
    private readonly IBrowserLauncher _browserLauncher;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Func<DateTimeOffset> _clock;
    private readonly SemaphoreSlim _sessionMutex = new(1, 1);

    private long _transitionGeneration;
    private UserAccountProfile _currentProfile = UserAccountProfile.Anonymous;
    private bool _disposed;

    public SupabaseAuthClient(
        SupabaseAuthOptions options,
        ILocalAuthSessionStore localStore,
        ICloudAuthSessionStore cloudSessionStore,
        IBrowserLauncher? browserLauncher = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _localStore = localStore ?? throw new ArgumentNullException(nameof(localStore));
        _cloudSessionStore = cloudSessionStore ?? throw new ArgumentNullException(nameof(cloudSessionStore));
        _browserLauncher = browserLauncher ?? new SystemBrowserLauncher();
        _clock = _options.Clock ?? (() => DateTimeOffset.UtcNow);

        _httpClient = _options.CustomHttpHandler is not null
            ? new HttpClient(_options.CustomHttpHandler, disposeHandler: false)
            : new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) });
        _ownsHttpClient = true;
        _httpClient.Timeout = _options.HttpTimeout > TimeSpan.Zero ? _options.HttpTimeout : TimeSpan.FromSeconds(15);
    }

    public event Action? StateChanged;

    public UserAccountProfile CurrentProfile => _currentProfile;
    public bool IsAuthenticated => _currentProfile.IsAuthenticated;
    public bool IsConfigured => _options.ResolveValidatedBaseUri() is not null;

    public async Task<UserAccountProfile> InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        long generationSnapshot = Interlocked.Read(ref _transitionGeneration);
        await _sessionMutex.WaitAsync(cancellationToken);
        try
        {
            PersistedAuthSession? cached = await _localStore.LoadAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.Read(ref _transitionGeneration) != generationSnapshot)
            {
                return _currentProfile;
            }

            if (cached is null || string.IsNullOrWhiteSpace(cached.AccessToken))
            {
                SetProfileAndCloudSession(UserAccountProfile.Anonymous, accessToken: null);
                return _currentProfile;
            }

            SetProfileAndCloudSession(ApplyLocalExpiryCheck(cached.Profile), cached.AccessToken);
        }
        finally
        {
            _sessionMutex.Release();
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Read(ref _transitionGeneration) != generationSnapshot)
        {
            return _currentProfile;
        }

        return await CheckSessionStatusAsync(cancellationToken);
    }

    private long BeginTransition() => Interlocked.Increment(ref _transitionGeneration);

    private Uri RequireConfiguredBaseUri() =>
        _options.ResolveValidatedBaseUri()
        ?? throw new AuthException(
            AuthErrorCode.NotConfigured,
            "بيئة المصادقة غير مهيأة (تأكد من SUPABASE_URL وSUPABASE_PUBLISHABLE_KEY)");

    private void SetProfileAndCloudSession(UserAccountProfile profile, string? accessToken)
    {
        _currentProfile = profile;
        if (profile.IsAuthenticated && !string.IsNullOrWhiteSpace(accessToken))
        {
            _cloudSessionStore.SetSession(new CloudAuthSessionSnapshot(
                AccessToken: accessToken,
                UserId: profile.UserId,
                Email: profile.Email,
                Plan: profile.EffectivePlan(_clock())));
        }
        else
        {
            _cloudSessionStore.ClearSession();
        }

        StateChanged?.Invoke();
    }

    private UserAccountProfile ApplyLocalExpiryCheck(UserAccountProfile profile, DateTimeOffset? nowOverride = null)
    {
        DateTimeOffset now = nowOverride ?? _clock();
        if (!string.Equals(profile.Plan, "free", StringComparison.OrdinalIgnoreCase) &&
            profile.ExpiresAtUtc is { } exp &&
            now >= exp)
        {
            return profile with
            {
                Plan = "free",
                Status = "expired",
                UpdatedAtUtc = now,
            };
        }

        return profile;
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _sessionMutex.Dispose();
        if (_ownsHttpClient) { _httpClient.Dispose(); }
    }
}
