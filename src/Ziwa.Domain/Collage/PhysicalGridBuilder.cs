using System.Collections.Immutable;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Domain.Collage;

public static partial class PhysicalGridBuilder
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

        MarginEdgesMm margins = CollageSlotMath.ResolveClampedMargins(pageWidthMm, pageHeightMm, spec, cols, rows);

        double availW = System.Math.Max(cols * MinCellSizeMm, pageWidthMm - margins.Left - margins.Right);
        double availH = System.Math.Max(rows * MinCellSizeMm, pageHeightMm - margins.Top - margins.Bottom);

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
            margins,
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
            ? (previous.Slots.FirstOrDefault(sl => sl.AssignedAssetId is { IsEmpty: false }) ?? previous.Slots[0])
            : null;
        AssetId? repeatSeed = previous is { AutoRepeatMode: true }
            ? previous.Slots.FirstOrDefault(sl => sl.AssignedAssetId is { IsEmpty: false })?.AssignedAssetId
              ?? previous.PendingAssets.FirstOrDefault(a => !a.IsEmpty)
            : null;
        bool inheritRepeatContent = autoRepeat && repeatSeed is { IsEmpty: false } && templateSlot?.AssignedAssetId == repeatSeed;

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
                    OriginalAssetId: repeatSeed is { IsEmpty: false } seed2 ? (inheritRepeatContent ? templateSlot!.OriginalAssetId ?? seed2 : seed2) : null,
                    Crop: inheritRepeatContent ? templateSlot!.Crop : null,
                    QuarterTurns: inheritRepeatContent ? templateSlot!.QuarterTurns : 0,
                    FlipHorizontal: inheritRepeatContent && templateSlot!.FlipHorizontal,
                    FlipVertical: inheritRepeatContent && templateSlot!.FlipVertical,
                    Mask: templateSlot?.Mask ?? MaskShapeKind.None,
                    CornerRadiusMm: templateSlot?.CornerRadiusMm ?? 0.0,
                    Filters: inheritRepeatContent ? templateSlot!.Filters : null,
                    Border: templateSlot?.Border,
                    FitMode: templateSlot?.FitMode ?? CollageFitMode.Cover,
                    BackgroundColor: templateSlot?.BackgroundColor,
                    Shadow: templateSlot?.Shadow,
                    RotationDeg: inheritRepeatContent ? templateSlot!.RotationDeg : 0.0,
                    Opacity: inheritRepeatContent ? templateSlot!.Opacity : null,
                    InnerPaddingMm: templateSlot?.InnerPaddingMm ?? 0.0,
                    BottomMatExtraMm: templateSlot?.BottomMatExtraMm ?? 0.0,
                    MatColor: templateSlot?.MatColor,
                    Caption: inheritRepeatContent ? templateSlot!.Caption : null,
                    CaptionColor: templateSlot?.CaptionColor));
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

    public static CollageGridSpec ComputeMaxFittingSpec(
        double pageWidthMm,
        double pageHeightMm,
        CollageGridSpec baseSpec,
        bool allowCellTranspose = true)
    {
        SchemaValidator.AssertFinitePositive(pageWidthMm, nameof(pageWidthMm));
        SchemaValidator.AssertFinitePositive(pageHeightMm, nameof(pageHeightMm));
        ArgumentNullException.ThrowIfNull(baseSpec);

        MarginEdgesMm margins = CollageSlotMath.ResolveClampedMargins(pageWidthMm, pageHeightMm, baseSpec, 1, 1);
        double availW = System.Math.Max(MinCellSizeMm, pageWidthMm - margins.Left - margins.Right);
        double availH = System.Math.Max(MinCellSizeMm, pageHeightMm - margins.Top - margins.Bottom);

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
            MarginMm = baseSpec.CustomMargins is null ? margins.Left : baseSpec.MarginMm,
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

        MarginEdgesMm margins = CollageSlotMath.ResolveClampedMargins(pageWidthMm, pageHeightMm, spec, 1, 1);
        double availW = System.Math.Max(MinCellSizeMm, pageWidthMm - margins.Left - margins.Right);
        double availH = System.Math.Max(MinCellSizeMm, pageHeightMm - margins.Top - margins.Bottom);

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
            margins,
            spanW,
            spanH,
            spec.Alignment);

        return new CollageGridFrameMm(originX, originY, spanW, spanH, gapX, gapY);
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
        MarginEdgesMm margins,
        double totalW,
        double totalH,
        GridAlignment9 alignment)
    {
        double availW = System.Math.Max(0.0, pageW - margins.Left - margins.Right);
        double availH = System.Math.Max(0.0, pageH - margins.Top - margins.Bottom);
        double leftX = margins.Left;
        double centerX = margins.Left + ((availW - totalW) * 0.5);
        double rightX = pageW - margins.Right - totalW;

        double topY = margins.Top;
        double middleY = margins.Top + ((availH - totalH) * 0.5);
        double bottomY = pageH - margins.Bottom - totalH;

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

    private static double SanitizeNonNegative(double v) => double.IsFinite(v) && v >= 0.0 ? v : 0.0;

    private static double SanitizePositiveOrDefault(double v, double fallback) =>
        double.IsFinite(v) && v > 0.0 ? v : fallback;
}
