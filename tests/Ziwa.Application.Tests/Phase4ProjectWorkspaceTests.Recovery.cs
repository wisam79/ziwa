using System.Text.Json.Nodes;
using System.Threading.Channels;
using Xunit;
using Ziwa.Application.Persistence;
using Ziwa.Application.Services;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Tests;

public sealed partial class Phase4ProjectWorkspaceTests
{
    [Fact]
    public async Task LibraryStartupFailure_DoesNotDisableRecovery()
    {
        var clock = new ManualClock();
        using var fixture = new Fixture(clock);
        fixture.Library.FailList = true;
        Assert.True(await fixture.Workspace.InitializeAsync());
        Assert.True(fixture.Workspace.IsStarted);
        Assert.Contains("المكتبة", fixture.Workspace.StatusMessage);
        fixture.EditTitle("before refresh");
        await clock.AdvanceWhenArmedAsync(5);
        Assert.Equal("before refresh", (await fixture.Crash.NextWriteAsync()).Document.Title);

        fixture.Library.FailList = false;
        Assert.True(await fixture.Workspace.RefreshLibraryAsync());
        fixture.EditTitle("after refresh");
        await clock.AdvanceWhenArmedAsync(5);
        Assert.Equal("after refresh", (await fixture.Crash.NextWriteAsync()).Document.Title);
    }

    [Fact]
    public async Task FailedRecoveryStartup_DoesNotReportSuccessfulCapture()
    {
        using var fixture = new Fixture();
        fixture.Crash.FailStart = true;
        Assert.False(await fixture.Workspace.InitializeAsync());
        fixture.EditTitle("not protected");
        Assert.False(await fixture.Workspace.CaptureRecoveryAsync());
        Assert.Equal(0, fixture.Crash.Attempts);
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
        public bool FailList { get; set; }
        public async Task<IReadOnlyList<ProjectLibraryEntry>> ListAsync(CancellationToken cancellationToken = default)
        {
            if (FailList) { throw new IOException("Library unavailable."); }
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
        public bool FailStart { get; set; }
        public Task<IReadOnlyList<RecoveryEntry>> StartAsync(CancellationToken cancellationToken = default) =>
            FailStart ? throw new IOException("Recovery unavailable.") : Task.FromResult(Entries);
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
