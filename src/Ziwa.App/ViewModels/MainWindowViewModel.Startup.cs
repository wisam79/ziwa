using System.Collections.ObjectModel;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.App.Services;
using Ziwa.Application.Persistence;
using Ziwa.Application.Printing;
using Ziwa.Domain.PrePress;

namespace Ziwa.App.ViewModels;

public sealed record ThemePreferenceOption(ThemePreference Value, string TitleAr);

/// <summary>
/// تجربة البدء والتفضيلات: شاشة الترحيب، استعادة آخر مشروع، المظهر، وحجم النافذة.
/// تُحفظ التفضيلات خارج ملف المشروع حتى لا تنتقل مع النسخ الاحتياطية.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private readonly IUserPreferencesService _preferences;
    private bool _isApplyingTheme;
    private bool _isSyncingThemeOption;
    private bool _startupExperienceInitialized;
    private bool _isApplyingStickyPreferences;

    [ObservableProperty]
    private bool _isWelcomeOpen;

    [ObservableProperty]
    private bool _isSettingsDialogOpen;

    [ObservableProperty]
    private ThemePreferenceOption? _selectedThemeOption;

    [ObservableProperty]
    private ProjectLibraryEntry? _selectedRecentProject;

    public IReadOnlyList<ThemePreferenceOption> AvailableThemeOptions { get; } =
    [
        new(ThemePreference.System, "حسب النظام"),
        new(ThemePreference.Light, "فاتح"),
        new(ThemePreference.Dark, "داكن"),
    ];

    public ObservableCollection<ProjectLibraryEntry> RecentProjects { get; } = [];

    public bool HasRecentProjects => RecentProjects.Count > 0;
    public bool HasSelectedRecentProject => SelectedRecentProject is not null;
    public string PreferencesFilePath => _preferences.FilePath;

    public bool RestoreLastProject
    {
        get => _preferences.Current.RestoreLastProject;
        set
        {
            if (value == _preferences.Current.RestoreLastProject)
            {
                return;
            }

            _preferences.Update(preferences => preferences with { RestoreLastProject = value });
            OnPropertyChanged();
        }
    }

    public bool ShowWelcomeOnStartup
    {
        get => !_preferences.Current.HasCompletedWelcome;
        set
        {
            bool completed = !value;
            if (completed == _preferences.Current.HasCompletedWelcome)
            {
                return;
            }

            _preferences.Update(preferences => preferences with { HasCompletedWelcome = completed });
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// يُستدعى مرة واحدة بعد تحميل مكتبة المشاريع: يستعيد آخر مشروع عند الطلب،
    /// وإلا يعرض شاشة الترحيب في أول تشغيل. لا يعمل داخل الاختبارات تلقائياً.
    /// </summary>
    public async Task InitializeStartupExperienceAsync()
    {
        if (_startupExperienceInitialized)
        {
            return;
        }

        _startupExperienceInitialized = true;
        if (HasRecoveries)
        {
            IsWelcomeOpen = false;
            return;
        }

        UserPreferences preferences = _preferences.Current;
        if (preferences.RestoreLastProject &&
            !string.IsNullOrWhiteSpace(preferences.LastProjectPath) &&
            File.Exists(preferences.LastProjectPath) &&
            await _projects.OpenAsync(preferences.LastProjectPath))
        {
            return;
        }

        IsWelcomeOpen = !preferences.HasCompletedWelcome;
    }

    /// <summary>يُستدعى عند فتح مشروع من سطر الأوامر حتى لا تظهر شاشة الترحيب فوقه.</summary>
    public void MarkStartupExperienceHandled() => _startupExperienceInitialized = true;

    /// <summary>يطبّق المظهر فوراً ويحفظه كتفضيل للمستخدم.</summary>
    public void ApplyThemePreference(ThemePreference preference)
    {
        ApplyTheme(preference);
        _preferences.Update(preferences => preferences with { Theme = preference });
    }

    /// <summary>يطبّق المظهر دون كتابة ملف التفضيلات؛ لبدء التشغيل وإعادة الضبط.</summary>
    public void ApplyThemePreferenceWithoutSaving(ThemePreference preference) => ApplyTheme(preference);

    private void ApplyTheme(ThemePreference preference)
    {
        SyncSelectedThemeOption(preference);
        ApplyThemeCore(preference);
    }

    private void SyncSelectedThemeOption(ThemePreference preference)
    {
        _isSyncingThemeOption = true;
        try
        {
            SelectedThemeOption = AvailableThemeOptions.FirstOrDefault(option => option.Value == preference)
                ?? AvailableThemeOptions[^1];
        }
        finally
        {
            _isSyncingThemeOption = false;
        }
    }

    private void ApplyThemeCore(ThemePreference preference)
    {
        if (global::Avalonia.Application.Current is not { } app)
        {
            return;
        }

        _isApplyingTheme = true;
        try
        {
            app.RequestedThemeVariant = preference switch
            {
                ThemePreference.Light => ThemeVariant.Light,
                ThemePreference.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
            IsDarkTheme = preference switch
            {
                ThemePreference.Light => false,
                ThemePreference.Dark => true,
                _ => app.ActualThemeVariant == ThemeVariant.Dark,
            };
        }
        finally
        {
            _isApplyingTheme = false;
        }
    }

    partial void OnSelectedThemeOptionChanged(ThemePreferenceOption? value)
    {
        if (_isSyncingThemeOption || value is null)
        {
            return;
        }

        ApplyThemePreference(value.Value);
    }

    partial void OnSelectedRecentProjectChanged(ProjectLibraryEntry? value) =>
        OnPropertyChanged(nameof(HasSelectedRecentProject));

    [RelayCommand]
    private void OpenWelcome()
    {
        IsSettingsDialogOpen = false;
        IsWelcomeOpen = true;
    }

    [RelayCommand]
    private void CloseWelcome() => IsWelcomeOpen = false;

    [RelayCommand]
    private void OpenSettings() => IsSettingsDialogOpen = true;

    [RelayCommand]
    private void CloseSettings() => IsSettingsDialogOpen = false;

    [RelayCommand]
    private void DismissWelcome()
    {
        MarkWelcomeCompleted();
        IsWelcomeOpen = false;
    }

    [RelayCommand]
    private async Task StartBlankFromWelcomeAsync(CancellationToken ct) =>
        await StartTemplateFromWelcomeAsync("quickstart.blankA4", ct);

    [RelayCommand]
    private async Task StartTemplateFromWelcomeAsync(string? commandId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(commandId))
        {
            return;
        }

        MarkWelcomeCompleted();
        IsWelcomeOpen = false;
        await StartQuickStartFromLibraryAsync(commandId, ct);
    }

    [RelayCommand]
    private async Task OpenProjectFromWelcomeAsync(CancellationToken ct)
    {
        if (await _projects.OpenAsync(ct: ct))
        {
            MarkWelcomeCompleted();
            IsWelcomeOpen = false;
        }
    }

    [RelayCommand]
    private async Task OpenLibraryFromWelcomeAsync(CancellationToken ct)
    {
        MarkWelcomeCompleted();
        IsWelcomeOpen = false;
        await OpenProjectLibraryAsync(ct);
    }

    [RelayCommand]
    private async Task OpenSelectedRecentFromWelcomeAsync(CancellationToken ct)
    {
        if (SelectedRecentProject is not { } entry)
        {
            return;
        }

        if (await _projects.OpenAsync(entry.Path, ct))
        {
            MarkWelcomeCompleted();
            IsWelcomeOpen = false;
        }
    }

    [RelayCommand]
    private void ResetPreferences()
    {
        _preferences.Reset();
        ApplyThemePreferenceWithoutSaving(_preferences.Current.Theme);
        ApplyStickyStudioPreferences();
        OnPropertyChanged(nameof(RestoreLastProject));
        OnPropertyChanged(nameof(ShowWelcomeOnStartup));
        IsSettingsDialogOpen = false;
        IsWelcomeOpen = true;
        StatusMessage = "أُعيدت التفضيلات الافتراضية";
    }

    private void ApplyStickyStudioPreferences()
    {
        UserPreferences prefs = _preferences.Current;
        _isApplyingStickyPreferences = true;
        try
        {
            _autoOpenedInspector = false;
            IsInspectorOpen = prefs.InspectorOpen ?? true;

            if (!string.IsNullOrWhiteSpace(prefs.LastCollagePresetCategory) &&
                Enum.TryParse<CollagePresetCategory>(prefs.LastCollagePresetCategory, ignoreCase: true, out CollagePresetCategory category))
            {
                SelectedCollagePresetCategory = category;
            }
            else
            {
                SelectedCollagePresetCategory = CollagePresetCategory.Creative;
            }

            SelectedFramingPresetOption = AvailableFramingPresets.FirstOrDefault(o => o.Preset == prefs.LastFramingPreset)
                ?? AvailableFramingPresets[0];

            SelectedScanFilterOption = DefaultScanFilter;

            SelectedScanDetectionModeOption = AvailableScanDetectionModeOptions.FirstOrDefault(o => o.Mode == prefs.LastScanDetectionMode)
                ?? AvailableScanDetectionModeOptions[0];

            SelectedPrintScaleMode = prefs.LastPrintScaleMode ?? PrintScaleMode.ActualSize1To1;
            PrintBorderless = prefs.LastPrintBorderless ?? false;
            SelectedCmykProfile = prefs.LastCmykProfile ?? CmykProfileKind.CoatedFogra39;
            CustomIccFilePath = !string.IsNullOrWhiteSpace(prefs.LastCustomIccFilePath) && File.Exists(prefs.LastCustomIccFilePath)
                ? prefs.LastCustomIccFilePath
                : null;

            ApplySavedOffsetsForPrinter(SelectedPrinter?.PrinterName);
        }
        finally
        {
            _isApplyingStickyPreferences = false;
        }
    }

    private void ApplySavedOffsetsForPrinter(string? printerName)
    {
        PrinterCalibrationPreference saved = _preferences.Current.GetPrinterOffset(printerName);
        PrintOffsetXMm = saved.OffsetXMm;
        PrintOffsetYMm = saved.OffsetYMm;
    }

    private void PersistInspectorOpenPreference()
    {
        if (_isApplyingStickyPreferences)
        {
            return;
        }

        _preferences.Update(preferences => preferences with { InspectorOpen = IsInspectorOpen });
    }

    private void MarkWelcomeCompleted()
    {
        if (_preferences.Current.HasCompletedWelcome)
        {
            return;
        }

        _preferences.Update(preferences => preferences with { HasCompletedWelcome = true });
        OnPropertyChanged(nameof(ShowWelcomeOnStartup));
    }
}
