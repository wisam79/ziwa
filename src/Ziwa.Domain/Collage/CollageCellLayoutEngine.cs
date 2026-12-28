using System.Collections.Immutable;

namespace Ziwa.Domain.Collage;

/// <summary>محرك عمليات البنية الحية لخلايا الكولاج: التقسيم، الدمج، الحذف، سحب الفواصل، الموازنة، والقلب.</summary>
public static partial class CollageCellLayoutEngine
{
    public const int MaxCustomCells = 64;
    private const double EdgeEps = 1e-4;
    private const double SnapThresholdNorm = 0.015;
    private const double MinSplitFraction = 0.04;

    private static readonly double[] StandardSnapFractions = [0.25, 1.0 / 3.0, 0.5, 2.0 / 3.0, 0.75];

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

    private static bool Near(double a, double b) => System.Math.Abs(a - b) <= EdgeEps;
}
