namespace Ziwa.Application.Persistence;

public sealed partial class ProjectWorkspace
{
    public Task<bool> CaptureRecoveryAsync(CancellationToken ct = default) =>
        RunAsync(CaptureRecoveryCoreAsync, ct, showBusy: false);

    private async Task<bool> CaptureRecoveryCoreAsync(CancellationToken token)
    {
        if (!_started)
        {
            return false;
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

    private readonly Lock _autosaveLock = new();

    private void ScheduleAutosave()
    {
        lock (_autosaveLock)
        {
            if (_disposed || !_started) { return; }
            _lastPendingChange = _timeProvider.GetTimestamp();
            _firstPendingChange ??= _lastPendingChange;
            if (_autosave is not null) { return; }
            _autosave = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _ = AutosaveAfterDelayAsync(_autosave);
        }
    }

    private void StopAutosave()
    {
        CancellationTokenSource? pending;
        lock (_autosaveLock)
        {
            _firstPendingChange = null;
            pending = _autosave;
            _autosave = null;
        }

        pending?.Cancel();
    }

    private async Task AutosaveAfterDelayAsync(CancellationTokenSource worker)
    {
        CancellationToken token = worker.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                long first;
                long last;
                lock (_autosaveLock)
                {
                    if (_firstPendingChange is not { } pendingFirst)
                    {
                        break;
                    }

                    first = pendingFirst;
                    last = _lastPendingChange;
                }

                long now = _timeProvider.GetTimestamp();
                TimeSpan idle = _autosaveDelay - _timeProvider.GetElapsedTime(last, now);
                TimeSpan deadline = MaxAutosaveDelay - _timeProvider.GetElapsedTime(first, now);
                TimeSpan remaining = idle < deadline ? idle : deadline;
                if (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining, _timeProvider, token);
                    continue;
                }

                bool captured = await RunAsync(ct =>
                {
                    lock (_autosaveLock)
                    {
                        _firstPendingChange = null;
                    }

                    return CaptureRecoveryCoreAsync(ct);
                }, token, showBusy: false);
                if (!captured)
                {
                    token.ThrowIfCancellationRequested();
                    lock (_autosaveLock)
                    {
                        _firstPendingChange ??= _timeProvider.GetTimestamp();
                    }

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
            CancellationTokenSource? restartWorker = null;
            lock (_autosaveLock)
            {
                if (ReferenceEquals(_autosave, worker))
                {
                    _autosave = null;
                    if (_firstPendingChange is not null && !_disposed && _started && !token.IsCancellationRequested)
                    {
                        restartWorker = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
                        _autosave = restartWorker;
                    }
                }
            }

            worker.Dispose();
            if (restartWorker is not null)
            {
                _ = AutosaveAfterDelayAsync(restartWorker);
            }
        }
    }

    private async Task<bool> RunAsync(Func<CancellationToken, Task<bool>> action, CancellationToken ct, bool showBusy = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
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
}
