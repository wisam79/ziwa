using System.Collections.Immutable;
using Ziwa.Domain.Primitives;

namespace Ziwa.Domain.Collage;

/// <summary>تعريف نمط بصري متكامل لشيت الكولاج (فجوات، حشوة داخلية، حدود، ظلال، وخلفية).</summary>
public sealed record CollageStylePresetDefinition(
    CollageStylePresetKind Kind,
    string TitleAr,
    double GapMm,
    double MarginMm,
    double CornerRadiusMm,
    double InnerPaddingMm,
    double BottomMatExtraMm,
    ColorRgba? MatColor,
    StrokeSpec? SlotBorder,
    ShadowSpec? SlotShadow,
    StrokeSpec? SheetBorder,
    ColorRgba? SheetBackgroundColor,
    double SheetCornerRadiusMm,
    bool ShowPrintCutGuides = false,
    CollageCutGuideStyle CutGuideStyle = CollageCutGuideStyle.CornerTicks);

public static class CollageStylePresets
{
    public static readonly CollageStylePresetDefinition Clean = new(
        Kind: CollageStylePresetKind.Clean,
        TitleAr: "نظيف",
        GapMm: 3.5,
        MarginMm: 5.0,
        CornerRadiusMm: 0.0,
        InnerPaddingMm: 0.0,
        BottomMatExtraMm: 0.0,
        MatColor: null,
        SlotBorder: null,
        SlotShadow: null,
        SheetBorder: null,
        SheetBackgroundColor: null,
        SheetCornerRadiusMm: 0.0);

    public static readonly CollageStylePresetDefinition Polaroid = new(
        Kind: CollageStylePresetKind.Polaroid,
        TitleAr: "بولارويد",
        GapMm: 4.5,
        MarginMm: 6.0,
        CornerRadiusMm: 1.0,
        InnerPaddingMm: 3.0,
        BottomMatExtraMm: 10.5,
        MatColor: new ColorRgba(255, 255, 255, 255),
        SlotBorder: new StrokeSpec(new ColorRgba(203, 213, 225, 255), 0.3),
        SlotShadow: CollageSlotMath.ElevatedShadow,
        SheetBorder: null,
        SheetBackgroundColor: new ColorRgba(241, 245, 249, 255),
        SheetCornerRadiusMm: 2.0);

    public static readonly CollageStylePresetDefinition GalleryMat = new(
        Kind: CollageStylePresetKind.GalleryMat,
        TitleAr: "معرض",
        GapMm: 5.0,
        MarginMm: 8.0,
        CornerRadiusMm: 0.0,
        InnerPaddingMm: 4.0,
        BottomMatExtraMm: 2.0,
        MatColor: new ColorRgba(250, 248, 244, 255),
        SlotBorder: new StrokeSpec(new ColorRgba(30, 41, 59, 255), 0.7),
        SlotShadow: CollageSlotMath.SoftShadow,
        SheetBorder: new StrokeSpec(new ColorRgba(148, 163, 184, 255), 0.4),
        SheetBackgroundColor: new ColorRgba(255, 255, 255, 255),
        SheetCornerRadiusMm: 0.0);

    public static readonly CollageStylePresetDefinition RoundedCards = new(
        Kind: CollageStylePresetKind.RoundedCards,
        TitleAr: "بطاقات",
        GapMm: 4.0,
        MarginMm: 6.0,
        CornerRadiusMm: 5.0,
        InnerPaddingMm: 0.0,
        BottomMatExtraMm: 0.0,
        MatColor: null,
        SlotBorder: new StrokeSpec(new ColorRgba(255, 255, 255, 255), 0.8),
        SlotShadow: CollageSlotMath.SoftShadow,
        SheetBorder: null,
        SheetBackgroundColor: null,
        SheetCornerRadiusMm: 0.0);

    public static readonly CollageStylePresetDefinition DarkFilm = new(
        Kind: CollageStylePresetKind.DarkFilm,
        TitleAr: "فيلم",
        GapMm: 3.0,
        MarginMm: 6.0,
        CornerRadiusMm: 1.5,
        InnerPaddingMm: 1.8,
        BottomMatExtraMm: 3.5,
        MatColor: new ColorRgba(18, 22, 30, 255),
        SlotBorder: new StrokeSpec(new ColorRgba(71, 85, 105, 255), 0.35),
        SlotShadow: null,
        SheetBorder: new StrokeSpec(new ColorRgba(15, 23, 42, 255), 1.0),
        SheetBackgroundColor: new ColorRgba(11, 15, 23, 255),
        SheetCornerRadiusMm: 2.0);

    public static readonly CollageStylePresetDefinition OfficialId = new(
        Kind: CollageStylePresetKind.OfficialId,
        TitleAr: "هوية",
        GapMm: 3.0,
        MarginMm: 4.0,
        CornerRadiusMm: 0.0,
        InnerPaddingMm: 0.0,
        BottomMatExtraMm: 0.0,
        MatColor: null,
        SlotBorder: new StrokeSpec(new ColorRgba(100, 116, 139, 255), 0.2),
        SlotShadow: null,
        SheetBorder: null,
        SheetBackgroundColor: null,
        SheetCornerRadiusMm: 0.0,
        ShowPrintCutGuides: true,
        CutGuideStyle: CollageCutGuideStyle.DashedGrid);

    public static ImmutableArray<CollageStylePresetDefinition> All { get; } =
    [
        Clean,
        Polaroid,
        GalleryMat,
        RoundedCards,
        DarkFilm,
        OfficialId,
    ];

    public static CollageStylePresetDefinition Get(CollageStylePresetKind kind) => kind switch
    {
        CollageStylePresetKind.Polaroid => Polaroid,
        CollageStylePresetKind.GalleryMat => GalleryMat,
        CollageStylePresetKind.RoundedCards => RoundedCards,
        CollageStylePresetKind.DarkFilm => DarkFilm,
        CollageStylePresetKind.OfficialId => OfficialId,
        _ => Clean,
    };
}

public static partial class CollagePresets
{
    public static readonly CollageGridSpec CreativeBento4 = new(
        PresetId: "bento-4",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 2,
        Columns: 2,
        CellWidthMm: 60.0,
        CellHeightMm: 60.0,
        GapXMm: 3.5,
        GapYMm: 3.5,
        MarginMm: 6.0,
        CustomCells:
        [
            new NormalizedCellSpec(0.0, 0.0, 0.62, 0.56),
            new NormalizedCellSpec(0.62, 0.0, 1.0, 0.56),
            new NormalizedCellSpec(0.0, 0.56, 0.38, 1.0),
            new NormalizedCellSpec(0.38, 0.56, 1.0, 1.0),
        ]);

    public static readonly CollageGridSpec CreativeDiagonalFeature4 = new(
        PresetId: "diagonal-4",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 2,
        Columns: 2,
        CellWidthMm: 60.0,
        CellHeightMm: 60.0,
        GapXMm: 3.5,
        GapYMm: 3.5,
        MarginMm: 6.0,
        CustomCells:
        [
            new NormalizedCellSpec(0.0, 0.0, 0.55, 1.0),
            new NormalizedCellSpec(0.55, 0.0, 1.0, 0.38),
            new NormalizedCellSpec(0.55, 0.38, 1.0, 0.72),
            new NormalizedCellSpec(0.55, 0.72, 1.0, 1.0),
        ]);

    public static readonly CollageGridSpec CreativePolaroidTrio3 = new(
        PresetId: "polaroid-trio-3",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 2,
        Columns: 2,
        CellWidthMm: 60.0,
        CellHeightMm: 60.0,
        GapXMm: 4.5,
        GapYMm: 4.5,
        MarginMm: 7.0,
        CustomCells:
        [
            new NormalizedCellSpec(0.0, 0.0, 0.50, 0.50),
            new NormalizedCellSpec(0.50, 0.0, 1.0, 0.50),
            new NormalizedCellSpec(0.0, 0.50, 1.0, 1.0),
        ]);

    public static readonly CollageGridSpec CreativeGoldenSpiral5 = new(
        PresetId: "golden-spiral-5",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 3,
        Columns: 3,
        CellWidthMm: 50.0,
        CellHeightMm: 50.0,
        GapXMm: 3.5,
        GapYMm: 3.5,
        MarginMm: 6.0,
        CustomCells:
        [
            new NormalizedCellSpec(0.0, 0.0, 0.618, 0.618),
            new NormalizedCellSpec(0.618, 0.0, 1.0, 0.618),
            new NormalizedCellSpec(0.0, 0.618, 0.382, 1.0),
            new NormalizedCellSpec(0.382, 0.618, 0.618, 1.0),
            new NormalizedCellSpec(0.618, 0.618, 1.0, 1.0),
        ]);

    public static readonly CollageGridSpec CreativePanoramaStack3 = new(
        PresetId: "panorama-stack-3",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 3,
        Columns: 1,
        CellWidthMm: 120.0,
        CellHeightMm: 50.0,
        GapXMm: 3.5,
        GapYMm: 3.5,
        MarginMm: 6.0);

    public static readonly CollageGridSpec CreativeGallery7 = new(
        PresetId: "gallery-7",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 3,
        Columns: 3,
        CellWidthMm: 50.0,
        CellHeightMm: 50.0,
        GapXMm: 3.0,
        GapYMm: 3.0,
        MarginMm: 6.0,
        CustomCells:
        [
            new NormalizedCellSpec(0.0, 0.0, 0.6667, 0.42),
            new NormalizedCellSpec(0.6667, 0.0, 1.0, 0.42),
            new NormalizedCellSpec(0.0, 0.42, 0.3333, 0.72),
            new NormalizedCellSpec(0.3333, 0.42, 0.6667, 0.72),
            new NormalizedCellSpec(0.6667, 0.42, 1.0, 0.72),
            new NormalizedCellSpec(0.0, 0.72, 0.5, 1.0),
            new NormalizedCellSpec(0.5, 0.72, 1.0, 1.0),
        ]);

    public static readonly CollageGridSpec CreativeGrid2x4Fit = new(
        PresetId: "grid-2x4-fit",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 4,
        Columns: 2,
        CellWidthMm: 50.0,
        CellHeightMm: 45.0,
        GapXMm: 3.0,
        GapYMm: 3.0,
        MarginMm: 5.0);

    public static readonly CollageGridSpec CreativeContactSheet3x4 = new(
        PresetId: "contact-3x4-fit",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 4,
        Columns: 3,
        CellWidthMm: 40.0,
        CellHeightMm: 40.0,
        GapXMm: 2.5,
        GapYMm: 2.5,
        MarginMm: 5.0);

    public static readonly CollageGridSpec ContactPrint4x4 = new(
        PresetId: "contact-4x4-fit",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 4,
        Columns: 4,
        CellWidthMm: 35.0,
        CellHeightMm: 35.0,
        GapXMm: 2.0,
        GapYMm: 2.0,
        MarginMm: 4.0);

    public static readonly CollageGridSpec IdVisaUs2x2In = new(
        PresetId: "visa-us-2x2",
        SizingMode: CollageSizingMode.FixedPhysicalCellMm,
        Rows: 2,
        Columns: 2,
        CellWidthMm: 50.8,
        CellHeightMm: 50.8,
        GapXMm: 3.0,
        GapYMm: 3.0,
        MarginMm: 4.0);

    public static readonly CollageGridSpec IdNational40x50 = new(
        PresetId: "id-40x50",
        SizingMode: CollageSizingMode.FixedPhysicalCellMm,
        Rows: 3,
        Columns: 2,
        CellWidthMm: 40.0,
        CellHeightMm: 50.0,
        GapXMm: 3.0,
        GapYMm: 3.0,
        MarginMm: 4.0);
}
