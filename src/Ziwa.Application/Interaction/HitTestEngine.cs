using System.Collections.Immutable;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Interaction;

public enum TransformHandleKind
{
    None,
    TopLeft,
    Top,
    TopRight,
    Right,
    BottomRight,
    Bottom,
    BottomLeft,
    Left,
    Rotate,
}

public readonly record struct HandlePointMm(TransformHandleKind Kind, double XMm, double YMm);

public readonly record struct SelectionBoundsInfo(RectMm BoundsMm, double RotationDeg, bool HasSelection);

public static class HitTestEngine
{
    public static SceneNode? HitTestTopmostNode(PageModel page, double xMm, double yMm)
    {
        if (page.Nodes.IsDefaultOrEmpty)
        {
            return null;
        }

        for (int i = page.Nodes.Length - 1; i >= 0; i--)
        {
            SceneNode node = page.Nodes[i];
            if (!node.IsVisible || node.IsLocked)
            {
                continue;
            }

            if (HitTestNodeBounds(node, xMm, yMm))
            {
                return node;
            }
        }

        return null;
    }

    public static SelectionBoundsInfo ComputeSelectionBounds(PageModel page, ImmutableArray<NodeId> selectedIds)
    {
        if (selectedIds.IsDefaultOrEmpty || page.Nodes.IsDefaultOrEmpty)
        {
            return new SelectionBoundsInfo(default, 0.0, false);
        }

        if (selectedIds.Length == 1)
        {
            NodeId targetId = selectedIds[0];
            ImmutableArray<SceneNode> nodes = page.Nodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                SceneNode n = nodes[i];
                if (n.Id == targetId && n.IsVisible)
                {
                    return new SelectionBoundsInfo(n.BoundsMm, n.RotationDeg, true);
                }
            }

            return new SelectionBoundsInfo(default, 0.0, false);
        }

        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        int matchCount = 0;
        SceneNode? singleMatch = null;

        ImmutableArray<SceneNode> allNodes = page.Nodes;
        for (int i = 0; i < allNodes.Length; i++)
        {
            SceneNode node = allNodes[i];
            if (!node.IsVisible || !ContainsNodeId(selectedIds, node.Id))
            {
                continue;
            }

            matchCount++;
            if (matchCount == 1)
            {
                singleMatch = node;
            }

            RectMm aabb = ComputeRotatedAabb(node.BoundsMm, node.RotationDeg);
            minX = Math.Min(minX, aabb.X);
            minY = Math.Min(minY, aabb.Y);
            maxX = Math.Max(maxX, aabb.Right);
            maxY = Math.Max(maxY, aabb.Bottom);
        }

        if (matchCount == 0)
        {
            return new SelectionBoundsInfo(default, 0.0, false);
        }

        if (matchCount == 1 && singleMatch is not null)
        {
            return new SelectionBoundsInfo(singleMatch.BoundsMm, singleMatch.RotationDeg, true);
        }

        return new SelectionBoundsInfo(new RectMm(minX, minY, maxX - minX, maxY - minY), 0.0, true);
    }

    private static bool ContainsNodeId(ImmutableArray<NodeId> ids, NodeId target)
    {
        for (int i = 0; i < ids.Length; i++)
        {
            if (ids[i] == target)
            {
                return true;
            }
        }

        return false;
    }

    public static HandlePointMm[] GetHandleLocationsMm(
        RectMm bounds,
        double rotationDeg,
        double rotateHandleOffsetMm)
    {
        double cx = bounds.CenterX;
        double cy = bounds.CenterY;
        var result = new HandlePointMm[HandleOrder.Length];
        for (int i = 0; i < HandleOrder.Length; i++)
        {
            TransformHandleKind kind = HandleOrder[i];
            (double lx, double ly) = GetLocalHandlePoint(kind, bounds, rotateHandleOffsetMm);
            (double wx, double wy) = RotatePoint(lx, ly, cx, cy, rotationDeg);
            result[i] = new HandlePointMm(kind, wx, wy);
        }

        return result;
    }

    public static TransformHandleKind HitTestHandles(
        RectMm selectionBounds,
        double rotationDeg,
        double xMm,
        double yMm,
        double handleToleranceMm,
        double rotateHandleOffsetMm)
    {
        double cx = selectionBounds.CenterX;
        double cy = selectionBounds.CenterY;
        (double lx, double ly) = RotatePoint(xMm, yMm, cx, cy, -rotationDeg);
        double tolSq = handleToleranceMm * handleToleranceMm;

        for (int i = 0; i < HandleOrder.Length; i++)
        {
            TransformHandleKind kind = HandleOrder[i];
            (double hx, double hy) = GetLocalHandlePoint(kind, selectionBounds, rotateHandleOffsetMm);
            if (IsWithinSq(lx, ly, hx, hy, tolSq))
            {
                return kind;
            }
        }

        return TransformHandleKind.None;
    }

    private static readonly TransformHandleKind[] HandleOrder =
    [
        TransformHandleKind.Rotate,
        TransformHandleKind.TopLeft,
        TransformHandleKind.Top,
        TransformHandleKind.TopRight,
        TransformHandleKind.Right,
        TransformHandleKind.BottomRight,
        TransformHandleKind.Bottom,
        TransformHandleKind.BottomLeft,
        TransformHandleKind.Left,
    ];

    private static (double X, double Y) GetLocalHandlePoint(
        TransformHandleKind kind,
        RectMm bounds,
        double rotateHandleOffsetMm) => kind switch
        {
            TransformHandleKind.Rotate => (bounds.CenterX, bounds.Y - rotateHandleOffsetMm),
            TransformHandleKind.TopLeft => (bounds.X, bounds.Y),
            TransformHandleKind.Top => (bounds.CenterX, bounds.Y),
            TransformHandleKind.TopRight => (bounds.Right, bounds.Y),
            TransformHandleKind.Right => (bounds.Right, bounds.CenterY),
            TransformHandleKind.BottomRight => (bounds.Right, bounds.Bottom),
            TransformHandleKind.Bottom => (bounds.CenterX, bounds.Bottom),
            TransformHandleKind.BottomLeft => (bounds.X, bounds.Bottom),
            TransformHandleKind.Left => (bounds.X, bounds.CenterY),
            _ => (double.NaN, double.NaN),
        };

    private static bool IsWithinSq(double x, double y, double hx, double hy, double tolSq)
    {
        double dx = x - hx;
        double dy = y - hy;
        return ((dx * dx) + (dy * dy)) <= tolSq;
    }

    public static ImmutableArray<NodeId> HitTestMarquee(PageModel page, RectMm marqueeMm)
    {
        if (page.Nodes.IsDefaultOrEmpty)
        {
            return [];
        }

        RectMm norm = NormalizeRect(marqueeMm);
        var hits = ImmutableArray.CreateBuilder<NodeId>();

        foreach (SceneNode node in page.Nodes)
        {
            if (!node.IsVisible || node.IsLocked)
            {
                continue;
            }

            RectMm aabb = ComputeRotatedAabb(node.BoundsMm, node.RotationDeg);
            if (Intersects(norm, aabb))
            {
                hits.Add(node.Id);
            }
        }

        return hits.ToImmutable();
    }

    public static RectMm ComputeRotatedAabb(RectMm bounds, double rotationDeg)
    {
        if (Math.Abs(rotationDeg) < 0.0001)
        {
            return bounds;
        }

        double cx = bounds.CenterX;
        double cy = bounds.CenterY;
        (double x1, double y1) = RotatePoint(bounds.X, bounds.Y, cx, cy, rotationDeg);
        (double x2, double y2) = RotatePoint(bounds.Right, bounds.Y, cx, cy, rotationDeg);
        (double x3, double y3) = RotatePoint(bounds.Right, bounds.Bottom, cx, cy, rotationDeg);
        (double x4, double y4) = RotatePoint(bounds.X, bounds.Bottom, cx, cy, rotationDeg);

        double minX = Math.Min(Math.Min(x1, x2), Math.Min(x3, x4));
        double minY = Math.Min(Math.Min(y1, y2), Math.Min(y3, y4));
        double maxX = Math.Max(Math.Max(x1, x2), Math.Max(x3, x4));
        double maxY = Math.Max(Math.Max(y1, y2), Math.Max(y3, y4));
        return new RectMm(minX, minY, maxX - minX, maxY - minY);
    }

    public static (double X, double Y) RotatePoint(double px, double py, double cx, double cy, double angleDeg)
    {
        if (Math.Abs(angleDeg) < 0.0001)
        {
            return (px, py);
        }

        double rad = angleDeg * Math.PI / 180.0;
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);
        double dx = px - cx;
        double dy = py - cy;
        return (cx + (dx * cos) - (dy * sin), cy + (dx * sin) + (dy * cos));
    }

    private static bool HitTestNodeBounds(SceneNode node, double xMm, double yMm)
    {
        (double lx, double ly) = RotatePoint(xMm, yMm, node.BoundsMm.CenterX, node.BoundsMm.CenterY, -node.RotationDeg);
        double pad = node is ShapeNode { Kind: ShapeKind.Line } ? 2.0 : 0.0;
        return lx >= node.BoundsMm.X - pad &&
               lx <= node.BoundsMm.Right + pad &&
               ly >= node.BoundsMm.Y - pad &&
               ly <= node.BoundsMm.Bottom + pad;
    }

    private static RectMm NormalizeRect(RectMm r)
    {
        double x = r.Width < 0 ? r.X + r.Width : r.X;
        double y = r.Height < 0 ? r.Y + r.Height : r.Y;
        return new RectMm(x, y, Math.Abs(r.Width), Math.Abs(r.Height));
    }

    private static bool Intersects(RectMm a, RectMm b)
    {
        return a.X <= b.Right && a.Right >= b.X && a.Y <= b.Bottom && a.Bottom >= b.Y;
    }
}
