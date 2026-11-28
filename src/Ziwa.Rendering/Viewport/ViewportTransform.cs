using Ziwa.Domain.Math;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Viewport;

public readonly record struct ViewportTransform(
    double Zoom,
    double PanXDip,
    double PanYDip,
    double DpiScale = 1.0)
{
    public const double BaseDipPerInch = 96.0;
    public const double MinZoom = 0.1;
    public const double MaxZoom = 16.0;

    public double DipPerMm => (BaseDipPerInch / DomainMath.MmPerInch) * Zoom;

    public double DevicePixelsPerMm => DipPerMm * DpiScale;

    public (double XDip, double YDip) PageMmToDip(double xMm, double yMm)
    {
        double scale = DipPerMm;
        return (PanXDip + (xMm * scale), PanYDip + (yMm * scale));
    }

    public (double XMm, double YMm) DipToPageMm(double xDip, double yDip)
    {
        double scale = DipPerMm;
        return ((xDip - PanXDip) / scale, (yDip - PanYDip) / scale);
    }

    public static ViewportTransform FitPage(
        double viewportWidthDip,
        double viewportHeightDip,
        double pageWidthMm,
        double pageHeightMm,
        double paddingDip = 32.0,
        double dpiScale = 1.0)
    {
        if (viewportWidthDip <= 0.0 || viewportHeightDip <= 0.0 || pageWidthMm <= 0.0 || pageHeightMm <= 0.0)
        {
            return new ViewportTransform(1.0, paddingDip, paddingDip, dpiScale);
        }

        double availableW = Math.Max(40.0, viewportWidthDip - (paddingDip * 2.0));
        double availableH = Math.Max(40.0, viewportHeightDip - (paddingDip * 2.0));

        double baseDipPerMm = BaseDipPerInch / DomainMath.MmPerInch;
        double pageBaseW = pageWidthMm * baseDipPerMm;
        double pageBaseH = pageHeightMm * baseDipPerMm;

        double fitZoom = DomainMath.Clamp(Math.Min(availableW / pageBaseW, availableH / pageBaseH), MinZoom, MaxZoom);
        double scaledW = pageBaseW * fitZoom;
        double scaledH = pageBaseH * fitZoom;

        double panX = (viewportWidthDip - scaledW) * 0.5;
        double panY = (viewportHeightDip - scaledH) * 0.5;
        return new ViewportTransform(fitZoom, panX, panY, dpiScale);
    }

    public ViewportTransform ZoomAroundCursor(double cursorXDip, double cursorYDip, double targetZoom)
    {
        double clampedZoom = DomainMath.Clamp(targetZoom, MinZoom, MaxZoom);
        (double anchorXMm, double anchorYMm) = DipToPageMm(cursorXDip, cursorYDip);
        double newScale = (BaseDipPerInch / DomainMath.MmPerInch) * clampedZoom;
        double newPanX = cursorXDip - (anchorXMm * newScale);
        double newPanY = cursorYDip - (anchorYMm * newScale);
        return this with { Zoom = clampedZoom, PanXDip = newPanX, PanYDip = newPanY };
    }

    public ViewportTransform ZoomAroundCenter(
        double viewportWidthDip,
        double viewportHeightDip,
        double targetZoom)
    {
        double cx = viewportWidthDip > 0.0 ? viewportWidthDip * 0.5 : 400.0;
        double cy = viewportHeightDip > 0.0 ? viewportHeightDip * 0.5 : 300.0;
        return ZoomAroundCursor(cx, cy, targetZoom);
    }

    public static ViewportTransform CenterAtActualSize(
        double viewportWidthDip,
        double viewportHeightDip,
        double pageWidthMm,
        double pageHeightMm,
        double dpiScale = 1.0)
    {
        if (viewportWidthDip <= 0.0 || viewportHeightDip <= 0.0 || pageWidthMm <= 0.0 || pageHeightMm <= 0.0)
        {
            return new ViewportTransform(1.0, 32.0, 32.0, dpiScale);
        }

        double baseDipPerMm = BaseDipPerInch / DomainMath.MmPerInch;
        double pageW = pageWidthMm * baseDipPerMm;
        double pageH = pageHeightMm * baseDipPerMm;
        double panX = (viewportWidthDip - pageW) * 0.5;
        double panY = (viewportHeightDip - pageH) * 0.5;
        return new ViewportTransform(1.0, panX, panY, dpiScale);
    }

    public static ViewportTransform FitRectMm(
        double viewportWidthDip,
        double viewportHeightDip,
        RectMm targetMm,
        double paddingDip = 40.0,
        double dpiScale = 1.0)
    {
        if (viewportWidthDip <= 0.0 || viewportHeightDip <= 0.0 || targetMm.Width <= 0.0 || targetMm.Height <= 0.0)
        {
            return new ViewportTransform(1.0, paddingDip, paddingDip, dpiScale);
        }

        double availableW = Math.Max(40.0, viewportWidthDip - (paddingDip * 2.0));
        double availableH = Math.Max(40.0, viewportHeightDip - (paddingDip * 2.0));

        double baseDipPerMm = BaseDipPerInch / DomainMath.MmPerInch;
        double targetBaseW = targetMm.Width * baseDipPerMm;
        double targetBaseH = targetMm.Height * baseDipPerMm;

        double fitZoom = DomainMath.Clamp(Math.Min(availableW / targetBaseW, availableH / targetBaseH), MinZoom, MaxZoom);
        double scale = baseDipPerMm * fitZoom;
        double panX = (viewportWidthDip * 0.5) - (targetMm.CenterX * scale);
        double panY = (viewportHeightDip * 0.5) - (targetMm.CenterY * scale);
        return new ViewportTransform(fitZoom, panX, panY, dpiScale);
    }

    public ViewportTransform PanBy(double deltaXDip, double deltaYDip)
    {
        return this with { PanXDip = PanXDip + deltaXDip, PanYDip = PanYDip + deltaYDip };
    }
}
