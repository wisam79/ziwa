using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Workspace;
using Ziwa.Application.Persistence;

namespace Ziwa.App.Tests;

public sealed class Phase4ProjectHeadlessTests
{
    [AvaloniaFact]
    public async Task ProjectSaveOpenAndLibrary_AreWiredAccessibleAndKeepDirtyStateCorrect()
    {
        string root = Path.Combine(Path.GetTempPath(), "ziwa-p4-ui-" + Guid.NewGuid().ToString("N"));
        var dialogs = new Dialogs(Path.Combine(root, "project.ziwa"));
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(root), dialogs, useShowcaseDocument: true);
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.InitializeProjectsAsync();
            Assert.Equal(Avalonia.Media.FlowDirection.RightToLeft, window.FlowDirection);
            var commandBar = Assert.IsType<CommandBarView>(window.FindControl<CommandBarView>("CommandBarRegion"));
            Assert.NotNull(commandBar.FindControl<Button>("ProjectFileMenuButton"));
            vm.Session.ApplyCommand("تغيير العنوان", doc => doc with { Title = "مشروع محفوظ بالعربية" });
            Assert.True(vm.HasUnsavedChanges);
            Assert.Contains("غير محفوظ", window.Title);
            await vm.SaveProjectCommand.ExecuteAsync(null);
            Assert.False(vm.HasUnsavedChanges);
            Assert.True(File.Exists(dialogs.Path));
            Assert.Single(vm.ProjectEntries);
            vm.Session.ApplyCommand("تعديل إضافي", doc => doc with { Title = "تعديل لاحق" });
            dialogs.Choice = UnsavedChangesChoice.Discard;
            await vm.OpenProjectCommand.ExecuteAsync(null);
            Assert.Equal("مشروع محفوظ بالعربية", vm.DocumentTitle);
            Assert.False(vm.HasUnsavedChanges);
            Assert.False(vm.CanUndo);
            await vm.OpenProjectLibraryCommand.ExecuteAsync(null);
            Assert.True(vm.IsProjectLibraryOpen);
            ProjectLibraryView library = Assert.Single(window.GetVisualDescendants().OfType<ProjectLibraryView>());
            Assert.Equal(Avalonia.Media.FlowDirection.RightToLeft, library.FlowDirection);
            foreach (Button button in library.GetVisualDescendants().OfType<Button>())
            {
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)));
                Assert.NotNull(ToolTip.GetTip(button));
            }

            Assert.True(await vm.RequestCloseAsync());
            window.Close();
        }
        finally
        {
            if (Directory.Exists(root)) { Directory.Delete(root, recursive: true); }
        }
    }

    [AvaloniaFact]
    public async Task QuickStartAndClose_DoNotDiscardDirtyWorkWhenConfirmationIsCancelled()
    {
        string root = Path.Combine(Path.GetTempPath(), "ziwa-p4-cancel-" + Guid.NewGuid().ToString("N"));
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(root), new Dialogs(Path.Combine(root, "project.ziwa")), useShowcaseDocument: true);
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            vm.Session.ApplyCommand("تعديل", doc => doc with { Title = "احتفظ بهذا العمل" });
            await vm.StartBusinessCardCommand.ExecuteAsync(null);
            Assert.Equal("احتفظ بهذا العمل", vm.DocumentTitle);
            Assert.False(await vm.RequestCloseAsync());
            Assert.True(vm.HasUnsavedChanges);
        }
        finally
        {
            if (Directory.Exists(root)) { Directory.Delete(root, recursive: true); }
        }
    }

    [AvaloniaFact]
    public async Task AbandonedRecovery_RestoresAsUnsavedAndSaveAsLeavesOriginalUnmodified()
    {
        string root = Path.Combine(Path.GetTempPath(), "ziwa-p4-recovery-ui-" + Guid.NewGuid().ToString("N"));
        string originalPath = Path.Combine(root, "original.ziwa");
        string restoredPath = Path.Combine(root, "restored.ziwa");
        try
        {
            byte[] originalBytes;
            using (ServiceProvider first = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(root), useShowcaseDocument: true))
            {
                var session = first.GetRequiredService<Ziwa.Application.Session.DocumentSession>();
                IProjectAssetStore assets = first.GetRequiredService<IProjectAssetStore>();
                ICrashGuard crash = first.GetRequiredService<ICrashGuard>();
                await crash.StartAsync();
                await first.GetRequiredService<IProjectStore>().SaveAsync(originalPath, assets.Capture(session.CommittedDocument));
                originalBytes = await File.ReadAllBytesAsync(originalPath);
                session.ApplyCommand("عمل قبل الانهيار", doc => doc with { Title = "عمل مستعاد بأصوله" });
                await crash.CaptureAsync(assets.Capture(session.CommittedDocument), originalPath);
            }

            File.SetLastWriteTimeUtc(originalPath, DateTime.UtcNow.AddDays(1));
            using ServiceProvider next = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(root), new Dialogs(restoredPath), useShowcaseDocument: true);
            MainWindowViewModel vm = next.GetRequiredService<MainWindowViewModel>();
            await vm.InitializeProjectsAsync();
            Assert.True(vm.IsProjectLibraryOpen);
            Assert.Equal(originalPath, Assert.Single(vm.RecoveryEntries).ProjectPath);
            await vm.RestoreSelectedRecoveryCommand.ExecuteAsync(null);
            Assert.Equal("عمل مستعاد بأصوله", vm.DocumentTitle);
            Assert.True(vm.HasUnsavedChanges);
            Assert.Null(vm.Projects.CurrentPath);
            Assert.Single(vm.RecoveryEntries);
            Assert.NotEmpty(next.GetRequiredService<IProjectAssetStore>().Capture(vm.Document).Assets);
            await vm.SaveProjectAsCommand.ExecuteAsync(null);
            Assert.False(vm.HasUnsavedChanges);
            Assert.Empty(vm.RecoveryEntries);
            Assert.Equal(restoredPath, vm.Projects.CurrentPath);
            ProjectSnapshot saved = await next.GetRequiredService<IProjectStore>().LoadAsync(restoredPath);
            Assert.Equal("عمل مستعاد بأصوله", saved.Document.Title);
            Assert.Equal(originalBytes, await File.ReadAllBytesAsync(originalPath));
            Assert.True(await vm.RequestCloseAsync());
        }
        finally
        {
            if (Directory.Exists(root)) { Directory.Delete(root, recursive: true); }
        }
    }

    [Fact]
    public void ProjectShortcutRouting_IsUnifiedAndRecognizesSaveAs()
    {
        Assert.Equal("Ctrl+O", KeyboardCommandRouter.GetGesture(Key.O, KeyModifiers.Control));
        Assert.Equal("Ctrl+S", KeyboardCommandRouter.GetGesture(Key.S, KeyModifiers.Control));
        Assert.Equal("Ctrl+Shift+S", KeyboardCommandRouter.GetGesture(Key.S, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Null(KeyboardCommandRouter.GetGesture(Key.S, KeyModifiers.Control | KeyModifiers.Alt));
    }

    private sealed class Dialogs(string path) : IProjectDialogs
    {
        public string Path => path;
        public UnsavedChangesChoice Choice { get; set; } = UnsavedChangesChoice.Cancel;
        public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(path);
        public Task<string?> PickSaveProjectAsync(string title, string? currentPath, CancellationToken cancellationToken = default) => Task.FromResult<string?>(path);
        public Task<string?> PickOpenBackupAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveBackupAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(Choice);
    }
}
