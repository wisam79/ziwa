using System.Collections.Immutable;

namespace Ziwa.Domain.Collage;

public static partial class CollageCellLayoutEngine
{
    public static ImmutableArray<CollageDividerSegment> FindDividers(
        double pageWidthMm,
        double pageHeightMm,
        CollageGridSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        CollageGridSpec materialized = MaterializeSpec(pageWidthMm, pageHeightMm, spec);
        ImmutableArray<NormalizedCellSpec> cells = materialized.CustomCells;
        if (cells.IsDefaultOrEmpty || cells.Length < 2)
        {
            return [];
        }

        CollageGridFrameMm frame = PhysicalGridBuilder.ComputeCustomGridFrame(pageWidthMm, pageHeightMm, materialized);
        var dividers = ImmutableArray.CreateBuilder<CollageDividerSegment>();

        CollectAxisDividers(cells, frame, CollageSplitAxis.Vertical, dividers);
        CollectAxisDividers(cells, frame, CollageSplitAxis.Horizontal, dividers);

        return dividers.ToImmutable();
    }

    public static DividerMoveResult MoveDivider(
        ImmutableArray<NormalizedCellSpec> cells,
        CollageDividerSegment divider,
        double targetPositionNorm,
        bool snapToGuides,
        ImmutableArray<CollageDividerSegment> allDividers = default)
    {
        if (cells.IsDefaultOrEmpty || divider.BeforeCellIndices.IsDefaultOrEmpty || divider.AfterCellIndices.IsDefaultOrEmpty)
        {
            return new DividerMoveResult(cells, divider.PositionNorm, null);
        }

        double minP = System.Math.Min(divider.MinPositionNorm, divider.MaxPositionNorm);
        double maxP = System.Math.Max(divider.MinPositionNorm, divider.MaxPositionNorm);
        double clamped = double.IsFinite(targetPositionNorm)
            ? System.Math.Clamp(targetPositionNorm, minP, maxP)
            : divider.PositionNorm;

        double? snapGuide = null;
        if (snapToGuides && maxP - minP > EdgeEps)
        {
            double bestDist = SnapThresholdNorm;
            double bestSnap = clamped;
            bool snapped = false;

            void TryCandidate(double candidate)
            {
                if (candidate < minP - EdgeEps || candidate > maxP + EdgeEps)
                {
                    return;
                }

                double c = System.Math.Clamp(candidate, minP, maxP);
                double d = System.Math.Abs(clamped - c);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestSnap = c;
                    snapped = true;
                }
            }

            // Local 50/50 midpoint between the tightest bounding cells on both sides of the divider
            double localCenter = ComputeLocalMidpoint(cells, divider);
            TryCandidate(localCenter);

            foreach (double frac in StandardSnapFractions)
            {
                TryCandidate(frac);
            }

            if (!allDividers.IsDefaultOrEmpty)
            {
                foreach (CollageDividerSegment other in allDividers)
                {
                    if (other.Axis == divider.Axis &&
                        System.Math.Abs(other.PositionNorm - divider.PositionNorm) > EdgeEps)
                    {
                        TryCandidate(other.PositionNorm);
                    }
                }
            }

            if (snapped)
            {
                clamped = bestSnap;
                snapGuide = bestSnap;
            }
        }

        ImmutableArray<NormalizedCellSpec>.Builder builder = cells.ToBuilder();
        if (divider.Axis == CollageSplitAxis.Vertical)
        {
            foreach (int idx in divider.BeforeCellIndices)
            {
                if (idx >= 0 && idx < builder.Count)
                {
                    builder[idx] = builder[idx] with { Right = clamped };
                }
            }

            foreach (int idx in divider.AfterCellIndices)
            {
                if (idx >= 0 && idx < builder.Count)
                {
                    builder[idx] = builder[idx] with { Left = clamped };
                }
            }
        }
        else
        {
            foreach (int idx in divider.BeforeCellIndices)
            {
                if (idx >= 0 && idx < builder.Count)
                {
                    builder[idx] = builder[idx] with { Bottom = clamped };
                }
            }

            foreach (int idx in divider.AfterCellIndices)
            {
                if (idx >= 0 && idx < builder.Count)
                {
                    builder[idx] = builder[idx] with { Top = clamped };
                }
            }
        }

        return new DividerMoveResult(builder.ToImmutable(), clamped, snapGuide);
    }

    public static DividerMoveResult CenterDivider(
        ImmutableArray<NormalizedCellSpec> cells,
        CollageDividerSegment divider)
    {
        double center = ComputeLocalMidpoint(cells, divider);
        return MoveDivider(cells, divider, center, snapToGuides: false);
    }

    public static CellSizeRangeInfo ComputeCellSizeRange(
        double pageWidthMm,
        double pageHeightMm,
        CollageGridSpec spec,
        int cellIndex,
        CollageSplitAxis axis)
    {
        CollageGridSpec materialized = MaterializeSpec(pageWidthMm, pageHeightMm, spec);
        ImmutableArray<NormalizedCellSpec> cells = materialized.CustomCells;
        if (cells.IsDefaultOrEmpty || cellIndex < 0 || cellIndex >= cells.Length)
        {
            return new CellSizeRangeInfo(false, 100.0, 10.0, 100.0, null, true);
        }

        NormalizedCellSpec cell = cells[cellIndex];
        double currentNorm = axis == CollageSplitAxis.Vertical ? cell.Width : cell.Height;
        double currentPct = System.Math.Round(currentNorm * 100.0, 1);

        ImmutableArray<CollageDividerSegment> dividers = FindDividers(pageWidthMm, pageHeightMm, materialized);

        // Prefer moving the end edge (Right / Bottom); fall back to start edge (Left / Top) if cell touches the far border
        CollageDividerSegment? endDivider = dividers.FirstOrDefault(d =>
            d.Axis == axis && d.BeforeCellIndices.Contains(cellIndex));
        if (endDivider is not null && endDivider.MaxPositionNorm - endDivider.MinPositionNorm > EdgeEps)
        {
            double start = axis == CollageSplitAxis.Vertical ? cell.Left : cell.Top;
            double minPct = System.Math.Round(System.Math.Clamp((endDivider.MinPositionNorm - start) * 100.0, 5.0, 95.0), 1);
            double maxPct = System.Math.Round(System.Math.Clamp((endDivider.MaxPositionNorm - start) * 100.0, minPct, 95.0), 1);
            return new CellSizeRangeInfo(maxPct > minPct + 0.2, currentPct, minPct, maxPct, endDivider, MovesEndEdge: true);
        }

        CollageDividerSegment? startDivider = dividers.FirstOrDefault(d =>
            d.Axis == axis && d.AfterCellIndices.Contains(cellIndex));
        if (startDivider is not null && startDivider.MaxPositionNorm - startDivider.MinPositionNorm > EdgeEps)
        {
            double end = axis == CollageSplitAxis.Vertical ? cell.Right : cell.Bottom;
            double minPct = System.Math.Round(System.Math.Clamp((end - startDivider.MaxPositionNorm) * 100.0, 5.0, 95.0), 1);
            double maxPct = System.Math.Round(System.Math.Clamp((end - startDivider.MinPositionNorm) * 100.0, minPct, 95.0), 1);
            return new CellSizeRangeInfo(maxPct > minPct + 0.2, currentPct, minPct, maxPct, startDivider, MovesEndEdge: false);
        }

        return new CellSizeRangeInfo(false, currentPct, currentPct, currentPct, null, true);
    }

    public static ImmutableArray<NormalizedCellSpec> EqualizeCells(ImmutableArray<NormalizedCellSpec> cells)
    {
        if (cells.IsDefaultOrEmpty || cells.Length < 2)
        {
            return cells;
        }

        List<double> xs = CollectUniqueSortedEdges(cells, horizontal: false);
        List<double> ys = CollectUniqueSortedEdges(cells, horizontal: true);

        if (xs.Count < 2 || ys.Count < 2)
        {
            return cells;
        }

        double MapEdge(List<double> edges, double value)
        {
            int bestIdx = 0;
            double bestDist = double.PositiveInfinity;
            for (int i = 0; i < edges.Count; i++)
            {
                double d = System.Math.Abs(edges[i] - value);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestIdx = i;
                }
            }

            return (double)bestIdx / (edges.Count - 1);
        }

        var equalized = ImmutableArray.CreateBuilder<NormalizedCellSpec>(cells.Length);
        foreach (NormalizedCellSpec c in cells)
        {
            double l = MapEdge(xs, c.Left);
            double r = MapEdge(xs, c.Right);
            double t = MapEdge(ys, c.Top);
            double b = MapEdge(ys, c.Bottom);
            equalized.Add(new NormalizedCellSpec(l, t, r, b));
        }

        return equalized.ToImmutable();
    }

    private static void CollectAxisDividers(
        ImmutableArray<NormalizedCellSpec> cells,
        CollageGridFrameMm frame,
        CollageSplitAxis axis,
        ImmutableArray<CollageDividerSegment>.Builder output)
    {
        bool isVertical = axis == CollageSplitAxis.Vertical;
        double spanAxisMm = isVertical ? frame.SpanWidthMm : frame.SpanHeightMm;
        double gapAxisMm = isVertical ? frame.GapXMm : frame.GapYMm;
        double minNormSpan = System.Math.Max(
            MinSplitFraction,
            (PhysicalGridBuilder.MinCellSizeMm + gapAxisMm) / System.Math.Max(PhysicalGridBuilder.MinCellSizeMm, spanAxisMm + gapAxisMm));

        var positions = new List<double>();
        foreach (NormalizedCellSpec c in cells)
        {
            double edge = isVertical ? c.Right : c.Bottom;
            if (edge > 0.001 && edge < 0.999 && !positions.Any(p => Near(p, edge)))
            {
                positions.Add(edge);
            }
        }

        positions.Sort();

        foreach (double pos in positions)
        {
            var beforeAll = new List<int>();
            var afterAll = new List<int>();

            for (int i = 0; i < cells.Length; i++)
            {
                NormalizedCellSpec c = cells[i];
                double endEdge = isVertical ? c.Right : c.Bottom;
                double startEdge = isVertical ? c.Left : c.Top;
                if (Near(endEdge, pos))
                {
                    beforeAll.Add(i);
                }
                else if (Near(startEdge, pos))
                {
                    afterAll.Add(i);
                }
            }

            if (beforeAll.Count == 0 || afterAll.Count == 0)
            {
                continue;
            }

            // Build connected components of touching before/after cells along the perpendicular axis
            var visitedBefore = new HashSet<int>();
            var visitedAfter = new HashSet<int>();

            foreach (int seed in beforeAll)
            {
                if (!visitedBefore.Add(seed))
                {
                    continue;
                }

                var compBefore = new List<int> { seed };
                var compAfter = new List<int>();
                var queue = new Queue<(bool IsBefore, int Index)>();
                queue.Enqueue((true, seed));

                while (queue.Count > 0)
                {
                    (bool isBefore, int current) = queue.Dequeue();
                    (double s0, double s1) = GetPerpSpan(cells[current], isVertical);
                    List<int> peers = isBefore ? afterAll : beforeAll;
                    HashSet<int> visited = isBefore ? visitedAfter : visitedBefore;
                    List<int> targetComp = isBefore ? compAfter : compBefore;

                    foreach (int other in peers)
                    {
                        if (visited.Contains(other))
                        {
                            continue;
                        }

                        (double o0, double o1) = GetPerpSpan(cells[other], isVertical);
                        if (System.Math.Min(s1, o1) - System.Math.Max(s0, o0) >= -EdgeEps)
                        {
                            visited.Add(other);
                            targetComp.Add(other);
                            queue.Enqueue((!isBefore, other));
                        }
                    }
                }

                if (compAfter.Count == 0)
                {
                    continue;
                }

                double spanStart = double.PositiveInfinity;
                double spanEnd = double.NegativeInfinity;
                double minPos = 0.0;
                double maxPos = 1.0;

                foreach (int idx in compBefore)
                {
                    (double p0, double p1) = GetPerpSpan(cells[idx], isVertical);
                    spanStart = System.Math.Min(spanStart, p0);
                    spanEnd = System.Math.Max(spanEnd, p1);
                    minPos = System.Math.Max(minPos, (isVertical ? cells[idx].Left : cells[idx].Top) + minNormSpan);
                }

                foreach (int idx in compAfter)
                {
                    (double p0, double p1) = GetPerpSpan(cells[idx], isVertical);
                    spanStart = System.Math.Min(spanStart, p0);
                    spanEnd = System.Math.Max(spanEnd, p1);
                    maxPos = System.Math.Min(maxPos, (isVertical ? cells[idx].Right : cells[idx].Bottom) - minNormSpan);
                }

                if (minPos > maxPos)
                {
                    minPos = pos;
                    maxPos = pos;
                }
                else
                {
                    minPos = System.Math.Min(minPos, pos);
                    maxPos = System.Math.Max(maxPos, pos);
                }

                double x1, y1, x2, y2;
                if (isVertical)
                {
                    double xCenter = frame.OriginXMm + (pos * (frame.SpanWidthMm + frame.GapXMm)) - (frame.GapXMm * 0.5);
                    y1 = frame.OriginYMm + (spanStart * (frame.SpanHeightMm + frame.GapYMm));
                    y2 = frame.OriginYMm + (spanEnd * (frame.SpanHeightMm + frame.GapYMm)) - frame.GapYMm;
                    x1 = xCenter;
                    x2 = xCenter;
                }
                else
                {
                    double yCenter = frame.OriginYMm + (pos * (frame.SpanHeightMm + frame.GapYMm)) - (frame.GapYMm * 0.5);
                    x1 = frame.OriginXMm + (spanStart * (frame.SpanWidthMm + frame.GapXMm));
                    x2 = frame.OriginXMm + (spanEnd * (frame.SpanWidthMm + frame.GapXMm)) - frame.GapXMm;
                    y1 = yCenter;
                    y2 = yCenter;
                }

                compBefore.Sort();
                compAfter.Sort();
                output.Add(new CollageDividerSegment(
                    Axis: axis,
                    PositionNorm: pos,
                    SpanStartNorm: spanStart,
                    SpanEndNorm: spanEnd,
                    X1Mm: x1,
                    Y1Mm: y1,
                    X2Mm: x2,
                    Y2Mm: y2,
                    MinPositionNorm: minPos,
                    MaxPositionNorm: maxPos,
                    BeforeCellIndices: [.. compBefore],
                    AfterCellIndices: [.. compAfter]));
            }
        }
    }

    private static double ComputeLocalMidpoint(ImmutableArray<NormalizedCellSpec> cells, CollageDividerSegment divider)
    {
        bool isVertical = divider.Axis == CollageSplitAxis.Vertical;
        double maxBeforeStart = 0.0;
        foreach (int idx in divider.BeforeCellIndices)
        {
            if (idx >= 0 && idx < cells.Length)
            {
                maxBeforeStart = System.Math.Max(maxBeforeStart, isVertical ? cells[idx].Left : cells[idx].Top);
            }
        }

        double minAfterEnd = 1.0;
        foreach (int idx in divider.AfterCellIndices)
        {
            if (idx >= 0 && idx < cells.Length)
            {
                minAfterEnd = System.Math.Min(minAfterEnd, isVertical ? cells[idx].Right : cells[idx].Bottom);
            }
        }

        return (maxBeforeStart + minAfterEnd) * 0.5;
    }

    private static List<double> CollectUniqueSortedEdges(ImmutableArray<NormalizedCellSpec> cells, bool horizontal)
    {
        var raw = new List<double>(cells.Length * 2);
        foreach (NormalizedCellSpec c in cells)
        {
            raw.Add(horizontal ? c.Top : c.Left);
            raw.Add(horizontal ? c.Bottom : c.Right);
        }

        raw.Sort();
        var unique = new List<double>();
        foreach (double v in raw)
        {
            if (unique.Count == 0 || System.Math.Abs(unique[^1] - v) > 1e-9)
            {
                unique.Add(v);
            }
        }

        return unique;
    }

    private static (double Start, double End) GetPerpSpan(NormalizedCellSpec c, bool isVertical) =>
        isVertical ? (c.Top, c.Bottom) : (c.Left, c.Right);
}
