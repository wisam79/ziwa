namespace Ziwa.Domain.Collage;

public static partial class CollagePresets
{
    public static readonly CollageGridSpec CreativeHeroTop1x2 = new(
        PresetId: "hero-top-1-2",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 2,
        Columns: 2,
        CellWidthMm: 45.0,
        CellHeightMm: 45.0,
        GapXMm: 4.0,
        GapYMm: 4.0,
        MarginMm: 6.0,
        MixedBands:
        [
            new MixedRowBandSpec(Columns: 1, CellWidthMm: 90.0, CellHeightMm: 60.0, Rows: 1),
            new MixedRowBandSpec(Columns: 2, CellWidthMm: 45.0, CellHeightMm: 45.0, Rows: 1),
        ]);

    public static readonly CollageGridSpec CreativeTriptych3x1 = new(
        PresetId: "triptych-3x1",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 1,
        Columns: 3,
        CellWidthMm: 45.0,
        CellHeightMm: 90.0,
        GapXMm: 4.0,
        GapYMm: 4.0,
        MarginMm: 6.0);

    public static readonly CollageGridSpec CreativeHeroSide1x2 = new(
        PresetId: "hero-side-1-2",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 2,
        Columns: 2,
        CellWidthMm: 95.0,
        CellHeightMm: 75.0,
        GapXMm: 4.0,
        GapYMm: 4.0,
        MarginMm: 6.0,
        MixedBands:
        [
            new MixedRowBandSpec(Columns: 1, CellWidthMm: 95.0, CellHeightMm: 150.0, Rows: 1),
            new MixedRowBandSpec(Columns: 1, CellWidthMm: 95.0, CellHeightMm: 73.0, Rows: 2),
        ],
        MixedOrientation: MixedBandsOrientation.VerticalColumns);

    public static readonly CollageGridSpec CreativeStoryStack2x1 = new(
        PresetId: "story-2x1-fit",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 2,
        Columns: 1,
        CellWidthMm: 90.0,
        CellHeightMm: 160.0,
        GapXMm: 4.0,
        GapYMm: 4.0,
        MarginMm: 6.0);

    public static readonly CollageGridSpec CreativeFilmStrip1x4 = new(
        PresetId: "film-1x4-fit",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 1,
        Columns: 4,
        CellWidthMm: 45.0,
        CellHeightMm: 90.0,
        GapXMm: 3.0,
        GapYMm: 3.0,
        MarginMm: 6.0);

    public static readonly CollageGridSpec CreativeDuoSide1x2 = new(
        PresetId: "duo-side-1x2",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 1,
        Columns: 2,
        CellWidthMm: 90.0,
        CellHeightMm: 140.0,
        GapXMm: 4.0,
        GapYMm: 4.0,
        MarginMm: 6.0);

    public static readonly CollageGridSpec CreativeGrid2x3Fit = new(
        PresetId: "grid-2x3-fit",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 3,
        Columns: 2,
        CellWidthMm: 60.0,
        CellHeightMm: 60.0,
        GapXMm: 3.5,
        GapYMm: 3.5,
        MarginMm: 6.0);

    public static readonly CollageGridSpec CreativeMagazine1Plus3 = new(
        PresetId: "magazine-1-3",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 2,
        Columns: 3,
        CellWidthMm: 60.0,
        CellHeightMm: 60.0,
        GapXMm: 4.0,
        GapYMm: 4.0,
        MarginMm: 6.0,
        CustomCells:
        [
            new NormalizedCellSpec(0.0, 0.0, 1.0, 0.62),
            new NormalizedCellSpec(0.0, 0.62, 1.0 / 3.0, 1.0),
            new NormalizedCellSpec(1.0 / 3.0, 0.62, 2.0 / 3.0, 1.0),
            new NormalizedCellSpec(2.0 / 3.0, 0.62, 1.0, 1.0),
        ]);

    public static readonly CollageGridSpec CreativeCenterMosaic5 = new(
        PresetId: "mosaic-center-5",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 2,
        Columns: 3,
        CellWidthMm: 60.0,
        CellHeightMm: 60.0,
        GapXMm: 3.5,
        GapYMm: 3.5,
        MarginMm: 6.0,
        CustomCells:
        [
            new NormalizedCellSpec(0.0, 0.0, 0.30, 0.50),
            new NormalizedCellSpec(0.0, 0.50, 0.30, 1.0),
            new NormalizedCellSpec(0.30, 0.0, 0.70, 1.0),
            new NormalizedCellSpec(0.70, 0.0, 1.0, 0.50),
            new NormalizedCellSpec(0.70, 0.50, 1.0, 1.0),
        ]);

    public static readonly CollageGridSpec CreativeEditorialShowcase6 = new(
        PresetId: "editorial-6",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 3,
        Columns: 3,
        CellWidthMm: 60.0,
        CellHeightMm: 60.0,
        GapXMm: 3.5,
        GapYMm: 3.5,
        MarginMm: 6.0,
        CustomCells:
        [
            new NormalizedCellSpec(0.0, 0.0, 0.62, 0.62),
            new NormalizedCellSpec(0.62, 0.0, 1.0, 0.31),
            new NormalizedCellSpec(0.62, 0.31, 1.0, 0.62),
            new NormalizedCellSpec(0.0, 0.62, 1.0 / 3.0, 1.0),
            new NormalizedCellSpec(1.0 / 3.0, 0.62, 2.0 / 3.0, 1.0),
            new NormalizedCellSpec(2.0 / 3.0, 0.62, 1.0, 1.0),
        ]);
}
