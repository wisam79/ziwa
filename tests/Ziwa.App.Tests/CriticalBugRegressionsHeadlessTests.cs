using Avalonia;
using Avalonia.Headless.XUnit;
using SkiaSharp;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Scanner;

namespace Ziwa.App.Tests;

public sealed class CriticalBugRegressionsHeadlessTests
{
    [AvaloniaFact]
    public void ScannerQuadCanvasControl_MapsFullResolutionCornersWhenSourceBitmapIsDownscaled()
    {
        using var preview = new SKBitmap(1400, 1050, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        preview.Erase(SKColors.Gray);

        var fullQuad = new DocumentQuadPx(
            new PointPx(400, 300),
            new PointPx(3600, 300),
            new PointPx(3600, 2700),
            new PointPx(400, 2700));
        var region = new DetectedDocumentRegion(Guid.NewGuid(), "مستند", fullQuad, 0.99, DocumentScanFilterKind.None);

        var control = new ScannerQuadCanvasControl
        {
            Width = 400,
            Height = 300,
            SourceBitmap = preview,
            FullImageWidthPx = 4000,
            FullImageHeightPx = 3000,
            Regions = [region],
            SelectedRegionIndex = 0,
        };
        control.Measure(new Size(400, 300));
        control.Arrange(new Rect(0, 0, 400, 300));

        Assert.True(control.TryGetCornerDipPosition(0, 0, out Point topLeftDip));
        Assert.True(control.TryGetCornerDipPosition(0, 2, out Point bottomRightDip));

        // 400/4000 = 10% and 3600/4000 = 90% of the fitted rect inside 400x300
        Assert.InRange(topLeftDip.X, 20.0, 80.0);
        Assert.InRange(topLeftDip.Y, 15.0, 60.0);
        Assert.InRange(bottomRightDip.X, 320.0, 380.0);
        Assert.InRange(bottomRightDip.Y, 240.0, 285.0);
        Assert.True(bottomRightDip.X <= control.Bounds.Width);
        Assert.True(bottomRightDip.Y <= control.Bounds.Height);
    }

    [AvaloniaFact]
    public void MaskBrushCanvasControl_AcceptsMaskRevisionPropertyChanges()
    {
        var control = new MaskBrushCanvasControl { Width = 200, Height = 200 };
        Assert.Equal(0, control.MaskRevision);
        control.MaskRevision = 1;
        Assert.Equal(1, control.MaskRevision);
    }
}
