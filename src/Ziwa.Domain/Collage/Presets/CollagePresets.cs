using System.Collections.Immutable;

namespace Ziwa.Domain.Collage;

public static partial class CollagePresets
{
    public static readonly CollageGridSpec IdPassport35x45 = new(
        PresetId: "id-35x45",
        SizingMode: CollageSizingMode.FixedPhysicalCellMm,
        Rows: 3,
        Columns: 2,
        CellWidthMm: 35.0,
        CellHeightMm: 45.0,
        GapXMm: 3.0,
        GapYMm: 3.0,
        MarginMm: 4.0);

    public static readonly CollageGridSpec IdOfficial40x60 = new(
        PresetId: "id-40x60",
        SizingMode: CollageSizingMode.FixedPhysicalCellMm,
        Rows: 2,
        Columns: 2,
        CellWidthMm: 40.0,
        CellHeightMm: 60.0,
        GapXMm: 4.0,
        GapYMm: 4.0,
        MarginMm: 4.0);

    public static readonly CollageGridSpec VisaSquare50x50 = new(
        PresetId: "visa-50x50",
        SizingMode: CollageSizingMode.FixedPhysicalCellMm,
        Rows: 2,
        Columns: 1,
        CellWidthMm: 50.0,
        CellHeightMm: 50.0,
        GapXMm: 4.0,
        GapYMm: 6.0,
        MarginMm: 5.0);

    public static readonly CollageGridSpec MixedIdentitySheet = new(
        PresetId: "mixed-identity",
        SizingMode: CollageSizingMode.FixedPhysicalCellMm,
        Rows: 3,
        Columns: 4,
        CellWidthMm: 30.0,
        CellHeightMm: 40.0,
        GapXMm: 4.0,
        GapYMm: 4.0,
        MarginMm: 5.0,
        MixedBands:
        [
            new MixedRowBandSpec(Columns: 3, CellWidthMm: 40.0, CellHeightMm: 60.0, Rows: 1),
            new MixedRowBandSpec(Columns: 4, CellWidthMm: 30.0, CellHeightMm: 40.0, Rows: 2),
        ]);

    public static readonly CollageGridSpec Custom2x2Fit = new(
        PresetId: "custom-2x2-fit",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 2,
        Columns: 2,
        CellWidthMm: 40.0,
        CellHeightMm: 60.0,
        GapXMm: 4.0,
        GapYMm: 4.0,
        MarginMm: 6.0);

    public static readonly CollageGridSpec IdArab30x40 = new(
        PresetId: "id-30x40",
        SizingMode: CollageSizingMode.FixedPhysicalCellMm,
        Rows: 3,
        Columns: 3,
        CellWidthMm: 30.0,
        CellHeightMm: 40.0,
        GapXMm: 3.0,
        GapYMm: 3.0,
        MarginMm: 4.0);

    public static readonly CollageGridSpec IdCardFrontBackCr80 = new(
        PresetId: "cr80-front-back",
        SizingMode: CollageSizingMode.FixedPhysicalCellMm,
        Rows: 2,
        Columns: 1,
        CellWidthMm: 85.6,
        CellHeightMm: 54.0,
        GapXMm: 4.0,
        GapYMm: 6.0,
        MarginMm: 6.0);

    public static readonly CollageGridSpec WalletPhotos60x90 = new(
        PresetId: "wallet-60x90",
        SizingMode: CollageSizingMode.FixedPhysicalCellMm,
        Rows: 2,
        Columns: 2,
        CellWidthMm: 60.0,
        CellHeightMm: 90.0,
        GapXMm: 4.0,
        GapYMm: 4.0,
        MarginMm: 5.0);

    public static readonly CollageGridSpec Custom3x3Fit = new(
        PresetId: "grid-3x3-fit",
        SizingMode: CollageSizingMode.FitGridToPaper,
        Rows: 3,
        Columns: 3,
        CellWidthMm: 40.0,
        CellHeightMm: 40.0,
        GapXMm: 3.0,
        GapYMm: 3.0,
        MarginMm: 5.0);

    private static ImmutableArray<CollageGridSpec> _all;

    public static ImmutableArray<CollageGridSpec> All => _all.IsDefault
        ? _all =
        [
            IdPassport35x45,
            IdOfficial40x60,
            IdNational40x50,
            IdArab30x40,
            VisaSquare50x50,
            IdVisaUs2x2In,
            IdCardFrontBackCr80,
            WalletPhotos60x90,
            MixedIdentitySheet,
            Custom2x2Fit,
            Custom3x3Fit,
            CreativeHeroTop1x2,
            CreativeTriptych3x1,
            CreativeHeroSide1x2,
            CreativeStoryStack2x1,
            CreativeFilmStrip1x4,
            CreativeDuoSide1x2,
            CreativeGrid2x3Fit,
            CreativeMagazine1Plus3,
            CreativeCenterMosaic5,
            CreativeEditorialShowcase6,
            CreativeBento4,
            CreativeDiagonalFeature4,
            CreativePolaroidTrio3,
            CreativeGoldenSpiral5,
            CreativePanoramaStack3,
            CreativeGallery7,
            CreativeGrid2x4Fit,
            CreativeContactSheet3x4,
            ContactPrint4x4,
        ]
        : _all;
}
