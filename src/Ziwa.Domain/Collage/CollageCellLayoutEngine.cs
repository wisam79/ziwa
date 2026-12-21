using System.Collections.Immutable;
using Ziwa.Domain.Primitives;

namespace Ziwa.Domain.Collage;

/// <summary>الإطار الفعلي بالملليمتر الذي تُسقَط داخله الخلايا المعيارية.</summary>
public readonly record struct CollageGridFrameMm(
    double OriginXMm,
    double OriginYMm,
    double SpanWidthMm,
    double SpanHeightMm,
    double GapXMm,
    double GapYMm);

/// <summary>نتيجة تحريك فاصل داخلي مع دعم الالتقاط المغناطيسي.</summary>
public readonly record struct DividerMoveResult(
    ImmutableArray<NormalizedCellSpec> Cells,
    double AppliedPositionNorm,
    double? SnapGuideNorm);

/// <summary>نطاق تحجيم خلية على محور واحد كنسبة من عرض أو ارتفاع إطار الشبكة.</summary>
public readonly record struct CellSizeRangeInfo(
    bool CanResize,
    double CurrentPercent,
    double MinPercent,
    double MaxPercent,
    CollageDividerSegment? ActiveDivider,
    bool MovesEndEdge);

/// <summary>محرك عمليات البنية الحية لخلايا الكولاج: التقسيم، الدمج، الحذف، سحب الفواصل، الموازنة، والقلب.</summary>
public static class CollageCellLayoutEngine
{
    public const int MaxCustomCells = 64;
    private const double EdgeEps = 1e-4;
    private const double SnapThresholdNorm = 0.015;
    private const double MinSplitFraction = 0.04;

    private static readonly double[] StandardSnapFractions = [0.25, 1.0 / 3.0, 0.5, 2.0 / 3.0, 0.75];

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

    public static bool TrySplitCell(
        ImmutableArray<NormalizedCellSpec> cells,
        int cellIndex,
        CollageSplitAxis axis,
        double ratio,
        out ImmutableArray<NormalizedCellSpec> nextCells,
        out int insertedIndex)
    {
        nextCells = cells;
        insertedIndex = -1;
        if (cells.IsDefaultOrEmpty ||
            cellIndex < 0 ||
            cellIndex >= cells.Length ||
            cells.Length >= MaxCustomCells)
        {
            return false;
        }

        double safeRatio = double.IsFinite(ratio) ? System.Math.Clamp(ratio, 0.15, 0.85) : 0.5;
        NormalizedCellSpec target = cells[cellIndex];

        NormalizedCellSpec first;
        NormalizedCellSpec second;
        if (axis == CollageSplitAxis.Vertical)
        {
            if (target.Width < MinSplitFraction * 2.0)
            {
                return false;
            }

            double mid = target.Left + (target.Width * safeRatio);
            first = target with { Right = mid };
            second = target with { Left = mid };
        }
        else
        {
            if (target.Height < MinSplitFraction * 2.0)
            {
                return false;
            }

            double mid = target.Top + (target.Height * safeRatio);
            first = target with { Bottom = mid };
            second = target with { Top = mid };
        }

        ImmutableArray<NormalizedCellSpec>.Builder builder = cells.ToBuilder();
        builder[cellIndex] = first;
        insertedIndex = cellIndex + 1;
        builder.Insert(insertedIndex, second);
        nextCells = builder.ToImmutable();
        return true;
    }

    public static ImmutableArray<int> FindMergeNeighbors(
        ImmutableArray<NormalizedCellSpec> cells,
        int cellIndex,
        CollageMergeDirection direction)
    {
        if (cells.IsDefaultOrEmpty || cellIndex < 0 || cellIndex >= cells.Length)
        {
            return [];
        }

        NormalizedCellSpec source = cells[cellIndex];
        var candidates = new List<int>();

        for (int i = 0; i < cells.Length; i++)
        {
            if (i == cellIndex)
            {
                continue;
            }

            NormalizedCellSpec other = cells[i];
            bool touchesAndWithinSpan = direction switch
            {
                CollageMergeDirection.Right =>
                    Near(other.Left, source.Right) &&
                    other.Top >= source.Top - EdgeEps &&
                    other.Bottom <= source.Bottom + EdgeEps,
                CollageMergeDirection.Left =>
                    Near(other.Right, source.Left) &&
                    other.Top >= source.Top - EdgeEps &&
                    other.Bottom <= source.Bottom + EdgeEps,
                CollageMergeDirection.Down =>
                    Near(other.Top, source.Bottom) &&
                    other.Left >= source.Left - EdgeEps &&
                    other.Right <= source.Right + EdgeEps,
                CollageMergeDirection.Up =>
                    Near(other.Bottom, source.Top) &&
                    other.Left >= source.Left - EdgeEps &&
                    other.Right <= source.Right + EdgeEps,
                _ => false,
            };

            if (touchesAndWithinSpan)
            {
                candidates.Add(i);
            }
        }

        if (candidates.Count == 0)
        {
            return [];
        }

        // All candidate neighbors must share the same outer far edge and form an exact contiguous partition of source's span
        if (direction is CollageMergeDirection.Right or CollageMergeDirection.Left)
        {
            double farEdge = direction == CollageMergeDirection.Right
                ? cells[candidates[0]].Right
                : cells[candidates[0]].Left;

            foreach (int idx in candidates)
            {
                double edge = direction == CollageMergeDirection.Right ? cells[idx].Right : cells[idx].Left;
                if (!Near(edge, farEdge))
                {
                    return [];
                }
            }

            candidates.Sort((a, b) => cells[a].Top.CompareTo(cells[b].Top));
            double cursor = source.Top;
            foreach (int idx in candidates)
            {
                if (!Near(cells[idx].Top, cursor))
                {
                    return [];
                }

                cursor = cells[idx].Bottom;
            }

            return Near(cursor, source.Bottom) ? [.. candidates] : [];
        }
        else
        {
            double farEdge = direction == CollageMergeDirection.Down
                ? cells[candidates[0]].Bottom
                : cells[candidates[0]].Top;

            foreach (int idx in candidates)
            {
                double edge = direction == CollageMergeDirection.Down ? cells[idx].Bottom : cells[idx].Top;
                if (!Near(edge, farEdge))
                {
                    return [];
                }
            }

            candidates.Sort((a, b) => cells[a].Left.CompareTo(cells[b].Left));
            double cursor = source.Left;
            foreach (int idx in candidates)
            {
                if (!Near(cells[idx].Left, cursor))
                {
                    return [];
                }

                cursor = cells[idx].Right;
            }

            return Near(cursor, source.Right) ? [.. candidates] : [];
        }
    }

    public static bool TryMergeCells(
        ImmutableArray<NormalizedCellSpec> cells,
        int cellIndex,
        CollageMergeDirection direction,
        out ImmutableArray<NormalizedCellSpec> nextCells,
        out ImmutableArray<int> removedIndices)
    {
        nextCells = cells;
        removedIndices = [];
        ImmutableArray<int> neighbors = FindMergeNeighbors(cells, cellIndex, direction);
        if (neighbors.IsDefaultOrEmpty)
        {
            return false;
        }

        NormalizedCellSpec source = cells[cellIndex];
        double left = source.Left;
        double top = source.Top;
        double right = source.Right;
        double bottom = source.Bottom;

        foreach (int idx in neighbors)
        {
            NormalizedCellSpec c = cells[idx];
            left = System.Math.Min(left, c.Left);
            top = System.Math.Min(top, c.Top);
            right = System.Math.Max(right, c.Right);
            bottom = System.Math.Max(bottom, c.Bottom);
        }

        var removeSet = neighbors.ToHashSet();
        var builder = ImmutableArray.CreateBuilder<NormalizedCellSpec>(cells.Length - neighbors.Length);
        for (int i = 0; i < cells.Length; i++)
        {
            if (i == cellIndex)
            {
                builder.Add(new NormalizedCellSpec(left, top, right, bottom));
            }
            else if (!removeSet.Contains(i))
            {
                builder.Add(cells[i]);
            }
        }

        nextCells = builder.ToImmutable();
        removedIndices = neighbors;
        return true;
    }

    public static bool CanDeleteCell(ImmutableArray<NormalizedCellSpec> cells, int cellIndex) =>
        TryDeleteCell(cells, cellIndex, out _);

    public static bool TryDeleteCell(
        ImmutableArray<NormalizedCellSpec> cells,
        int cellIndex,
        out ImmutableArray<NormalizedCellSpec> nextCells)
    {
        nextCells = cells;
        if (cells.IsDefaultOrEmpty || cells.Length <= 1 || cellIndex < 0 || cellIndex >= cells.Length)
        {
            return false;
        }

        NormalizedCellSpec removed = cells[cellIndex];
        CollageMergeDirection[] order =
        [
            CollageMergeDirection.Left,
            CollageMergeDirection.Right,
            CollageMergeDirection.Up,
            CollageMergeDirection.Down,
        ];

        CollageMergeDirection? bestDir = null;
        List<int>? bestExpanders = null;

        foreach (CollageMergeDirection dir in order)
        {
            List<int>? expanders = FindPartitioningEdgeNeighbors(cells, cellIndex, dir);
            if (expanders is null || expanders.Count == 0)
            {
                continue;
            }

            if (bestExpanders is null || expanders.Count < bestExpanders.Count)
            {
                bestDir = dir;
                bestExpanders = expanders;
            }
        }

        if (bestDir is null || bestExpanders is null)
        {
            return false;
        }

        var expanderSet = bestExpanders.ToHashSet();
        var builder = ImmutableArray.CreateBuilder<NormalizedCellSpec>(cells.Length - 1);
        for (int i = 0; i < cells.Length; i++)
        {
            if (i == cellIndex)
            {
                continue;
            }

            NormalizedCellSpec c = cells[i];
            if (expanderSet.Contains(i))
            {
                c = bestDir.Value switch
                {
                    CollageMergeDirection.Left => c with { Right = removed.Right },
                    CollageMergeDirection.Right => c with { Left = removed.Left },
                    CollageMergeDirection.Up => c with { Bottom = removed.Bottom },
                    CollageMergeDirection.Down => c with { Top = removed.Top },
                    _ => c,
                };
            }

            builder.Add(c);
        }

        nextCells = builder.ToImmutable();
        return true;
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
            equalized.Add(new NormalizedCellSpec(l, t, System.Math.Max(r, l + MinSplitFraction), System.Math.Max(b, t + MinSplitFraction)));
        }

        return equalized.ToImmutable();
    }

    public static ImmutableArray<NormalizedCellSpec> MirrorHorizontal(ImmutableArray<NormalizedCellSpec> cells)
    {
        if (cells.IsDefaultOrEmpty)
        {
            return cells;
        }

        return [.. cells.Select(c => new NormalizedCellSpec(
            System.Math.Clamp(1.0 - c.Right, 0.0, 1.0),
            c.Top,
            System.Math.Clamp(1.0 - c.Left, 0.0, 1.0),
            c.Bottom))];
    }

    public static ImmutableArray<NormalizedCellSpec> MirrorVertical(ImmutableArray<NormalizedCellSpec> cells)
    {
        if (cells.IsDefaultOrEmpty)
        {
            return cells;
        }

        return [.. cells.Select(c => new NormalizedCellSpec(
            c.Left,
            System.Math.Clamp(1.0 - c.Bottom, 0.0, 1.0),
            c.Right,
            System.Math.Clamp(1.0 - c.Top, 0.0, 1.0)))];
    }

    public static ImmutableArray<NormalizedCellSpec> TransposeCells(ImmutableArray<NormalizedCellSpec> cells)
    {
        if (cells.IsDefaultOrEmpty)
        {
            return cells;
        }

        return [.. cells.Select(c => new NormalizedCellSpec(c.Top, c.Left, c.Bottom, c.Right))];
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

                    if (isBefore)
                    {
                        foreach (int other in afterAll)
                        {
                            if (visitedAfter.Contains(other))
                            {
                                continue;
                            }

                            (double o0, double o1) = GetPerpSpan(cells[other], isVertical);
                            if (System.Math.Min(s1, o1) - System.Math.Max(s0, o0) >= -EdgeEps)
                            {
                                visitedAfter.Add(other);
                                compAfter.Add(other);
                                queue.Enqueue((false, other));
                            }
                        }
                    }
                    else
                    {
                        foreach (int other in beforeAll)
                        {
                            if (visitedBefore.Contains(other))
                            {
                                continue;
                            }

                            (double o0, double o1) = GetPerpSpan(cells[other], isVertical);
                            if (System.Math.Min(s1, o1) - System.Math.Max(s0, o0) >= -EdgeEps)
                            {
                                visitedBefore.Add(other);
                                compBefore.Add(other);
                                queue.Enqueue((true, other));
                            }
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
                    double cellStart = isVertical ? cells[idx].Left : cells[idx].Top;
                    minPos = System.Math.Max(minPos, cellStart + minNormSpan);
                }

                foreach (int idx in compAfter)
                {
                    (double p0, double p1) = GetPerpSpan(cells[idx], isVertical);
                    spanStart = System.Math.Min(spanStart, p0);
                    spanEnd = System.Math.Max(spanEnd, p1);
                    double cellEnd = isVertical ? cells[idx].Right : cells[idx].Bottom;
                    maxPos = System.Math.Min(maxPos, cellEnd - minNormSpan);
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

    private static List<int>? FindPartitioningEdgeNeighbors(
        ImmutableArray<NormalizedCellSpec> cells,
        int cellIndex,
        CollageMergeDirection direction)
    {
        NormalizedCellSpec removed = cells[cellIndex];
        var list = new List<int>();

        for (int i = 0; i < cells.Length; i++)
        {
            if (i == cellIndex)
            {
                continue;
            }

            NormalizedCellSpec other = cells[i];
            bool touches = direction switch
            {
                CollageMergeDirection.Left =>
                    Near(other.Right, removed.Left) &&
                    other.Top >= removed.Top - EdgeEps &&
                    other.Bottom <= removed.Bottom + EdgeEps,
                CollageMergeDirection.Right =>
                    Near(other.Left, removed.Right) &&
                    other.Top >= removed.Top - EdgeEps &&
                    other.Bottom <= removed.Bottom + EdgeEps,
                CollageMergeDirection.Up =>
                    Near(other.Bottom, removed.Top) &&
                    other.Left >= removed.Left - EdgeEps &&
                    other.Right <= removed.Right + EdgeEps,
                CollageMergeDirection.Down =>
                    Near(other.Top, removed.Bottom) &&
                    other.Left >= removed.Left - EdgeEps &&
                    other.Right <= removed.Right + EdgeEps,
                _ => false,
            };

            if (touches)
            {
                list.Add(i);
            }
        }

        if (list.Count == 0)
        {
            return null;
        }

        if (direction is CollageMergeDirection.Left or CollageMergeDirection.Right)
        {
            list.Sort((a, b) => cells[a].Top.CompareTo(cells[b].Top));
            double cursor = removed.Top;
            foreach (int idx in list)
            {
                if (!Near(cells[idx].Top, cursor))
                {
                    return null;
                }

                cursor = cells[idx].Bottom;
            }

            return Near(cursor, removed.Bottom) ? list : null;
        }
        else
        {
            list.Sort((a, b) => cells[a].Left.CompareTo(cells[b].Left));
            double cursor = removed.Left;
            foreach (int idx in list)
            {
                if (!Near(cells[idx].Left, cursor))
                {
                    return null;
                }

                cursor = cells[idx].Right;
            }

            return Near(cursor, removed.Right) ? list : null;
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
            if (unique.Count == 0 || System.Math.Abs(unique[^1] - v) > 1e-3)
            {
                unique.Add(v);
            }
        }

        return unique;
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

    private static (double Start, double End) GetPerpSpan(NormalizedCellSpec c, bool isVertical) =>
        isVertical ? (c.Top, c.Bottom) : (c.Left, c.Right);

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

    private static bool Near(double a, double b) => System.Math.Abs(a - b) <= EdgeEps;
}
