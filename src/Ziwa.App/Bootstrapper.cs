using Microsoft.Extensions.DependencyInjection;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Persistence;
using Ziwa.Infrastructure.Ai;
using Ziwa.Infrastructure.Auth;
using Ziwa.Infrastructure.Bridge;
using Ziwa.Infrastructure.DependencyInjection;
using Ziwa.Infrastructure.Scanner;
using Ziwa.Infrastructure.Updates;
#if WINDOWS
using Ziwa.Platform.Windows;
#endif

namespace Ziwa.App;

public static class Bootstrapper
{
    public static bool UseInMemoryPreferencesWhenDefaultStorage { get; set; }

    public static ServiceProvider BuildServiceProvider(
        ProjectStorageOptions? storageOptions = null,
        IProjectDialogs? dialogs = null,
        OfflineAiOptions? aiOptions = null,
        DocumentScannerOptions? scannerOptions = null,
        CloudAiOptions? cloudAiOptions = null,
        SupabaseAuthOptions? authOptions = null,
        IBrowserLauncher? browserLauncher = null,
        PhoneBridgeOptions? phoneBridgeOptions = null,
        AppUpdaterOptions? updaterOptions = null,
        bool useShowcaseDocument = false)
    {
        var services = new ServiceCollection();
        services.AddZiwaCoreServices(
            storageOptions,
            aiOptions,
            scannerOptions,
            cloudAiOptions,
            authOptions,
            browserLauncher,
            phoneBridgeOptions,
            updaterOptions,
            useShowcaseDocument);
        services.AddSingleton<IProjectDialogs>(dialogs ?? new AvaloniaProjectDialogs());
        if (storageOptions is null && UseInMemoryPreferencesWhenDefaultStorage)
        {
            services.AddSingleton<IUserPreferencesService, InMemoryUserPreferencesService>();
            services.AddSingleton<IFileExplorerService, NoOpFileExplorerService>();
        }
        else
        {
            services.AddSingleton<IUserPreferencesService, JsonUserPreferencesService>();
            services.AddSingleton<IFileExplorerService, SystemFileExplorerService>();
        }

        services.AddSingleton<ProjectWorkspace>();

#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            services.AddZiwaWindowsPlatform();
        }
#endif

        services.AddTransient<MainWindowViewModel>();
        return services.BuildServiceProvider();
    }
}
