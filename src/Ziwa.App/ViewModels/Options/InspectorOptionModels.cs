using System.Globalization;
using System.Text;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed record MaskOption(MaskShapeKind Kind, string TitleAr);

public sealed record FilterPresetOption(PhotoFilterPreset Preset, string TitleAr);

public sealed record TextCurveOption(TextCurveKind Kind, string TitleAr);

public sealed record TextDirectionOption(TextDirectionMode Mode, string TitleAr);

public sealed record FontWeightOption(int Weight, string LabelAr)
{
    /// <summary>Preview weight for the inspector picker, so each option reads in its own stroke.</summary>
    public Avalonia.Media.FontWeight PreviewFontWeight => (Avalonia.Media.FontWeight)Weight;
}

public sealed record SceneLayerItemViewModel(
    NodeId Id,
    string Name,
    string KindBadgeAr,
    string DimensionsText,
    bool IsVisible,
    bool IsLocked,
    bool IsSelected)
{
    public string? MatchSnippet { get; init; }

    internal static string SearchKey(string text)
    {
        StringBuilder? folded = null;
        for (int i = 0; i < text.Length; i++)
        {
            if (IsSearchDecoration(text[i]))
            {
                folded ??= new StringBuilder(text.Length).Append(text, 0, i);
            }
            else
            {
                folded?.Append(text[i]);
            }
        }

        return folded?.ToString() ?? text;
    }

    internal static string? FindContentSnippet(string text, string query)
    {
        string key = SearchKey(text);
        int hit = key.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (hit < 0)
        {
            return null;
        }

        // The search key omits marks; translate the hit back before taking an excerpt of the original.
        int sourceHit = hit;
        if (!ReferenceEquals(key, text))
        {
            sourceHit = 0;
            for (int remaining = hit; remaining > 0 || IsSearchDecoration(text[sourceHit]); sourceHit++)
            {
                if (!IsSearchDecoration(text[sourceHit]))
                {
                    remaining--;
                }
            }
        }

        int start = Math.Max(0, sourceHit - 8);
        int end = sourceHit + Math.Min(40, text.Length - sourceHit);
        if (char.IsLowSurrogate(text[start]) && start > 0) { start--; }
        if (end < text.Length && char.IsLowSurrogate(text[end])) { end++; }
        return (start > 0 ? "…" : "") + text[start..end].ReplaceLineEndings(" ") + (end < text.Length ? "…" : "");
    }

    private static bool IsSearchDecoration(char c) => c == '\u0640' ||
        (c is (>= '\u0600' and <= '\u06FF') or (>= '\u0890' and <= '\u08FF') &&
         char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark);

    public string VisibilityLabel => IsVisible ? "إخفاء" : "إظهار";
    public string LockLabel => IsLocked ? "فتح" : "قفل";
    public bool CanSelectOnCanvas => IsVisible && !IsLocked;
    public string SelectAccessibleName => $"تحديد الطبقة {Name}";
    public string VisibilityAccessibleName => $"{VisibilityLabel} الطبقة {Name}";
    public string LockAccessibleName => $"{LockLabel} الطبقة {Name}";
    public string LayerTip => IsLocked
        ? "طبقة مقفلة"
        : (IsVisible ? "انقر للتحديد" : "طبقة مخفية");
}
