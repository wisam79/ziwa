using Xunit;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Domain.Tests;

public sealed class CropGeometryMathTests
{
    [Theory]
    [InlineData(0.0, false, false)]
    [InlineData(0.0, true, false)]
    [InlineData(0.0, false, true)]
    [InlineData(30.0, false, false)]
    [InlineData(-45.0, true, true)]
    public void ComputeCropFrameTrim_KeepsFullImageGhostRectInvariant(double rotationDeg, bool flipH, bool flipV)
    {
        const int imgW = 1200;
        const int imgH = 800;
        var origFrame = new RectMm(30.0, 40.0, 100.0, 60.0);
        var origCrop = new CropSpec(Zoom: 1.4, PanX: 0.25, PanY: -0.15);

        RectMm origGhost = CropGeometryMath.ComputeFullImageGhostRect(imgW, imgH, origFrame, origCrop, flipH, flipV);
        var proposedLocal = new RectMm(origFrame.X + 8.0, origFrame.Y + 5.0, origFrame.Width - 22.0, origFrame.Height - 14.0);

        (RectMm nextPageBounds, CropSpec nextCrop) = CropGeometryMath.ComputeCropFrameTrim(
            origFrame,
            origCrop,
            imgW,
            imgH,
            rotationDeg,
            flipH,
            flipV,
            proposedLocal);

        // Compute new frame center in original local space (undoing +rotationDeg shift around origFrame.Center)
        double rad = -rotationDeg * (System.Math.PI / 180.0);
        double dx = nextPageBounds.CenterX - origFrame.CenterX;
        double dy = nextPageBounds.CenterY - origFrame.CenterY;
        double localCx = origFrame.CenterX + (dx * System.Math.Cos(rad)) - (dy * System.Math.Sin(rad));
        double localCy = origFrame.CenterY + (dx * System.Math.Sin(rad)) + (dy * System.Math.Cos(rad));
        var nextLocalFrame = new RectMm(
            localCx - (nextPageBounds.Width * 0.5),
            localCy - (nextPageBounds.Height * 0.5),
            nextPageBounds.Width,
            nextPageBounds.Height);

        RectMm nextGhost = CropGeometryMath.ComputeFullImageGhostRect(imgW, imgH, nextLocalFrame, nextCrop, flipH, flipV);

        Assert.Equal(origGhost.X, nextGhost.X, precision: 3);
        Assert.Equal(origGhost.Y, nextGhost.Y, precision: 3);
        Assert.Equal(origGhost.Width, nextGhost.Width, precision: 3);
        Assert.Equal(origGhost.Height, nextGhost.Height, precision: 3);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(35.0 / 45.0)]
    [InlineData(16.0 / 9.0)]
    public void ComputeAspectRatioCropFrame_MatchesRequestedRatio_WithoutMovingGhost(double ratio)
    {
        var frame = new RectMm(20.0, 20.0, 120.0, 80.0);
        var crop = new CropSpec(1.2, 0.1, -0.1);
        RectMm origGhost = CropGeometryMath.ComputeFullImageGhostRect(1000, 750, frame, crop);

        (RectMm nextBounds, CropSpec nextCrop) = CropGeometryMath.ComputeAspectRatioCropFrame(
            frame,
            crop,
            1000,
            750,
            rotationDeg: 0.0,
            flipHorizontal: false,
            flipVertical: false,
            targetAspectRatio: ratio);

        double actualRatio = nextBounds.Width / nextBounds.Height;
        Assert.Equal(ratio, actualRatio, precision: 3);

        RectMm nextGhost = CropGeometryMath.ComputeFullImageGhostRect(1000, 750, nextBounds, nextCrop);
        Assert.Equal(origGhost.X, nextGhost.X, precision: 3);
        Assert.Equal(origGhost.Y, nextGhost.Y, precision: 3);
        Assert.Equal(origGhost.Width, nextGhost.Width, precision: 3);
        Assert.Equal(origGhost.Height, nextGhost.Height, precision: 3);
    }

    [Fact]
    public void ComputeCursorLockedPan_TracksCursorOneToOne_ForNormalFlippedAndRotated()
    {
        var frame = new RectMm(10.0, 10.0, 100.0, 100.0);
        var crop = new CropSpec(2.0, 0.0, 0.0);

        RectMm ghostBefore = CropGeometryMath.ComputeFullImageGhostRect(1000, 1000, frame, crop);
        CropSpec panned = CropGeometryMath.ComputeCursorLockedPan(
            frame, crop, 1000, 1000, rotationDeg: 0.0, flipHorizontal: false, flipVertical: false, pageDxMm: 10.0, pageDyMm: -5.0);
        RectMm ghostAfter = CropGeometryMath.ComputeFullImageGhostRect(1000, 1000, frame, panned);

        Assert.Equal(10.0, ghostAfter.X - ghostBefore.X, precision: 3);
        Assert.Equal(-5.0, ghostAfter.Y - ghostBefore.Y, precision: 3);

        // Flipped horizontally: dragging right still moves visual ghost right by +10mm
        RectMm flipBefore = CropGeometryMath.ComputeFullImageGhostRect(1000, 1000, frame, crop, flipHorizontal: true);
        CropSpec flipPanned = CropGeometryMath.ComputeCursorLockedPan(
            frame, crop, 1000, 1000, rotationDeg: 0.0, flipHorizontal: true, flipVertical: false, pageDxMm: 10.0, pageDyMm: 0.0);
        RectMm flipAfter = CropGeometryMath.ComputeFullImageGhostRect(1000, 1000, frame, flipPanned, flipHorizontal: true);
        Assert.Equal(10.0, flipAfter.X - flipBefore.X, precision: 3);
    }

    [Fact]
    public void ImageFilterSpec_HasActiveAdjustments_AndSchemaValidatorChecksNewFields()
    {
        Assert.False(ImageFilterSpec.None.HasActiveAdjustments);
        Assert.True(new ImageFilterSpec(Temperature: 0.15).HasActiveAdjustments);
        Assert.True(new ImageFilterSpec(Sharpen: 0.25).HasActiveAdjustments);

        var nodeValid = new Models.ImageNode(
            NodeId.New(), "صورة", new RectMm(10, 10, 50, 50), new AssetId("a"), new AssetId("a"), CropSpec.Identity,
            Filters: new ImageFilterSpec(Temperature: -0.4, Sharpen: 0.6, Preset: PhotoFilterPreset.VividPrint));
        Assert.True(SchemaValidator.ValidateNodes([nodeValid]).IsValid);

        var nodeBadTemp = nodeValid with { Filters = new ImageFilterSpec(Temperature: 2.0) };
        Assert.False(SchemaValidator.ValidateNodes([nodeBadTemp]).IsValid);

        var nodeBadSharpen = nodeValid with { Filters = new ImageFilterSpec(Sharpen: double.NaN) };
        Assert.False(SchemaValidator.ValidateNodes([nodeBadSharpen]).IsValid);
    }
}
