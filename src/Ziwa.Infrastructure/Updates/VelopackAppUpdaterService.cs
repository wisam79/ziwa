using Velopack;
using Velopack.Sources;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Platform;

namespace Ziwa.Infrastructure.Updates;

/// <summary>
/// Hybrid auto-updater: uses Velopack binary delta updates when installed via Velopack,
/// and delegates transparently to the existing fail-closed HTTPS + SHA-256 updater otherwise
/// (portable ZIP, InnoSetup, developer runs, and unit tests).
/// </summary>
public sealed class VelopackAppUpdaterService : IAppUpdaterService, IDisposable
{
    public const string StagedVelopackMarkerPath = "velopack://staged";

    private readonly AppUpdaterOptions _options;
    private readonly SecureAppUpdaterService _fallback;
    private readonly IStructuredAppLogger? _logger;
    private readonly Lock _stateLock = new();
    private UpdateManager? _manager;
    private UpdateInfo? _pendingUpdate;
    private bool _velPackInitAttempted;
    private bool _disposed;

    public VelopackAppUpdaterService(
        AppUpdaterOptions options,
        SecureAppUpdaterService fallback,
        IStructuredAppLogger? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _fallback = fallback ?? throw new ArgumentNullException(nameof(fallback));
        _logger = logger;
    }

    public bool IsVelopackActive => TryGetInstalledManager() is not null;

    public async Task<AppUpdateInfo> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        UpdateManager? mgr = TryGetInstalledManager();
        if (mgr is null)
        {
            return await _fallback.CheckForUpdateAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            UpdateInfo? info = await mgr.CheckForUpdatesAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            lock (_stateLock)
            {
                _pendingUpdate = info;
            }

            if (info is null)
            {
                return new AppUpdateInfo(
                    HasUpdate: false,
                    CurrentVersion: mgr.CurrentVersion?.ToString() ?? _options.CurrentVersion,
                    LatestVersion: mgr.CurrentVersion?.ToString() ?? _options.CurrentVersion,
                    ReleaseNotes: string.Empty,
                    DownloadUrl: string.Empty,
                    ExpectedSha256: string.Empty,
                    EngineName: "Velopack");
            }

            bool isDelta = info.DeltasToTarget is { Length: > 0 };
            long sizeBytes = isDelta
                ? info.DeltasToTarget!.Sum(d => Math.Max(0L, d.Size))
                : Math.Max(0L, info.TargetFullRelease.Size);
            string latestVersion = info.TargetFullRelease.Version.ToString();
            string sha = info.TargetFullRelease.SHA256 ?? string.Empty;
            string notes = info.TargetFullRelease.NotesMarkdown ?? string.Empty;

            _logger?.LogInfo("Updater", $"Velopack update available: {latestVersion} (delta={isDelta}, bytes={sizeBytes})");
            return new AppUpdateInfo(
                HasUpdate: true,
                CurrentVersion: mgr.CurrentVersion?.ToString() ?? _options.CurrentVersion,
                LatestVersion: latestVersion,
                ReleaseNotes: notes,
                DownloadUrl: _options.VelopackRepoUrl ?? AppUpdaterOptions.DefaultGitHubRepoUrl,
                ExpectedSha256: sha,
                IsDeltaUpdate: isDelta,
                DownloadSizeBytes: sizeBytes,
                EngineName: "Velopack");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("Updater", $"Velopack check failed, falling back to HTTPS+SHA256: {ex.Message}");
            return await _fallback.CheckForUpdateAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<AppUpdateDownloadResult> DownloadAndVerifyUpdateAsync(
        AppUpdateInfo update,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(update);

        if (!string.Equals(update.EngineName, "Velopack", StringComparison.Ordinal))
        {
            return await _fallback.DownloadAndVerifyUpdateAsync(update, progress, cancellationToken).ConfigureAwait(false);
        }

        UpdateManager? mgr = TryGetInstalledManager();
        UpdateInfo? pending;
        lock (_stateLock)
        {
            pending = _pendingUpdate;
        }

        if (mgr is null || pending is null)
        {
            return await _fallback.DownloadAndVerifyUpdateAsync(update, progress, cancellationToken).ConfigureAwait(false);
        }

        await mgr.DownloadUpdatesAsync(pending, p => progress?.Report(p), cancellationToken).ConfigureAwait(false);
        progress?.Report(100);

        long sizeBytes = update.DownloadSizeBytes ?? Math.Max(0L, pending.TargetFullRelease.Size);
        string sha = pending.TargetFullRelease.SHA256 ?? update.ExpectedSha256;
        return new AppUpdateDownloadResult(
            VerifiedInstallerPath: StagedVelopackMarkerPath,
            ActualSha256: sha,
            FileSizeBytes: sizeBytes,
            RequiresAppRestart: true);
    }

    public Task<bool> LaunchVerifiedInstallerAsync(
        AppUpdateDownloadResult verifiedUpdate,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(verifiedUpdate);

        if (!verifiedUpdate.RequiresAppRestart ||
            !string.Equals(verifiedUpdate.VerifiedInstallerPath, StagedVelopackMarkerPath, StringComparison.Ordinal))
        {
            return _fallback.LaunchVerifiedInstallerAsync(verifiedUpdate, cancellationToken);
        }

        UpdateManager? mgr = TryGetInstalledManager();
        UpdateInfo? pending;
        lock (_stateLock)
        {
            pending = _pendingUpdate;
        }

        if (mgr is null || pending is null)
        {
            return Task.FromResult(false);
        }

        _logger?.LogInfo("Updater", $"Applying Velopack update {pending.TargetFullRelease.Version} and restarting");
        mgr.ApplyUpdatesAndRestart(pending.TargetFullRelease);
        return Task.FromResult(true);
    }

    private UpdateManager? TryGetInstalledManager()
    {
        if (!_options.EnableVelopack || _options.CustomHttpHandler is not null)
        {
            return null;
        }

        lock (_stateLock)
        {
            if (_velPackInitAttempted)
            {
                return _manager;
            }

            _velPackInitAttempted = true;
            try
            {
                string repoUrl = string.IsNullOrWhiteSpace(_options.VelopackRepoUrl)
                    ? AppUpdaterOptions.DefaultGitHubRepoUrl
                    : _options.VelopackRepoUrl;
                if (!Uri.TryCreate(repoUrl, UriKind.Absolute, out Uri? uri) ||
                    !AppUpdatePolicy.IsSecureHttpsUri(uri, _options.AllowInsecureHttpForTesting))
                {
                    return null;
                }

                var source = new GithubSource(repoUrl, accessToken: null, prerelease: false);
                var candidate = new UpdateManager(source);
                if (candidate.IsInstalled)
                {
                    _manager = candidate;
                }
            }
            catch
            {
                _manager = null;
            }

            return _manager;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _fallback.Dispose();
    }
}
