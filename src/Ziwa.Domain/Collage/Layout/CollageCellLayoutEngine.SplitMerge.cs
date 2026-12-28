using System.Collections.Immutable;

namespace Ziwa.Domain.Collage;

public static partial class CollageCellLayoutEngine
{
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
}
