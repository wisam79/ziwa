using System.Text.Json;
using System.Text.Json.Serialization;
using Ziwa.Application.Persistence;
using Ziwa.Application.Printing;
using Ziwa.Domain.Ai;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Scanner;

namespace Ziwa.App.Services;

public enum ThemePreference
{
    System,
    Light,
    Dark,
}

public sealed record WindowPlacementPreferences(
    int X,
    int Y,
    double Width,
    double Height,
    bool IsMaximized);

public sealed record PrinterCalibrationPreference(double OffsetXMm, double OffsetYMm);

public sealed record SmartPrintPricing(bool Enabled, double PaperCost, double PrintCost, string Unit)
{
    internal static SmartPrintPricing Default { get; } = new(false, 0, 0, "وحدة");
    internal const int MaxUnitLength = 8;
    private const double MaxCost = 1_000_000_000;

    internal bool IsValid => PaperCost is >= 0 and <= MaxCost && PrintCost is >= 0 and <= MaxCost &&
        SmartPrintRecipe.ValidLabel(Unit, MaxUnitLength);
}

/// <summary>
/// تفضيلات المستخدم المحلية. تُحفظ في ملف JSON صغير داخل مجلد بيانات التطبيق
/// ولا تدخل أبداً في ملف المشروع أو النسخ الاحتياطية.
/// </summary>
public sealed record UserPreferences
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public ThemePreference Theme { get; init; } = ThemePreference.Dark;
    public bool HasCompletedWelcome { get; init; }
    public bool RestoreLastProject { get; init; }
    public string? LastProjectPath { get; init; }
    public WindowPlacementPreferences? Window { get; init; }
    public bool? InspectorOpen { get; init; }
    public SmartPrintSettings? SmartPrint { get; init; }
    public IReadOnlyList<SmartPrintRecipe> SmartRecipes { get; init; } = [];
    public IReadOnlyList<TextStyleFavorite> TextStyleFavorites { get; init; } = [];
    public SmartPrintPricing? SmartPricing { get; init; }
    public string? LastPrinterName { get; init; }
    public Dictionary<string, PrinterCalibrationPreference>? PrinterOffsets { get; init; }
    public PrintScaleMode? LastPrintScaleMode { get; init; }
    public bool? LastPrintBorderless { get; init; }
    public double? LastExportDpi { get; init; }
    public CmykProfileKind? LastCmykProfile { get; init; }
    public string? LastCustomIccFilePath { get; init; }
    public string? LastCollagePresetCategory { get; init; }
    public IdPhotoFramingPreset? LastFramingPreset { get; init; }
    public DocumentScanFilterKind? LastScanFilter { get; init; }
    public ScanDetectionMode? LastScanDetectionMode { get; init; }

    public UserPreferences WithPrinterOffset(string printerName, double offsetXMm, double offsetYMm)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            return this;
        }

        double x = double.IsFinite(offsetXMm)
            ? Math.Clamp(offsetXMm, PrintCalibrationPlanner.MinOffsetMm, PrintCalibrationPlanner.MaxOffsetMm)
            : 0.0;
        double y = double.IsFinite(offsetYMm)
            ? Math.Clamp(offsetYMm, PrintCalibrationPlanner.MinOffsetMm, PrintCalibrationPlanner.MaxOffsetMm)
            : 0.0;

        var copy = PrinterOffsets is null
            ? new Dictionary<string, PrinterCalibrationPreference>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, PrinterCalibrationPreference>(PrinterOffsets, StringComparer.OrdinalIgnoreCase);

        if (Math.Abs(x) < 0.001 && Math.Abs(y) < 0.001)
        {
            copy.Remove(printerName);
        }
        else
        {
            copy[printerName] = new PrinterCalibrationPreference(x, y);
        }

        return this with { PrinterOffsets = copy.Count == 0 ? null : copy };
    }

    public PrinterCalibrationPreference GetPrinterOffset(string? printerName)
    {
        if (string.IsNullOrWhiteSpace(printerName) || PrinterOffsets is null)
        {
            return new PrinterCalibrationPreference(0.0, 0.0);
        }

        foreach ((string key, PrinterCalibrationPreference value) in PrinterOffsets)
        {
            if (string.Equals(key, printerName, StringComparison.OrdinalIgnoreCase))
            {
                double x = double.IsFinite(value.OffsetXMm)
                    ? Math.Clamp(value.OffsetXMm, PrintCalibrationPlanner.MinOffsetMm, PrintCalibrationPlanner.MaxOffsetMm)
                    : 0.0;
                double y = double.IsFinite(value.OffsetYMm)
                    ? Math.Clamp(value.OffsetYMm, PrintCalibrationPlanner.MinOffsetMm, PrintCalibrationPlanner.MaxOffsetMm)
                    : 0.0;
                return new PrinterCalibrationPreference(x, y);
            }
        }

        return new PrinterCalibrationPreference(0.0, 0.0);
    }
}

public interface IUserPreferencesService
{
    UserPreferences Current { get; }
    string FilePath { get; }

    /// <summary>يعدّل التفضيلات ويحفظها فوراً. أي استثناء في الكتابة لا يُسقط التطبيق.</summary>
    void Update(Func<UserPreferences, UserPreferences> mutate);

    void Save(UserPreferences preferences);

    /// <summary>يعيد التفضيلات إلى القيم الافتراضية ويحفظها.</summary>
    void Reset();
}

/// <summary>
/// تخزين ذري لتفضيلات المستخدم: كتابة إلى ملف مؤقت ثم نقل فوق الملف الأصلي،
/// مع الرجوع إلى القيم الافتراضية عند تلف الملف أو تعذر قراءته.
/// </summary>
public sealed class JsonUserPreferencesService : IUserPreferencesService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();
    private UserPreferences _current;

    public JsonUserPreferencesService(ProjectStorageOptions storageOptions)
    {
        ArgumentNullException.ThrowIfNull(storageOptions);
        ArgumentException.ThrowIfNullOrWhiteSpace(storageOptions.RootDirectory);
        FilePath = Path.Combine(storageOptions.RootDirectory, "settings.json");
        _current = Load(FilePath);
    }

    public UserPreferences Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public string FilePath { get; }

    public void Update(Func<UserPreferences, UserPreferences> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        lock (_gate)
        {
            _current = Normalize(mutate(_current));
            TryWrite(_current);
        }
    }

    public void Save(UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        lock (_gate)
        {
            _current = Normalize(preferences);
            TryWrite(_current);
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _current = new UserPreferences();
            TryWrite(_current);
        }
    }

    private static UserPreferences Normalize(UserPreferences preferences) =>
        preferences with
        {
            SchemaVersion = UserPreferences.CurrentSchemaVersion,
            SmartRecipes = SmartPrintRecipe.Normalize(preferences.SmartRecipes),
            TextStyleFavorites = TextStyleFavorite.Normalize(preferences.TextStyleFavorites),
            SmartPricing = preferences.SmartPricing is { IsValid: true } pricing ? pricing with { Unit = pricing.Unit.Trim() } : null,
        };

    private static UserPreferences Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new UserPreferences();
            }

            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<UserPreferences>(json, JsonOptions) is { } loaded
                ? Normalize(loaded)
                : new UserPreferences();
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new UserPreferences();
        }
    }

    private void TryWrite(UserPreferences preferences)
    {
        string tempPath = $"{FilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            string? directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, preferences, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // التفضيلات تحسين وليست شرطاً لتشغيل المحرر؛ لا نُسقط الجلسة بسبب قرص ممتلئ أو صلاحية.
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (IOException)
            {
            }
        }
    }
}

/// <summary>بديل صامت للاختبارات أو البناء اليدوي لنموذج العرض دون نظام ملفات.</summary>
internal sealed class InMemoryUserPreferencesService : IUserPreferencesService
{
    private UserPreferences _current = new();

    public UserPreferences Current => _current;
    public string FilePath => string.Empty;

    public void Update(Func<UserPreferences, UserPreferences> mutate) => _current = mutate(_current);
    public void Save(UserPreferences preferences) => _current = preferences;
    public void Reset() => _current = new();
}
