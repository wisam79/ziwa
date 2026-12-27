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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<NormalizedCellSpec> CustomCells = default);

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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double? Opacity = null)
{
    public CropSpec EffectiveCrop => Crop ?? CropSpec.Identity;
    public ImageFilterSpec EffectiveFilters => Filters ?? ImageFilterSpec.None;
    public double EffectiveOpacity => Opacity is { } o && double.IsFinite(o) ? System.Math.Clamp(o, 0.0, 1.0) : 1.0;
    public double TotalRotationDeg => (QuarterTurns * 90.0) + (double.IsFinite(RotationDeg) ? RotationDeg : 0.0);
}

public sealed record CollageLayoutModel(
    CollageGridSpec Spec,
    ImmutableArray<CollageSlot> Slots,
    ImmutableArray<AssetId> PendingAssets,
    bool AutoRepeatMode = false);
