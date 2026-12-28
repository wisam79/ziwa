using System.Runtime.InteropServices;
using OpenCvSharp;
using SkiaSharp;
using Ziwa.Domain.Scanner;

namespace Ziwa.Infrastructure.Scanner;

public sealed partial class OpenCvDocumentScanner
{
    private static SKBitmap WarpQuadToSkBitmap(Mat srcRgbaMat, DocumentQuadPx quad, int outW, int outH)
    {
        Point2f[] srcPts =
        [
            new Point2f((float)quad.TopLeft.X, (float)quad.TopLeft.Y),
            new Point2f((float)quad.TopRight.X, (float)quad.TopRight.Y),
            new Point2f((float)quad.BottomRight.X, (float)quad.BottomRight.Y),
            new Point2f((float)quad.BottomLeft.X, (float)quad.BottomLeft.Y),
        ];
        Point2f[] dstPts =
        [
            new Point2f(0f, 0f),
            new Point2f(outW - 1f, 0f),
            new Point2f(outW - 1f, outH - 1f),
            new Point2f(0f, outH - 1f),
        ];

        using Mat homography = Cv2.GetPerspectiveTransform(srcPts, dstPts);
        using var warped = new Mat();
        Cv2.WarpPerspective(
            srcRgbaMat,
            warped,
            homography,
            new Size(outW, outH),
            InterpolationFlags.Cubic,
            BorderTypes.Replicate);

        var result = new SKBitmap(new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using SKPixmap dstPixmap = result.PeekPixels()
            ?? throw new InvalidOperationException("Unable to access destination preview pixels.");

        int copyBytesPerRow = outW * 4;
        long srcStep = warped.Step();
        int dstStep = dstPixmap.RowBytes;
        IntPtr srcPtr = warped.Data;
        IntPtr dstPtr = dstPixmap.GetPixels();
        byte[] rowBuf = new byte[copyBytesPerRow];

        for (int y = 0; y < outH; y++)
        {
            Marshal.Copy(IntPtr.Add(srcPtr, (int)(y * srcStep)), rowBuf, 0, copyBytesPerRow);
            Marshal.Copy(rowBuf, 0, IntPtr.Add(dstPtr, y * dstStep), copyBytesPerRow);
        }

        result.NotifyPixelsChanged();
        return result;
    }

    private static Point2f[]? TryFitQuadWithHuberLines(Point[] hull, int imgW, int imgH)
    {
        Point2f[] rectPts = Cv2.MinAreaRect(hull).Points();
        if (rectPts.Length != 4) { return null; }

        List<Point2f>[] sideBuckets = [[], [], [], []];
        foreach (Point p in hull)
        {
            float bestDist = float.MaxValue;
            int bestSide = 0;
            for (int s = 0; s < 4; s++)
            {
                float d = PointToSegmentDistance(p.X, p.Y, rectPts[s], rectPts[(s + 1) % 4]);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestSide = s;
                }
            }

            sideBuckets[bestSide].Add(new Point2f(p.X, p.Y));
        }

        Line2D[] lines = new Line2D[4];
        for (int s = 0; s < 4; s++)
        {
            if (sideBuckets[s].Count < 4) { return null; }
            lines[s] = Cv2.FitLine(sideBuckets[s], DistanceTypes.Huber, 0.0, 0.01, 0.01);
        }

        Point2f[] corners = new Point2f[4];
        double pad = Math.Max(imgW, imgH) * 0.06;
        for (int s = 0; s < 4; s++)
        {
            if (!TryIntersectLines(lines[s], lines[(s + 1) % 4], out Point2f pt)) { return null; }
            if (pt.X < -pad || pt.X > imgW + pad || pt.Y < -pad || pt.Y > imgH + pad) { return null; }
            corners[s] = new Point2f(Math.Clamp(pt.X, 0f, imgW - 1f), Math.Clamp(pt.Y, 0f, imgH - 1f));
        }

        return corners;
    }

    private static float PointToSegmentDistance(float px, float py, Point2f a, Point2f b)
    {
        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        float lenSq = (dx * dx) + (dy * dy);
        if (lenSq < 1e-4f)
        {
            return MathF.Sqrt(((px - a.X) * (px - a.X)) + ((py - a.Y) * (py - a.Y)));
        }

        float t = Math.Clamp((((px - a.X) * dx) + ((py - a.Y) * dy)) / lenSq, 0f, 1f);
        float projX = a.X + (t * dx);
        float projY = a.Y + (t * dy);
        return MathF.Sqrt(((px - projX) * (px - projX)) + ((py - projY) * (py - projY)));
    }

    private static bool TryIntersectLines(Line2D l1, Line2D l2, out Point2f intersection)
    {
        double det = (l1.Vx * l2.Vy) - (l1.Vy * l2.Vx);
        if (Math.Abs(det) < 1e-4)
        {
            intersection = default;
            return false;
        }

        double dx = l2.X1 - l1.X1;
        double dy = l2.Y1 - l1.Y1;
        double t = ((dx * l2.Vy) - (dy * l2.Vx)) / det;
        double ix = l1.X1 + (t * l1.Vx);
        double iy = l1.Y1 + (t * l1.Vy);
        if (!double.IsFinite(ix) || !double.IsFinite(iy))
        {
            intersection = default;
            return false;
        }

        intersection = new Point2f((float)ix, (float)iy);
        return true;
    }

    private static (double EdgeScore, double ContrastScore) ScoreQuadPhotometric(
        DocumentQuadPx detQuad,
        Mat gradMag,
        Mat labMat)
    {
        int w = gradMag.Cols;
        int h = gradMag.Rows;
        double cx = (detQuad.TopLeft.X + detQuad.TopRight.X + detQuad.BottomRight.X + detQuad.BottomLeft.X) * 0.25;
        double cy = (detQuad.TopLeft.Y + detQuad.TopRight.Y + detQuad.BottomRight.Y + detQuad.BottomLeft.Y) * 0.25;

        const int samplesPerEdge = 16;
        double totalGrad = 0.0;
        double totalContrast = 0.0;
        int sampleCount = 0;

        for (int e = 0; e < 4; e++)
        {
            PointPx a = detQuad.GetCorner(e);
            PointPx b = detQuad.GetCorner((e + 1) % 4);
            double ex = b.X - a.X;
            double ey = b.Y - a.Y;
            double len = Math.Sqrt((ex * ex) + (ey * ey));
            if (len < 2.0) { continue; }

            double nx = -ey / len;
            double ny = ex / len;
            double midX = (a.X + b.X) * 0.5;
            double midY = (a.Y + b.Y) * 0.5;
            if (((cx - midX) * nx) + ((cy - midY) * ny) > 0.0)
            {
                nx = -nx;
                ny = -ny;
            }

            for (int s = 1; s < samplesPerEdge; s++)
            {
                double t = (double)s / samplesPerEdge;
                double px = a.X + (ex * t);
                double py = a.Y + (ey * t);
                int ix = Math.Clamp((int)Math.Round(px), 0, w - 1);
                int iy = Math.Clamp((int)Math.Round(py), 0, h - 1);
                totalGrad += gradMag.At<float>(iy, ix);

                int ox = Math.Clamp((int)Math.Round(px + (nx * 4.0)), 0, w - 1);
                int oy = Math.Clamp((int)Math.Round(py + (ny * 4.0)), 0, h - 1);
                int inx = Math.Clamp((int)Math.Round(px - (nx * 4.0)), 0, w - 1);
                int iny = Math.Clamp((int)Math.Round(py - (ny * 4.0)), 0, h - 1);

                Vec3b outLab = labMat.At<Vec3b>(oy, ox);
                Vec3b inLab = labMat.At<Vec3b>(iny, inx);
                double dl = outLab.Item0 - inLab.Item0;
                double da = outLab.Item1 - inLab.Item1;
                double db = outLab.Item2 - inLab.Item2;
                totalContrast += Math.Sqrt((dl * dl) + (da * da * 1.4) + (db * db * 1.4));
                sampleCount++;
            }
        }

        if (sampleCount == 0) { return (0.0, 0.0); }
        return (Math.Clamp((totalGrad / sampleCount) / 100.0, 0.0, 1.0), Math.Clamp((totalContrast / sampleCount) / 45.0, 0.0, 1.0));
    }

    private static byte[] EncodeBitmapPng(SKBitmap bitmap)
    {
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
