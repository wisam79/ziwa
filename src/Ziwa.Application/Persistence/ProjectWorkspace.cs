using Ziwa.Application.Session;
using Ziwa.Domain.Models;

namespace Ziwa.Application.Persistence;

public sealed class ProjectWorkspace : IDisposable
{
    private readonly DocumentSession _session;
    private readonly IProjectStore _store;
    private readonly IProjectAssetStore _assets;
    private readonly IProjectLibrary _library;
    private readonly ICrashGuard _crashGuard;
    private readonly IProjectDialogs _dialogs;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private static readonly TimeSpan MaxAutosaveDelay = TimeSpan.FromMinutes(1);
    private readonly TimeSpan _autosaveDelay;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _autosave;
    private long? _firstPendingChange;
    private long _lastPendingChange;
    private CancellationTokenSource? _operation;
    private ZiwaDocument _observedDocument;
    private string? _savedFingerprint;
    private long _observedGeneration;
    private string? _restoredRecoveryId;
    private bool _started;
    private bool _replacing;
    private bool _disposed;

    public ProjectWorkspace(
        DocumentSession session,
        IProjectStore store,
        IProjectAssetStore assets,
        IProjectLibrary library,
        ICrashGuard crashGuard,
        IProjectDialogs dialogs,
        TimeSpan? autosaveDelay = null,
        TimeProvider? timeProvider = null)
    {
        _session = session;
        _store = store;
        _assets = assets;
        _library = library;
        _crashGuard = crashGuard;
        _dialogs = dialogs;
        _autosaveDelay = autosaveDelay ?? TimeSpan.FromSeconds(5);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_autosaveDelay, TimeSpan.Zero);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _observedDocument = session.CommittedDocument;
        _observedGeneration = session.Generation;
        _savedFingerprint = ProjectDocumentSerializer.EditableContentFingerprint(_observedDocument);
        session.SessionChanged += OnSessionChanged;
    }

    public event Action? Changed;

    public string? CurrentPath { get; private set; }
    public bool IsDirty { get; private set; }
    public bool IsBusy => _operation is not null;
    public bool IsStarted => _started;
    public string StatusMessage { get; private set; } = string.Empty;
    public IReadOnlyList<ProjectLibraryEntry> Projects { get; private set; } = [];
    public IReadOnlyList<RecoveryEntry> Recoveries { get; private set; } = [];

    public Task<bool> InitializeAsync(CancellationToken ct = default) => RunAsync(async token =>
    {
        if (_started)
        {
            return true;
        }

        Recoveries = await _crashGuard.StartAsync(token);
        _started = true;
        Projects = await _library.ListAsync(token);
        StatusMessage = Recoveries.Count > 0 ? "توجد مشاريع قابلة للتعافي — اختر استعادة أو الاحتفاظ للاحق" : "مكتبة المشاريع جاهزة";
        if (IsDirty)
        {
            ScheduleAutosave();
        }

        return true;
    }, ct);

    public Task<bool> SaveAsync(bool saveAs = false, CancellationToken ct = default) =>
        RunAsync(token => SaveCoreAsync(saveAs, token), ct);

    public Task<bool> OpenAsync(string? path = null, CancellationToken ct = default) => RunAsync(async token =>
    {
        path ??= await _dialogs.PickOpenProjectAsync(token);
        if (path is null || !await CanLeaveCoreAsync(token))
        {
            return false;
        }

        long generation = _session.Generation;
        long revision = _session.Revision;
        ProjectSnapshot snapshot = await _store.LoadAsync(path, token);
        token.ThrowIfCancellationRequested();
        if (generation != _session.Generation || revision != _session.Revision)
        {
            StatusMessage = "لم يُفتح الملف لأن المشروع تغير أثناء القراءة";
            return false;
        }

        _assets.Restore(snapshot);
        Replace(snapshot.Document, path, saved: true);
        await _crashGuard.ClearCurrentAsync(token);
        await RecordCoreAsync(snapshot.Document, path, token);
        StatusMessage = string.IsNullOrEmpty(StatusMessage) ? "تم فتح المشروع بأصوله الأصلية" : StatusMessage;
        return true;
    }, ct);

    public Task<bool> ReplaceAsync(ZiwaDocument document, CancellationToken ct = default) => RunAsync(async token =>
    {
        if (!await CanLeaveCoreAsync(token))
        {
            return false;
        }

        long generation = _session.Generation;
        long revision = _session.Revision;
        await _crashGuard.ClearCurrentAsync(token);
        token.ThrowIfCancellationRequested();
        if (generation != _session.Generation || revision != _session.Revision)
        {
            StatusMessage = "تغير المشروع أثناء التحضير — لم يُستبدل العمل";
            return false;
        }

        Replace(document, null, saved: false);
        StatusMessage = "مشروع جديد — احفظه بصيغة .ziwa";
        return true;
    }, ct);

    public Task<bool> RestoreAsync(RecoveryEntry entry, CancellationToken ct = default) => RunAsync(async token =>
    {
        if (!await CanLeaveCoreAsync(token))
        {
            return false;
        }

        long generation = _session.Generation;
        long revision = _session.Revision;
        ProjectSnapshot snapshot = await _crashGuard.LoadRecoveryAsync(entry.Id, token);
        token.ThrowIfCancellationRequested();
        if (generation != _session.Generation || revision != _session.Revision)
        {
            StatusMessage = "أُلغيت الاستعادة لأن المشروع تغير";
            return false;
        }

        _assets.Restore(snapshot);
        Replace(snapshot.Document, null, saved: false);
        _restoredRecoveryId = entry.Id;
        await _crashGuard.CaptureAsync(_assets.Capture(_session.CommittedDocument), null, token);
        StatusMessage = "تمت استعادة المشروع — احفظه باسم جديد؛ لقطة التعافي محفوظة حتى نجاح الحفظ";
        return true;
    }, ct);

    public Task<bool> DiscardRecoveryAsync(RecoveryEntry entry, CancellationToken ct = default) => RunAsync(async token =>
    {
        await _crashGuard.DiscardRecoveryAsync(entry.Id, token);
        Recoveries = Recoveries.Where(r => r.Id != entry.Id).ToArray();
        StatusMessage = "تم تجاهل لقطة التعافي المختارة";
        return true;
    }, ct);

    public Task<bool> RefreshLibraryAsync(CancellationToken ct = default) => RunAsync(async token =>
    {
        Projects = await _library.ListAsync(token);
        return true;
    }, ct);

    public Task<bool> RemoveFromLibraryAsync(string path, CancellationToken ct = default) => RunAsync(async token =>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        await _library.RemoveAsync(path, token);
        Projects = await _library.ListAsync(token);
        StatusMessage = "تمت إزالة المشروع من قائمة المكتبة";
        return true;
    }, ct);

    public Task<bool> ExportBackupAsync(CancellationToken ct = default) => RunAsync(async token =>
    {
        string? path = await _dialogs.PickSaveBackupAsync(token);
        if (path is null)
        {
            return false;
        }

        await _library.ExportBackupAsync(path, token);
        StatusMessage = "تم تصدير نسخة احتياطية من المكتبة والمشاريع";
        return true;
    }, ct);

    public Task<bool> ImportBackupAsync(CancellationToken ct = default) => RunAsync(async token =>
    {
        string? path = await _dialogs.PickOpenBackupAsync(token);
        if (path is null)
        {
            return false;
        }

        int count = await _library.ImportBackupAsync(path, token);
        Projects = await _library.ListAsync(token);
        StatusMessage = $"تم استيراد {count} مشروع إلى مجلد مستقل دون استبدال مشاريعك";
        return true;
    }, ct);

    public Task<bool> RequestCloseAsync(CancellationToken ct = default) => RunAsync(async token =>
    {
        if (!await CanLeaveCoreAsync(token))
        {
            return false;
        }

        await _crashGuard.CompleteAsync(token);
        _started = false;
        StopAutosave();
        return true;
    }, ct);

    public Task<bool> CaptureRecoveryAsync(CancellationToken ct = default) =>
        RunAsync(CaptureRecoveryCoreAsync, ct, showBusy: false);

    private async Task<bool> CaptureRecoveryCoreAsync(CancellationToken token)
    {
        if (!_started)
        {
            return true;
        }

        if (!IsDirty)
        {
            await _crashGuard.ClearCurrentAsync(token);
            return true;
        }

        long revision = _session.Revision;
        ProjectSnapshot snapshot = _assets.Capture(_session.CommittedDocument);
        await _crashGuard.CaptureAsync(snapshot, CurrentPath, token);
        if (revision == _session.Revision && !IsBusy)
        {
            StatusMessage = "حُفظت لقطة التعافي تلقائياً — ملف المشروع الأصلي لم يتغير";
        }

        return true;
    }

    public void CancelOperation() => _operation?.Cancel();

    private async Task<bool> SaveCoreAsync(bool saveAs, CancellationToken token)
    {
        _session.CommitInteraction();
        string? path = !saveAs ? CurrentPath : null;
        path ??= await _dialogs.PickSaveProjectAsync(_session.CommittedDocument.Title, CurrentPath, token);
        if (path is null)
        {
            return false;
        }

        long generation = _session.Generation;
        ProjectSnapshot snapshot = _assets.Capture(_session.CommittedDocument);
        string fingerprint = ProjectDocumentSerializer.EditableContentFingerprint(snapshot.Document);
        await _store.SaveAsync(path, snapshot, token);
        if (generation != _session.Generation)
        {
            StatusMessage = "حُفظت اللقطة السابقة؛ المشروع الحالي لم يتغير";
            return false;
        }

        CurrentPath = path;
        _savedFingerprint = fingerprint;
        UpdateDirty();
        StatusMessage = "تم حفظ المشروع وجميع أصوله بأمان";
        // The file is committed. Index/recovery maintenance must not turn a successful save into a failure.
        try
        {
            await RecordCoreAsync(snapshot.Document, path, CancellationToken.None);
            if (!IsDirty)
            {
                StopAutosave();
                await _crashGuard.ClearCurrentAsync(CancellationToken.None);
                if (_restoredRecoveryId is { } recoveryId)
                {
                    await _crashGuard.DiscardRecoveryAsync(recoveryId, CancellationToken.None);
                    Recoveries = Recoveries.Where(r => r.Id != recoveryId).ToArray();
                    _restoredRecoveryId = null;
                }
            }
            else
            {
                ScheduleAutosave();
                StatusMessage = "حُفظت اللقطة؛ توجد تعديلات أحدث لم تُحفظ بعد";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"تم حفظ الملف؛ تعذرت صيانة المكتبة أو التعافي: {ex.Message}";
        }

        return true;
    }

    private async Task<bool> CanLeaveCoreAsync(CancellationToken token)
    {
        _session.CommitInteraction();
        if (!IsDirty)
        {
            return true;
        }

        long generation = _session.Generation;
        long revision = _session.Revision;
        UnsavedChangesChoice choice = await _dialogs.ConfirmUnsavedChangesAsync(token);
        token.ThrowIfCancellationRequested();
        if (generation != _session.Generation || revision != _session.Revision)
        {
            StatusMessage = "تغير المشروع أثناء التأكيد — لم يُستبدل العمل";
            return false;
        }

        if (choice == UnsavedChangesChoice.Cancel)
        {
            return false;
        }

        if (choice == UnsavedChangesChoice.Save)
        {
            return await SaveCoreAsync(saveAs: false, token) && !IsDirty;
        }

        return true;
    }

    private async Task RecordCoreAsync(ZiwaDocument document, string path, CancellationToken token)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        try
        {
            await _library.RecordAsync(new ProjectLibraryEntry(path, document.Id, document.Title, now, now), token);
            Projects = await _library.ListAsync(token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StatusMessage = $"الملف صالح؛ تعذر تحديث مكتبة المشاريع: {ex.Message}";
        }
    }

    private void Replace(ZiwaDocument document, string? path, bool saved)
    {
        StopAutosave();
        _restoredRecoveryId = null;
        CurrentPath = path;
        _savedFingerprint = saved ? ProjectDocumentSerializer.EditableContentFingerprint(document) : null;
        _replacing = true;
        try
        {
            _session.ReplaceDocument(document);
        }
        finally
        {
            _replacing = false;
        }

        _observedGeneration = _session.Generation;
        _observedDocument = document;
        UpdateDirty();
        if (IsDirty && _started)
        {
            ScheduleAutosave();
        }
    }

    private void OnSessionChanged()
    {
        if (_replacing || (ReferenceEquals(_observedDocument, _session.CommittedDocument) && _observedGeneration == _session.Generation))
        {
            return;
        }

        if (_observedGeneration != _session.Generation)
        {
            StopAutosave();
            CurrentPath = null;
            _savedFingerprint = null;
            _restoredRecoveryId = null;
        }

        _observedGeneration = _session.Generation;
        _observedDocument = _session.CommittedDocument;
        UpdateDirty();
        Changed?.Invoke();
        if (_started)
        {
            ScheduleAutosave();
        }
    }

    private void UpdateDirty() => IsDirty = _savedFingerprint is null || _savedFingerprint != ProjectDocumentSerializer.EditableContentFingerprint(_session.CommittedDocument);

    private void ScheduleAutosave()
    {
        if (_disposed || !_started) { return; }
        _lastPendingChange = _timeProvider.GetTimestamp();
        _firstPendingChange ??= _lastPendingChange;
        if (_autosave is not null) { return; }
        _autosave = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _ = AutosaveAfterDelayAsync(_autosave);
    }

    private void StopAutosave()
    {
        _firstPendingChange = null;
        var pending = _autosave;
        _autosave = null;
        pending?.Cancel();
    }

    private async Task AutosaveAfterDelayAsync(CancellationTokenSource worker)
    {
        CancellationToken token = worker.Token;
        try
        {
            while (!token.IsCancellationRequested && _firstPendingChange is { } first)
            {
                long now = _timeProvider.GetTimestamp();
                TimeSpan idle = _autosaveDelay - _timeProvider.GetElapsedTime(_lastPendingChange, now);
                TimeSpan deadline = MaxAutosaveDelay - _timeProvider.GetElapsedTime(first, now);
                TimeSpan remaining = idle < deadline ? idle : deadline;
                if (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining, _timeProvider, token);
                    continue;
                }

                // Capture consumes the pending edits under the operation gate. Edits during the
                // write start the next interval without cancelling this snapshot.
                bool captured = await RunAsync(ct =>
                {
                    _firstPendingChange = null;
                    return CaptureRecoveryCoreAsync(ct);
                }, token, showBusy: false);
                if (!captured)
                {
                    token.ThrowIfCancellationRequested();
                    _firstPendingChange ??= _timeProvider.GetTimestamp();
                    await Task.Delay(_autosaveDelay, _timeProvider, token);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The project was saved, replaced or closed.
        }
        finally
        {
            if (ReferenceEquals(_autosave, worker)) { _autosave = null; }
            worker.Dispose();
        }
    }

    private async Task<bool> RunAsync(Func<CancellationToken, Task<bool>> action, CancellationToken ct, bool showBusy = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        // Admit one user command even when a recovery write is finishing, but not a second user command.
        if (showBusy && Interlocked.CompareExchange(ref _operation, operation, null) is not null)
        {
            return false;
        }

        bool entered = false;
        try
        {
            if (showBusy)
            {
                StatusMessage = string.Empty;
                Changed?.Invoke();
            }

            await _operationGate.WaitAsync(operation.Token);
            entered = true;
            operation.Token.ThrowIfCancellationRequested();
            return await action(operation.Token);
        }
        catch (OperationCanceledException)
        {
            if (showBusy) { StatusMessage = "أُلغيت العملية — لم يُستبدل العمل الحالي"; }
            return false;
        }
        catch (Exception ex)
        {
            StatusMessage = $"تعذرت العملية: {ex.Message}";
            return false;
        }
        finally
        {
            if (showBusy) { _operation = null; }
            if (entered) { _operationGate.Release(); }
            Changed?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.SessionChanged -= OnSessionChanged;
        StopAutosave();
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
