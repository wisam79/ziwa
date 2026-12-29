using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Ziwa.Domain.Primitives;

namespace Ziwa.Domain.Collage;

public enum CollageFitMode
{
    Cover = 0,
    Contain = 1,
}

public enum GridAlignment9
{
    TopLeft,
    TopCenter,
    TopRight,
    MiddleLeft,
    MiddleCenter,
    MiddleRight,
    BottomLeft,
    BottomCenter,
    BottomRight,
}

public enum CollageSizingMode
{
    FixedPhysicalCellMm,
    FitGridToPaper,
}

/// <summary>نمط علامات قص خانات الكولاج أثناء الطباعة والتصدير.</summary>
public enum CollageCutGuideStyle
{
    CornerTicks = 0,
    DashedGrid = 1,
    FullHairline = 2,
}

/// <summary>مستوى ظل خانة الكولاج الجاهز.</summary>
public enum CollageShadowPreset
{
    None = 0,
    Soft = 1,
    Elevated = 2,
    StudioHard = 3,
}

/// <summary>أنماط بصرية متكاملة لشيت الكولاج تُطبَّق بخطوة تراجع واحدة.</summary>
public enum CollageStylePresetKind
{
    Clean = 0,
    Polaroid = 1,
    GalleryMat = 2,
    RoundedCards = 3,
    DarkFilm = 4,
    OfficialId = 5,
}

/// <summary>أشكال إطارات خانات الكولاج المتقدمة (إضافة إلى الأقنعة الثمانية في MaskShapeKind).</summary>
public enum CollageSlotShapeKind
{
    InheritMask = 0,
    Pill = 1,
    Squircle = 2,
    Chamfer = 3,
    Notched = 4,
    Octagon = 5,
    Pentagon = 6,
    Triangle = 7,
    Shield = 8,
    Teardrop = 9,
    Leaf = 10,
    SlantedRight = 11,
    SlantedLeft = 12,
    WaveTopBottom = 13,
    BlobOrganic = 14,
}

/// <summary>أنماط التوزيع المكاني التلقائي لخانات الكولاج.</summary>
public enum CollageSpatialArrangementKind
{
    GridReset = 0,
    ScatterPolaroid = 1,
    StaggeredCascade = 2,
    SpotlightCenter = 3,
}

/// <summary>هوامش مستقلة للجهات الأربع بالمليمتر.</summary>
public readonly record struct MarginEdgesMm(
    double Top,
    double Right,
    double Bottom,
    double Left)
{
    public static MarginEdgesMm Uniform(double valueMm) => new(valueMm, valueMm, valueMm, valueMm);

    [JsonIgnore]
    public bool IsUniform =>
        System.Math.Abs(Top - Right) < 0.001 &&
        System.Math.Abs(Top - Bottom) < 0.001 &&
        System.Math.Abs(Top - Left) < 0.001;
}

/// <summary>اتجاه تكديس النطاقات المختلطة: صفوف أفقية (افتراضي) أو أعمدة عمودية (Hero جانبي).</summary>
public enum MixedBandsOrientation
{
    HorizontalRows = 0,
    VerticalColumns = 1,
}

/// <summary>محور تقسيم خلية الكولاج أو محور الفاصل التفاعلي.</summary>
public enum CollageSplitAxis
{
    Vertical = 0,
    Horizontal = 1,
}

/// <summary>اتجاه دمج الخلية المحددة مع جارتها في إحداثيات الورقة (+X يمين، +Y أسفل).</summary>
public enum CollageMergeDirection
{
    Right = 0,
    Left = 1,
    Down = 2,
    Up = 3,
}

/// <summary>مستطيل خلية معياري داخل إطار الشبكة ضمن النطاق [0..1].</summary>
public sealed record NormalizedCellSpec(
    double Left,
    double Top,
    double Right,
    double Bottom)
{
    [JsonIgnore]
    public double Width => Right - Left;

    [JsonIgnore]
    public double Height => Bottom - Top;
}

/// <summary>فاصل داخلي مشترك بين خلايا متجاورة قابل للسحب المباشر على اللوحة.</summary>
public sealed record CollageDividerSegment(
    CollageSplitAxis Axis,
    double PositionNorm,
    double SpanStartNorm,
    double SpanEndNorm,
    double X1Mm,
    double Y1Mm,
    double X2Mm,
    double Y2Mm,
    double MinPositionNorm,
    double MaxPositionNorm,
    ImmutableArray<int> BeforeCellIndices,
    ImmutableArray<int> AfterCellIndices);

public sealed record MixedRowBandSpec(
    int Columns,
    double CellWidthMm,
    double CellHeightMm,
    int Rows = 1);

public sealed record CollageGridSpec(
    string PresetId,
    CollageSizingMode SizingMode,
    int Rows,
    int Columns,
    double CellWidthMm,
    double CellHeightMm,
    double GapXMm,
    double GapYMm,
    double MarginMm,
    GridAlignment9 Alignment = GridAlignment9.MiddleCenter,
    ImmutableArray<MixedRowBandSpec> MixedBands = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ShowPrintCutGuides = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] MixedBandsOrientation MixedOrientation = MixedBandsOrientation.HorizontalRows,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<NormalizedCellSpec> CustomCells = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CollageCutGuideStyle CutGuideStyle = CollageCutGuideStyle.CornerTicks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] MarginEdgesMm? CustomMargins = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] StrokeSpec? SheetBorder = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ColorRgba? SheetBackgroundColor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double SheetCornerRadiusMm = 0.0);

public sealed record CollageSlot(
    SlotId Id,
    int Index,
    RectMm BoundsMm,
    AssetId? AssignedAssetId = null,
    AssetId? OriginalAssetId = null,
    CropSpec? Crop = null,
    int QuarterTurns = 0,
    bool FlipHorizontal = false,
    bool FlipVertical = false,
    MaskShapeKind Mask = MaskShapeKind.None,
    double CornerRadiusMm = 0.0,
    ImageFilterSpec? Filters = null,
    StrokeSpec? Border = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CollageFitMode FitMode = CollageFitMode.Cover,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ColorRgba? BackgroundColor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ShadowSpec? Shadow = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double RotationDeg = 0.0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double? Opacity = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsLocked = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double InnerPaddingMm = 0.0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double BottomMatExtraMm = 0.0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ColorRgba? MatColor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] string? Caption = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ColorRgba? CaptionColor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CollageSlotShapeKind Shape = CollageSlotShapeKind.InheritMask,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CornerRadiiMm? CustomCornerRadii = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double FrameRotationDeg = 0.0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double FrameScale = 0.0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double OffsetXMm = 0.0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double OffsetYMm = 0.0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int ZOrder = 0)
{
    public CropSpec EffectiveCrop => Crop ?? CropSpec.Identity;
    public ImageFilterSpec EffectiveFilters => Filters ?? ImageFilterSpec.None;
    public double EffectiveOpacity => Opacity is { } o && double.IsFinite(o) ? System.Math.Clamp(o, 0.0, 1.0) : 1.0;
    public double TotalRotationDeg => (QuarterTurns * 90.0) + (double.IsFinite(RotationDeg) ? RotationDeg : 0.0);

    [JsonIgnore]
    public double EffectiveFrameScale => double.IsFinite(FrameScale) && FrameScale > 0.01
        ? System.Math.Clamp(FrameScale, 0.35, 1.8)
        : 1.0;

    [JsonIgnore]
    public bool HasCustomFramePlacement =>
        (double.IsFinite(OffsetXMm) && System.Math.Abs(OffsetXMm) > 0.001) ||
        (double.IsFinite(OffsetYMm) && System.Math.Abs(OffsetYMm) > 0.001) ||
        System.Math.Abs(EffectiveFrameScale - 1.0) > 0.001 ||
        (double.IsFinite(FrameRotationDeg) && System.Math.Abs(FrameRotationDeg) > 0.001) ||
        ZOrder != 0;

    [JsonIgnore]
    public bool HasMatFrame =>
        (double.IsFinite(InnerPaddingMm) && InnerPaddingMm > 0.001) ||
        (double.IsFinite(BottomMatExtraMm) && BottomMatExtraMm > 0.001) ||
        MatColor is { A: > 0 };

    [JsonIgnore]
    public bool HasCaption => !string.IsNullOrWhiteSpace(Caption);
}

public sealed record CollageLayoutModel(
    CollageGridSpec Spec,
    ImmutableArray<CollageSlot> Slots,
    ImmutableArray<AssetId> PendingAssets,
    bool AutoRepeatMode = false);
