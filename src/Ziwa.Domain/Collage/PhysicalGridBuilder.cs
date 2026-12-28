using System.Collections.Immutable;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Domain.Collage;

public static class CollagePresets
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

    public static ImmutableArray<CollageGridSpec> All { get; } =
    [
        IdPassport35x45,
        IdOfficial40x60,
        IdArab30x40,
        VisaSquare50x50,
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
    ];
}

public static class PhysicalGridBuilder
{
    public const double MinCellSizeMm = 1.0;

    public static ImmutableArray<RectMm> BuildSlotRects(double pageWidthMm, double pageHeightMm, CollageGridSpec spec)
    {
        SchemaValidator.AssertFinitePositive(pageWidthMm, nameof(pageWidthMm));
        SchemaValidator.AssertFinitePositive(pageHeightMm, nameof(pageHeightMm));

        if (pageWidthMm < MinCellSizeMm)
        {
            throw new ArgumentOutOfRangeException(nameof(pageWidthMm), pageWidthMm, "Page width must be >= 1.0 mm.");
        }

        if (pageHeightMm < MinCellSizeMm)
        {
            throw new ArgumentOutOfRangeException(nameof(pageHeightMm), pageHeightMm, "Page height must be >= 1.0 mm.");
        }

        if (!spec.CustomCells.IsDefaultOrEmpty)
        {
            return BuildCustomCellSlotRects(pageWidthMm, pageHeightMm, spec);
        }

        if (!spec.MixedBands.IsDefaultOrEmpty)
        {
            return spec.MixedOrientation == MixedBandsOrientation.VerticalColumns
                ? BuildVerticalMixedBandSlotRects(pageWidthMm, pageHeightMm, spec)
                : BuildMixedBandSlotRects(pageWidthMm, pageHeightMm, spec);
        }

        int maxCols = System.Math.Max(1, (int)System.Math.Floor(pageWidthMm / MinCellSizeMm));
        int maxRows = System.Math.Max(1, (int)System.Math.Floor(pageHeightMm / MinCellSizeMm));
        int cols = System.Math.Clamp(spec.Columns, 1, maxCols);
        int rows = System.Math.Clamp(spec.Rows, 1, maxRows);

        double maxMargin = System.Math.Max(
            0.0,
            System.Math.Min((pageWidthMm - (cols * MinCellSizeMm)) * 0.5, (pageHeightMm - (rows * MinCellSizeMm)) * 0.5));
        double margin = System.Math.Clamp(SanitizeNonNegative(spec.MarginMm), 0.0, maxMargin);

        double availW = System.Math.Max(cols * MinCellSizeMm, pageWidthMm - (2.0 * margin));
        double availH = System.Math.Max(rows * MinCellSizeMm, pageHeightMm - (2.0 * margin));

        double maxGapX = cols > 1 ? System.Math.Max(0.0, (availW - (cols * MinCellSizeMm)) / (cols - 1)) : 0.0;
        double maxGapY = rows > 1 ? System.Math.Max(0.0, (availH - (rows * MinCellSizeMm)) / (rows - 1)) : 0.0;
        double gapX = cols > 1 ? System.Math.Clamp(SanitizeNonNegative(spec.GapXMm), 0.0, maxGapX) : 0.0;
        double gapY = rows > 1 ? System.Math.Clamp(SanitizeNonNegative(spec.GapYMm), 0.0, maxGapY) : 0.0;

        double maxCellsW = System.Math.Max(cols * MinCellSizeMm, availW - ((cols - 1) * gapX));
        double maxCellsH = System.Math.Max(rows * MinCellSizeMm, availH - ((rows - 1) * gapY));

        double cellW;
        double cellH;
        if (spec.SizingMode == CollageSizingMode.FitGridToPaper)
        {
            cellW = System.Math.Max(MinCellSizeMm, maxCellsW / cols);
            cellH = System.Math.Max(MinCellSizeMm, maxCellsH / rows);
        }
        else
        {
            double rawCellW = SanitizePositiveOrDefault(spec.CellWidthMm, 35.0);
            double rawCellH = SanitizePositiveOrDefault(spec.CellHeightMm, 45.0);
            double scale = System.Math.Min(
                1.0,
                System.Math.Min(maxCellsW / (cols * rawCellW), maxCellsH / (rows * rawCellH)));

            cellW = System.Math.Max(MinCellSizeMm, rawCellW * scale);
            cellH = System.Math.Max(MinCellSizeMm, rawCellH * scale);
        }

        (cellW, gapX) = FitAxisToAvailable(availW, cols, cellW, gapX);
        (cellH, gapY) = FitAxisToAvailable(availH, rows, cellH, gapY);

        double totalW = (cols * cellW) + ((cols - 1) * gapX);
        double totalH = (rows * cellH) + ((rows - 1) * gapY);

        (double startX, double startY) = ComputeAlignedOrigin(
            pageWidthMm,
            pageHeightMm,
            margin,
            totalW,
            totalH,
            spec.Alignment);

        var rects = ImmutableArray.CreateBuilder<RectMm>(rows * cols);
        for (int r = 0; r < rows; r++)
        {
            double y = startY + (r * (cellH + gapY));
            double safeH = System.Math.Clamp(cellH, MinCellSizeMm, System.Math.Max(MinCellSizeMm, pageHeightMm - y));
            for (int c = 0; c < cols; c++)
            {
                double x = startX + (c * (cellW + gapX));
                double safeW = System.Math.Clamp(cellW, MinCellSizeMm, System.Math.Max(MinCellSizeMm, pageWidthMm - x));
                rects.Add(new RectMm(x, y, safeW, safeH));
            }
        }

        return rects.ToImmutable();
    }

    public static CollageLayoutModel BuildOrReflowLayout(
        double pageWidthMm,
        double pageHeightMm,
        CollageGridSpec spec,
        CollageLayoutModel? previous = null)
    {
        ImmutableArray<RectMm> rects = BuildSlotRects(pageWidthMm, pageHeightMm, spec);
        var slots = ImmutableArray.CreateBuilder<CollageSlot>(rects.Length);
        var spilledAssets = ImmutableArray.CreateBuilder<AssetId>();
        bool autoRepeat = previous?.AutoRepeatMode ?? false;

        if (previous is not null && !autoRepeat && !previous.PendingAssets.IsDefaultOrEmpty)
        {
            spilledAssets.AddRange(previous.PendingAssets);
        }

        CollageSlot? templateSlot = previous is not null && !previous.Slots.IsDefaultOrEmpty
            ? previous.Slots[0]
            : null;
        AssetId? repeatSeed = previous is { AutoRepeatMode: true }
            ? previous.Slots.FirstOrDefault(sl => sl.AssignedAssetId is { IsEmpty: false })?.AssignedAssetId
              ?? previous.PendingAssets.FirstOrDefault(a => !a.IsEmpty)
            : null;

        for (int i = 0; i < rects.Length; i++)
        {
            if (previous is not null && i < previous.Slots.Length)
            {
                CollageSlot prev = previous.Slots[i];
                slots.Add(prev with { Index = i, BoundsMm = rects[i] });
            }
            else
            {
                slots.Add(new CollageSlot(
                    Id: SlotId.New(),
                    Index: i,
                    BoundsMm: rects[i],
                    AssignedAssetId: repeatSeed is { IsEmpty: false } seed1 ? seed1 : null,
                    OriginalAssetId: repeatSeed is { IsEmpty: false } seed2 ? seed2 : null,
                    Mask: templateSlot?.Mask ?? MaskShapeKind.None,
                    CornerRadiusMm: templateSlot?.CornerRadiusMm ?? 0.0,
                    Border: templateSlot?.Border,
                    FitMode: templateSlot?.FitMode ?? CollageFitMode.Cover,
                    BackgroundColor: templateSlot?.BackgroundColor,
                    Shadow: templateSlot?.Shadow));
            }
        }

        if (previous is not null && !autoRepeat && previous.Slots.Length > rects.Length)
        {
            for (int i = rects.Length; i < previous.Slots.Length; i++)
            {
                if (previous.Slots[i].AssignedAssetId is { } asset && !asset.IsEmpty)
                {
                    spilledAssets.Add(asset);
                }
            }
        }

        return new CollageLayoutModel(
            spec,
            slots.ToImmutable(),
            spilledAssets.ToImmutableArray(),
            autoRepeat);
    }

    private static ImmutableArray<RectMm> BuildVerticalMixedBandSlotRects(double pageWidthMm, double pageHeightMm, CollageGridSpec spec)
    {
        // Transpose trick: column bands become row bands on a swapped page, reuse the row-band solver, map rects back.
        var transposedBands = ImmutableArray.CreateBuilder<MixedRowBandSpec>(spec.MixedBands.Length);
        foreach (MixedRowBandSpec band in spec.MixedBands)
        {
            transposedBands.Add(new MixedRowBandSpec(
                Columns: band.Rows,
                CellWidthMm: band.CellHeightMm,
                CellHeightMm: band.CellWidthMm,
                Rows: band.Columns));
        }

        CollageGridSpec transposedSpec = spec with
        {
            GapXMm = spec.GapYMm,
            GapYMm = spec.GapXMm,
            Alignment = TransposeAlignment(spec.Alignment),
            MixedBands = transposedBands.ToImmutable(),
            MixedOrientation = MixedBandsOrientation.HorizontalRows,
        };

        ImmutableArray<RectMm> transposedRects = BuildMixedBandSlotRects(pageHeightMm, pageWidthMm, transposedSpec);
        var rects = ImmutableArray.CreateBuilder<RectMm>(transposedRects.Length);
        foreach (RectMm r in transposedRects)
        {
            rects.Add(new RectMm(r.Y, r.X, r.Height, r.Width));
        }

        return rects.ToImmutable();
    }

    private static GridAlignment9 TransposeAlignment(GridAlignment9 alignment) => alignment switch
    {
        GridAlignment9.TopCenter => GridAlignment9.MiddleLeft,
        GridAlignment9.TopRight => GridAlignment9.BottomLeft,
        GridAlignment9.MiddleLeft => GridAlignment9.TopCenter,
        GridAlignment9.MiddleRight => GridAlignment9.BottomCenter,
        GridAlignment9.BottomLeft => GridAlignment9.TopRight,
        GridAlignment9.BottomCenter => GridAlignment9.MiddleRight,
        _ => alignment,
    };

    private static ImmutableArray<RectMm> BuildMixedBandSlotRects(double pageWidthMm, double pageHeightMm, CollageGridSpec spec)
    {
        int maxTotalRows = System.Math.Max(1, (int)System.Math.Floor(pageHeightMm / MinCellSizeMm));
        int maxCols = System.Math.Max(1, (int)System.Math.Floor(pageWidthMm / MinCellSizeMm));

        var sanitizedBands = new List<(int Cols, int Rows, double CellW, double CellH)>();
        int remainingRows = maxTotalRows;

        foreach (MixedRowBandSpec band in spec.MixedBands)
        {
            if (remainingRows <= 0)
            {
                break;
            }

            int r = System.Math.Clamp(band.Rows, 1, remainingRows);
            int c = System.Math.Clamp(band.Columns, 1, maxCols);
            double cw = SanitizePositiveOrDefault(band.CellWidthMm, 30.0);
            double ch = SanitizePositiveOrDefault(band.CellHeightMm, 40.0);
            sanitizedBands.Add((c, r, cw, ch));
            remainingRows -= r;
        }

        if (sanitizedBands.Count == 0)
        {
            return BuildSlotRects(pageWidthMm, pageHeightMm, spec with { MixedBands = default });
        }

        int totalRows = sanitizedBands.Sum(b => b.Rows);
        int maxBandCols = sanitizedBands.Max(b => b.Cols);
        double maxMargin = System.Math.Max(
            0.0,
            System.Math.Min((pageWidthMm - (maxBandCols * MinCellSizeMm)) * 0.5, (pageHeightMm - (totalRows * MinCellSizeMm)) * 0.5));
        double margin = System.Math.Clamp(SanitizeNonNegative(spec.MarginMm), 0.0, maxMargin);

        double availW = System.Math.Max(maxBandCols * MinCellSizeMm, pageWidthMm - (2.0 * margin));
        double availH = System.Math.Max(totalRows * MinCellSizeMm, pageHeightMm - (2.0 * margin));

        double maxGapX = maxBandCols > 1 ? System.Math.Max(0.0, (availW - (maxBandCols * MinCellSizeMm)) / (maxBandCols - 1)) : 0.0;
        double maxGapY = totalRows > 1 ? System.Math.Max(0.0, (availH - (totalRows * MinCellSizeMm)) / (totalRows - 1)) : 0.0;
        double gapX = System.Math.Clamp(SanitizeNonNegative(spec.GapXMm), 0.0, maxGapX);
        double gapY = totalRows > 1 ? System.Math.Clamp(SanitizeNonNegative(spec.GapYMm), 0.0, maxGapY) : 0.0;

        double rawBandsHeight = sanitizedBands.Sum(b => b.Rows * b.CellH);
        double maxCellsH = System.Math.Max(totalRows * MinCellSizeMm, availH - ((totalRows - 1) * gapY));
        bool fitToPaper = spec.SizingMode == CollageSizingMode.FitGridToPaper;
        double yScale = fitToPaper
            ? maxCellsH / System.Math.Max(MinCellSizeMm, rawBandsHeight)
            : System.Math.Min(1.0, maxCellsH / rawBandsHeight);

        double maxBandRawWidth = sanitizedBands.Max(b => (b.Cols * b.CellW) + (System.Math.Max(0, b.Cols - 1) * gapX));
        double xScale = maxBandRawWidth > availW
            ? System.Math.Min(1.0, availW / maxBandRawWidth)
            : 1.0;
        double uniformScale = fitToPaper ? yScale : System.Math.Min(xScale, yScale);

        var rowHeights = new List<double>(totalRows);
        var bandMeta = new List<(int Cols, int Rows, double CellW, double CellH)>(sanitizedBands.Count);
        foreach ((int cols, int rows, double rawW, double rawH) in sanitizedBands)
        {
            double maxRowCellW = (availW - (System.Math.Max(0, cols - 1) * gapX)) / cols;
            double cellW = fitToPaper
                ? System.Math.Max(MinCellSizeMm, maxRowCellW)
                : System.Math.Clamp(rawW * uniformScale, MinCellSizeMm, System.Math.Max(MinCellSizeMm, maxRowCellW));
            double cellH = System.Math.Max(MinCellSizeMm, rawH * uniformScale);
            bandMeta.Add((cols, rows, cellW, cellH));
            for (int r = 0; r < rows; r++)
            {
                rowHeights.Add(cellH);
            }
        }

        double totalCellsH = rowHeights.Sum();
        if (totalCellsH + ((totalRows - 1) * gapY) > availH)
        {
            gapY = totalRows > 1 ? System.Math.Max(0.0, (availH - totalCellsH) / (totalRows - 1)) : 0.0;
            if (totalCellsH + ((totalRows - 1) * gapY) > availH)
            {
                double shrink = availH / System.Math.Max(MinCellSizeMm, totalCellsH);
                for (int i = 0; i < bandMeta.Count; i++)
                {
                    bandMeta[i] = bandMeta[i] with { CellH = System.Math.Max(MinCellSizeMm, bandMeta[i].CellH * shrink) };
                }

                totalCellsH = bandMeta.Sum(b => b.Rows * b.CellH);
            }
        }

        double totalH = totalCellsH + (System.Math.Max(0, totalRows - 1) * gapY);
        double maxTotalW = bandMeta.Max(b => (b.Cols * b.CellW) + (System.Math.Max(0, b.Cols - 1) * gapX));
        (_, double startY) = ComputeAlignedOrigin(pageWidthMm, pageHeightMm, margin, maxTotalW, totalH, spec.Alignment);

        var rects = ImmutableArray.CreateBuilder<RectMm>();
        double curY = startY;
        foreach ((int cols, int rows, double cellW, double cellH) in bandMeta)
        {
            (double bandW, double bandGapX) = FitAxisToAvailable(availW, cols, cellW, gapX);
            double bandTotalW = (cols * bandW) + (System.Math.Max(0, cols - 1) * bandGapX);
            (double startX, _) = ComputeAlignedOrigin(pageWidthMm, pageHeightMm, margin, bandTotalW, totalH, spec.Alignment);

            for (int r = 0; r < rows; r++)
            {
                double safeH = System.Math.Clamp(cellH, MinCellSizeMm, System.Math.Max(MinCellSizeMm, pageHeightMm - curY));
                for (int c = 0; c < cols; c++)
                {
                    double x = startX + (c * (bandW + bandGapX));
                    double safeW = System.Math.Clamp(bandW, MinCellSizeMm, System.Math.Max(MinCellSizeMm, pageWidthMm - x));
                    rects.Add(new RectMm(x, curY, safeW, safeH));
                }

                curY += safeH + gapY;
            }
        }

        return rects.ToImmutable();
    }

    private static (double CellSize, double Gap) FitAxisToAvailable(double availSpan, int count, double cellSize, double gap)
    {
        if (count <= 1)
        {
            return (System.Math.Clamp(cellSize, MinCellSizeMm, availSpan), 0.0);
        }

        double total = (count * cellSize) + ((count - 1) * gap);
        if (total <= availSpan)
        {
            return (cellSize, gap);
        }

        double shrunkGap = System.Math.Max(0.0, (availSpan - (count * cellSize)) / (count - 1));
        if ((count * cellSize) + ((count - 1) * shrunkGap) <= availSpan + 1e-9)
        {
            return (cellSize, shrunkGap);
        }

        double shrunkCell = System.Math.Max(MinCellSizeMm, availSpan / count);
        return (shrunkCell, 0.0);
    }

    private static (double StartX, double StartY) ComputeAlignedOrigin(
        double pageW,
        double pageH,
        double margin,
        double totalW,
        double totalH,
        GridAlignment9 alignment)
    {
        double leftX = margin;
        double centerX = (pageW - totalW) * 0.5;
        double rightX = pageW - margin - totalW;

        double topY = margin;
        double middleY = (pageH - totalH) * 0.5;
        double bottomY = pageH - margin - totalH;

        double x = alignment switch
        {
            GridAlignment9.TopLeft or GridAlignment9.MiddleLeft or GridAlignment9.BottomLeft => leftX,
            GridAlignment9.TopRight or GridAlignment9.MiddleRight or GridAlignment9.BottomRight => rightX,
            _ => centerX,
        };

        double y = alignment switch
        {
            GridAlignment9.TopLeft or GridAlignment9.TopCenter or GridAlignment9.TopRight => topY,
            GridAlignment9.BottomLeft or GridAlignment9.BottomCenter or GridAlignment9.BottomRight => bottomY,
            _ => middleY,
        };

        double maxStartX = System.Math.Max(0.0, pageW - totalW);
        double maxStartY = System.Math.Max(0.0, pageH - totalH);
        return (System.Math.Clamp(x, 0.0, maxStartX), System.Math.Clamp(y, 0.0, maxStartY));
    }

    public static CollageGridSpec ComputeMaxFittingSpec(
        double pageWidthMm,
        double pageHeightMm,
        CollageGridSpec baseSpec,
        bool allowCellTranspose = true)
    {
        SchemaValidator.AssertFinitePositive(pageWidthMm, nameof(pageWidthMm));
        SchemaValidator.AssertFinitePositive(pageHeightMm, nameof(pageHeightMm));
        ArgumentNullException.ThrowIfNull(baseSpec);

        double maxMargin = System.Math.Max(
            0.0,
            System.Math.Min((pageWidthMm - MinCellSizeMm) * 0.5, (pageHeightMm - MinCellSizeMm) * 0.5));
        double margin = System.Math.Clamp(SanitizeNonNegative(baseSpec.MarginMm), 0.0, maxMargin);
        double availW = System.Math.Max(MinCellSizeMm, pageWidthMm - (2.0 * margin));
        double availH = System.Math.Max(MinCellSizeMm, pageHeightMm - (2.0 * margin));

        double gapX = SanitizeNonNegative(baseSpec.GapXMm);
        double gapY = SanitizeNonNegative(baseSpec.GapYMm);
        double cw = SanitizePositiveOrDefault(baseSpec.CellWidthMm, 35.0);
        double ch = SanitizePositiveOrDefault(baseSpec.CellHeightMm, 45.0);

        static int CountAlongAxis(double availSpan, double cellSize, double gap)
        {
            if (availSpan < cellSize - 1e-6)
            {
                return 1;
            }

            double step = System.Math.Max(MinCellSizeMm * 0.1, cellSize + gap);
            return 1 + System.Math.Max(0, (int)System.Math.Floor((availSpan - cellSize + 1e-6) / step));
        }

        int normalCols = CountAlongAxis(availW, cw, gapX);
        int normalRows = CountAlongAxis(availH, ch, gapY);
        int normalCount = normalCols * normalRows;

        int bestCols = normalCols;
        int bestRows = normalRows;
        double bestCellW = cw;
        double bestCellH = ch;

        if (allowCellTranspose && System.Math.Abs(cw - ch) > 0.01)
        {
            int rotCols = CountAlongAxis(availW, ch, gapX);
            int rotRows = CountAlongAxis(availH, cw, gapY);
            if ((rotCols * rotRows) > normalCount)
            {
                bestCols = rotCols;
                bestRows = rotRows;
                bestCellW = ch;
                bestCellH = cw;
            }
        }

        return baseSpec with
        {
            PresetId = "auto-pack",
            SizingMode = CollageSizingMode.FixedPhysicalCellMm,
            Rows = System.Math.Max(1, bestRows),
            Columns = System.Math.Max(1, bestCols),
            CellWidthMm = bestCellW,
            CellHeightMm = bestCellH,
            GapXMm = gapX,
            GapYMm = gapY,
            MarginMm = margin,
            MixedBands = default,
            CustomCells = default,
        };
    }

    public static CollageGridFrameMm ComputeCustomGridFrame(
        double pageWidthMm,
        double pageHeightMm,
        CollageGridSpec spec)
    {
        ImmutableArray<NormalizedCellSpec> cells = CollageCellLayoutEngine.SanitizeCells(spec.CustomCells);
        double minWFrac = cells.IsDefaultOrEmpty ? 1.0 : cells.Min(c => c.Width);
        double minHFrac = cells.IsDefaultOrEmpty ? 1.0 : cells.Min(c => c.Height);

        double maxMargin = System.Math.Max(
            0.0,
            System.Math.Min((pageWidthMm - MinCellSizeMm) * 0.5, (pageHeightMm - MinCellSizeMm) * 0.5));
        double margin = System.Math.Clamp(SanitizeNonNegative(spec.MarginMm), 0.0, maxMargin);

        double availW = System.Math.Max(MinCellSizeMm, pageWidthMm - (2.0 * margin));
        double availH = System.Math.Max(MinCellSizeMm, pageHeightMm - (2.0 * margin));

        double rawGapX = SanitizeNonNegative(spec.GapXMm);
        double rawGapY = SanitizeNonNegative(spec.GapYMm);

        double spanW;
        double spanH;
        if (spec.SizingMode == CollageSizingMode.FitGridToPaper)
        {
            spanW = availW;
            spanH = availH;
        }
        else
        {
            int cols = System.Math.Max(1, spec.Columns);
            int rows = System.Math.Max(1, spec.Rows);
            double rawCellW = SanitizePositiveOrDefault(spec.CellWidthMm, 35.0);
            double rawCellH = SanitizePositiveOrDefault(spec.CellHeightMm, 45.0);
            double rawTotalW = (cols * rawCellW) + (System.Math.Max(0, cols - 1) * rawGapX);
            double rawTotalH = (rows * rawCellH) + (System.Math.Max(0, rows - 1) * rawGapY);
            double scale = System.Math.Min(1.0, System.Math.Min(availW / rawTotalW, availH / rawTotalH));
            spanW = System.Math.Max(MinCellSizeMm, rawTotalW * scale);
            spanH = System.Math.Max(MinCellSizeMm, rawTotalH * scale);
        }

        double maxGapX = minWFrac < 1.0 - 1e-6
            ? System.Math.Max(0.0, ((minWFrac * spanW) - MinCellSizeMm) / (1.0 - minWFrac))
            : 0.0;
        double maxGapY = minHFrac < 1.0 - 1e-6
            ? System.Math.Max(0.0, ((minHFrac * spanH) - MinCellSizeMm) / (1.0 - minHFrac))
            : 0.0;

        double gapX = System.Math.Clamp(rawGapX, 0.0, maxGapX);
        double gapY = System.Math.Clamp(rawGapY, 0.0, maxGapY);

        (double originX, double originY) = ComputeAlignedOrigin(
            pageWidthMm,
            pageHeightMm,
            margin,
            spanW,
            spanH,
            spec.Alignment);

        return new CollageGridFrameMm(originX, originY, spanW, spanH, gapX, gapY);
    }

    private static ImmutableArray<RectMm> BuildCustomCellSlotRects(
        double pageWidthMm,
        double pageHeightMm,
        CollageGridSpec spec)
    {
        ImmutableArray<NormalizedCellSpec> cells = CollageCellLayoutEngine.SanitizeCells(spec.CustomCells);
        if (cells.IsDefaultOrEmpty)
        {
            return BuildSlotRects(pageWidthMm, pageHeightMm, spec with { CustomCells = default });
        }

        CollageGridFrameMm frame = ComputeCustomGridFrame(pageWidthMm, pageHeightMm, spec);
        double pitchW = frame.SpanWidthMm + frame.GapXMm;
        double pitchH = frame.SpanHeightMm + frame.GapYMm;

        var rects = ImmutableArray.CreateBuilder<RectMm>(cells.Length);
        foreach (NormalizedCellSpec cell in cells)
        {
            double x0 = frame.OriginXMm + (cell.Left * pitchW);
            double x1 = frame.OriginXMm + (cell.Right * pitchW) - frame.GapXMm;
            double y0 = frame.OriginYMm + (cell.Top * pitchH);
            double y1 = frame.OriginYMm + (cell.Bottom * pitchH) - frame.GapYMm;

            double safeX = System.Math.Clamp(x0, 0.0, System.Math.Max(0.0, pageWidthMm - MinCellSizeMm));
            double safeY = System.Math.Clamp(y0, 0.0, System.Math.Max(0.0, pageHeightMm - MinCellSizeMm));
            double safeW = System.Math.Clamp(x1 - safeX, MinCellSizeMm, System.Math.Max(MinCellSizeMm, pageWidthMm - safeX));
            double safeH = System.Math.Clamp(y1 - safeY, MinCellSizeMm, System.Math.Max(MinCellSizeMm, pageHeightMm - safeY));

            rects.Add(new RectMm(safeX, safeY, safeW, safeH));
        }

        return rects.ToImmutable();
    }

    private static double SanitizeNonNegative(double v) => double.IsFinite(v) && v >= 0.0 ? v : 0.0;

    private static double SanitizePositiveOrDefault(double v, double fallback) =>
        double.IsFinite(v) && v > 0.0 ? v : fallback;
}
