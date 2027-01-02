using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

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

    [RelayCommand] private void ShowInspectorPage() => InspectorTabIndex = PageTabIndex;

    [RelayCommand]
    private void OpenPageSettingsInInspector()
    {
        OpenInspector();
        InspectorTabIndex = PageTabIndex;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRenamingAnyLayer))]
    private NodeId? _editingLayerId;

    [ObservableProperty]
    private string _editingLayerName = string.Empty;

    public bool IsRenamingAnyLayer => EditingLayerId is not null;

    [RelayCommand]
    private void ShowInspectorWarnings()
    {
        ShowInspectorPage();
        InspectorPreflightReviewRequested?.Invoke();
    }

    public ObservableCollection<SceneLayerItemViewModel> LayerItems { get; } = [];

    [ObservableProperty] private string _layerSearchQuery = string.Empty;
    private (long Generation, PageId Page) _layerSearchScope;

    partial void OnLayerSearchQueryChanged(string value)
    {
        if (!_isSyncingInspectorFields)
        {
            RefreshLayerRows();
        }
    }

    [RelayCommand] private void ClearLayerSearch() => LayerSearchQuery = string.Empty;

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
        new(PhotoFilterPreset.VividPrint, "طباعة حيوية"),
        new(PhotoFilterPreset.SoftPortrait, "بورتريه ناعم"),
        new(PhotoFilterPreset.MatteFilm, "فيلم مطفي"),
        new(PhotoFilterPreset.ClassicBw, "أبيض وأسود كلاسيكي"),
        new(PhotoFilterPreset.HighKeyId, "إضاءة هوية ناصعة"),
        new(PhotoFilterPreset.SepiaVintage, "سيبيا عتيق"),
    ];

    private string? _weightFamily;
    public IReadOnlyList<FontWeightOption> SelectedFamilyWeights { get; private set; } = [];

    public IReadOnlyList<FontWeightOption> AvailableFontWeights { get; } =
    [
        new(100, "دقيق (100)"),
        new(200, "رفيع جداً (200)"),
        new(300, "رفيع (300)"),
        new(400, "عادي (400)"),
        new(500, "متوسط (500)"),
        new(600, "شبه عريض (600)"),
        new(700, "عريض (700)"),
        new(800, "عريض جداً (800)"),
        new(900, "ثقيل (900)"),
        new(950, "ثقيل جداً (950)"),
        new(1000, "أقصى سُمك (1000)"),
    ];

    public IReadOnlyList<TextDirectionOption> AvailableTextDirections { get; } =
    [
        new(TextDirectionMode.AutoRtl, "تلقائي"),
        new(TextDirectionMode.Rtl, "من اليمين إلى اليسار"),
        new(TextDirectionMode.Ltr, "من اليسار إلى اليمين"),
    ];

    public IReadOnlyList<TextCurveOption> AvailableTextCurveOptions { get; } =
    [
        new(TextCurveKind.None, "مستقيم (عادي)"),
        new(TextCurveKind.ArcUp, "قوس علوي ◠"),
        new(TextCurveKind.ArcDown, "قوس سفلي ◡"),
        new(TextCurveKind.FullCircle, "دائري كامل ◯"),
    ];

    private const double DefaultOutlineWidthMm = 0.35;
    private static readonly ColorRgba DefaultPillColor = new(17, 107, 54);

    [ObservableProperty] private double _selectedNodeXMm;
    [ObservableProperty] private double _selectedNodeYMm;
    [ObservableProperty] private double _selectedNodeWidthMm = 40.0;
    [ObservableProperty] private double _selectedNodeHeightMm = 40.0;
    [ObservableProperty] private double _selectedNodeRotationDeg;
    [ObservableProperty] private double _selectedNodeOpacityPercent = 100.0;
    [ObservableProperty] private Color _selectedShapeStrokeColor = Color.FromRgb(15, 23, 42);
    [ObservableProperty] private double _selectedShapeStrokeWidthMm = 1.0;
    [ObservableProperty] private double _selectedShapeCornerRadiusMm;
    [ObservableProperty] private double _selectedImageCornerRadiusMm;

    public bool IsRectangleShapeSelected => SelectedNodes is [ShapeNode { Kind: ShapeKind.Rectangle }];

    public IBrush SlotBgSwatchWhiteBrush { get; } = new SolidColorBrush(Colors.White);
    public IBrush SlotBgSwatchBlueBrush { get; } = new SolidColorBrush(Color.FromRgb(24, 90, 189));
    public IBrush SlotBgSwatchSkyBrush { get; } = new SolidColorBrush(Color.FromRgb(214, 236, 255));
    [ObservableProperty] private double _selectedImageBorderWidthMm;
    [ObservableProperty] private Color _selectedImageBorderColor = Color.FromRgb(15, 23, 42);
    [ObservableProperty] private bool _selectedImageHasShadow;
    [ObservableProperty] private MaskOption? _selectedMaskOption;
    [ObservableProperty] private FilterPresetOption? _selectedFilterPresetOption;
    [ObservableProperty] private bool _selectedTextBold;
    [ObservableProperty] private FontWeightOption? _selectedTextFontWeightOption;
    [ObservableProperty] private bool _selectedTextItalic;
    [ObservableProperty] private bool _selectedTextUnderline;
    [ObservableProperty] private bool _selectedTextStrikethrough;
    [ObservableProperty] private double _selectedTextParagraphSpacingPt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InlineTextFlowDirection))]
    private TextDirectionOption? _selectedTextDirectionOption;

    [ObservableProperty] private double _selectedTextLineHeight = 1.35;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InlineTextFlowDirection))]
    private bool _selectedTextWrapToFrame;

    [ObservableProperty] private TextCurveOption? _selectedTextCurveOption;
    [ObservableProperty] private double _selectedTextCurveBend = 0.65;
    [ObservableProperty] private double _selectedTextLetterSpacingEm;
    [ObservableProperty] private bool _selectedTextHasOutline;
    [ObservableProperty] private Color _selectedTextOutlineColor = Colors.White;
    [ObservableProperty] private double _selectedTextOutlineWidthMm = DefaultOutlineWidthMm;
    [ObservableProperty] private bool _selectedTextHasPill;
    [ObservableProperty] private Color _selectedTextPillColor = ToAvaloniaColor(DefaultPillColor);
    [ObservableProperty] private bool _selectedTextHasShadow;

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
                if (_assetRegistrar?.TryGetAssetDimensions(slotAsset) is not { WidthPx: > 0, HeightPx: > 0 } slotDims)
                {
                    return "—";
                }

                double effDpi = Ziwa.Domain.Collage.CollageSlotMath.ComputeEffectiveDpi(slotDims, slot);
                return $"{slotDims.WidthPx}×{slotDims.HeightPx} px · {effDpi:0} DPI";
            }

            return string.Empty;
        }
    }

    public bool IsSelectedPhotoLowDpi =>
        ComputeSelectedPhotoEffectiveDpi() is double effDpi &&
        effDpi < Application.PrePress.PreflightChecker.ResolveRequiredDpi(Document.PrintSettings.ExportDpi);

    private string FormatPhotoResolutionText(AssetId assetId, double widthMm, double heightMm, CropSpec crop, double zoomMultiplier = 1.0)
    {
        if (_assetRegistrar?.TryGetAssetDimensions(assetId) is not { WidthPx: > 0, HeightPx: > 0 } dims)
        {
            return "—";
        }

        double effDpi = ComputeEffectiveDpi(dims, widthMm, heightMm, crop, zoomMultiplier);
        return $"{dims.WidthPx}×{dims.HeightPx} px · {effDpi:0} DPI";
    }

    private double? ComputeSelectedPhotoEffectiveDpi()
    {
        AssetId assetId = AssetId.Empty;
        double widthMm = 0;
        double heightMm = 0;
        CropSpec crop = CropSpec.Identity;
        double zoomMultiplier = 1.0;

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
            if (_assetRegistrar?.TryGetAssetDimensions(slotAsset) is not { WidthPx: > 0, HeightPx: > 0 } slotDims)
            {
                return null;
            }

            return Ziwa.Domain.Collage.CollageSlotMath.ComputeEffectiveDpi(slotDims, slot);
        }

        if (assetId.IsEmpty || widthMm <= 0 || heightMm <= 0 ||
            _assetRegistrar?.TryGetAssetDimensions(assetId) is not { WidthPx: > 0, HeightPx: > 0 } dims)
        {
            return null;
        }

        return ComputeEffectiveDpi(dims, widthMm, heightMm, crop, zoomMultiplier);
    }

    private static double ComputeSlotRotationZoomFactor(double rotationDeg)
    {
        if (!double.IsFinite(rotationDeg) || Math.Abs(rotationDeg) < 0.0001)
        {
            return 1.0;
        }

        double rad = rotationDeg * Math.PI / 180.0;
        return Math.Abs(Math.Cos(rad)) + Math.Abs(Math.Sin(rad));
    }

    private static double ComputeEffectiveDpi(AssetPixelDimensions dims, double widthMm, double heightMm, CropSpec crop, double zoomMultiplier = 1.0)
    {
        double cropZoom = Math.Max(1.0, double.IsFinite(crop.Zoom) ? crop.Zoom : 1.0);
        double extraZoom = double.IsFinite(zoomMultiplier) && zoomMultiplier > 1.0 ? zoomMultiplier : 1.0;
        double zoom = cropZoom * extraZoom;
        double dpiX = (dims.WidthPx / zoom) / (widthMm / DomainMath.MmPerInch);
        double dpiY = (dims.HeightPx / zoom) / (heightMm / DomainMath.MmPerInch);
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
            int end = 0;
            while (end < text.Text.Length && end < 96)
            {
                end += StringInfo.GetNextTextElementLength(text.Text.AsSpan(end));
            }

            return text.Text[..end].ReplaceLineEndings(" ") + (end < text.Text.Length ? "…" : "");
        }
    }

    public bool HasNoFreeformLayers => ActivePage.Nodes.IsEmpty;
    public bool HasNoLayerMatches => IsCollageMode
        ? (ActivePage.Nodes.Length + (ActivePage.CollageLayout?.Slots.Length ?? 0)) > 0 &&
          LayerItems.Count == 0 && CollageSlotItems.Count == 0
        : !HasNoFreeformLayers && LayerItems.Count == 0;
    public string LayerCountBadgeText => IsCollageMode
        ? FormattableString.Invariant($"{CollageSlotItems.Count + LayerItems.Count} / {(ActivePage.CollageLayout?.Slots.Length ?? 0) + ActivePage.Nodes.Length}")
        : FormattableString.Invariant($"{LayerItems.Count} / {ActivePage.Nodes.Length}");
}
