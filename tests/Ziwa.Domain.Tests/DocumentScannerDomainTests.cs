using Xunit;
using Ziwa.Domain.Scanner;

namespace Ziwa.Domain.Tests;

public sealed class DocumentScannerDomainTests
{
    [Fact]
    public void OrderClockwise_NormalizesScrambledCorners_StartingFromTopLeft()
    {
        PointPx[] scrambled =
        [
            new PointPx(420, 310), // BottomRight
            new PointPx(100, 90),  // TopLeft
            new PointPx(90, 300),  // BottomLeft
            new PointPx(410, 100), // TopRight
        ];

        DocumentQuadPx ordered = DocumentQuadPx.OrderClockwise(scrambled);
        Assert.Equal(new PointPx(100, 90), ordered.TopLeft);
        Assert.Equal(new PointPx(410, 100), ordered.TopRight);
        Assert.Equal(new PointPx(420, 310), ordered.BottomRight);
        Assert.Equal(new PointPx(90, 300), ordered.BottomLeft);
    }

    [Fact]
    public void WithCorner_ClampsToImageBounds_AndRejectsDegenerateCollapse()
    {
        DocumentQuadPx quad = DocumentQuadPx.CreateInsetDefault(400, 300, 0.1);
        DocumentQuadPx clamped = quad.WithCorner(0, new PointPx(-50, -30), 400, 300);
        Assert.Equal(new PointPx(0, 0), clamped.TopLeft);

        DocumentQuadPx degenerate = quad.WithCorner(2, quad.TopLeft, 400, 300);
        Assert.Equal(quad, degenerate);
    }

    [Fact]
    public void SplitForIdCard_ProducesNonOverlappingHalvesWithGutterTrim()
    {
        var quad = new DocumentQuadPx(
            new PointPx(20, 40),
            new PointPx(220, 40),
            new PointPx(220, 340),
            new PointPx(20, 340));

        (DocumentQuadPx top, DocumentQuadPx bottom) = quad.SplitForIdCard(IdCardSplitAxis.HorizontalTopBottom, splitRatio: 0.5, gutterTrimRatio: 0.04);
        Assert.True(top.BottomLeft.Y < bottom.TopLeft.Y);
        Assert.Equal(40.0, top.TopLeft.Y, precision: 4);
        Assert.Equal(340.0, bottom.BottomLeft.Y, precision: 4);

        (DocumentQuadPx left, DocumentQuadPx right) = quad.SplitForIdCard(IdCardSplitAxis.VerticalLeftRight, splitRatio: 0.5, gutterTrimRatio: 0.04);
        Assert.True(left.TopRight.X < right.TopLeft.X);
        Assert.Equal(20.0, left.TopLeft.X, precision: 4);
        Assert.Equal(220.0, right.TopRight.X, precision: 4);
    }

    [Fact]
    public void ComputeOutputDimensionsPx_RespectsMaxEdgeCap()
    {
        var huge = new DocumentQuadPx(
            new PointPx(0, 0),
            new PointPx(8000, 0),
            new PointPx(8000, 4000),
            new PointPx(0, 4000));

        (int w, int h) = huge.ComputeOutputDimensionsPx(maxEdgePx: 2000);
        Assert.Equal(2000, w);
        Assert.Equal(1000, h);
    }

    [Fact]
    public void ComputeOutputDimensionsPx_WithRotationQuarterTurns_SwapsOnOddTurns()
    {
        var quad = new DocumentQuadPx(
            new PointPx(0, 0),
            new PointPx(600, 0),
            new PointPx(600, 300),
            new PointPx(0, 300));

        Assert.Equal((600, 300), quad.ComputeOutputDimensionsPx(4096, 0));
        Assert.Equal((300, 600), quad.ComputeOutputDimensionsPx(4096, 1));
        Assert.Equal((600, 300), quad.ComputeOutputDimensionsPx(4096, 2));
        Assert.Equal((300, 600), quad.ComputeOutputDimensionsPx(4096, 3));
        Assert.Equal((300, 600), quad.ComputeOutputDimensionsPx(4096, -1));
    }

    [Fact]
    public void IsValidConvexQuad_AcceptsRegularQuad_AndRejectsBowtieTinyAndSpike()
    {
        var valid = new DocumentQuadPx(
            new PointPx(40, 50),
            new PointPx(340, 40),
            new PointPx(360, 260),
            new PointPx(30, 240));
        Assert.True(valid.IsValidConvexQuad());

        var bowtie = new DocumentQuadPx(
            new PointPx(40, 40),
            new PointPx(300, 240),
            new PointPx(300, 40),
            new PointPx(40, 240));
        Assert.False(bowtie.IsValidConvexQuad());

        var tiny = new DocumentQuadPx(
            new PointPx(10, 10),
            new PointPx(12, 10),
            new PointPx(12, 12),
            new PointPx(10, 12));
        Assert.False(tiny.IsValidConvexQuad());

        var spike = new DocumentQuadPx(
            new PointPx(0, 0),
            new PointPx(400, 10),
            new PointPx(20, 40),
            new PointPx(0, 200));
        Assert.False(spike.IsValidConvexQuad());
    }

    [Fact]
    public void EstimatePerspectiveAspectRatio_RecoversPerspectiveRect_AndReturnsNullForOrthographic()
    {
        var orthographic = new DocumentQuadPx(
            new PointPx(100, 100),
            new PointPx(500, 100),
            new PointPx(500, 350),
            new PointPx(100, 350));
        Assert.Null(orthographic.EstimatePerspectiveAspectRatio(800, 600));

        // Project a known 3D rectangle (W=1.5, H=1.0) tilted around both X and Y axes using pinhole camera f=600
        const double imgW = 800.0;
        const double imgH = 600.0;
        const double f = 600.0;
        const double halfW = 0.75;
        const double halfH = 0.50;
        double tiltX = 22.0 * (System.Math.PI / 180.0);
        double tiltY = 18.0 * (System.Math.PI / 180.0);
        double cosX = System.Math.Cos(tiltX);
        double sinX = System.Math.Sin(tiltX);
        double cosY = System.Math.Cos(tiltY);
        double sinY = System.Math.Sin(tiltY);

        PointPx Project(double x, double y)
        {
            double yr = y * cosX;
            double z1 = y * sinX;
            double xr = (x * cosY) + (z1 * sinY);
            double zr = 2.8 + (-(x * sinY) + (z1 * cosY));
            return new PointPx((imgW * 0.5) + (f * xr / zr), (imgH * 0.5) + (f * yr / zr));
        }

        var projected = new DocumentQuadPx(
            Project(-halfW, -halfH),
            Project(halfW, -halfH),
            Project(halfW, halfH),
            Project(-halfW, halfH));

        double? estimated = projected.EstimatePerspectiveAspectRatio((int)imgW, (int)imgH);
        Assert.NotNull(estimated);
        Assert.InRange(estimated!.Value, 1.40, 1.60);
    }
}
