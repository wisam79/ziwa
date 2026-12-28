using Ziwa.Domain.Math;

namespace Ziwa.Domain.Primitives;

public readonly record struct SourceCropRectPx(double Left, double Top, double Width, double Height);

public static class CropGeometryMath
{
    public const double MinZoom = 1.0;
    public const double MaxZoom = 20.0;

    public static SourceCropRectPx ComputeCoverSourceRectPx(
        int imageWidthPx,
        int imageHeightPx,
        double slotWidthMm,
        double slotHeightMm,
        CropSpec crop)
    {
        if (imageWidthPx <= 0 || imageHeightPx <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(imageWidthPx), "Image dimensions must be positive.");
        }

        if (slotWidthMm <= 0.0 || slotHeightMm <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(slotWidthMm), "Slot dimensions must be positive.");
        }

        double zoom = DomainMath.Clamp(crop.Zoom, MinZoom, MaxZoom);
        double imageAspect = (double)imageWidthPx / imageHeightPx;
        double slotAspect = slotWidthMm / slotHeightMm;

        double baseCropW;
        double baseCropH;
        if (imageAspect > slotAspect)
        {
            baseCropH = imageHeightPx;
            baseCropW = imageHeightPx * slotAspect;
        }
        else
        {
            baseCropW = imageWidthPx;
            baseCropH = imageWidthPx / slotAspect;
        }

        double cropW = baseCropW / zoom;
        double cropH = baseCropH / zoom;

        double maxPanX = System.Math.Max(0.0, (imageWidthPx - cropW) * 0.5);
        double maxPanY = System.Math.Max(0.0, (imageHeightPx - cropH) * 0.5);

        double panXFactor = DomainMath.Clamp(crop.PanX, -1.0, 1.0);
        double panYFactor = DomainMath.Clamp(crop.PanY, -1.0, 1.0);

        double centerX = (imageWidthPx * 0.5) + (panXFactor * maxPanX);
        double centerY = (imageHeightPx * 0.5) + (panYFactor * maxPanY);

        return new SourceCropRectPx(
            centerX - (cropW * 0.5),
            centerY - (cropH * 0.5),
            cropW,
            cropH);
    }

    public static RectMm ComputeFullImageGhostRect(
        int imageWidthPx,
        int imageHeightPx,
        RectMm frameBoundsMm,
        CropSpec crop,
        bool flipHorizontal = false,
        bool flipVertical = false)
    {
        SourceCropRectPx src = ComputeCoverSourceRectPx(
            imageWidthPx,
            imageHeightPx,
            frameBoundsMm.Width,
            frameBoundsMm.Height,
            crop);

        double leftVisPx = flipHorizontal
            ? imageWidthPx - (src.Left + src.Width)
            : src.Left;
        double topVisPx = flipVertical
            ? imageHeightPx - (src.Top + src.Height)
            : src.Top;

        double mmPerPxX = frameBoundsMm.Width / System.Math.Max(0.001, src.Width);
        double mmPerPxY = frameBoundsMm.Height / System.Math.Max(0.001, src.Height);

        return new RectMm(
            frameBoundsMm.X - (leftVisPx * mmPerPxX),
            frameBoundsMm.Y - (topVisPx * mmPerPxY),
            imageWidthPx * mmPerPxX,
            imageHeightPx * mmPerPxY);
    }

    public static (RectMm NextPageBoundsMm, CropSpec NextCrop) ComputeCropFrameTrim(
        RectMm originalFrameMm,
        CropSpec originalCrop,
        int imageWidthPx,
        int imageHeightPx,
        double rotationDeg,
        bool flipHorizontal,
        bool flipVertical,
        RectMm proposedLocalFrameMm,
        double minSizeMm = 4.0)
    {
        if (imageWidthPx <= 0 || imageHeightPx <= 0 ||
            originalFrameMm.Width <= 0.0 || originalFrameMm.Height <= 0.0 ||
            !double.IsFinite(proposedLocalFrameMm.X) || !double.IsFinite(proposedLocalFrameMm.Y) ||
            !double.IsFinite(proposedLocalFrameMm.Width) || !double.IsFinite(proposedLocalFrameMm.Height))
        {
            return (originalFrameMm, originalCrop);
        }

        RectMm ghostMm = ComputeFullImageGhostRect(
            imageWidthPx,
            imageHeightPx,
            originalFrameMm,
            originalCrop,
            flipHorizontal,
            flipVertical);

        double safeMinW = System.Math.Min(ghostMm.Width, System.Math.Max(minSizeMm, ghostMm.Width / MaxZoom));
        double safeMinH = System.Math.Min(ghostMm.Height, System.Math.Max(minSizeMm, ghostMm.Height / MaxZoom));

        double maxLeft = System.Math.Max(ghostMm.X, ghostMm.Right - safeMinW);
        double maxTop = System.Math.Max(ghostMm.Y, ghostMm.Bottom - safeMinH);
        double left = System.Math.Clamp(proposedLocalFrameMm.X, ghostMm.X, maxLeft);
        double top = System.Math.Clamp(proposedLocalFrameMm.Y, ghostMm.Y, maxTop);
        double minRight = System.Math.Min(ghostMm.Right, left + safeMinW);
        double minBottom = System.Math.Min(ghostMm.Bottom, top + safeMinH);
        double right = System.Math.Clamp(proposedLocalFrameMm.Right, minRight, ghostMm.Right);
        double bottom = System.Math.Clamp(proposedLocalFrameMm.Bottom, minBottom, ghostMm.Bottom);

        double newW = System.Math.Max(safeMinW, right - left);
        double newH = System.Math.Max(safeMinH, bottom - top);

        double imageAspect = (double)imageWidthPx / imageHeightPx;
        double frameAspect = newW / newH;
        double rawZoom = imageAspect > frameAspect
            ? ghostMm.Height / newH
            : ghostMm.Width / newW;
        double nextZoom = DomainMath.Clamp(rawZoom, MinZoom, MaxZoom);

        double maxPanXMm = System.Math.Max(0.0, ghostMm.Width - newW) * 0.5;
        double maxPanYMm = System.Math.Max(0.0, ghostMm.Height - newH) * 0.5;

        double visPanX = maxPanXMm > 1e-6
            ? DomainMath.Clamp(((left - ghostMm.X) / maxPanXMm) - 1.0, -1.0, 1.0)
            : 0.0;
        double visPanY = maxPanYMm > 1e-6
            ? DomainMath.Clamp(((top - ghostMm.Y) / maxPanYMm) - 1.0, -1.0, 1.0)
            : 0.0;

        double nextPanX = flipHorizontal ? -visPanX : visPanX;
        double nextPanY = flipVertical ? -visPanY : visPanY;

        double localDx = (left + (newW * 0.5)) - originalFrameMm.CenterX;
        double localDy = (top + (newH * 0.5)) - originalFrameMm.CenterY;

        double rad = rotationDeg * (System.Math.PI / 180.0);
        double cos = System.Math.Cos(rad);
        double sin = System.Math.Sin(rad);

        double pageDx = (localDx * cos) - (localDy * sin);
        double pageDy = (localDx * sin) + (localDy * cos);
        double nextPageCx = originalFrameMm.CenterX + pageDx;
        double nextPageCy = originalFrameMm.CenterY + pageDy;

        var nextPageBounds = new RectMm(
            nextPageCx - (newW * 0.5),
            nextPageCy - (newH * 0.5),
            newW,
            newH);
        var nextCrop = new CropSpec(nextZoom, nextPanX, nextPanY);
        return (nextPageBounds, nextCrop);
    }

    public static (RectMm NextPageBoundsMm, CropSpec NextCrop) ComputeAspectRatioCropFrame(
        RectMm currentFrameMm,
        CropSpec currentCrop,
        int imageWidthPx,
        int imageHeightPx,
        double rotationDeg,
        bool flipHorizontal,
        bool flipVertical,
        double targetAspectRatio,
        double minSizeMm = 4.0)
    {
        if (!double.IsFinite(targetAspectRatio) || targetAspectRatio <= 0.01 ||
            imageWidthPx <= 0 || imageHeightPx <= 0)
        {
            return (currentFrameMm, currentCrop);
        }

        double currentAspect = currentFrameMm.Width / System.Math.Max(0.001, currentFrameMm.Height);
        double targetW;
        double targetH;
        if (currentAspect > targetAspectRatio)
        {
            targetH = currentFrameMm.Height;
            targetW = targetH * targetAspectRatio;
        }
        else
        {
            targetW = currentFrameMm.Width;
            targetH = targetW / targetAspectRatio;
        }

        RectMm ghostMm = ComputeFullImageGhostRect(
            imageWidthPx,
            imageHeightPx,
            currentFrameMm,
            currentCrop,
            flipHorizontal,
            flipVertical);

        // If the centered crop is smaller than minSizeMm, expand gently within ghost bounds preserving ratio.
        if (targetW < minSizeMm || targetH < minSizeMm)
        {
            double boost = System.Math.Max(minSizeMm / System.Math.Max(0.001, targetW), minSizeMm / System.Math.Max(0.001, targetH));
            targetW *= boost;
            targetH *= boost;
            double maxFit = System.Math.Min(1.0, System.Math.Min(ghostMm.Width / targetW, ghostMm.Height / targetH));
            targetW *= maxFit;
            targetH *= maxFit;
        }

        var proposed = new RectMm(
            currentFrameMm.CenterX - (targetW * 0.5),
            currentFrameMm.CenterY - (targetH * 0.5),
            targetW,
            targetH);

        return ComputeCropFrameTrim(
            currentFrameMm,
            currentCrop,
            imageWidthPx,
            imageHeightPx,
            rotationDeg,
            flipHorizontal,
            flipVertical,
            proposed,
            minSizeMm);
    }

    public static CropSpec ComputeCursorLockedPan(
        RectMm frameBoundsMm,
        CropSpec currentCrop,
        int imageWidthPx,
        int imageHeightPx,
        double rotationDeg,
        bool flipHorizontal,
        bool flipVertical,
        double pageDxMm,
        double pageDyMm)
    {
        double localDx = pageDxMm;
        double localDy = pageDyMm;
        if (System.Math.Abs(rotationDeg) > 0.0001)
        {
            double rad = -rotationDeg * (System.Math.PI / 180.0);
            double cos = System.Math.Cos(rad);
            double sin = System.Math.Sin(rad);
            localDx = (pageDxMm * cos) - (pageDyMm * sin);
            localDy = (pageDxMm * sin) + (pageDyMm * cos);
        }

        double signX = flipHorizontal ? -1.0 : 1.0;
        double signY = flipVertical ? -1.0 : 1.0;

        if (imageWidthPx > 0 && imageHeightPx > 0 &&
            frameBoundsMm.Width > 0.0 && frameBoundsMm.Height > 0.0)
        {
            RectMm ghostMm = ComputeFullImageGhostRect(
                imageWidthPx,
                imageHeightPx,
                frameBoundsMm,
                currentCrop,
                flipHorizontal,
                flipVertical);

            double maxPanXMm = System.Math.Max(0.0, ghostMm.Width - frameBoundsMm.Width) * 0.5;
            double maxPanYMm = System.Math.Max(0.0, ghostMm.Height - frameBoundsMm.Height) * 0.5;

            double nextPanX = maxPanXMm > 1e-4
                ? DomainMath.Clamp(currentCrop.PanX - ((localDx * signX) / maxPanXMm), -1.0, 1.0)
                : currentCrop.PanX;
            double nextPanY = maxPanYMm > 1e-4
                ? DomainMath.Clamp(currentCrop.PanY - ((localDy * signY) / maxPanYMm), -1.0, 1.0)
                : currentCrop.PanY;

            return currentCrop with { PanX = nextPanX, PanY = nextPanY };
        }

        return currentCrop with
        {
            PanX = DomainMath.Clamp(currentCrop.PanX - ((localDx * signX) / System.Math.Max(1.0, frameBoundsMm.Width)), -1.0, 1.0),
            PanY = DomainMath.Clamp(currentCrop.PanY - ((localDy * signY) / System.Math.Max(1.0, frameBoundsMm.Height)), -1.0, 1.0),
        };
    }
}
