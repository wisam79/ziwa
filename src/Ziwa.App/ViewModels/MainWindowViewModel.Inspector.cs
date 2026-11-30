using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed record MaskOption(MaskShapeKind Kind, string TitleAr);

public sealed record FilterPresetOption(PhotoFilterPreset Preset, string TitleAr);

public sealed record TextCurveOption(TextCurveKind Kind, string TitleAr);

public sealed record TextDirectionOption(TextDirectionMode Mode, string TitleAr);

public sealed record FontWeightOption(int Weight, string LabelAr);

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
        ? "طبقة مقفلة — افتح القفل لتحديدها وتحريرها"
        : (IsVisible ? "انقر لتحديد هذا العنصر على اللوحة" : "طبقة مخفية — أظهرها أولاً");
}

public sealed partial class MainWindowViewModel
{
    private const int PropertiesTabIndex = 0;
    private const int PageTabIndex = 2;

    [ObservableProperty]
    private int _inspectorTabIndex = PropertiesTabIndex;

    public event Action? InspectorPreflightReviewRequested;

    partial void OnInspectorTabIndexChanged(int value)
    {
        if (value != PropertiesTabIndex)
        {
            _autoOpenedInspector = false;
        }
    }

    [RelayCommand]
    private void ShowInspectorPage() => InspectorTabIndex = PageTabIndex;

    [RelayCommand]
    private void ShowInspectorWarnings()
    {
        ShowInspectorPage();
        InspectorPreflightReviewRequested?.Invoke();
    }

    public ObservableCollection<SceneLayerItemViewModel> LayerItems { get; } = [];

    [ObservableProperty]
    private string _layerSearchQuery = string.Empty;
    private (long Generation, PageId Page) _layerSearchScope;

    partial void OnLayerSearchQueryChanged(string value)
    {
        if (!_isSyncingInspectorFields)
        {
            RefreshLayerRows();
        }
    }

    [RelayCommand]
    private void ClearLayerSearch() => LayerSearchQuery = string.Empty;

    private NodeId? _syncedTransformNodeId;
    private RectMm _syncedTransformBounds;
    private double _syncedTransformRotation;

    public IReadOnlyList<MaskOption> AvailableMaskOptions { get; } =
    [
        new(MaskShapeKind.None, "بلا قناع"),
        new(MaskShapeKind.Circle, "دائرة"),
        new(MaskShapeKind.Arch, "قوس"),
        new(MaskShapeKind.Hexagon, "سداسي"),
        new(MaskShapeKind.Diamond, "معين"),
        new(MaskShapeKind.Heart, "قلب"),
        new(MaskShapeKind.Star, "نجمة"),
        new(MaskShapeKind.Seal, "ختم"),
    ];

    public IReadOnlyList<FilterPresetOption> AvailableFilterPresetOptions { get; } =
    [
        new(PhotoFilterPreset.None, "أصلي (بلا مرشح)"),
        new(PhotoFilterPreset.WarmStudio, "استوديو دافئ"),
        new(PhotoFilterPreset.CoolCrisp, "بارد نقي"),
        new(PhotoFilterPreset.ClassicBw, "أبيض وأسود كلاسيكي"),
        new(PhotoFilterPreset.HighKeyId, "إضاءة هوية ناصعة"),
        new(PhotoFilterPreset.SepiaVintage, "سيبيا عتيق"),
    ];

    [ObservableProperty]
    private double _selectedNodeXMm;

    [ObservableProperty]
    private double _selectedNodeYMm;

    [ObservableProperty]
    private double _selectedNodeWidthMm = 40.0;

    [ObservableProperty]
    private double _selectedNodeHeightMm = 40.0;

    [ObservableProperty]
    private double _selectedNodeRotationDeg;

    [ObservableProperty]
    private double _selectedNodeOpacityPercent = 100.0;

    [ObservableProperty]
    private Color _selectedShapeStrokeColor = Color.FromRgb(15, 23, 42);

    [ObservableProperty]
    private double _selectedShapeStrokeWidthMm = 1.0;

    [ObservableProperty]
    private double _selectedImageCornerRadiusMm;

    [ObservableProperty]
    private double _selectedImageBorderWidthMm;

    [ObservableProperty]
    private Color _selectedImageBorderColor = Color.FromRgb(15, 23, 42);

    [ObservableProperty]
    private bool _selectedImageHasShadow;

    [ObservableProperty]
    private MaskOption? _selectedMaskOption;

    [ObservableProperty]
    private FilterPresetOption? _selectedFilterPresetOption;

    [ObservableProperty]
    private bool _selectedTextBold;

    [ObservableProperty]
    private FontWeightOption? _selectedTextFontWeightOption;

    [ObservableProperty]
    private bool _selectedTextItalic;

    [ObservableProperty]
    private bool _selectedTextUnderline;

    [ObservableProperty]
    private bool _selectedTextStrikethrough;

    [ObservableProperty]
    private double _selectedTextParagraphSpacingPt;

    public IReadOnlyList<FontWeightOption> AvailableFontWeights { get; } =
    [
        new(300, "رفيع (300)"),
        new(400, "عادي (400)"),
        new(500, "متوسط (500)"),
        new(600, "شبه عريض (600)"),
        new(700, "عريض (700)"),
        new(800, "عريض جداً (800)"),
        new(900, "ثقيل (900)"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InlineTextFlowDirection))]
    private TextDirectionOption? _selectedTextDirectionOption;

    [ObservableProperty]
    private double _selectedTextLineHeight = 1.35;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InlineTextFlowDirection))]
    private bool _selectedTextWrapToFrame;

    public IReadOnlyList<TextDirectionOption> AvailableTextDirections { get; } =
    [
        new(TextDirectionMode.AutoRtl, "تلقائي"),
        new(TextDirectionMode.Rtl, "من اليمين إلى اليسار"),
        new(TextDirectionMode.Ltr, "من اليسار إلى اليمين"),
    ];

    [ObservableProperty]
    private TextCurveOption? _selectedTextCurveOption;

    [ObservableProperty]
    private double _selectedTextCurveBend = 0.65;

    [ObservableProperty]
    private double _selectedTextLetterSpacingEm;

    [ObservableProperty]
    private bool _selectedTextHasOutline;

    [ObservableProperty]
    private Color _selectedTextOutlineColor = Colors.White;

    private const double DefaultOutlineWidthMm = 0.35;
    private static readonly ColorRgba DefaultPillColor = new(17, 107, 54);

    [ObservableProperty]
    private double _selectedTextOutlineWidthMm = DefaultOutlineWidthMm;

    [ObservableProperty]
    private bool _selectedTextHasPill;

    [ObservableProperty]
    private Color _selectedTextPillColor = ToAvaloniaColor(DefaultPillColor);

    [ObservableProperty]
    private bool _selectedTextHasShadow;

    public IReadOnlyList<TextCurveOption> AvailableTextCurveOptions { get; } =
    [
        new(TextCurveKind.None, "مستقيم (عادي)"),
        new(TextCurveKind.ArcUp, "قوس علوي ◠"),
        new(TextCurveKind.ArcDown, "قوس سفلي ◡"),
        new(TextCurveKind.FullCircle, "دائري كامل ◯"),
    ];

    public bool IsSingleNodeSelected => SelectedNodes.Count == 1;

    public string SelectedPhotoResolutionAndDpiText
    {
        get
        {
            if (SelectedNodes.Count == 1)
            {
                if (SelectedNodes[0] is ImageNode img)
                {
                    return FormatPhotoResolutionText(img.CurrentAssetId, img.BoundsMm.Width, img.BoundsMm.Height, img.Crop);
                }

                if (SelectedNodes[0] is ShapeNode { Fill: ImageShapeFill fill } shape)
                {
                    return FormatPhotoResolutionText(fill.CurrentAssetId, shape.BoundsMm.Width, shape.BoundsMm.Height, fill.Crop);
                }
            }

            if (IsCollageSlotWithImageSelected &&
                SelectedCollageSlot is { AssignedAssetId: { IsEmpty: false } slotAsset } slot)
            {
                bool swapsAxes = slot.QuarterTurns is 1 or 3;
                double wMm = swapsAxes ? slot.BoundsMm.Height : slot.BoundsMm.Width;
                double hMm = swapsAxes ? slot.BoundsMm.Width : slot.BoundsMm.Height;
                return FormatPhotoResolutionText(slotAsset, wMm, hMm, slot.EffectiveCrop);
            }

            return string.Empty;
        }
    }

    public bool IsSelectedPhotoLowDpi
    {
        get
        {
            double? eff = ComputeSelectedPhotoEffectiveDpi();
            return eff is < Ziwa.Application.PrePress.PreflightChecker.MinimumRecommendedPrintDpi;
        }
    }

    private string FormatPhotoResolutionText(AssetId assetId, double widthMm, double heightMm, CropSpec crop)
    {
        if (_assetRegistrar?.TryGetAssetDimensions(assetId) is not { WidthPx: > 0, HeightPx: > 0 } dims)
        {
            return "أبعاد الصورة: قيد التحديث";
        }

        double effDpi = ComputeEffectiveDpi(dims, widthMm, heightMm, crop);
        string status = effDpi < Ziwa.Application.PrePress.PreflightChecker.MinimumRecommendedPrintDpi
            ? "منخفضة للطباعة"
            : "مناسبة للطباعة";
        return $"{dims.WidthPx}×{dims.HeightPx} px · {effDpi:0} DPI ({status})";
    }

    private double? ComputeSelectedPhotoEffectiveDpi()
    {
        AssetId assetId = AssetId.Empty;
        double widthMm = 0;
        double heightMm = 0;
        CropSpec crop = CropSpec.Identity;

        if (SelectedNodes.Count == 1)
        {
            if (SelectedNodes[0] is ImageNode img)
            {
                assetId = img.CurrentAssetId;
                widthMm = img.BoundsMm.Width;
                heightMm = img.BoundsMm.Height;
                crop = img.Crop;
            }
            else if (SelectedNodes[0] is ShapeNode { Fill: ImageShapeFill fill } shape)
            {
                assetId = fill.CurrentAssetId;
                widthMm = shape.BoundsMm.Width;
                heightMm = shape.BoundsMm.Height;
                crop = fill.Crop;
            }
        }
        else if (IsCollageSlotWithImageSelected && SelectedCollageSlot is { AssignedAssetId: { IsEmpty: false } slotAsset } slot)
        {
            bool swapsAxes = slot.QuarterTurns is 1 or 3;
            assetId = slotAsset;
            widthMm = swapsAxes ? slot.BoundsMm.Height : slot.BoundsMm.Width;
            heightMm = swapsAxes ? slot.BoundsMm.Width : slot.BoundsMm.Height;
            crop = slot.EffectiveCrop;
        }

        if (assetId.IsEmpty || widthMm <= 0 || heightMm <= 0 ||
            _assetRegistrar?.TryGetAssetDimensions(assetId) is not { WidthPx: > 0, HeightPx: > 0 } dims)
        {
            return null;
        }

        return ComputeEffectiveDpi(dims, widthMm, heightMm, crop);
    }

    private static double ComputeEffectiveDpi(Ziwa.Domain.PrePress.AssetPixelDimensions dims, double widthMm, double heightMm, CropSpec crop)
    {
        double zoom = Math.Max(1.0, double.IsFinite(crop.Zoom) ? crop.Zoom : 1.0);
        double dpiX = (dims.WidthPx / zoom) / (widthMm / Ziwa.Domain.Math.DomainMath.MmPerInch);
        double dpiY = (dims.HeightPx / zoom) / (heightMm / Ziwa.Domain.Math.DomainMath.MmPerInch);
        return Math.Min(dpiX, dpiY);
    }

    public bool IsTextAlignRight => SelectedNodes.Count == 1 && SelectedNodes[0] is TextNode { Alignment: TextAlignmentKind.Right };
    public bool IsTextAlignCenter => SelectedNodes.Count == 1 && SelectedNodes[0] is TextNode { Alignment: TextAlignmentKind.Center };
    public bool IsTextAlignLeft => SelectedNodes.Count == 1 && SelectedNodes[0] is TextNode { Alignment: TextAlignmentKind.Left };
    public bool HasSelectedTextCurve => SelectedTextCurveOption?.Kind is not (null or TextCurveKind.None);
    public bool HasSelectedTextArc => SelectedTextCurveOption?.Kind is TextCurveKind.ArcUp or TextCurveKind.ArcDown;
    public bool SelectedTextHasOverflow => SelectedNodes is [TextNode txt] && SceneRenderer.HasTextOverflow(txt);
    public bool SelectedTextIsParagraphFrame => SelectedNodes is [TextNode { WrapToFrame: true }];
    public string SelectedTextFramingModeBadgeText => SelectedTextIsParagraphFrame ? "نص فقرة (إطار)" : "نص نقطي (حر)";
    public string ToggleTextFramingModeMenuText => SelectedTextIsParagraphFrame ? "تحويل إلى نص نقطي" : "تحويل إلى نص فقرة";

    public string SelectedTextExcerpt
    {
        get
        {
            if (SelectedNodes is not [TextNode text]) { return string.Empty; }
            // Bound the preview without cutting a grapheme (Arabic marks, emoji, etc.).
            int end = 0;
            while (end < text.Text.Length && end < 96)
            {
                end += StringInfo.GetNextTextElementLength(text.Text.AsSpan(end));
            }

            return text.Text[..end].ReplaceLineEndings(" ") + (end < text.Text.Length ? "…" : "");
        }
    }

    public bool HasNoFreeformLayers => ActivePage.Nodes.IsEmpty;
    public bool HasNoLayerMatches => !HasNoFreeformLayers && LayerItems.Count == 0;
    public string LayerCountBadgeText => FormattableString.Invariant($"{LayerItems.Count} / {ActivePage.Nodes.Length}");

    public IBrush StudioPrimaryBrush => new SolidColorBrush(ToAvaloniaColor(CurrentStickerPalette.Primary));
    public IBrush StudioSecondaryBrush => new SolidColorBrush(ToAvaloniaColor(CurrentStickerPalette.Secondary));
    public IBrush StudioAccentBrush => new SolidColorBrush(ToAvaloniaColor(CurrentStickerPalette.Accent));
    public IBrush StudioSurfaceBrush => new SolidColorBrush(ToAvaloniaColor(CurrentStickerPalette.SurfaceBackground));

    public string SelectedStickerTemplateTitle => SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode st
        ? Domain.Stickers.ParametricStickerCatalog.ResolveTemplate(st.TemplateId).TitleAr
        : string.Empty;

    public IBrush SelectedStickerPrimaryBrush => SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode st
        ? new SolidColorBrush(ToAvaloniaColor(st.Palette.Primary))
        : Brushes.Transparent;

    public IBrush SelectedStickerSecondaryBrush => SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode st
        ? new SolidColorBrush(ToAvaloniaColor(st.Palette.Secondary))
        : Brushes.Transparent;

    public IBrush SelectedStickerAccentBrush => SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode st
        ? new SolidColorBrush(ToAvaloniaColor(st.Palette.Accent))
        : Brushes.Transparent;

    public IBrush SelectedStickerSurfaceBrush => SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode st
        ? new SolidColorBrush(ToAvaloniaColor(st.Palette.SurfaceBackground))
        : Brushes.Transparent;

    private void SyncExtendedInspectorFields()
    {
        _isSyncingInspectorFields = true;
        try
        {
            if (SelectedNodes.Count == 1)
            {
                SceneNode single = SelectedNodes[0];
                if (_syncedTransformNodeId != single.Id ||
                    !Equals(_syncedTransformBounds, single.BoundsMm) ||
                    Math.Abs(_syncedTransformRotation - single.RotationDeg) > 0.0001)
                {
                    _syncedTransformNodeId = single.Id;
                    _syncedTransformBounds = single.BoundsMm;
                    _syncedTransformRotation = single.RotationDeg;
                    SelectedNodeXMm = Math.Round(single.BoundsMm.X, 1);
                    SelectedNodeYMm = Math.Round(single.BoundsMm.Y, 1);
                    SelectedNodeWidthMm = Math.Round(single.BoundsMm.Width, 1);
                    SelectedNodeHeightMm = Math.Round(single.BoundsMm.Height, 1);
                    SelectedNodeRotationDeg = Math.Round(((single.RotationDeg % 360.0) + 360.0) % 360.0, 1);
                }

                SelectedNodeOpacityPercent = Math.Round(single.Opacity * 100.0);

                if (single is ImageNode imgNode)
                {
                    SelectedImageCornerRadiusMm = Math.Round(imgNode.CornerRadiusMm, 1);
                    if (imgNode.Border is { } ib)
                    {
                        SelectedImageBorderWidthMm = Math.Round(ib.WidthMm, 1);
                        SelectedImageBorderColor = ToAvaloniaColor(ib.Color);
                    }
                    else
                    {
                        SelectedImageBorderWidthMm = 0.0;
                    }

                    SelectedImageHasShadow = imgNode.Shadow is { Color.A: > 0 };
                }
                else if (single is ShapeNode shape)
                {
                    if (shape.Stroke is { } stroke)
                    {
                        SelectedShapeStrokeColor = ToAvaloniaColor(stroke.Color);
                        SelectedShapeStrokeWidthMm = Math.Round(stroke.WidthMm, 1);
                    }
                    else
                    {
                        SelectedShapeStrokeWidthMm = 0.0;
                    }
                }
                else if (single is TextNode txt)
                {
                    SelectedTextBold = txt.FontWeight >= 600;
                    SelectedTextFontWeightOption = AvailableFontWeights.MinBy(w => Math.Abs(w.Weight - txt.FontWeight));
                    SelectedTextItalic = txt.IsItalic;
                    SelectedTextUnderline = txt.IsUnderline;
                    SelectedTextStrikethrough = txt.IsStrikethrough;
                    SelectedTextParagraphSpacingPt = txt.ParagraphSpacingPt;
                    SelectedTextDirectionOption = AvailableTextDirections.FirstOrDefault(o => o.Mode == txt.Direction);
                    SelectedTextLineHeight = txt.LineHeight;
                    SelectedTextWrapToFrame = txt.WrapToFrame;
                    TextCurveKind ck = txt.Curve?.Kind ?? TextCurveKind.None;
                    SelectedTextCurveOption = AvailableTextCurveOptions.FirstOrDefault(o => o.Kind == ck)
                        ?? AvailableTextCurveOptions[0];
                    SelectedTextCurveBend = txt.Curve?.BendFactor ?? 0.65;
                    SelectedTextLetterSpacingEm = txt.LetterSpacingEm;

                    TextEffectSpec fx = txt.EffectiveEffects;
                    SelectedTextHasOutline = fx.Outline is not null;
                    SelectedTextOutlineColor = ToAvaloniaColor(fx.Outline?.Color ?? ColorRgba.White);
                    SelectedTextOutlineWidthMm = fx.Outline?.WidthMm ?? DefaultOutlineWidthMm;
                    SelectedTextHasPill = fx.PillBackgroundColor is not null;
                    SelectedTextPillColor = ToAvaloniaColor(fx.PillBackgroundColor ?? DefaultPillColor);
                    SelectedTextHasShadow = fx.Shadow is not null;
                }
            }
            else
            {
                _syncedTransformNodeId = null;
            }

            SelectedMaskOption = AvailableMaskOptions.FirstOrDefault(m => m.Kind == SelectedImageMask)
                ?? AvailableMaskOptions[0];
            SelectedFilterPresetOption = AvailableFilterPresetOptions.FirstOrDefault(p => p.Preset == SelectedFilterPreset)
                ?? AvailableFilterPresetOptions[0];

            var scope = (_session.Generation, ActivePage.Id);
            if (_layerSearchScope != scope)
            {
                _layerSearchScope = scope;
                ClearLayerSearch();
            }

            RefreshLayerRows();
        }
        finally
        {
            _isSyncingInspectorFields = false;
        }

        OnPropertyChanged(nameof(IsSingleNodeSelected));
        OnPropertyChanged(nameof(SelectedPhotoResolutionAndDpiText));
        OnPropertyChanged(nameof(IsSelectedPhotoLowDpi));
        OnPropertyChanged(nameof(IsTextAlignRight));
        OnPropertyChanged(nameof(IsTextAlignCenter));
        OnPropertyChanged(nameof(IsTextAlignLeft));
        OnPropertyChanged(nameof(SelectedTextExcerpt));
        OnPropertyChanged(nameof(SelectedTextHasOverflow));
        OnPropertyChanged(nameof(SelectedTextIsParagraphFrame));
        OnPropertyChanged(nameof(SelectedTextFramingModeBadgeText));
        OnPropertyChanged(nameof(ToggleTextFramingModeMenuText));
        OnPropertyChanged(nameof(SelectedStickerTemplateTitle));
        OnPropertyChanged(nameof(SelectedStickerPrimaryBrush));
        OnPropertyChanged(nameof(SelectedStickerSecondaryBrush));
        OnPropertyChanged(nameof(SelectedStickerAccentBrush));
        OnPropertyChanged(nameof(SelectedStickerSurfaceBrush));
    }

    private void RefreshLayerRows()
    {
        string query = SceneLayerItemViewModel.SearchKey(LayerSearchQuery ?? string.Empty).Trim();
        HashSet<NodeId> selected = _session.SelectedNodeIds.ToHashSet();
        LayerItems.Clear();
        for (int i = ActivePage.Nodes.Length - 1; i >= 0; i--)
        {
            SceneNode node = ActivePage.Nodes[i];
            string kind = ResolveNodeKindBadge(node);
            string? snippet = null;
            if (query.Length != 0)
            {
                snippet = node is TextNode text ? SceneLayerItemViewModel.FindContentSnippet(text.Text, query) : null;
                if (snippet is null && !SceneLayerItemViewModel.SearchKey(node.Name).Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !kind.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            LayerItems.Add(new SceneLayerItemViewModel(node.Id, node.Name, kind,
                $"{node.BoundsMm.Width:0.#}×{node.BoundsMm.Height:0.#} mm", node.IsVisible, node.IsLocked, selected.Contains(node.Id))
            {
                MatchSnippet = snippet,
            });
        }

        OnPropertyChanged(nameof(HasNoFreeformLayers));
        OnPropertyChanged(nameof(HasNoLayerMatches));
        OnPropertyChanged(nameof(LayerCountBadgeText));
    }

    private static string ResolveNodeKindBadge(SceneNode node) => node switch
    {
        ImageNode => "صورة",
        TextNode => "نص",
        ShapeNode => "شكل",
        SvgNode => "شعار",
        StickerNode => "ملصق",
        GroupNode => "مجموعة",
        _ => "عنصر",
    };

    partial void OnSelectedMaskOptionChanged(MaskOption? value)
    {
        if (!_isSyncingInspectorFields && value is not null)
        {
            SelectedImageMask = value.Kind;
        }
    }

    partial void OnSelectedFilterPresetOptionChanged(FilterPresetOption? value)
    {
        if (_isSyncingInspectorFields || value is null)
        {
            return;
        }

        SelectedFilterPreset = value.Preset;
        if (IsPhotoToolsVisible)
        {
            ApplyImageFilters();
        }
    }

    partial void OnSelectedNodeOpacityPercentChanged(double value)
    {
        if (_isSyncingInspectorFields || SelectedNodes.Count != 1)
        {
            return;
        }

        SceneNode target = SelectedNodes[0];
        double op = Math.Clamp(value / 100.0, 0.05, 1.0);
        _session.ApplyCommand(
            "تغيير شفافية العنصر",
            doc => FreeformSceneOperations.SetNodeTransform(doc, target.Id, opacity: op),
            coalesceKey: "node.opacity");
    }

    partial void OnSelectedShapeStrokeColorChanged(Color value)
    {
        if (_isSyncingInspectorFields || SelectedNodes.Count != 1 || SelectedNodes[0] is not ShapeNode shape)
        {
            return;
        }

        ColorRgba rgba = ToColorRgba(value);
        double width = Math.Max(0.4, SelectedShapeStrokeWidthMm);
        _session.ApplyCommand(
            "تغيير لون حدود الشكل",
            doc => FreeformSceneOperations.UpdateShapeNodeStyle(doc, shape.Id, strokeColor: rgba, strokeWidthMm: width),
            coalesceKey: "shape.stroke.color");
    }

    partial void OnSelectedImageCornerRadiusMmChanged(double value) =>
        ApplyLiveImageFrameStyle("image.frame.corner", "تعديل استدارة زوايا الصورة");

    partial void OnSelectedImageBorderWidthMmChanged(double value) =>
        ApplyLiveImageFrameStyle("image.frame.border", "تعديل سُمك إطار الصورة");

    partial void OnSelectedImageBorderColorChanged(Color value)
    {
        if (!_isSyncingInspectorFields && SelectedImageBorderWidthMm > 0.05)
        {
            ApplyLiveImageFrameStyle("image.frame.borderColor", "تغيير لون إطار الصورة");
        }
    }

    partial void OnSelectedImageHasShadowChanged(bool value) =>
        ApplyLiveImageFrameStyle(null, value ? "إضافة ظل للصورة" : "إزالة ظل الصورة");

    private void ApplyLiveImageFrameStyle(string? coalesceKey, string descriptionAr)
    {
        if (_isSyncingInspectorFields || !IsProjectEditable || SelectedNodes is not [ImageNode { IsLocked: false } img])
        {
            return;
        }

        double corner = double.IsFinite(SelectedImageCornerRadiusMm) ? Math.Clamp(SelectedImageCornerRadiusMm, 0.0, 50.0) : 0.0;
        double borderW = double.IsFinite(SelectedImageBorderWidthMm) ? Math.Clamp(SelectedImageBorderWidthMm, 0.0, 20.0) : 0.0;
        StrokeSpec? border = borderW > 0.05 ? new StrokeSpec(ToColorRgba(SelectedImageBorderColor), borderW) : null;
        ShadowSpec? shadow = SelectedImageHasShadow ? (img.Shadow ?? new ShadowSpec(new ColorRgba(15, 23, 42, 72), 0.8, 1.4, 2.6)) : null;

        _session.ApplyCommand(
            descriptionAr,
            doc => FreeformSceneOperations.UpdateImageFrameStyle(
                doc,
                img.Id,
                cornerRadiusMm: corner,
                border: border,
                updateBorder: true,
                shadow: shadow,
                updateShadow: true),
            coalesceKey: coalesceKey);
    }

    private void EditSelectedText(string description, string property, Func<ZiwaDocument, NodeId, ZiwaDocument> edit)
    {
        if (!_isSyncingInspectorFields && IsProjectEditable && SelectedNodes is [TextNode { IsLocked: false, IsVisible: true } text])
        {
            _session.ApplyCommand(description, doc => edit(doc, text.Id), $"text.{text.Id.Value:N}.{property}");
        }
    }

    partial void OnSelectedTextFontSizePtChanged(double value) =>
        EditSelectedText("تغيير حجم الخط", nameof(SelectedTextFontSizePt),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, fontSizePt: value));

    partial void OnSelectedTextFontFamilyChanged(string value) =>
        EditSelectedText("تغيير نوع الخط", nameof(SelectedTextFontFamily),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, fontFamily: value));

    [RelayCommand]
    private void ApplyNumericTransform()
    {
        if (SelectedNodes.Count != 1)
        {
            return;
        }

        SceneNode single = SelectedNodes[0];
        var nextRect = new RectMm(
            SelectedNodeXMm,
            SelectedNodeYMm,
            Math.Max(2.0, SelectedNodeWidthMm),
            Math.Max(2.0, SelectedNodeHeightMm));
        double opacity = Math.Clamp(SelectedNodeOpacityPercent / 100.0, 0.05, 1.0);
        _session.ApplyCommand(
            "ضبط الأبعاد والموقع",
            doc => FreeformSceneOperations.SetNodeTransform(doc, single.Id, nextRect, SelectedNodeRotationDeg, opacity));
        StatusMessage = "تم تحديث موقع وأبعاد العنصر بالمليمتر";
    }

    [RelayCommand]
    private void AlignSelectionLeft() => AlignSelectedNodes(PageAlignmentKind.Left, "محاذاة لليسار");

    [RelayCommand]
    private void AlignSelectionCenterH() => AlignSelectedNodes(PageAlignmentKind.CenterH, "توسيط أفقي");

    [RelayCommand]
    private void AlignSelectionRight() => AlignSelectedNodes(PageAlignmentKind.Right, "محاذاة لليمين");

    [RelayCommand]
    private void AlignSelectionTop() => AlignSelectedNodes(PageAlignmentKind.Top, "محاذاة للأعلى");

    [RelayCommand]
    private void AlignSelectionCenterV() => AlignSelectedNodes(PageAlignmentKind.CenterV, "توسيط رأسي");

    [RelayCommand]
    private void AlignSelectionBottom() => AlignSelectedNodes(PageAlignmentKind.Bottom, "محاذاة للأسفل");

    private void AlignSelectedNodes(PageAlignmentKind kind, string descriptionAr)
    {
        if (!HasSelection)
        {
            return;
        }

        var ids = _session.SelectedNodeIds;
        if (_session.ApplyCommand(descriptionAr, doc => FreeformSceneOperations.AlignSelectionToPage(doc, ids, kind)))
        {
            StatusMessage = $"تم تنفيذ: {descriptionAr}";
        }
    }

    [RelayCommand]
    private void AlignTextRight() => ApplyTextAlignment(TextAlignmentKind.Right);

    [RelayCommand]
    private void AlignTextCenter() => ApplyTextAlignment(TextAlignmentKind.Center);

    [RelayCommand]
    private void AlignTextLeft() => ApplyTextAlignment(TextAlignmentKind.Left);

    private void ApplyTextAlignment(TextAlignmentKind alignment)
    {
        if (!HasSelectedTextCurve)
        {
            EditSelectedText("تغيير محاذاة النص", nameof(TextNode.Alignment),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, alignment: alignment));
        }
    }

    partial void OnSelectedTextDirectionOptionChanged(TextDirectionOption? value)
    {
        if (value is not null)
        {
            EditSelectedText("تغيير اتجاه قراءة النص", nameof(SelectedTextDirectionOption),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, direction: value.Mode));
        }
    }

    partial void OnSelectedTextLineHeightChanged(double value)
    {
        if (!HasSelectedTextCurve)
        {
            EditSelectedText("تغيير تباعد الأسطر", nameof(SelectedTextLineHeight),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, lineHeight: value));
        }
    }

    partial void OnSelectedTextWrapToFrameChanged(bool value)
    {
        if (!HasSelectedTextCurve)
        {
            EditSelectedText("تغيير التفاف النص", nameof(SelectedTextWrapToFrame),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, wrapToFrame: value));
        }
    }

    partial void OnSelectedTextBoldChanged(bool value) =>
        EditSelectedText("تغيير سُمك الخط", nameof(SelectedTextBold),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, fontWeight: value ? 700 : 400));

    partial void OnSelectedTextFontWeightOptionChanged(FontWeightOption? value)
    {
        if (value is not null)
        {
            EditSelectedText("تغيير وزن الخط", nameof(SelectedTextFontWeightOption),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, fontWeight: value.Weight));
        }
    }

    partial void OnSelectedTextItalicChanged(bool value) =>
        EditSelectedText("تغيير إمالة النص", nameof(SelectedTextItalic),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, isItalic: value));

    partial void OnSelectedTextUnderlineChanged(bool value) =>
        EditSelectedText("تغيير تسطير النص", nameof(SelectedTextUnderline),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, isUnderline: value));

    partial void OnSelectedTextStrikethroughChanged(bool value) =>
        EditSelectedText("تغيير شطب النص", nameof(SelectedTextStrikethrough),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, isStrikethrough: value));

    partial void OnSelectedTextParagraphSpacingPtChanged(double value)
    {
        if (!HasSelectedTextCurve && double.IsFinite(value))
        {
            EditSelectedText("تعديل تباعد الفقرات", nameof(SelectedTextParagraphSpacingPt),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, paragraphSpacingPt: value));
        }
    }

    [RelayCommand]
    private void ToggleTextFramingMode()
    {
        if (!IsProjectEditable || SelectedNodes is not [TextNode { IsLocked: false, IsVisible: true } text])
        {
            return;
        }

        bool toParagraph = !text.WrapToFrame;
        TextNode sample = toParagraph && text.Curve is not null ? text with { Curve = null } : text;
        Rendering.MeasuredTextMetrics metrics = SceneRenderer.MeasureTextMetrics(sample);
        if (_session.ApplyCommand(
            toParagraph ? "تحويل إلى نص فقرة" : "تحويل إلى نص نقطي",
            doc => FreeformSceneOperations.ConvertTextFramingMode(
                doc,
                text.Id,
                toParagraph,
                metrics.TightWidthMm,
                metrics.TightHeightMm,
                metrics.VisualLines)))
        {
            StatusMessage = toParagraph ? "تم التحويل إلى نص فقرة داخل إطار" : "تم التحويل إلى نص نقطي حر";
        }
    }

    [RelayCommand]
    private void FitTextFrameToContent()
    {
        if (!IsProjectEditable || SelectedNodes is not [TextNode { IsLocked: false, IsVisible: true } text])
        {
            return;
        }

        Rendering.MeasuredTextMetrics metrics = SceneRenderer.MeasureTextMetrics(text);
        if (_session.ApplyCommand(
            "ملاءمة إطار النص",
            doc => FreeformSceneOperations.FitTextFrameToContent(
                doc,
                text.Id,
                metrics.TightWidthMm,
                metrics.TightHeightMm)))
        {
            StatusMessage = "تم ضبط إطار النص على مقاس المحتوى";
        }
    }

    [RelayCommand]
    private void IncreaseTextFontSize() => StepSelectedTextSize(2.0, "تكبير الخط");

    [RelayCommand]
    private void DecreaseTextFontSize() => StepSelectedTextSize(-2.0, "تصغير الخط");

    private void StepSelectedTextSize(double deltaPt, string labelAr)
    {
        if (!IsProjectEditable || SelectedNodes is not [TextNode { IsLocked: false, IsVisible: true } text])
        {
            return;
        }

        _session.ApplyCommand(
            labelAr,
            doc => FreeformSceneOperations.StepTextFontSize(doc, text.Id, deltaPt),
            $"text.{text.Id.Value:N}.stepSize");
    }

    [RelayCommand]
    private void TransformTextUpperCase() => ApplyTextCase(TextCaseTransformKind.Upper, "تحويل الأحرف اللاتينية لكبيرة");

    [RelayCommand]
    private void TransformTextLowerCase() => ApplyTextCase(TextCaseTransformKind.Lower, "تحويل الأحرف اللاتينية لصغيرة");

    [RelayCommand]
    private void TransformTextTitleCase() => ApplyTextCase(TextCaseTransformKind.Title, "تحويل أوائل الكلمات لأحرف كبيرة");

    private void ApplyTextCase(TextCaseTransformKind kind, string descriptionAr)
    {
        if (!IsProjectEditable || SelectedNodes is not [TextNode { IsLocked: false, IsVisible: true } text])
        {
            return;
        }

        _session.ApplyCommand(descriptionAr, doc => FreeformSceneOperations.TransformTextCase(doc, text.Id, kind));
    }

    partial void OnSelectedTextCurveOptionChanged(TextCurveOption? value)
    {
        OnPropertyChanged(nameof(HasSelectedTextCurve));
        OnPropertyChanged(nameof(HasSelectedTextArc));
        if (value is not null)
        {
            EditSelectedText("تغيير مسار النص", nameof(SelectedTextCurveOption),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, curveKind: value.Kind));
        }
    }

    partial void OnSelectedTextCurveBendChanged(double value)
    {
        if (HasSelectedTextArc)
        {
            EditSelectedText("تعديل شدة انحناء النص", nameof(SelectedTextCurveBend),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, curveBendFactor: value));
        }
    }

    partial void OnSelectedTextLetterSpacingEmChanged(double value) =>
        EditSelectedText("تعديل تباعد أحرف النص", nameof(SelectedTextLetterSpacingEm),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, letterSpacingEm: value));

    private void EditTextEffect(string description, string property, Func<TextEffectSpec, TextEffectSpec> change) =>
        EditSelectedText(description, property, (doc, id) => FreeformSceneOperations.UpdateTextNodeEffects(doc, id, change));

    partial void OnSelectedTextHasOutlineChanged(bool value) =>
        EditTextEffect("تغيير حد النص", nameof(SelectedTextHasOutline), fx => fx with
        {
            Outline = value ? fx.Outline ?? new StrokeSpec(ColorRgba.White, DefaultOutlineWidthMm) : null,
        });

    partial void OnSelectedTextOutlineColorChanged(Color value) =>
        EditTextEffect("تغيير لون حد النص", nameof(SelectedTextOutlineColor), fx => fx.Outline is { } outline
            ? fx with { Outline = outline with { Color = ToColorRgba(value) } } : fx);

    partial void OnSelectedTextOutlineWidthMmChanged(double value)
    {
        if (double.IsFinite(value))
        {
            EditTextEffect("تغيير سُمك حد النص", nameof(SelectedTextOutlineWidthMm), fx => fx.Outline is { } outline
                ? fx with { Outline = outline with { WidthMm = Math.Clamp(value, 0.1, 5.0) } } : fx);
        }
    }

    partial void OnSelectedTextHasPillChanged(bool value)
    {
        if (!HasSelectedTextCurve)
        {
            EditTextEffect("تغيير خلفية النص", nameof(SelectedTextHasPill), fx => fx with
            {
                PillBackgroundColor = value ? fx.PillBackgroundColor ?? DefaultPillColor : null,
            });
        }
    }

    partial void OnSelectedTextPillColorChanged(Color value)
    {
        if (!HasSelectedTextCurve)
        {
            EditTextEffect("تغيير لون خلفية النص", nameof(SelectedTextPillColor), fx => fx.PillBackgroundColor is not null
                ? fx with { PillBackgroundColor = ToColorRgba(value) } : fx);
        }
    }

    partial void OnSelectedTextHasShadowChanged(bool value) =>
        EditTextEffect("تغيير ظل النص", nameof(SelectedTextHasShadow), fx => fx with
        {
            Shadow = value ? fx.Shadow ?? new ShadowSpec(new ColorRgba(15, 23, 42, 70), 0.4, 0.8, 1.4) : null,
        });

    [RelayCommand]
    private void SelectLayer(SceneLayerItemViewModel? layer)
    {
        if (layer is not { CanSelectOnCanvas: true })
        {
            return;
        }

        _session.SetSelection([layer.Id]);
    }

    [RelayCommand]
    private void ToggleLayerVisibility(SceneLayerItemViewModel? layer)
    {
        if (layer is null)
        {
            return;
        }

        _session.ApplyCommand(
            layer.IsVisible ? "إخفاء طبقة" : "إظهار طبقة",
            doc => FreeformSceneOperations.ToggleNodeVisibility(doc, layer.Id));
    }

    [RelayCommand]
    private void ToggleLayerLock(SceneLayerItemViewModel? layer)
    {
        if (layer is null)
        {
            return;
        }

        _session.ApplyCommand(
            layer.IsLocked ? "فتح قفل طبقة" : "قفل طبقة",
            doc => FreeformSceneOperations.ToggleNodeLock(doc, layer.Id));
    }
}
