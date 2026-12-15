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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] MixedBandsOrientation MixedOrientation = MixedBandsOrientation.HorizontalRows);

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
