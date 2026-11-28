using System.Text.Json.Nodes;
using System.Threading.Channels;
using Xunit;
using Ziwa.Application.Persistence;
using Ziwa.Application.Services;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Tests;

public sealed class Phase4ProjectWorkspaceTests
{
    [Fact]
    public async Task DirtyState_IgnoresSelectionAndTransientPreviewAndTracksSaveUndoRedo()
    {
        using var fixture = new Fixture();
        SceneNode first = fixture.Session.CommittedDocument.ActivePage.Nodes[0];
        fixture.Session.SetSelection([first.Id]);
        Assert.False(fixture.Workspace.IsDirty);
        fixture.Session.BeginInteraction("preview");
        fixture.Session.UpdateTransientPreview(doc => doc with { Title = "changed" });
        Assert.False(fixture.Workspace.IsDirty);
        fixture.Session.CommitInteraction();
        Assert.True(fixture.Workspace.IsDirty);
        Assert.True(await fixture.Workspace.SaveAsync());
        Assert.False(fixture.Workspace.IsDirty);
        fixture.Session.Undo();
        Assert.True(fixture.Workspace.IsDirty);
        fixture.Session.Redo();
        Assert.False(fixture.Workspace.IsDirty);
        Assert.Equal("memory.ziwa", fixture.Workspace.CurrentPath);
    }

    [Fact]
    public async Task SaveWhileEditing_DoesNotMarkNewerChangesAsSaved()
    {
        using var fixture = new Fixture();
        fixture.Session.ApplyCommand("first", doc => doc with { Title = "first" });
        fixture.Store.SaveBlock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> save = fixture.Workspace.SaveAsync();
        Assert.True(fixture.Workspace.IsBusy);
        fixture.Session.ApplyCommand("second", doc => doc with { Title = "second" });
        fixture.Store.SaveBlock.SetResult();
        Assert.True(await save);
        Assert.True(fixture.Workspace.IsDirty);
        Assert.Equal("first", fixture.Store.Saved!.Document.Title);
        Assert.Equal("second", fixture.Session.CommittedDocument.Title);
    }

    [Fact]
    public async Task OpenReplacedSessionWithSameId_RejectsLateResult()
    {
        using var fixture = new Fixture();
        fixture.Store.Loaded = new ProjectSnapshot(fixture.Session.CommittedDocument with { Title = "loaded" }, []);
        fixture.Store.LoadBlock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> opening = fixture.Workspace.OpenAsync("source.ziwa");
        fixture.Session.ReplaceDocument(fixture.Session.CommittedDocument with { Title = "replacement with same id" });
        fixture.Store.LoadBlock.SetResult();
        Assert.False(await opening);
        Assert.Equal("replacement with same id", fixture.Session.CommittedDocument.Title);
        Assert.Null(fixture.Workspace.CurrentPath);
    }

    [Fact]
    public async Task CancelledPickerAndFailedSavePreventReplacingDirtyProjectOrClosing()
    {
        using var fixture = new Fixture();
        fixture.Session.ApplyCommand("change", doc => doc with { Title = "keep" });
        fixture.Dialogs.Choice = UnsavedChangesChoice.Save;
        fixture.Dialogs.SavePath = null;
        Assert.False(await fixture.Workspace.ReplaceAsync(fixture.Session.CommittedDocument with { Title = "replace" }));
        Assert.Equal("keep", fixture.Session.CommittedDocument.Title);
        fixture.Dialogs.SavePath = "memory.ziwa";
        fixture.Store.FailSave = true;
        Assert.False(await fixture.Workspace.RequestCloseAsync());
        Assert.True(fixture.Workspace.IsDirty);
        Assert.False(fixture.Crash.Completed);
        fixture.Dialogs.Choice = UnsavedChangesChoice.Cancel;
        Assert.False(await fixture.Workspace.OpenAsync("open.ziwa"));
        Assert.Equal("keep", fixture.Session.CommittedDocument.Title);
    }

    [Fact]
    public async Task IndexFailureAfterSave_ReportsSuccessfulFileAndLeavesProjectClean()
    {
        using var fixture = new Fixture();
        fixture.Session.ApplyCommand("change", doc => doc with { Title = "changed" });
        fixture.Library.Fail = true;
        Assert.True(await fixture.Workspace.SaveAsync());
        Assert.NotNull(fixture.Store.Saved);
        Assert.False(fixture.Workspace.IsDirty);
        Assert.Contains("الملف صالح", fixture.Workspace.StatusMessage);
    }

    [Fact]
    public async Task RestoreRecovery_StaysDirtyAndOriginalSnapshotIsKeptUntilSuccessfulSave()
    {
        using var fixture = new Fixture();
        var entry = new RecoveryEntry(Guid.NewGuid().ToString("N"), "recovered", DateTimeOffset.UtcNow, "original.ziwa");
        fixture.Crash.Entries = [entry];
        fixture.Crash.Snapshot = new ProjectSnapshot(fixture.Session.CommittedDocument with { Title = "recovered" }, []);
        Assert.True(await fixture.Workspace.InitializeAsync());
        Assert.True(await fixture.Workspace.RestoreAsync(entry));
        Assert.True(fixture.Workspace.IsDirty);
        Assert.Null(fixture.Workspace.CurrentPath);
        Assert.Null(fixture.Crash.Discarded);
        Assert.True(await fixture.Workspace.SaveAsync());
        Assert.False(fixture.Workspace.IsDirty);
        Assert.Equal(entry.Id, fixture.Crash.Discarded);
    }

    [Fact]
    public async Task RecoveryCapture_UsesCommittedStateAndUndoToSavedStateClearsDirtyRecovery()
    {
        using var fixture = new Fixture();
        await fixture.Workspace.InitializeAsync();
        fixture.Session.ApplyCommand("change", doc => doc with { Title = "committed" });
        fixture.Session.BeginInteraction("preview");
        fixture.Session.UpdateTransientPreview(doc => doc with { Title = "transient" });
        Assert.True(await fixture.Workspace.CaptureRecoveryAsync());
        Assert.Equal("committed", fixture.Crash.Snapshot!.Document.Title);
        fixture.Session.CancelInteraction();
        fixture.Session.Undo();
        Assert.False(fixture.Workspace.IsDirty);
        await fixture.Workspace.CaptureRecoveryAsync();
        Assert.True(fixture.Crash.Cleared);
    }

    // Wall time only guards against a missing signal; autosave time is advanced explicitly.
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Autosave_WaitsForFiveQuietSecondsAndWritesOnlyTheLatestCommit()
    {
        var clock = new ManualClock();
        using var fixture = new Fixture(clock);
        Assert.True(await fixture.Workspace.InitializeAsync());

        fixture.EditTitle("first");
        await clock.AdvanceWhenArmedAsync(4);
        fixture.EditTitle("second");
        await clock.AdvanceWhenArmedAsync(4);
        Assert.False(fixture.Crash.FirstCapture.Task.IsCompleted);

        fixture.Session.BeginInteraction("preview");
        fixture.Session.UpdateTransientPreview(doc => doc with { Title = "uncommitted" });
        await clock.AdvanceWhenArmedAsync(1);

        Assert.Equal("second", (await fixture.Crash.NextWriteAsync()).Document.Title);
        Assert.Equal("uncommitted", fixture.Session.EffectiveDocument.Title);
        Assert.True(fixture.Workspace.IsDirty);
        Assert.Null(fixture.Store.Saved);
    }

    [Fact]
    public async Task Autosave_SustainedEditsWriteAtSixtySecondsFromTheFirstCommit()
    {
        var clock = new ManualClock();
        using var fixture = new Fixture(clock);
        Assert.True(await fixture.Workspace.InitializeAsync());

        fixture.EditTitle("edit 0");
        for (int second = 4; second <= 56; second += 4)
        {
            await clock.AdvanceWhenArmedAsync(4);
            fixture.EditTitle($"edit {second}");
        }

        await clock.AdvanceWhenArmedAsync(3);
        fixture.EditTitle("edit 59");
        Assert.False(fixture.Crash.FirstCapture.Task.IsCompleted);
        await clock.AdvanceWhenArmedAsync(1);

        Assert.Equal("edit 59", (await fixture.Crash.NextWriteAsync()).Document.Title);
    }

    [Fact]
    public async Task Autosave_EditsDuringBlockedWriteCompleteFirstSnapshotThenWriteLatest()
    {
        var clock = new ManualClock();
        using var fixture = new Fixture(clock);
        Assert.True(await fixture.Workspace.InitializeAsync());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Crash.WriteBlock = release;

        fixture.EditTitle("in flight");
        await clock.AdvanceWhenArmedAsync(5);
        CancellationToken writing = await fixture.Crash.FirstCapture.Task.WaitAsync(SignalTimeout);
        fixture.EditTitle("intermediate");
        fixture.EditTitle("follow-up");
        clock.AdvanceSeconds(5);
        Assert.False(writing.IsCancellationRequested);
        Assert.Equal(1, fixture.Crash.Attempts);

        release.SetResult();
        Assert.Equal("in flight", (await fixture.Crash.NextWriteAsync()).Document.Title);
        Assert.Equal("follow-up", (await fixture.Crash.NextWriteAsync()).Document.Title);
        Assert.Equal(2, fixture.Crash.Attempts);
    }

    [Fact]
    public async Task Autosave_CloseCancelsPendingTimerWithoutWritingRecovery()
    {
        var clock = new ManualClock();
        using var fixture = new Fixture(clock);
        Assert.True(await fixture.Workspace.InitializeAsync());
        fixture.EditTitle("discard on close");
        await clock.AdvanceWhenArmedAsync(4);
        fixture.Dialogs.Choice = UnsavedChangesChoice.Discard;

        Assert.True(await fixture.Workspace.RequestCloseAsync().WaitAsync(SignalTimeout));
        Assert.True(fixture.Crash.Completed);
        Assert.False(clock.HasArmedTimer);
        clock.AdvanceSeconds(60);
        Assert.False(fixture.Crash.FirstCapture.Task.IsCompleted);
    }

    [Fact]
    public async Task Autosave_DueDuringForegroundOperationWritesAfterItWithoutAnotherEdit()
    {
        var clock = new ManualClock();
        using var fixture = new Fixture(clock);
        Assert.True(await fixture.Workspace.InitializeAsync());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Library.ListBlock = release;
        Task<bool> foreground = fixture.Workspace.RefreshLibraryAsync();
        Assert.True(fixture.Workspace.IsBusy);

        fixture.EditTitle("queued");
        await clock.AdvanceWhenArmedAsync(5);
        Assert.False(fixture.Crash.FirstCapture.Task.IsCompleted);
        release.SetResult();
        Assert.True(await foreground.WaitAsync(SignalTimeout));

        // Releasing the gate is sufficient: no further timer tick or edit is needed.
        Assert.Equal("queued", (await fixture.Crash.NextWriteAsync()).Document.Title);
        Assert.Equal(1, fixture.Crash.Attempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Autosave_ForegroundSaveOrCloseWaitsForBlockedCapture(bool close)
    {
        var clock = new ManualClock();
        using var fixture = new Fixture(clock);
        Assert.True(await fixture.Workspace.InitializeAsync());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Crash.WriteBlock = release;
        fixture.Dialogs.Choice = UnsavedChangesChoice.Discard;
        fixture.EditTitle("captured first");
        await clock.AdvanceWhenArmedAsync(5);
        CancellationToken writing = await fixture.Crash.FirstCapture.Task.WaitAsync(SignalTimeout);

        Task<bool> foreground = close ? fixture.Workspace.RequestCloseAsync() : fixture.Workspace.SaveAsync();
        Assert.False(foreground.IsCompleted);
        Assert.False(await fixture.Workspace.RefreshLibraryAsync().WaitAsync(SignalTimeout)); // Only one foreground command is admitted.
        Assert.Null(fixture.Store.Saved);
        Assert.False(fixture.Crash.Completed);
        Assert.False(writing.IsCancellationRequested);

        release.SetResult();
        Assert.Equal("captured first", (await fixture.Crash.NextWriteAsync()).Document.Title);
        Assert.True(await foreground.WaitAsync(SignalTimeout));
        if (close)
        {
            Assert.True(fixture.Crash.Completed);
        }
        else
        {
            Assert.Equal("captured first", fixture.Store.Saved!.Document.Title);
            Assert.False(fixture.Workspace.IsDirty);
        }
    }

    [Fact]
    public async Task Autosave_FailedCaptureRetriesWithoutAnotherEdit()
    {
        var clock = new ManualClock();
        using var fixture = new Fixture(clock);
        Assert.True(await fixture.Workspace.InitializeAsync());
        fixture.Crash.FailNextCapture = true;
        fixture.EditTitle("retry me");
        await clock.AdvanceWhenArmedAsync(5);
        await fixture.Crash.FirstCapture.Task.WaitAsync(SignalTimeout);
        Assert.Null(fixture.Crash.Snapshot);

        await clock.AdvanceWhenArmedAsync(5);
        Assert.Equal("retry me", (await fixture.Crash.NextWriteAsync()).Document.Title);
        Assert.Equal(2, fixture.Crash.Attempts);
    }

    [Fact]
    public void ProjectJson_RejectsDuplicatePropertiesAndUnsupportedEnumValues()
    {
        Assert.Throws<InvalidDataException>(() => ProjectDocumentSerializer.ValidateUniqueProperties("{\"title\":\"first\",\"Title\":\"second\"}"u8));
        ZiwaDocument document = SampleVerticalSliceFactory.CreateShowcaseDocument(new AssetId("sample"));
        byte[] json = ProjectDocumentSerializer.Serialize(document);
        JsonObject node = JsonNode.Parse(json)!.AsObject();
        node["mode"] = 12345;
        Assert.Throws<InvalidDataException>(() => ProjectDocumentSerializer.Deserialize(System.Text.Encoding.UTF8.GetBytes(node.ToJsonString())));
    }

    [Fact]
    public void MigrationPipeline_IsSequentialAndDoesNotModifyInput()
    {
        var original = new JsonObject { ["schemaVersion"] = 1 };
        JsonObject migrated = ProjectDocumentSerializer.ApplyMigrations(original, 3, [new Migration(1), new Migration(2)]);
        Assert.Equal(1, original["schemaVersion"]!.GetValue<int>());
        Assert.Equal(3, migrated["schemaVersion"]!.GetValue<int>());
        Assert.Throws<InvalidDataException>(() => ProjectDocumentSerializer.ApplyMigrations(original, 3, [new Migration(1)]));
        Assert.Throws<InvalidDataException>(() => ProjectDocumentSerializer.ApplyMigrations(new JsonObject { ["schemaVersion"] = 4 }, 3, []));
    }

    private sealed class ManualClock : TimeProvider
    {
        private readonly HashSet<ManualTimer> _timers = [];
        private TaskCompletionSource? _armed;
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() { lock (_timers) { return _ticks; } }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(GetTimestamp());
        public bool HasArmedTimer { get { lock (_timers) { return _timers.Count != 0; } } }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }

        public async Task AdvanceWhenArmedAsync(int seconds)
        {
            // A continuation may still be registering its next delay. Don't advance past it.
            Task armed;
            lock (_timers)
            {
                armed = _timers.Count != 0 ? Task.CompletedTask :
                    (_armed ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
            }

            await armed.WaitAsync(SignalTimeout);
            AdvanceSeconds(seconds);
        }

        public void AdvanceSeconds(int seconds)
        {
            long target = GetTimestamp() + TimeSpan.FromSeconds(seconds).Ticks;
            while (true)
            {
                ManualTimer? timer;
                lock (_timers)
                {
                    timer = _timers.MinBy(t => t.Due);
                    if (timer is null || timer.Due > target)
                    {
                        _ticks = target;
                        return;
                    }

                    _ticks = timer.Due;
                    if (timer.Period > 0) { timer.Due += timer.Period; }
                    else { _timers.Remove(timer); }
                }

                timer.Fire(); // Callbacks can dispose or re-arm timers.
            }
        }

        private sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state) : ITimer
        {
            private bool _disposed;
            public long Due { get; set; }
            public long Period { get; private set; }
            public void Fire() => callback(state);

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (clock._timers)
                {
                    if (_disposed) { return false; }
                    clock._timers.Remove(this);
                    if (dueTime != Timeout.InfiniteTimeSpan)
                    {
                        Due = clock._ticks + dueTime.Ticks;
                        Period = period.Ticks;
                        clock._timers.Add(this);
                        clock._armed?.TrySetResult();
                        clock._armed = null;
                    }

                    return true;
                }
            }

            public void Dispose()
            {
                lock (clock._timers)
                {
                    _disposed = true;
                    clock._timers.Remove(this);
                }
            }

            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private sealed class Migration(int version) : IDocumentMigrator
    {
        public int FromVersion => version;
        public int ToVersion => version + 1;
        public JsonObject Migrate(JsonObject document) { document["schemaVersion"] = ToVersion; return document; }
    }

    private sealed class Fixture : IDisposable
    {
        public DocumentSession Session { get; } = new(SampleVerticalSliceFactory.CreateShowcaseDocument(new AssetId("sample")));
        public Store Store { get; } = new();
        public Dialogs Dialogs { get; } = new();
        public Library Library { get; } = new();
        public Crash Crash { get; } = new();
        public ProjectWorkspace Workspace { get; }
        public Fixture(TimeProvider? clock = null) => Workspace = clock is null
            ? new ProjectWorkspace(Session, Store, new Assets(), Library, Crash, Dialogs, TimeSpan.FromHours(1))
            : new ProjectWorkspace(Session, Store, new Assets(), Library, Crash, Dialogs, timeProvider: clock);
        public void EditTitle(string title) => Assert.True(Session.ApplyCommand(title, doc => doc with { Title = title }));
        public void Dispose() => Workspace.Dispose();
    }

    private sealed class Assets : IProjectAssetStore
    {
        public ProjectSnapshot Capture(ZiwaDocument document) => new(document, []);
        public void Restore(ProjectSnapshot snapshot) { }
    }

    private sealed class Store : IProjectStore
    {
        public ProjectSnapshot? Saved { get; private set; }
        public ProjectSnapshot? Loaded { get; set; }
        public TaskCompletionSource? SaveBlock { get; set; }
        public TaskCompletionSource? LoadBlock { get; set; }
        public bool FailSave { get; set; }
        public async Task SaveAsync(string path, ProjectSnapshot snapshot, CancellationToken cancellationToken = default)
        {
            if (SaveBlock is not null) { await SaveBlock.Task.WaitAsync(cancellationToken); }
            if (FailSave) { throw new IOException("Injected failure."); }
            Saved = snapshot;
        }
        public async Task<ProjectSnapshot> LoadAsync(string path, CancellationToken cancellationToken = default)
        {
            if (LoadBlock is not null) { await LoadBlock.Task.WaitAsync(cancellationToken); }
            return Loaded ?? throw new InvalidDataException("No snapshot.");
        }
    }

    private sealed class Dialogs : IProjectDialogs
    {
        public string? SavePath { get; set; } = "memory.ziwa";
        public UnsavedChangesChoice Choice { get; set; } = UnsavedChangesChoice.Cancel;
        public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveProjectAsync(string title, string? currentPath, CancellationToken cancellationToken = default) => Task.FromResult(SavePath);
        public Task<string?> PickOpenBackupAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveBackupAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(Choice);
    }

    private sealed class Library : IProjectLibrary
    {
        public bool Fail { get; set; }
        public TaskCompletionSource? ListBlock { get; set; }
        public async Task<IReadOnlyList<ProjectLibraryEntry>> ListAsync(CancellationToken cancellationToken = default)
        {
            if (ListBlock is not null) { await ListBlock.Task.WaitAsync(cancellationToken); }
            return [];
        }
        public Task RecordAsync(ProjectLibraryEntry entry, CancellationToken cancellationToken = default) => Fail ? Task.FromException(new IOException("Index failure.")) : Task.CompletedTask;
        public Task RemoveAsync(string path, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ExportBackupAsync(string path, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> ImportBackupAsync(string path, CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class Crash : ICrashGuard
    {
        public IReadOnlyList<RecoveryEntry> Entries { get; set; } = [];
        public ProjectSnapshot? Snapshot { get; set; }
        public string? Discarded { get; private set; }
        public bool Completed { get; private set; }
        public bool Cleared { get; private set; }
        private readonly Channel<ProjectSnapshot> _writes = Channel.CreateUnbounded<ProjectSnapshot>();
        private int _attempts;
        public int Attempts => Volatile.Read(ref _attempts);
        public TaskCompletionSource<CancellationToken> FirstCapture { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? WriteBlock { get; set; }
        public bool FailNextCapture { get; set; }
        public Task<ProjectSnapshot> NextWriteAsync() => _writes.Reader.ReadAsync().AsTask().WaitAsync(SignalTimeout);
        public Task<IReadOnlyList<RecoveryEntry>> StartAsync(CancellationToken cancellationToken = default) => Task.FromResult(Entries);
        public async Task CaptureAsync(ProjectSnapshot snapshot, string? projectPath, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _attempts);
            FirstCapture.TrySetResult(cancellationToken);
            if (WriteBlock is not null) { await WriteBlock.Task.WaitAsync(cancellationToken); }
            cancellationToken.ThrowIfCancellationRequested();
            if (FailNextCapture)
            {
                FailNextCapture = false;
                throw new IOException("Injected capture failure.");
            }

            Snapshot = snapshot;
            _writes.Writer.TryWrite(snapshot);
        }
        public Task<ProjectSnapshot> LoadRecoveryAsync(string id, CancellationToken cancellationToken = default) => Task.FromResult(Snapshot!);
        public Task DiscardRecoveryAsync(string id, CancellationToken cancellationToken = default) { Discarded = id; return Task.CompletedTask; }
        public Task ClearCurrentAsync(CancellationToken cancellationToken = default) { Cleared = true; return Task.CompletedTask; }
        public Task CompleteAsync(CancellationToken cancellationToken = default) { Completed = true; return Task.CompletedTask; }
    }
}
