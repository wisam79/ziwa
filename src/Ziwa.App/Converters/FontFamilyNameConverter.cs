using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Ziwa.App.Converters;

/// <summary>
/// Maps a stored font family name to the bundled Avalonia face so inspector previews render the
/// real Arabic typeface instead of whatever the system happens to substitute for a bare name.
/// </summary>
public sealed class FontFamilyNameConverter : IValueConverter
{
    private const string FontAssetRoot = "avares://Ziwa.App/Assets/Fonts#";

    private static readonly Dictionary<string, FontFamily> Bundled = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Cairo"] = new(FontAssetRoot + "Cairo"),
        ["Tajawal"] = new(FontAssetRoot + "Tajawal"),
        ["IBM Plex Sans Arabic"] = new(FontAssetRoot + "IBM Plex Sans Arabic"),
    };

    public static FontFamily Resolve(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return FontFamily.Default;
        }

        return Bundled.TryGetValue(name.Trim(), out FontFamily? bundled) ? bundled : new FontFamily(name.Trim());
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Resolve(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
