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
    public bool IsEditingName { get; init; }
    public bool CanMoveUp { get; init; }
    public bool CanMoveDown { get; init; }

    internal static string? FindContentSnippet(string text, string query)
    {
        int sourceHit = ArabicSearch.SourceIndexOf(text, query);
        if (sourceHit < 0)
        {
            return null;
        }

        int start = Math.Max(0, sourceHit - 8);
        int end = sourceHit + Math.Min(40, text.Length - sourceHit);
        if (char.IsLowSurrogate(text[start]) && start > 0) { start--; }
        if (end < text.Length && char.IsLowSurrogate(text[end])) { end++; }
        return (start > 0 ? "…" : "") + text[start..end].ReplaceLineEndings(" ") + (end < text.Length ? "…" : "");
    }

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
