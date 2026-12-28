using Xunit;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Bridge;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Domain.Tests;

public sealed class CriticalBugRegressionsTests
{
    [Theory]
    [InlineData("uid-1/tok-1/%2e%2e/%2e%2e/other/victim.png", "uid-1/tok-1", false)]
    [InlineData("uid-1/tok-1/sub%2fphoto.png", "uid-1/tok-1", false)]
    [InlineData("uid-1/tok-1/photo.png?token=abc", "uid-1/tok-1", false)]
    [InlineData("uid-1/tok-1/photo.png#frag", "uid-1/tok-1", false)]
    [InlineData("uid-1/tok-1/./photo.png", "uid-1/tok-1", false)]
    [InlineData("uid-1/tok-1/.handshake.json", "uid-1/tok-1", true)]
    [InlineData("uid-1/tok-1/sub/shot-01.png", "uid-1/tok-1", true)]
    public void IsSafeCloudObjectPath_RejectsEncodedTraversalQueriesAndDotSegments(string path, string prefix, bool expected)
    {
        Assert.Equal(expected, PhoneBridgeUrlPolicy.IsSafeCloudObjectPath(path, prefix));
    }

    [Fact]
    public void ComputeCropFrameTrim_DoesNotThrowOnIeee754RoundingEdgeCasesOrNonFiniteInput()
    {
        // Large photo rounding edge: (R - S) + S > R by 1 ULP
        (RectMm bounds1, CropSpec crop1) = CropGeometryMath.ComputeCropFrameTrim(
            new RectMm(10.3, 10.3, 110.09, 80.0),
            CropSpec.Identity,
            imageWidthPx: 4000,
            imageHeightPx: 2906,
            rotationDeg: 0.0,
            flipHorizontal: false,
            flipVertical: false,
            proposedLocalFrameMm: new RectMm(125.0, 10.3, 1.0, 80.0));
        Assert.True(double.IsFinite(bounds1.X) && double.IsFinite(bounds1.Width));
        Assert.True(double.IsFinite(crop1.Zoom) && double.IsFinite(crop1.PanX) && double.IsFinite(crop1.PanY));

        // Small photo rounding edge: (X + W) - W < X by 1 ULP
        (RectMm bounds2, CropSpec crop2) = CropGeometryMath.ComputeCropFrameTrim(
            new RectMm(1.1, 1.1, 3.0, 3.0),
            CropSpec.Identity,
            imageWidthPx: 300,
            imageHeightPx: 300,
            rotationDeg: 0.0,
            flipHorizontal: false,
            flipVertical: false,
            proposedLocalFrameMm: new RectMm(1.1, 1.1, 3.0, 3.0));
        Assert.True(double.IsFinite(bounds2.X) && double.IsFinite(bounds2.Width));
        Assert.True(double.IsFinite(crop2.Zoom));

        // Non-finite proposed frame falls back cleanly
        var originalFrame = new RectMm(10.0, 10.0, 40.0, 40.0);
        (RectMm bounds3, CropSpec crop3) = CropGeometryMath.ComputeCropFrameTrim(
            originalFrame,
            CropSpec.Identity,
            400,
            400,
            0.0,
            false,
            false,
            new RectMm(double.NaN, 10.0, 20.0, 20.0));
        Assert.Equal(originalFrame, bounds3);
        Assert.Equal(CropSpec.Identity, crop3);
    }

    [Theory]
    [InlineData(0, false, false, 0.4, -0.2, 0.4, -0.2)]
    [InlineData(0, true, false, 0.4, -0.2, -0.4, -0.2)]
    [InlineData(0, false, true, 0.4, -0.2, 0.4, 0.2)]
    [InlineData(1, false, false, 0.4, -0.2, -0.2, -0.4)]
    [InlineData(2, false, false, 0.4, -0.2, -0.4, 0.2)]
    [InlineData(3, false, false, 0.4, -0.2, 0.2, 0.4)]
    [InlineData(1, true, false, 0.4, -0.2, -0.2, 0.4)]
    public void InverseMapPanToSourceSpace_MatchesInverseScaleAndRotationOrder(
        int quarterTurns,
        bool flipH,
        bool flipV,
        double orientedPanX,
        double orientedPanY,
        double expectedRawX,
        double expectedRawY)
    {
        CropSpec mapped = IdPhotoFramingCatalog.InverseMapPanToSourceSpace(
            new CropSpec(2.0, orientedPanX, orientedPanY),
            quarterTurns,
            flipH,
            flipV);

        Assert.Equal(2.0, mapped.Zoom, 6);
        Assert.Equal(expectedRawX, mapped.PanX, 6);
        Assert.Equal(expectedRawY, mapped.PanY, 6);
    }

    [Fact]
    public void SchemaValidator_RejectsCrossTypeAssetIds()
    {
        var badImage = new ImageNode(
            NodeId.New(),
            "bad-img",
            new RectMm(0, 0, 20, 20),
            new AssetId("svg-12345"),
            new AssetId("svg-12345"),
            CropSpec.Identity);
        Assert.False(SchemaValidator.ValidateNodes([badImage]).IsValid);

        var badSvg = new SvgNode(
            NodeId.New(),
            "bad-svg",
            new RectMm(0, 0, 20, 20),
            new AssetId("raster-hash-123"));
        Assert.False(SchemaValidator.ValidateNodes([badSvg]).IsValid);

        var validSvg = badSvg with { SvgAssetId = new AssetId("svg-abc123") };
        Assert.True(SchemaValidator.ValidateNodes([validSvg]).IsValid);
    }
}
