using System.Collections.Immutable;
using Ziwa.Domain.Primitives;

namespace Ziwa.Domain.Collage;

public static partial class PhysicalGridBuilder
{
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
            CustomMargins = spec.CustomMargins is { } cm
                ? new MarginEdgesMm(cm.Left, cm.Bottom, cm.Right, cm.Top)
                : null,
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
        MarginEdgesMm margins = CollageSlotMath.ResolveClampedMargins(pageWidthMm, pageHeightMm, spec, maxBandCols, totalRows);

        double availW = System.Math.Max(maxBandCols * MinCellSizeMm, pageWidthMm - margins.Left - margins.Right);
        double availH = System.Math.Max(totalRows * MinCellSizeMm, pageHeightMm - margins.Top - margins.Bottom);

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
        (_, double startY) = ComputeAlignedOrigin(pageWidthMm, pageHeightMm, margins, maxTotalW, totalH, spec.Alignment);

        var rects = ImmutableArray.CreateBuilder<RectMm>();
        double curY = startY;
        foreach ((int cols, int rows, double cellW, double cellH) in bandMeta)
        {
            (double bandW, double bandGapX) = FitAxisToAvailable(availW, cols, cellW, gapX);
            double bandTotalW = (cols * bandW) + (System.Math.Max(0, cols - 1) * bandGapX);
            (double startX, _) = ComputeAlignedOrigin(pageWidthMm, pageHeightMm, margins, bandTotalW, totalH, spec.Alignment);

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
}
