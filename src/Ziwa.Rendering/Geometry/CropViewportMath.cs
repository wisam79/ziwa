using SkiaSharp;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Geometry;

public static class CropViewportMath
{
    public static SKRect ComputeCoverSourceRect(
        int imageWidthPx,
        int imageHeightPx,
        double slotWidthMm,
        double slotHeightMm,
        CropSpec crop)
    {
        SourceCropRectPx rect = CropGeometryMath.ComputeCoverSourceRectPx(
            imageWidthPx,
            imageHeightPx,
            slotWidthMm,
            slotHeightMm,
            crop);
        return SKRect.Create((float)rect.Left, (float)rect.Top, (float)rect.Width, (float)rect.Height);
    }

    public static RectMm ComputeFullImageGhostRect(
        int imageWidthPx,
        int imageHeightPx,
        RectMm frameBoundsMm,
        CropSpec crop,
        bool flipHorizontal = false,
        bool flipVertical = false) =>
        CropGeometryMath.ComputeFullImageGhostRect(
            imageWidthPx,
            imageHeightPx,
            frameBoundsMm,
            crop,
            flipHorizontal,
            flipVertical);

    public static SKRect ComputeContainDestRect(
        int imageWidthPx,
        int imageHeightPx,
        double slotWidthMm,
        double slotHeightMm)
    {
        if (imageWidthPx <= 0 || imageHeightPx <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(imageWidthPx), "Image dimensions must be positive.");
        }

        if (slotWidthMm <= 0.0 || slotHeightMm <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(slotWidthMm), "Slot dimensions must be positive.");
        }

        double imageAspect = (double)imageWidthPx / imageHeightPx;
        double slotAspect = slotWidthMm / slotHeightMm;

        double destW;
        double destH;
        if (imageAspect > slotAspect)
        {
            destW = slotWidthMm;
            destH = slotWidthMm / imageAspect;
        }
        else
        {
            destH = slotHeightMm;
            destW = slotHeightMm * imageAspect;
        }

        return SKRect.Create(
            -(float)(destW * 0.5),
            -(float)(destH * 0.5),
            (float)destW,
            (float)destH);
    }
}
