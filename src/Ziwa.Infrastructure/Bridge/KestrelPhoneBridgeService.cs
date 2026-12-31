using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Bridge;
using Ziwa.Infrastructure.Auth;
using Ziwa.Rendering.Assets;

namespace Ziwa.Infrastructure.Bridge;

public sealed partial class KestrelPhoneBridgeService : IPhoneBridgeService, IAsyncDisposable, IDisposable
{
    private const string SignInRequiredMessageAr =
        "للمزامنة عبر الإنترنت سجّل الدخول أولاً — وضع الشبكة المحلية (LAN) جاهز للاستخدام.";
    private const string SessionInvalidMessageAr =
        "تعذّر التحقق من جلسة حسابك في Supabase — يمكنك المتابعة بوضع الشبكة المحلية (LAN) أو إعادة تسجيل الدخول.";

    private static readonly Lazy<byte[]> EmbeddedCameraPageHtml = new(LoadEmbeddedCameraPageHtml);

    private readonly AssetStore _assetStore;
    private readonly ICloudAuthSessionProvider _cloudSessionProvider;
    private readonly SupabaseAuthOptions _authOptions;
    private readonly PhoneBridgeOptions _options;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Func<Uri, CancellationToken, Task<WebSocket>> _webSocketFactory;
    private readonly IStructuredAppLogger? _logger;

    private readonly object _stateSync = new();
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _processedCloudObjects = new(StringComparer.Ordinal);

    private WebApplication? _webApp;
    private CancellationTokenSource? _cloudCts;
    private long _generation;
    private string _sessionToken = string.Empty;
    private string _ipAddress = "127.0.0.1";
    private int _port;
    private string _localUrl = string.Empty;
    private string _cloudUrl = string.Empty;
    private string _pairedDevice = string.Empty;
    private int _receivedCount;
    private string _lastReceivedAtText = string.Empty;
    private string _cloudUserId = string.Empty;
    private string _cloudAccessToken = string.Empty;
    private string _cloudErrorMessage = string.Empty;
    private volatile bool _bindLoopbackOnly;
    private bool _disposed;

    public KestrelPhoneBridgeService(
        AssetStore assetStore,
        ICloudAuthSessionProvider cloudSessionProvider,
        SupabaseAuthOptions authOptions,
        PhoneBridgeOptions? options = null,
        IStructuredAppLogger? logger = null)
        : this(assetStore, cloudSessionProvider, authOptions, options, httpMessageHandler: null, webSocketFactory: null, logger: logger)
    {
    }

    internal KestrelPhoneBridgeService(
        AssetStore assetStore,
        ICloudAuthSessionProvider cloudSessionProvider,
        SupabaseAuthOptions authOptions,
        PhoneBridgeOptions? options,
        HttpMessageHandler? httpMessageHandler,
        Func<Uri, CancellationToken, Task<WebSocket>>? webSocketFactory,
        IStructuredAppLogger? logger = null)
    {
        _logger = logger;
        _assetStore = assetStore;
        _cloudSessionProvider = cloudSessionProvider;
        _authOptions = authOptions;
        _options = options ?? new PhoneBridgeOptions();
        _bindLoopbackOnly = _options.BindLoopbackOnly;
        HttpMessageHandler? effectiveHandler = httpMessageHandler ?? authOptions.CustomHttpHandler;
        _ownsHttpClient = effectiveHandler is null;
        _httpClient = effectiveHandler is null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(15) }
            : new HttpClient(effectiveHandler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) };
        _webSocketFactory = webSocketFactory ?? ConnectDefaultWebSocketAsync;

        _cloudSessionProvider.SessionChanged += OnCloudSessionChanged;
    }

    public event Action<PhoneBridgeStatus>? StatusChanged;
    public event Action<string>? DevicePaired;
    public event Action<PhoneBridgeReceivedPhoto>? PhotoReceived;
    public event Action<string>? CloudErrorOccurred;

    public PhoneBridgeStatus CurrentStatus
    {
        get
        {
            lock (_stateSync)
            {
                return BuildStatusLocked();
            }
        }
    }

    public bool BindLoopbackOnly
    {
        get => _bindLoopbackOnly;
        set => _bindLoopbackOnly = value;
    }

    public async Task<PhoneBridgeStartInfo> StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            CloudAuthSessionSnapshot? cloudSession = ResolveValidCloudSession();

            bool alreadyRunning;
            lock (_stateSync)
            {
                alreadyRunning = _webApp is not null && !string.IsNullOrEmpty(_sessionToken);
            }

            if (alreadyRunning)
            {
                PhoneBridgeStartInfo existingInfo;
                string? cloudErrorToEmit = null;
                lock (_stateSync)
                {
                    ApplyCloudIdentityLocked(cloudSession);
                    EnsureCloudSyncStartedLocked(out cloudErrorToEmit);
                    existingInfo = new PhoneBridgeStartInfo(_ipAddress, _port, _sessionToken, _localUrl, _cloudUrl, IsRunning: true);
                }

                if (!string.IsNullOrWhiteSpace(cloudErrorToEmit))
                {
                    CloudErrorOccurred?.Invoke(cloudErrorToEmit);
                }

                RaiseStatusChanged();
                return existingInfo;
            }

            string bindIp = _bindLoopbackOnly ? "127.0.0.1" : DiscoverLocalIpv4();
            string token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

            (WebApplication app, int boundPort) = await StartKestrelListenerAsync(bindIp, cancellationToken).ConfigureAwait(false);
            string localUrl = PhoneBridgeUrlPolicy.FormatLocalPairingUrl(bindIp, boundPort, token);

            string? startupCloudError;
            PhoneBridgeStartInfo startInfo;
            lock (_stateSync)
            {
                Interlocked.Increment(ref _generation);
                _processedCloudObjects.Clear();
                _webApp = app;
                _ipAddress = bindIp;
                _port = boundPort;
                _sessionToken = token;
                _localUrl = localUrl;
                _pairedDevice = string.Empty;
                _receivedCount = 0;
                _lastReceivedAtText = string.Empty;
                _cloudErrorMessage = string.Empty;

                ApplyCloudIdentityLocked(cloudSession);
                EnsureCloudSyncStartedLocked(out startupCloudError);

                startInfo = new PhoneBridgeStartInfo(_ipAddress, _port, _sessionToken, _localUrl, _cloudUrl, IsRunning: true);
            }

            if (!string.IsNullOrWhiteSpace(startupCloudError))
            {
                CloudErrorOccurred?.Invoke(startupCloudError);
            }

            RaiseStatusChanged();
            return startInfo;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopCoreLockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task StopCoreLockedAsync(CancellationToken cancellationToken)
    {
        WebApplication? appToStop;
        CancellationTokenSource? cloudCtsToCancel;
        string prefixToClean = string.Empty;
        string tokenToClean = string.Empty;

        lock (_stateSync)
        {
            Interlocked.Increment(ref _generation);
            cloudCtsToCancel = _cloudCts;
            _cloudCts = null;

            if (PhoneBridgeUrlPolicy.TryBuildCloudObjectPrefix(_cloudUserId, _sessionToken, out string prefix))
            {
                prefixToClean = prefix;
                tokenToClean = _cloudAccessToken;
            }

            appToStop = _webApp;
            _webApp = null;
            _sessionToken = string.Empty;
            _port = 0;
            _localUrl = string.Empty;
            _cloudUrl = string.Empty;
            _pairedDevice = string.Empty;
            _receivedCount = 0;
            _lastReceivedAtText = string.Empty;
            _cloudUserId = string.Empty;
            _cloudAccessToken = string.Empty;
            _cloudErrorMessage = string.Empty;
            _processedCloudObjects.Clear();
        }

        if (cloudCtsToCancel is not null)
        {
            try
            {
                await cloudCtsToCancel.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (appToStop is not null)
        {
            using var stopTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            stopTimeoutCts.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                await appToStop.StopAsync(stopTimeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                await appToStop.DisposeAsync().ConfigureAwait(false);
            }
        }

        if (!string.IsNullOrEmpty(prefixToClean) && !string.IsNullOrEmpty(tokenToClean))
        {
            await TryDeleteCloudPrefixAsync(prefixToClean, tokenToClean).ConfigureAwait(false);
        }

        RaiseStatusChanged();
    }

    private bool GenerationMatches(long capturedGeneration)
    {
        lock (_stateSync)
        {
            return _webApp is not null && Interlocked.Read(ref _generation) == capturedGeneration;
        }
    }

    private bool TryRecordPhotoArrival(
        long capturedGeneration,
        PhoneBridgeReceivedPhoto photo,
        DateTimeOffset receivedAtUtc,
        out PhoneBridgeStatus? updatedStatus)
    {
        lock (_stateSync)
        {
            if (_webApp is null || Interlocked.Read(ref _generation) != capturedGeneration)
            {
                updatedStatus = null;
                return false;
            }

            _receivedCount++;
            _lastReceivedAtText = receivedAtUtc.ToLocalTime().ToString("HH:mm:ss");
            updatedStatus = BuildStatusLocked();
        }

        PhotoReceived?.Invoke(photo);
        return true;
    }

    private void RecordDevicePaired(long capturedGeneration, string deviceName)
    {
        PhoneBridgeStatus? updatedStatus;
        lock (_stateSync)
        {
            if (_webApp is null || Interlocked.Read(ref _generation) != capturedGeneration) { return; }
            _pairedDevice = deviceName;
            updatedStatus = BuildStatusLocked();
        }

        DevicePaired?.Invoke(deviceName);
        StatusChanged?.Invoke(updatedStatus);
    }

    private CloudAuthSessionSnapshot? ResolveValidCloudSession()
    {
        CloudAuthSessionSnapshot? snapshot = _cloudSessionProvider.GetCurrentSession();
        if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.AccessToken) || string.IsNullOrWhiteSpace(snapshot.UserId) || !Guid.TryParse(snapshot.UserId, out _))
        {
            return null;
        }

        return snapshot;
    }

    private void OnCloudSessionChanged()
    {
        CloudAuthSessionSnapshot? snapshot = ResolveValidCloudSession();
        long capturedGeneration;
        lock (_stateSync)
        {
            if (_webApp is null) { return; }
            capturedGeneration = Interlocked.Read(ref _generation);
            if (snapshot is not null)
            {
                _cloudAccessToken = snapshot.AccessToken.Trim();
            }
        }

        if (snapshot is null)
        {
            DisableCloudSync(capturedGeneration, SignInRequiredMessageAr);
        }
    }

    private PhoneBridgeStatus BuildStatusLocked() =>
        _webApp is not null
            ? new PhoneBridgeStatus(true, _localUrl, _cloudUrl, _pairedDevice, _receivedCount, _lastReceivedAtText, _cloudErrorMessage)
            : PhoneBridgeStatus.Stopped;

    private void RaiseStatusChanged() => StatusChanged?.Invoke(CurrentStatus);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) { return; }
        _cloudSessionProvider.SessionChanged -= OnCloudSessionChanged;
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _disposed = true;
        if (_ownsHttpClient) { _httpClient.Dispose(); }
        _lifecycleGate.Dispose();
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
