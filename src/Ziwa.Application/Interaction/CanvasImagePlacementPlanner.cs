using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Interaction;

public static class CanvasImagePlacementPlanner
{
    public static RectMm ComputeProportionalPlacementBounds(
        PageModel page,
        int widthPx,
        int heightPx,
        (double XMm, double YMm)? anchorMm = null,
        int batchIndex = 0,
        int batchCount = 1)
    {
        ArgumentNullException.ThrowIfNull(page);

        double aspect = widthPx > 0 && heightPx > 0
            ? (double)widthPx / heightPx
            : 1.0;

        double maxW = Math.Max(16.0, page.WidthMm - 16.0);
        double maxH = Math.Max(16.0, page.HeightMm - 16.0);

        // Aim for ~45% of the limiting page dimension while strictly preserving natural aspect ratio.
        double targetW = Math.Max(20.0, page.WidthMm * 0.45);
        double targetH = targetW / Math.Max(0.1, aspect);

        if (targetH > page.HeightMm * 0.45 && page.HeightMm * 0.45 >= 20.0)
        {
            targetH = page.HeightMm * 0.45;
            targetW = targetH * aspect;
        }

        double fitScale = Math.Min(1.0, Math.Min(maxW / Math.Max(1.0, targetW), maxH / Math.Max(1.0, targetH)));
        targetW = Math.Max(10.0, targetW * fitScale);
        targetH = Math.Max(10.0, targetH * fitScale);

        double baseX = anchorMm is { } a
            ? a.XMm - (targetW * 0.5)
            : (page.WidthMm - targetW) * 0.5;
        double baseY = anchorMm is { } b
            ? b.YMm - (targetH * 0.5)
            : (page.HeightMm - targetH) * 0.5;

        if (batchCount > 1)
        {
            double stepMm = Math.Min(10.0, Math.Max(4.0, Math.Min(page.WidthMm, page.HeightMm) * 0.05));
            double offset = (batchIndex - ((batchCount - 1) * 0.5)) * stepMm;
            baseX += offset;
            baseY += offset;
        }

        double minMarginX = Math.Min(4.0, Math.Max(0.0, (page.WidthMm - targetW) * 0.5));
        double minMarginY = Math.Min(4.0, Math.Max(0.0, (page.HeightMm - targetH) * 0.5));
        double clampedX = Math.Clamp(baseX, minMarginX, Math.Max(minMarginX, page.WidthMm - targetW - minMarginX));
        double clampedY = Math.Clamp(baseY, minMarginY, Math.Max(minMarginY, page.HeightMm - targetH - minMarginY));

        return new RectMm(clampedX, clampedY, targetW, targetH);
    }
}
