using System.Collections.Immutable;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Interaction;

public readonly record struct DistanceGuideSegment(
    double X1Mm,
    double Y1Mm,
    double X2Mm,
    double Y2Mm,
    double DistanceMm,
    bool IsVertical);

/// <summary>
/// حاسبة خطوط القياس الذكية بالمليمتر عند تمرير المؤشر مع <c>Alt</c>
/// بين التحديد الحالي وحواف الورقة أو أي عنصر مجاور.
/// </summary>
public static class DistanceGuideCalculator
{
    public const double MinDistanceMm = 0.1;

    public static ImmutableArray<DistanceGuideSegment> Compute(
        RectMm selectedBoundsMm,
        double pageWidthMm,
        double pageHeightMm,
        RectMm? targetBoundsMm)
    {
        if (!IsValidRect(selectedBoundsMm))
        {
            return [];
        }

        ImmutableArray<DistanceGuideSegment>.Builder builder = ImmutableArray.CreateBuilder<DistanceGuideSegment>(4);

        if (targetBoundsMm is { } target && IsValidRect(target))
        {
            bool separatedH = selectedBoundsMm.Right < target.X || target.Right < selectedBoundsMm.X;
            bool separatedV = selectedBoundsMm.Bottom < target.Y || target.Bottom < selectedBoundsMm.Y;

            if (separatedH || separatedV)
            {
                double overlapY = ComputeOverlapMidpoint(
                    selectedBoundsMm.Y, selectedBoundsMm.Bottom,
                    target.Y, target.Bottom,
                    selectedBoundsMm.CenterY);
                double overlapX = ComputeOverlapMidpoint(
                    selectedBoundsMm.X, selectedBoundsMm.Right,
                    target.X, target.Right,
                    selectedBoundsMm.CenterX);

                if (selectedBoundsMm.Right < target.X)
                {
                    AddHorizontal(builder, selectedBoundsMm.Right, target.X, overlapY);
                }
                else if (target.Right < selectedBoundsMm.X)
                {
                    AddHorizontal(builder, target.Right, selectedBoundsMm.X, overlapY);
                }

                if (selectedBoundsMm.Bottom < target.Y)
                {
                    AddVertical(builder, overlapX, selectedBoundsMm.Bottom, target.Y);
                }
                else if (target.Bottom < selectedBoundsMm.Y)
                {
                    AddVertical(builder, overlapX, target.Bottom, selectedBoundsMm.Y);
                }
            }
            else
            {
                // Overlapping or nested: measure distances between corresponding edges.
                double innerOverlapY = ComputeOverlapMidpoint(
                    selectedBoundsMm.Y, selectedBoundsMm.Bottom,
                    target.Y, target.Bottom,
                    selectedBoundsMm.CenterY);
                double innerOverlapX = ComputeOverlapMidpoint(
                    selectedBoundsMm.X, selectedBoundsMm.Right,
                    target.X, target.Right,
                    selectedBoundsMm.CenterX);

                AddHorizontal(builder, selectedBoundsMm.X, target.X, innerOverlapY);
                AddHorizontal(builder, selectedBoundsMm.Right, target.Right, innerOverlapY);
                AddVertical(builder, innerOverlapX, selectedBoundsMm.Y, target.Y);
                AddVertical(builder, innerOverlapX, selectedBoundsMm.Bottom, target.Bottom);
            }

            return builder.ToImmutable();
        }

        if (double.IsFinite(pageWidthMm) && pageWidthMm > 0.0 && double.IsFinite(pageHeightMm) && pageHeightMm > 0.0)
        {
            double cy = selectedBoundsMm.CenterY;
            double cx = selectedBoundsMm.CenterX;
            AddHorizontal(builder, 0.0, selectedBoundsMm.X, cy);
            AddHorizontal(builder, selectedBoundsMm.Right, pageWidthMm, cy);
            AddVertical(builder, cx, 0.0, selectedBoundsMm.Y);
            AddVertical(builder, cx, selectedBoundsMm.Bottom, pageHeightMm);
        }

        return builder.ToImmutable();
    }

    private static bool IsValidRect(RectMm r) =>
        double.IsFinite(r.X) &&
        double.IsFinite(r.Y) &&
        double.IsFinite(r.Width) &&
        double.IsFinite(r.Height) &&
        r.Width > 0.0 &&
        r.Height > 0.0;

    private static double ComputeOverlapMidpoint(double a0, double a1, double b0, double b1, double fallback)
    {
        double start = Math.Max(a0, b0);
        double end = Math.Min(a1, b1);
        return end >= start ? (start + end) * 0.5 : fallback;
    }

    private static void AddHorizontal(ImmutableArray<DistanceGuideSegment>.Builder builder, double xA, double xB, double y)
    {
        double dist = Math.Abs(xB - xA);
        if (double.IsFinite(dist) && double.IsFinite(y) && dist >= MinDistanceMm)
        {
            double x1 = Math.Min(xA, xB);
            double x2 = Math.Max(xA, xB);
            builder.Add(new DistanceGuideSegment(x1, y, x2, y, dist, IsVertical: false));
        }
    }

    private static void AddVertical(ImmutableArray<DistanceGuideSegment>.Builder builder, double x, double yA, double yB)
    {
        double dist = Math.Abs(yB - yA);
        if (double.IsFinite(dist) && double.IsFinite(x) && dist >= MinDistanceMm)
        {
            double y1 = Math.Min(yA, yB);
            double y2 = Math.Max(yA, yB);
            builder.Add(new DistanceGuideSegment(x, y1, x, y2, dist, IsVertical: true));
        }
    }
}
