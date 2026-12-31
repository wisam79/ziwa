using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Platform;

namespace Ziwa.App;

public sealed class App : global::Avalonia.Application
{
    private ServiceProvider? _serviceProvider;
    private ISingleInstanceCoordinator? _activeSingleInstance;
    private Action<string?>? _singleInstanceHandler;
    private AppCrashBoundary? _crashBoundary;
    private bool _isExiting;

    internal static string[] StartupArgs { get; set; } = [];
    internal static ISingleInstanceCoordinator? PrimarySingleInstanceCoordinator { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        _serviceProvider = Bootstrapper.BuildServiceProvider();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            MainWindowViewModel viewModel = _serviceProvider.GetRequiredService<MainWindowViewModel>();
            IUserPreferencesService preferences = _serviceProvider.GetRequiredService<IUserPreferencesService>();
            IStructuredAppLogger? logger = _serviceProvider.GetService<IStructuredAppLogger>();
            IFileAssociationService? association = _serviceProvider.GetService<IFileAssociationService>();

            // تُطبَّق التفضيلات قبل إنشاء النافذة حتى لا تومض السمة الافتراضية ثم تتغير.
            viewModel.ApplyThemePreferenceWithoutSaving(preferences.Current.Theme);
            if (global::Avalonia.Application.Current is { } themeHost)
            {
                themeHost.ActualThemeVariantChanged += (_, _) => viewModel.SyncThemeFromApplication();
            }

            _crashBoundary = new AppCrashBoundary(
                logger,
                message => Dispatcher.UIThread.Post(() => viewModel.StatusMessage = message));
            _crashBoundary.Install();

            try
            {
                association?.EnsureZiwaExtensionRegistered();
            }
            catch (Exception ex)
            {
                logger?.LogWarning("FileAssociation", $"Could not register .ziwa association: {ex.Message}");
            }

            var mainWindow = new MainWindow
            {
                DataContext = viewModel,
            };
            WindowPlacementPersistence.Apply(mainWindow, preferences.Current.Window);
            WindowPlacementPersistence.Track(mainWindow, preferences);
            desktop.MainWindow = mainWindow;
            if (_serviceProvider.GetRequiredService<IProjectDialogs>() is AvaloniaProjectDialogs dialogs)
            {
                dialogs.Owner = mainWindow;
            }

            string? startupProjectPath = StartupArgumentParser.TryExtractZiwaProjectPath(StartupArgs);
            _ = new DesktopProjectLifetime(mainWindow, viewModel, desktop, startupProjectPath);

            _activeSingleInstance = PrimarySingleInstanceCoordinator
                ?? _serviceProvider.GetService<ISingleInstanceCoordinator>();

            if (_activeSingleInstance is not null)
            {
                _singleInstanceHandler = openPath =>
                {
                    Dispatcher.UIThread.Post(() => _ = HandleSecondaryInstanceActivationAsync(mainWindow, viewModel, openPath));
                };
                _activeSingleInstance.SecondaryInstanceActivated += _singleInstanceHandler;
                _activeSingleInstance.StartListening();
            }

            desktop.Exit += (_, _) =>
            {
                _isExiting = true;
                if (_activeSingleInstance is not null && _singleInstanceHandler is not null)
                {
                    _activeSingleInstance.SecondaryInstanceActivated -= _singleInstanceHandler;
                    _singleInstanceHandler = null;
                }

                _activeSingleInstance?.Dispose();
                ShutdownServiceProvider();
                _crashBoundary?.Dispose();
                _crashBoundary = null;
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task HandleSecondaryInstanceActivationAsync(
        MainWindow mainWindow,
        MainWindowViewModel viewModel,
        string? openPath)
    {
        if (_isExiting || _serviceProvider is null)
        {
            return;
        }

        try
        {
            if (mainWindow.WindowState == WindowState.Minimized)
            {
                mainWindow.WindowState = WindowState.Normal;
            }

            mainWindow.Activate();
            await viewModel.OpenExternalProjectFileAsync(openPath);
        }
        catch (Exception exception)
        {
            _crashBoundary?.Report(exception, "SingleInstanceActivation");
        }
    }

    /// <summary>
    /// إغلاق محدود المهلة على خيط خلفية: يضمن إتمام التخلص من قواعد البيانات والخوادم
    /// قبل إنهاء العملية دون تعليق دائم إذا بقيت خدمة مشغولة.
    /// </summary>
    private void ShutdownServiceProvider()
    {
        ServiceProvider? provider = _serviceProvider;
        _serviceProvider = null;
        if (provider is null)
        {
            return;
        }

        try
        {
            Task disposeTask = Task.Run(async () => await provider.DisposeAsync().ConfigureAwait(false));
            if (!disposeTask.Wait(TimeSpan.FromSeconds(5)))
            {
                _ = disposeTask.ContinueWith(
                    static t => _ = t.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                _crashBoundary?.Report(
                    new TimeoutException("Service shutdown exceeded the 5 second budget."),
                    "Shutdown");
            }
        }
        catch (AggregateException exception)
        {
            _crashBoundary?.Report(exception.Flatten().InnerException ?? exception, "Shutdown");
        }
        catch (Exception exception)
        {
            _crashBoundary?.Report(exception, "Shutdown");
        }
    }
}
