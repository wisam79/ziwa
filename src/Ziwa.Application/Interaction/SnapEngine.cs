using System.Collections.Immutable;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Interaction;

public sealed record SnapGuideLine(bool IsVertical, double PositionMm, double StartMm, double EndMm);

public sealed record SnapResult(RectMm SnappedBoundsMm, ImmutableArray<SnapGuideLine> Guides);

public static class SnapEngine
{
    public const double DefaultSnapToleranceMm = 2.0;

    public static SnapResult ComputeMoveSnap(
        RectMm candidateBounds,
        PageModel page,
        IReadOnlySet<NodeId> excludedIds,
        double toleranceMm = DefaultSnapToleranceMm,
        bool bypassSnap = false)
    {
        if (bypassSnap || toleranceMm <= 0.0)
        {
            return new SnapResult(candidateBounds, []);
        }

        List<RectMm> siblings = page.Nodes
            .Where(n => n.IsVisible && !excludedIds.Contains(n.Id))
            .Select(n => HitTestEngine.ComputeRotatedAabb(n.BoundsMm, n.RotationDeg))
            .ToList();
        if (page.CollageLayout is { Slots.IsDefaultOrEmpty: false } layout)
        {
            foreach (var slot in layout.Slots)
            {
                siblings.Add(slot.BoundsMm);
            }
        }

        List<(double Position, double Start, double End)> xTargets = BuildAxisTargets(
            page.WidthMm,
            page.HeightMm,
            page.SafeMarginMm,
            siblings,
            candidateBounds.Width,
            isVertical: true);

        List<(double Position, double Start, double End)> yTargets = BuildAxisTargets(
            page.HeightMm,
            page.WidthMm,
            page.SafeMarginMm,
            siblings,
            candidateBounds.Height,
            isVertical: false);

        (double dx, SnapGuideLine? xGuide) = FindBestAxisSnap(
            [candidateBounds.X, candidateBounds.CenterX, candidateBounds.Right],
            xTargets,
            toleranceMm,
            isVertical: true);

        (double dy, SnapGuideLine? yGuide) = FindBestAxisSnap(
            [candidateBounds.Y, candidateBounds.CenterY, candidateBounds.Bottom],
            yTargets,
            toleranceMm,
            isVertical: false);

        var snapped = candidateBounds with
        {
            X = candidateBounds.X + dx,
            Y = candidateBounds.Y + dy,
        };

        var guides = ImmutableArray.CreateBuilder<SnapGuideLine>();
        if (xGuide is not null)
        {
            double minY = Math.Min(xGuide.StartMm, snapped.Y);
            double maxY = Math.Max(xGuide.EndMm, snapped.Bottom);
            guides.Add(xGuide with { StartMm = minY, EndMm = maxY });
        }

        if (yGuide is not null)
        {
            double minX = Math.Min(yGuide.StartMm, snapped.X);
            double maxX = Math.Max(yGuide.EndMm, snapped.Right);
            guides.Add(yGuide with { StartMm = minX, EndMm = maxX });
        }

        return new SnapResult(snapped, guides.ToImmutable());
    }

    public static SnapResult ComputeResizeSnap(
        RectMm candidateBounds,
        TransformHandleKind handle,
        PageModel page,
        IReadOnlySet<NodeId> excludedIds,
        double toleranceMm = DefaultSnapToleranceMm,
        bool bypassSnap = false,
        double minSizeMm = 2.0)
    {
        if (bypassSnap || toleranceMm <= 0.0 || handle is TransformHandleKind.None or TransformHandleKind.Rotate)
        {
            return new SnapResult(candidateBounds, []);
        }

        bool movesLeft = handle is TransformHandleKind.TopLeft or TransformHandleKind.Left or TransformHandleKind.BottomLeft;
        bool movesRight = handle is TransformHandleKind.TopRight or TransformHandleKind.Right or TransformHandleKind.BottomRight;
        bool movesTop = handle is TransformHandleKind.TopLeft or TransformHandleKind.Top or TransformHandleKind.TopRight;
        bool movesBottom = handle is TransformHandleKind.BottomLeft or TransformHandleKind.Bottom or TransformHandleKind.BottomRight;

        List<RectMm> siblings = page.Nodes
            .Where(n => n.IsVisible && !excludedIds.Contains(n.Id))
            .Select(n => HitTestEngine.ComputeRotatedAabb(n.BoundsMm, n.RotationDeg))
            .ToList();
        if (page.CollageLayout is { Slots.IsDefaultOrEmpty: false } layout)
        {
            foreach (var slot in layout.Slots)
            {
                siblings.Add(slot.BoundsMm);
            }
        }

        double left = candidateBounds.X;
        double top = candidateBounds.Y;
        double right = candidateBounds.Right;
        double bottom = candidateBounds.Bottom;
        var guides = ImmutableArray.CreateBuilder<SnapGuideLine>();

        if (movesLeft || movesRight)
        {
            List<(double Position, double Start, double End)> xTargets = BuildSimpleEdgeTargets(
                page.WidthMm,
                page.HeightMm,
                page.SafeMarginMm,
                siblings,
                isVertical: true);

            double movingEdge = movesRight ? right : left;
            (double dx, SnapGuideLine? xGuide) = FindBestAxisSnap([movingEdge], xTargets, toleranceMm, isVertical: true);
            if (xGuide is not null)
            {
                if (movesRight)
                {
                    double snappedRight = right + dx;
                    if (snappedRight - left >= minSizeMm)
                    {
                        right = snappedRight;
                        guides.Add(xGuide with
                        {
                            StartMm = Math.Min(xGuide.StartMm, top),
                            EndMm = Math.Max(xGuide.EndMm, bottom),
                        });
                    }
                }
                else
                {
                    double snappedLeft = left + dx;
                    if (right - snappedLeft >= minSizeMm)
                    {
                        left = snappedLeft;
                        guides.Add(xGuide with
                        {
                            StartMm = Math.Min(xGuide.StartMm, top),
                            EndMm = Math.Max(xGuide.EndMm, bottom),
                        });
                    }
                }
            }
        }

        if (movesTop || movesBottom)
        {
            List<(double Position, double Start, double End)> yTargets = BuildSimpleEdgeTargets(
                page.HeightMm,
                page.WidthMm,
                page.SafeMarginMm,
                siblings,
                isVertical: false);

            double movingEdge = movesBottom ? bottom : top;
            (double dy, SnapGuideLine? yGuide) = FindBestAxisSnap([movingEdge], yTargets, toleranceMm, isVertical: false);
            if (yGuide is not null)
            {
                if (movesBottom)
                {
                    double snappedBottom = bottom + dy;
                    if (snappedBottom - top >= minSizeMm)
                    {
                        bottom = snappedBottom;
                        guides.Add(yGuide with
                        {
                            StartMm = Math.Min(yGuide.StartMm, left),
                            EndMm = Math.Max(yGuide.EndMm, right),
                        });
                    }
                }
                else
                {
                    double snappedTop = top + dy;
                    if (bottom - snappedTop >= minSizeMm)
                    {
                        top = snappedTop;
                        guides.Add(yGuide with
                        {
                            StartMm = Math.Min(yGuide.StartMm, left),
                            EndMm = Math.Max(yGuide.EndMm, right),
                        });
                    }
                }
            }
        }

        return new SnapResult(
            new RectMm(left, top, Math.Max(minSizeMm, right - left), Math.Max(minSizeMm, bottom - top)),
            guides.ToImmutable());
    }

    private static List<(double Position, double Start, double End)> BuildSimpleEdgeTargets(
        double primaryPageLength,
        double crossPageLength,
        double safeMarginMm,
        List<RectMm> siblings,
        bool isVertical)
    {
        var targets = new List<(double Position, double Start, double End)>
        {
            (0.0, 0.0, crossPageLength),
            (primaryPageLength * 0.5, 0.0, crossPageLength),
            (primaryPageLength, 0.0, crossPageLength),
        };

        if (safeMarginMm > 0.0 && (safeMarginMm * 2.0) < primaryPageLength)
        {
            targets.Add((safeMarginMm, safeMarginMm, crossPageLength - safeMarginMm));
            targets.Add((primaryPageLength - safeMarginMm, safeMarginMm, crossPageLength - safeMarginMm));
        }

        foreach (RectMm s in siblings)
        {
            double p0 = isVertical ? s.X : s.Y;
            double pc = isVertical ? s.CenterX : s.CenterY;
            double p1 = isVertical ? s.Right : s.Bottom;
            double c0 = isVertical ? s.Y : s.X;
            double c1 = isVertical ? s.Bottom : s.Right;

            targets.Add((p0, c0, c1));
            targets.Add((pc, c0, c1));
            targets.Add((p1, c0, c1));
        }

        return targets;
    }

    private static List<(double Position, double Start, double End)> BuildAxisTargets(
        double primaryPageLength,
        double crossPageLength,
        double safeMarginMm,
        List<RectMm> siblings,
        double candidateSpan,
        bool isVertical)
    {
        List<(double Position, double Start, double End)> targets = BuildSimpleEdgeTargets(
            primaryPageLength,
            crossPageLength,
            safeMarginMm,
            siblings,
            isVertical);

        // Equal-spacing targets between ordered pairs of siblings
        if (siblings.Count >= 2)
        {
            List<RectMm> ordered = siblings
                .OrderBy(s => isVertical ? s.X : s.Y)
                .ToList();

            for (int i = 0; i < ordered.Count - 1; i++)
            {
                RectMm a = ordered[i];
                RectMm b = ordered[i + 1];
                double aStart = isVertical ? a.X : a.Y;
                double aEnd = isVertical ? a.Right : a.Bottom;
                double bStart = isVertical ? b.X : b.Y;
                double bEnd = isVertical ? b.Right : b.Bottom;
                double gap = bStart - aEnd;
                if (gap <= 0.5)
                {
                    continue;
                }

                double crossMin = isVertical ? Math.Min(a.Y, b.Y) : Math.Min(a.X, b.X);
                double crossMax = isVertical ? Math.Max(a.Bottom, b.Bottom) : Math.Max(a.Right, b.Right);

                // Candidate placed after B with equal gap: candidate.Start == bEnd + gap
                targets.Add((bEnd + gap, crossMin, crossMax));
                // Candidate placed before A with equal gap: candidate.End == aStart - gap
                targets.Add((aStart - gap, crossMin, crossMax));
                // Candidate centered inside gap (if wide enough)
                if (gap >= candidateSpan)
                {
                    targets.Add(((aEnd + bStart) * 0.5, crossMin, crossMax));
                }
            }
        }

        return targets;
    }

    private static (double Delta, SnapGuideLine? Guide) FindBestAxisSnap(
        ReadOnlySpan<double> candidatePoints,
        List<(double Position, double Start, double End)> targets,
        double toleranceMm,
        bool isVertical)
    {
        double bestAbs = toleranceMm + 0.0001;
        double bestDelta = 0.0;
        SnapGuideLine? bestGuide = null;

        foreach ((double targetPos, double start, double end) in targets)
        {
            foreach (double cand in candidatePoints)
            {
                double delta = targetPos - cand;
                double abs = Math.Abs(delta);
                if (abs <= toleranceMm && abs < bestAbs)
                {
                    bestAbs = abs;
                    bestDelta = delta;
                    bestGuide = new SnapGuideLine(isVertical, targetPos, start, end);
                }
            }
        }

        return (bestDelta, bestGuide);
    }
}
