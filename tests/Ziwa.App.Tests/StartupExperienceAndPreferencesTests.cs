using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Workspace;
using Ziwa.Application.Persistence;

namespace Ziwa.App.Tests;

public sealed class StartupExperienceAndPreferencesTests
{
    [Fact]
    public void Preferences_RoundTripAndCorruptFileFallsBackToDefaults()
    {
        string root = Path.Combine(Path.GetTempPath(), "ziwa-preferences-" + Guid.NewGuid().ToString("N"));
        try
        {
            var service = new JsonUserPreferencesService(new ProjectStorageOptions(root));
            Assert.Equal(ThemePreference.Dark, service.Current.Theme);
            Assert.False(service.Current.HasCompletedWelcome);

            var placement = new WindowPlacementPreferences(120, 80, 1280, 820, IsMaximized: true);
            service.Update(preferences => preferences with
            {
                Theme = ThemePreference.Light,
                HasCompletedWelcome = true,
                RestoreLastProject = true,
                LastProjectPath = @"C:\projects\sample.ziwa",
                Window = placement,
            });

            var reloaded = new JsonUserPreferencesService(new ProjectStorageOptions(root));
            Assert.Equal(ThemePreference.Light, reloaded.Current.Theme);
            Assert.True(reloaded.Current.HasCompletedWelcome);
            Assert.True(reloaded.Current.RestoreLastProject);
            Assert.Equal(@"C:\projects\sample.ziwa", reloaded.Current.LastProjectPath);
            Assert.Equal(placement, reloaded.Current.Window);

            File.WriteAllText(service.FilePath, "{ not valid json");
            var recovered = new JsonUserPreferencesService(new ProjectStorageOptions(root));
            Assert.Equal(ThemePreference.Dark, recovered.Current.Theme);
            Assert.False(recovered.Current.HasCompletedWelcome);
            Assert.Null(recovered.Current.Window);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Welcome_ShowsOnFirstRunAndBlankA4CompletesIt()
    {
        string root = Path.Combine(Path.GetTempPath(), "ziwa-welcome-" + Guid.NewGuid().ToString("N"));
        try
        {
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(
                new ProjectStorageOptions(root),
                new PreferencesTestDialogs());
            MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();

            await viewModel.InitializeProjectsAsync();
            await viewModel.InitializeStartupExperienceAsync();

            Assert.True(viewModel.IsWelcomeOpen);
            Assert.True(viewModel.ShowWelcomeOnStartup);

            await viewModel.StartBlankFromWelcomeCommand.ExecuteAsync(null);

            Assert.False(viewModel.IsWelcomeOpen);
            Assert.Equal("تصميم حر جديد A4", viewModel.DocumentTitle);

            IUserPreferencesService preferences = services.GetRequiredService<IUserPreferencesService>();
            Assert.True(preferences.Current.HasCompletedWelcome);
            Assert.False(viewModel.ShowWelcomeOnStartup);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Welcome_IsSkippedWhenItWasCompletedBefore()
    {
        string root = Path.Combine(Path.GetTempPath(), "ziwa-welcome-done-" + Guid.NewGuid().ToString("N"));
        try
        {
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(
                new ProjectStorageOptions(root),
                new PreferencesTestDialogs());
            IUserPreferencesService preferences = services.GetRequiredService<IUserPreferencesService>();
            preferences.Update(current => current with { HasCompletedWelcome = true });

            MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();
            await viewModel.InitializeProjectsAsync();
            await viewModel.InitializeStartupExperienceAsync();

            Assert.False(viewModel.IsWelcomeOpen);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Welcome_FitsAtMinimumWindowAndKeepsPrimaryActionsReachable()
    {
        string root = Path.Combine(Path.GetTempPath(), "ziwa-welcome-layout-" + Guid.NewGuid().ToString("N"));
        try
        {
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(
                new ProjectStorageOptions(root),
                new PreferencesTestDialogs());
            MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = viewModel, Width = 960, Height = 640 };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                await viewModel.InitializeProjectsAsync();
                await viewModel.InitializeStartupExperienceAsync();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                WelcomeView welcome = Assert.Single(window.GetVisualDescendants().OfType<WelcomeView>());
                Assert.True(welcome.IsVisible);

                foreach (string name in new[]
                         {
                             "WelcomeBlankButton",
                             "WelcomeOpenProjectButton",
                             "WelcomeLibraryButton",
                             "WelcomeContinueButton",
                         })
                {
                    Button button = Assert.IsType<Button>(welcome.FindControl<Button>(name));
                    Rect bounds = BoundsIn(button, window);
                    Assert.True(bounds.Width > 0 && bounds.Height > 0, $"{name} has no layout bounds.");
                    Assert.True(bounds.X >= -1 && bounds.Right <= window.Bounds.Width + 1,
                        $"{name} escapes the window horizontally: {bounds} vs {window.Bounds.Width}.");
                    Assert.True(bounds.Y >= -1 && bounds.Bottom <= window.Bounds.Height + 1,
                        $"{name} escapes the window vertically: {bounds} vs {window.Bounds.Height}.");
                }
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public void ThemePreference_AppliesImmediatelyAndPersists()
    {
        string root = Path.Combine(Path.GetTempPath(), "ziwa-theme-" + Guid.NewGuid().ToString("N"));
        var app = global::Avalonia.Application.Current!;
        ThemeVariant? previousTheme = app.RequestedThemeVariant;
        try
        {
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(
                new ProjectStorageOptions(root),
                new PreferencesTestDialogs());
            MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();
            IUserPreferencesService preferences = services.GetRequiredService<IUserPreferencesService>();

            viewModel.ApplyThemePreference(ThemePreference.Light);
            Assert.Equal(ThemeVariant.Light, app.RequestedThemeVariant);
            Assert.False(viewModel.IsDarkTheme);
            Assert.Equal(ThemePreference.Light, preferences.Current.Theme);

            viewModel.ApplyThemePreference(ThemePreference.Dark);
            Assert.Equal(ThemeVariant.Dark, app.RequestedThemeVariant);
            Assert.True(viewModel.IsDarkTheme);
            Assert.Equal(ThemePreference.Dark, preferences.Current.Theme);

            viewModel.ApplyThemePreference(ThemePreference.System);
            Assert.Equal(ThemeVariant.Default, app.RequestedThemeVariant);
            Assert.Equal(ThemePreference.System, viewModel.SelectedThemeOption?.Value);
            Assert.Equal(app.ActualThemeVariant == ThemeVariant.Dark, viewModel.IsDarkTheme);
            Assert.Equal(ThemePreference.System, preferences.Current.Theme);
        }
        finally
        {
            app.RequestedThemeVariant = previousTheme;
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task StartupExperience_RestoresLastProjectWhenEnabled()
    {
        string root = Path.Combine(Path.GetTempPath(), "ziwa-restore-" + Guid.NewGuid().ToString("N"));
        string savedPath = Path.Combine(root, "restored.ziwa");
        var dialogs = new PreferencesTestDialogs(savedPath);
        try
        {
            using (ServiceProvider first = Bootstrapper.BuildServiceProvider(
                       new ProjectStorageOptions(root),
                       dialogs))
            {
                MainWindowViewModel viewModel = first.GetRequiredService<MainWindowViewModel>();
                await viewModel.InitializeProjectsAsync();
                viewModel.EditableDocumentTitle = "مشروع مستعاد";
                viewModel.RenameDocumentCommand.Execute(null);
                await viewModel.SaveProjectCommand.ExecuteAsync(null);
                Assert.True(File.Exists(savedPath));

                IUserPreferencesService preferences = first.GetRequiredService<IUserPreferencesService>();
                preferences.Update(current => current with
                {
                    HasCompletedWelcome = true,
                    RestoreLastProject = true,
                    LastProjectPath = savedPath,
                });
                Assert.True(await viewModel.RequestCloseAsync());
            }

            using ServiceProvider second = Bootstrapper.BuildServiceProvider(
                new ProjectStorageOptions(root),
                dialogs);
            MainWindowViewModel restored = second.GetRequiredService<MainWindowViewModel>();
            await restored.InitializeProjectsAsync();
            await restored.InitializeStartupExperienceAsync();

            Assert.False(restored.IsWelcomeOpen);
            Assert.Equal("مشروع مستعاد", restored.DocumentTitle);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public void SettingsDialog_ChangesThemeThroughItsComboBox()
    {
        string root = Path.Combine(Path.GetTempPath(), "ziwa-settings-" + Guid.NewGuid().ToString("N"));
        var app = global::Avalonia.Application.Current!;
        ThemeVariant? previousTheme = app.RequestedThemeVariant;
        try
        {
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(
                new ProjectStorageOptions(root),
                new PreferencesTestDialogs());
            MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();
            IUserPreferencesService preferences = services.GetRequiredService<IUserPreferencesService>();
            var window = new MainWindow { DataContext = viewModel, Width = 960, Height = 640 };
            try
            {
                window.Show();
                viewModel.OpenSettingsCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                SettingsView settings = Assert.Single(window.GetVisualDescendants().OfType<SettingsView>());
                Assert.True(settings.IsVisible);
                ComboBox combo = Assert.IsType<ComboBox>(settings.FindControl<ComboBox>("ThemePreferenceComboBox"));
                combo.SelectedItem = viewModel.AvailableThemeOptions.Single(option => option.Value == ThemePreference.Light);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(ThemeVariant.Light, app.RequestedThemeVariant);
                Assert.False(viewModel.IsDarkTheme);
                Assert.Equal(ThemePreference.Light, preferences.Current.Theme);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            app.RequestedThemeVariant = previousTheme;
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public void WindowPlacement_AppliesValidSizeAndRejectsInvalidPlacement()
    {
        string root = Path.Combine(Path.GetTempPath(), "ziwa-placement-" + Guid.NewGuid().ToString("N"));
        try
        {
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(
                new ProjectStorageOptions(root),
                new PreferencesTestDialogs());
            var window = new MainWindow
            {
                DataContext = services.GetRequiredService<MainWindowViewModel>(),
            };

            WindowPlacementPersistence.Apply(
                window,
                new WindowPlacementPreferences(40, 40, 1200, 800, IsMaximized: false));
            Assert.Equal(1200, window.Width);
            Assert.Equal(800, window.Height);

            WindowPlacementPersistence.Apply(
                window,
                new WindowPlacementPreferences(0, 0, double.NaN, 100, IsMaximized: false));
            Assert.Equal(1200, window.Width);
            Assert.Equal(800, window.Height);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public void StatusBar_AiCancelButtonTargetsAnExistingGridColumn()
    {
        string root = Path.Combine(Path.GetTempPath(), "ziwa-statusbar-" + Guid.NewGuid().ToString("N"));
        try
        {
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(
                new ProjectStorageOptions(root),
                new PreferencesTestDialogs());
            var view = new WorkspaceStatusBarView
            {
                DataContext = services.GetRequiredService<MainWindowViewModel>(),
            };
            var window = new Window { Content = view, Width = 960, Height = 120 };
            try
            {
                window.Show();
                window.UpdateLayout();

                Grid grid = Assert.IsType<Grid>(view.FindControl<Grid>("StatusBarGrid"));
                Button aiCancel = Assert.IsType<Button>(view.FindControl<Button>("CancelAiStatusBarButton"));
                Button projectCancel = Assert.IsType<Button>(view.FindControl<Button>("CancelProjectStatusBarButton"));

                Assert.InRange(Grid.GetColumn(aiCancel), 0, grid.ColumnDefinitions.Count - 1);
                Assert.InRange(Grid.GetColumn(projectCancel), 0, grid.ColumnDefinitions.Count - 1);
                Assert.NotEqual(Grid.GetColumn(projectCancel), Grid.GetColumn(aiCancel));
                Assert.Equal(grid.ColumnDefinitions.Count - 1, Grid.GetColumn(aiCancel));
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static Rect BoundsIn(Control element, Control owner)
    {
        Point start = element.TranslatePoint(default, owner)!.Value;
        Point end = element.TranslatePoint(new Point(element.Bounds.Width, element.Bounds.Height), owner)!.Value;
        return new Rect(start, end).Normalize();
    }

    private sealed class PreferencesTestDialogs(string? savePath = null) : IProjectDialogs
    {
        public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<string?> PickSaveProjectAsync(
            string title,
            string? currentPath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(savePath);

        public Task<string?> PickOpenBackupAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<string?> PickSaveBackupAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(UnsavedChangesChoice.Discard);
    }
}
