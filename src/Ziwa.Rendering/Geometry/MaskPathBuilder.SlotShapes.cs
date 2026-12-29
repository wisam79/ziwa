using SkiaSharp;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Geometry;

public static partial class MaskPathBuilder
{
    public static SKPath BuildSlotMaskPath(CollageSlot slot, SKRect bounds, double? cornerRadiusOverrideMm = null)
    {
        ArgumentNullException.ThrowIfNull(slot);
        double effectiveCorner = cornerRadiusOverrideMm ?? slot.CornerRadiusMm;
        CornerRadiiMm? customCorners = cornerRadiusOverrideMm is { } ov && slot.CustomCornerRadii is { } cr
            ? new CornerRadiiMm(
                System.Math.Min(cr.TopLeft, ov > 0 ? ov : cr.TopLeft),
                System.Math.Min(cr.TopRight, ov > 0 ? ov : cr.TopRight),
                System.Math.Min(cr.BottomRight, ov > 0 ? ov : cr.BottomRight),
                System.Math.Min(cr.BottomLeft, ov > 0 ? ov : cr.BottomLeft))
            : slot.CustomCornerRadii;

        return BuildShapeKindPath(slot.Shape, slot.Mask, bounds, effectiveCorner, customCorners);
    }

    public static SKPath BuildShapeKindPath(
        CollageSlotShapeKind shape,
        MaskShapeKind fallbackMask,
        SKRect bounds,
        double cornerRadiusMm = 0.0,
        CornerRadiiMm? customCorners = null)
    {
        if (shape == CollageSlotShapeKind.InheritMask)
        {
            if (fallbackMask == MaskShapeKind.None && customCorners is { IsZero: false } cc)
            {
                var customPath = new SKPath();
                float maxR = System.Math.Min(bounds.Width, bounds.Height) * 0.5f;
                using var rr = new SKRoundRect();
                rr.SetRectRadii(
                    bounds,
                    [
                        new SKPoint(System.Math.Clamp((float)cc.TopLeft, 0f, maxR), System.Math.Clamp((float)cc.TopLeft, 0f, maxR)),
                        new SKPoint(System.Math.Clamp((float)cc.TopRight, 0f, maxR), System.Math.Clamp((float)cc.TopRight, 0f, maxR)),
                        new SKPoint(System.Math.Clamp((float)cc.BottomRight, 0f, maxR), System.Math.Clamp((float)cc.BottomRight, 0f, maxR)),
                        new SKPoint(System.Math.Clamp((float)cc.BottomLeft, 0f, maxR), System.Math.Clamp((float)cc.BottomLeft, 0f, maxR)),
                    ]);
                customPath.AddRoundRect(rr);
                return customPath;
            }

            return BuildMaskPath(fallbackMask, bounds, cornerRadiusMm);
        }

        var path = new SKPath();
        float l = bounds.Left;
        float t = bounds.Top;
        float r = bounds.Right;
        float b = bounds.Bottom;
        float w = bounds.Width;
        float h = bounds.Height;
        float minDim = System.Math.Min(w, h);

        switch (shape)
        {
            case CollageSlotShapeKind.Pill:
                {
                    float rad = minDim * 0.5f;
                    using var rr = new SKRoundRect(bounds, rad, rad);
                    path.AddRoundRect(rr);
                    return path;
                }

            case CollageSlotShapeKind.Squircle:
                {
                    float rad = minDim * 0.28f;
                    using var rr = new SKRoundRect(bounds, rad, rad);
                    path.AddRoundRect(rr);
                    return path;
                }

            case CollageSlotShapeKind.Chamfer:
                {
                    float c = minDim * 0.16f;
                    path.MoveTo(l + c, t);
                    path.LineTo(r - c, t);
                    path.LineTo(r, t + c);
                    path.LineTo(r, b - c);
                    path.LineTo(r - c, b);
                    path.LineTo(l + c, b);
                    path.LineTo(l, b - c);
                    path.LineTo(l, t + c);
                    path.Close();
                    return path;
                }

            case CollageSlotShapeKind.Notched:
                {
                    float n = minDim * 0.13f;
                    path.MoveTo(l + n, t);
                    path.LineTo(r - n, t);
                    path.ArcTo(SKRect.Create(r - n, t - n, n * 2f, n * 2f), 180f, -90f, forceMoveTo: false);
                    path.LineTo(r, b - n);
                    path.ArcTo(SKRect.Create(r - n, b - n, n * 2f, n * 2f), -90f, -90f, forceMoveTo: false);
                    path.LineTo(l + n, b);
                    path.ArcTo(SKRect.Create(l - n, b - n, n * 2f, n * 2f), 0f, -90f, forceMoveTo: false);
                    path.LineTo(l, t + n);
                    path.ArcTo(SKRect.Create(l - n, t - n, n * 2f, n * 2f), 90f, -90f, forceMoveTo: false);
                    path.Close();
                    return path;
                }

            case CollageSlotShapeKind.Octagon:
                AddRegularPolygon(path, bounds, sides: 8, startAngleDeg: -22.5);
                return path;

            case CollageSlotShapeKind.Pentagon:
                AddRegularPolygon(path, bounds, sides: 5, startAngleDeg: -90.0);
                return path;

            case CollageSlotShapeKind.Triangle:
                path.MoveTo(bounds.MidX, t);
                path.LineTo(r, b);
                path.LineTo(l, b);
                path.Close();
                return path;

            case CollageSlotShapeKind.Shield:
                return BuildShieldPath(bounds);

            case CollageSlotShapeKind.Teardrop:
                {
                    float rad = minDim * 0.48f;
                    using var rr = new SKRoundRect();
                    rr.SetRectRadii(
                        bounds,
                        [
                            new SKPoint(0f, 0f),
                            new SKPoint(rad, rad),
                            new SKPoint(rad, rad),
                            new SKPoint(rad, rad),
                        ]);
                    path.AddRoundRect(rr);
                    return path;
                }

            case CollageSlotShapeKind.Leaf:
                {
                    float rad = minDim * 0.45f;
                    using var rr = new SKRoundRect();
                    rr.SetRectRadii(
                        bounds,
                        [
                            new SKPoint(rad, rad),
                            new SKPoint(0f, 0f),
                            new SKPoint(rad, rad),
                            new SKPoint(0f, 0f),
                        ]);
                    path.AddRoundRect(rr);
                    return path;
                }

            case CollageSlotShapeKind.SlantedRight:
                {
                    float skew = w * 0.14f;
                    path.MoveTo(l + skew, t);
                    path.LineTo(r, t);
                    path.LineTo(r - skew, b);
                    path.LineTo(l, b);
                    path.Close();
                    return path;
                }

            case CollageSlotShapeKind.SlantedLeft:
                {
                    float skew = w * 0.14f;
                    path.MoveTo(l, t);
                    path.LineTo(r - skew, t);
                    path.LineTo(r, b);
                    path.LineTo(l + skew, b);
                    path.Close();
                    return path;
                }

            case CollageSlotShapeKind.WaveTopBottom:
                {
                    float amp = h * 0.09f;
                    path.MoveTo(l, t + amp);
                    path.CubicTo(l + (w * 0.30f), t - (amp * 0.5f), l + (w * 0.70f), t + (amp * 2.2f), r, t + amp);
                    path.LineTo(r, b - amp);
                    path.CubicTo(l + (w * 0.70f), b + (amp * 0.5f), l + (w * 0.30f), b - (amp * 2.2f), l, b - amp);
                    path.Close();
                    return path;
                }

            case CollageSlotShapeKind.BlobOrganic:
                {
                    path.MoveTo(l + (w * 0.50f), t + (h * 0.02f));
                    path.CubicTo(l + (w * 0.88f), t + (h * 0.01f), r, t + (h * 0.25f), r - (w * 0.03f), t + (h * 0.52f));
                    path.CubicTo(r - (w * 0.06f), t + (h * 0.82f), l + (w * 0.75f), b, l + (w * 0.46f), b - (h * 0.02f));
                    path.CubicTo(l + (w * 0.16f), b - (h * 0.04f), l, t + (h * 0.74f), l + (w * 0.03f), t + (h * 0.46f));
                    path.CubicTo(l + (w * 0.06f), t + (h * 0.18f), l + (w * 0.22f), t + (h * 0.03f), l + (w * 0.50f), t + (h * 0.02f));
                    path.Close();
                    return path;
                }

            default:
                return BuildMaskPath(fallbackMask, bounds, cornerRadiusMm);
        }
    }
}
