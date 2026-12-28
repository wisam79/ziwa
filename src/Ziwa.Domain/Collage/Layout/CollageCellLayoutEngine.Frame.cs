using System.Collections.Immutable;
using Ziwa.Domain.Primitives;

namespace Ziwa.Domain.Collage;

public static partial class CollageCellLayoutEngine
{
    public static ImmutableArray<NormalizedCellSpec> MaterializeCells(
        double pageWidthMm,
        double pageHeightMm,
        CollageGridSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        if (!spec.CustomCells.IsDefaultOrEmpty)
        {
            ImmutableArray<NormalizedCellSpec> sanitized = SanitizeCells(spec.CustomCells);
            if (!sanitized.IsDefaultOrEmpty)
            {
                return sanitized;
            }
        }

        if (spec.MixedBands.IsDefaultOrEmpty)
        {
            int maxCols = System.Math.Max(1, (int)System.Math.Floor(pageWidthMm / PhysicalGridBuilder.MinCellSizeMm));
            int maxRows = System.Math.Max(1, (int)System.Math.Floor(pageHeightMm / PhysicalGridBuilder.MinCellSizeMm));
            int cols = System.Math.Clamp(spec.Columns, 1, maxCols);
            int rows = System.Math.Clamp(spec.Rows, 1, maxRows);

            var uniform = ImmutableArray.CreateBuilder<NormalizedCellSpec>(rows * cols);
            for (int r = 0; r < rows; r++)
            {
                double top = (double)r / rows;
                double bottom = (double)(r + 1) / rows;
                for (int c = 0; c < cols; c++)
                {
                    double left = (double)c / cols;
                    double right = (double)(c + 1) / cols;
                    uniform.Add(new NormalizedCellSpec(left, top, right, bottom));
                }
            }

            return uniform.ToImmutable();
        }

        ImmutableArray<RectMm> rects = PhysicalGridBuilder.BuildSlotRects(pageWidthMm, pageHeightMm, spec);
        if (rects.IsDefaultOrEmpty)
        {
            return [new NormalizedCellSpec(0.0, 0.0, 1.0, 1.0)];
        }

        double minX = rects.Min(r => r.X);
        double minY = rects.Min(r => r.Y);
        double maxX = rects.Max(r => r.Right);
        double maxY = rects.Max(r => r.Bottom);
        double spanW = System.Math.Max(PhysicalGridBuilder.MinCellSizeMm, maxX - minX);
        double spanH = System.Math.Max(PhysicalGridBuilder.MinCellSizeMm, maxY - minY);

        double gapX = EstimateGapFromRects(rects, isVerticalGap: false, fallback: System.Math.Max(0.0, double.IsFinite(spec.GapXMm) ? spec.GapXMm : 0.0));
        double gapY = EstimateGapFromRects(rects, isVerticalGap: true, fallback: System.Math.Max(0.0, double.IsFinite(spec.GapYMm) ? spec.GapYMm : 0.0));

        double denomX = System.Math.Max(PhysicalGridBuilder.MinCellSizeMm, spanW + gapX);
        double denomY = System.Math.Max(PhysicalGridBuilder.MinCellSizeMm, spanH + gapY);

        var raw = new List<NormalizedCellSpec>(rects.Length);
        foreach (RectMm r in rects)
        {
            double l = SnapBoundary((r.X - minX) / denomX);
            double t = SnapBoundary((r.Y - minY) / denomY);
            double ri = SnapBoundary((r.Right - minX + gapX) / denomX);
            double b = SnapBoundary((r.Bottom - minY + gapY) / denomY);
            if (ri > l + EdgeEps && b > t + EdgeEps)
            {
                raw.Add(new NormalizedCellSpec(l, t, ri, b));
            }
        }

        return SnapSharedEdges(raw);
    }

    public static CollageGridSpec MaterializeSpec(
        double pageWidthMm,
        double pageHeightMm,
        CollageGridSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (!spec.CustomCells.IsDefaultOrEmpty)
        {
            return spec;
        }

        ImmutableArray<NormalizedCellSpec> cells = MaterializeCells(pageWidthMm, pageHeightMm, spec);

        if (!spec.MixedBands.IsDefaultOrEmpty && spec.SizingMode == CollageSizingMode.FixedPhysicalCellMm)
        {
            ImmutableArray<RectMm> rects = PhysicalGridBuilder.BuildSlotRects(pageWidthMm, pageHeightMm, spec);
            double spanW = rects.IsDefaultOrEmpty ? spec.CellWidthMm : System.Math.Max(PhysicalGridBuilder.MinCellSizeMm, rects.Max(r => r.Right) - rects.Min(r => r.X));
            double spanH = rects.IsDefaultOrEmpty ? spec.CellHeightMm : System.Math.Max(PhysicalGridBuilder.MinCellSizeMm, rects.Max(r => r.Bottom) - rects.Min(r => r.Y));
            return spec with
            {
                PresetId = "custom",
                Rows = 1,
                Columns = 1,
                CellWidthMm = spanW,
                CellHeightMm = spanH,
                MixedBands = default,
                CustomCells = cells,
            };
        }

        return spec with
        {
            PresetId = "custom",
            MixedBands = default,
            CustomCells = cells,
        };
    }

    public static CollageGridSpec BuildSmartSpecForPhotoCount(
        int photoCount,
        double pageWidthMm,
        double pageHeightMm,
        CollageGridSpec referenceSpec)
    {
        ArgumentNullException.ThrowIfNull(referenceSpec);
        int count = System.Math.Max(1, photoCount);
        bool isLandscape = pageWidthMm > pageHeightMm * 1.08;

        CollageGridSpec chosen = count switch
        {
            1 => referenceSpec with
            {
                PresetId = "smart-1",
                SizingMode = CollageSizingMode.FitGridToPaper,
                Rows = 1,
                Columns = 1,
                MixedBands = default,
                CustomCells = default,
            },
            2 => isLandscape ? CollagePresets.CreativeDuoSide1x2 : CollagePresets.CreativeStoryStack2x1,
            3 => isLandscape ? CollagePresets.CreativeHeroSide1x2 : CollagePresets.CreativeHeroTop1x2,
            4 => CollagePresets.Custom2x2Fit,
            5 => CollagePresets.CreativeCenterMosaic5,
            6 => isLandscape ? CollagePresets.CreativeEditorialShowcase6 : CollagePresets.CreativeGrid2x3Fit,
            7 or 8 or 9 => CollagePresets.Custom3x3Fit,
            _ => BuildBalancedUniformFit(count, isLandscape, referenceSpec),
        };

        return chosen with
        {
            GapXMm = referenceSpec.GapXMm,
            GapYMm = referenceSpec.GapYMm,
            MarginMm = referenceSpec.MarginMm,
            Alignment = referenceSpec.Alignment,
            ShowPrintCutGuides = referenceSpec.ShowPrintCutGuides,
        };
    }

    internal static ImmutableArray<NormalizedCellSpec> SanitizeCells(ImmutableArray<NormalizedCellSpec> raw)
    {
        if (raw.IsDefaultOrEmpty)
        {
            return [];
        }

        var builder = ImmutableArray.CreateBuilder<NormalizedCellSpec>(raw.Length);
        foreach (NormalizedCellSpec cell in raw)
        {
            if (cell is null ||
                !double.IsFinite(cell.Left) || !double.IsFinite(cell.Top) ||
                !double.IsFinite(cell.Right) || !double.IsFinite(cell.Bottom))
            {
                continue;
            }

            double l = System.Math.Clamp(cell.Left, 0.0, 1.0);
            double r = System.Math.Clamp(cell.Right, 0.0, 1.0);
            double t = System.Math.Clamp(cell.Top, 0.0, 1.0);
            double b = System.Math.Clamp(cell.Bottom, 0.0, 1.0);
            if (r > l + EdgeEps && b > t + EdgeEps)
            {
                builder.Add(new NormalizedCellSpec(l, t, r, b));
            }
        }

        return builder.ToImmutable();
    }

    private static CollageGridSpec BuildBalancedUniformFit(int count, bool isLandscape, CollageGridSpec referenceSpec)
    {
        int capped = System.Math.Min(count, MaxCustomCells);
        int cols = (int)System.Math.Ceiling(System.Math.Sqrt(capped));
        int rows = (int)System.Math.Ceiling((double)capped / cols);
        if (!isLandscape && cols > rows)
        {
            (rows, cols) = (cols, rows);
        }
        else if (isLandscape && rows > cols)
        {
            (rows, cols) = (cols, rows);
        }

        rows = System.Math.Clamp(rows, 1, 12);
        cols = System.Math.Clamp(cols, 1, 12);
        return referenceSpec with
        {
            PresetId = "custom",
            SizingMode = CollageSizingMode.FitGridToPaper,
            Rows = rows,
            Columns = cols,
            MixedBands = default,
            CustomCells = default,
        };
    }

    private static double EstimateGapFromRects(ImmutableArray<RectMm> rects, bool isVerticalGap, double fallback)
    {
        double minPositiveGap = double.PositiveInfinity;
        for (int i = 0; i < rects.Length; i++)
        {
            for (int j = i + 1; j < rects.Length; j++)
            {
                RectMm a = rects[i];
                RectMm b = rects[j];
                if (!isVerticalGap)
                {
                    double overlapY = System.Math.Min(a.Bottom, b.Bottom) - System.Math.Max(a.Y, b.Y);
                    if (overlapY > 0.1)
                    {
                        double gap = a.Right <= b.X + 1e-4 ? b.X - a.Right : (b.Right <= a.X + 1e-4 ? a.X - b.Right : -1.0);
                        if (gap >= -1e-4 && gap < minPositiveGap)
                        {
                            minPositiveGap = System.Math.Max(0.0, gap);
                        }
                    }
                }
                else
                {
                    double overlapX = System.Math.Min(a.Right, b.Right) - System.Math.Max(a.X, b.X);
                    if (overlapX > 0.1)
                    {
                        double gap = a.Bottom <= b.Y + 1e-4 ? b.Y - a.Bottom : (b.Bottom <= a.Y + 1e-4 ? a.Y - b.Bottom : -1.0);
                        if (gap >= -1e-4 && gap < minPositiveGap)
                        {
                            minPositiveGap = System.Math.Max(0.0, gap);
                        }
                    }
                }
            }
        }

        return double.IsFinite(minPositiveGap) ? minPositiveGap : fallback;
    }

    private static ImmutableArray<NormalizedCellSpec> SnapSharedEdges(List<NormalizedCellSpec> cells)
    {
        if (cells.Count == 0)
        {
            return [new NormalizedCellSpec(0.0, 0.0, 1.0, 1.0)];
        }

        var xs = new List<double> { 0.0, 1.0 };
        var ys = new List<double> { 0.0, 1.0 };

        static double Canonicalize(List<double> pool, double value)
        {
            foreach (double existing in pool)
            {
                if (System.Math.Abs(existing - value) <= 1e-3)
                {
                    return existing;
                }
            }

            pool.Add(value);
            return value;
        }

        var result = ImmutableArray.CreateBuilder<NormalizedCellSpec>(cells.Count);
        foreach (NormalizedCellSpec c in cells)
        {
            double l = Canonicalize(xs, c.Left);
            double r = Canonicalize(xs, c.Right);
            double t = Canonicalize(ys, c.Top);
            double b = Canonicalize(ys, c.Bottom);
            result.Add(new NormalizedCellSpec(l, t, r, b));
        }

        return result.ToImmutable();
    }

    private static double SnapBoundary(double value)
    {
        double clamped = System.Math.Clamp(value, 0.0, 1.0);
        if (clamped < 1e-3)
        {
            return 0.0;
        }

        if (clamped > 1.0 - 1e-3)
        {
            return 1.0;
        }

        return clamped;
    }
}
