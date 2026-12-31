using Clipper2Lib;
using SkiaSharp;
using Ziwa.Domain.Models;
using Ziwa.Rendering.Ai;

namespace Ziwa.Rendering.Geometry;

internal static class AlphaContourTracer
{
    private const int MaxWorkingEdgePx = 220;
    private const byte AlphaThreshold = 32;

    public static Paths64? TryTraceVisibleAlphaContourMm(SKImage image, ImageNode node)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(node);

        int srcW = image.Width;
        int srcH = image.Height;
        if (srcW <= 1 || srcH <= 1)
        {
            return null;
        }

        SKRect srcRect = CropViewportMath.ComputeCoverSourceRect(
            srcW,
            srcH,
            node.BoundsMm.Width,
            node.BoundsMm.Height,
            node.Crop);

        double maxDim = Math.Max(node.BoundsMm.Width, node.BoundsMm.Height);
        double scaleToGrid = maxDim > 0.001 ? MaxWorkingEdgePx / maxDim : 1.0;
        int gridW = Math.Clamp((int)Math.Round(node.BoundsMm.Width * scaleToGrid), 16, MaxWorkingEdgePx);
        int gridH = Math.Clamp((int)Math.Round(node.BoundsMm.Height * scaleToGrid), 16, MaxWorkingEdgePx);

        using var bitmap = new SKBitmap(new SKImageInfo(gridW, gridH, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);

            var destRect = SKRect.Create(0, 0, gridW, gridH);
            using SKPath maskPath = MaskPathBuilder.BuildMaskPath(
                node.Mask,
                destRect,
                node.CornerRadiusMm * (gridW / Math.Max(0.001, node.BoundsMm.Width)));
            canvas.ClipPath(maskPath, SKClipOperation.Intersect, antialias: false);

            SKRect drawRect = destRect;
            if (node.FlipHorizontal || node.FlipVertical)
            {
                canvas.Translate(destRect.MidX, destRect.MidY);
                canvas.Scale(node.FlipHorizontal ? -1f : 1f, node.FlipVertical ? -1f : 1f);
                drawRect = SKRect.Create(-destRect.Width * 0.5f, -destRect.Height * 0.5f, destRect.Width, destRect.Height);
            }

            using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.Low };
            canvas.DrawImage(image, srcRect, drawRect, paint);
        }

        byte[] rgba = new byte[checked(gridW * gridH * 4)];
        AlphaMaskCompositor.ReadRgbaPixels(bitmap, rgba);

        bool hasTransparent = false;
        bool hasOpaque = false;
        bool[] mask = new bool[gridW * gridH];
        for (int i = 0; i < mask.Length; i++)
        {
            byte a = rgba[(i * 4) + 3];
            if (a >= AlphaThreshold)
            {
                mask[i] = true;
                hasOpaque = true;
            }

            if (a < 240)
            {
                hasTransparent = true;
            }
        }

        if (!hasTransparent || !hasOpaque)
        {
            return null;
        }

        // Convert horizontal opaque spans (run-length rectangles) into exact Clipper2 Union!
        // This guarantees watertight, hole-safe, multi-island contours with zero tracing edge bugs.
        var spanRects = new Paths64();
        double mmPerCellX = node.BoundsMm.Width / gridW;
        double mmPerCellY = node.BoundsMm.Height / gridH;
        double originX = node.BoundsMm.X;
        double originY = node.BoundsMm.Y;

        for (int y = 0; y < gridH; y++)
        {
            int rowStart = y * gridW;
            int x = 0;
            while (x < gridW)
            {
                if (!mask[rowStart + x])
                {
                    x++;
                    continue;
                }

                int runStart = x;
                while (x < gridW && mask[rowStart + x])
                {
                    x++;
                }

                long left = (long)Math.Round((originX + (runStart * mmPerCellX)) * ClipperPathBridge.FixedScale);
                long right = (long)Math.Round((originX + (x * mmPerCellX)) * ClipperPathBridge.FixedScale);
                long top = (long)Math.Round((originY + (y * mmPerCellY)) * ClipperPathBridge.FixedScale);
                long bottom = (long)Math.Round((originY + ((y + 1) * mmPerCellY)) * ClipperPathBridge.FixedScale);
                spanRects.Add(new Path64
                {
                    new Point64(left, top),
                    new Point64(right, top),
                    new Point64(right, bottom),
                    new Point64(left, bottom),
                });
            }
        }

        if (spanRects.Count == 0)
        {
            return null;
        }

        // Union adjacent scanline spans and smooth staircase steps using slight epsilon simplification.
        Paths64 unioned = Clipper.Union(spanRects, FillRule.NonZero);
        double smoothEpsilon = Math.Max(mmPerCellX, mmPerCellY) * 0.72 * ClipperPathBridge.FixedScale;
        return Clipper.SimplifyPaths(unioned, epsilon: smoothEpsilon);
    }
}
