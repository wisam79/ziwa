using Avalonia.Media;
using SkiaSharp;

namespace Ziwa.App.Controls;

/// <summary>
/// Shared brush-to-Skia color resolution for canvas controls, so every preview
/// falls back to the same pasteboard/accent colors when a themed brush is absent.
/// </summary>
internal static class SkiaBrushColor
{
    public static SKColor Resolve(IBrush? brush, SKColor fallback) =>
        brush is ISolidColorBrush solid
            ? new SKColor(solid.Color.R, solid.Color.G, solid.Color.B, solid.Color.A)
            : fallback;
}

/// <summary>
/// The single fit-to-view rectangle math shared by the bitmap preview, mask
/// editor, and document scanner canvases (16 DIP padding, centered, with
/// optional zoom/pan for the mask editor).
/// </summary>
internal static class FittedImageRect
{
    private const float PadDip = 16f;

    public static SKRect Compute(
        double controlWidth,
        double controlHeight,
        int imageWidth,
        int imageHeight,
        double zoom = 1.0,
        double panX = 0.0,
        double panY = 0.0,
        float paddingDip = PadDip)
    {
        float availW = Math.Max(1f, (float)controlWidth - (paddingDip * 2f));
        float availH = Math.Max(1f, (float)controlHeight - (paddingDip * 2f));
        float fitScale = Math.Min(availW / imageWidth, availH / imageHeight) * (float)zoom;
        float drawW = imageWidth * fitScale;
        float drawH = imageHeight * fitScale;
        float left = ((float)controlWidth - drawW) * 0.5f + (float)panX;
        float top = ((float)controlHeight - drawH) * 0.5f + (float)panY;
        return SKRect.Create(left, top, drawW, drawH);
    }
}
