using OpenCvSharp;
using Ziwa.Domain.Scanner;

namespace Ziwa.Infrastructure.Scanner;

public sealed partial class OpenCvDocumentScanner
{
    private sealed record CandidateQuad(
        DocumentQuadPx Quad,
        DocumentQuadPx DetQuad,
        double AreaRatio,
        double Confidence,
        double EdgeScore);

    private static Mat BuildMultiChannelGradientMagnitude(Mat chL, Mat chA, Mat chB)
    {
        using Mat magL = ComputeSobelMagnitude(chL);
        using Mat magA = ComputeSobelMagnitude(chA);
        using Mat magB = ComputeSobelMagnitude(chB);
        using var scaledA = new Mat();
        using var scaledB = new Mat();
        magA.ConvertTo(scaledA, MatType.CV_32F, 1.4);
        magB.ConvertTo(scaledB, MatType.CV_32F, 1.4);

        var merged = new Mat();
        using var tmp = new Mat();
        Cv2.Max(magL, scaledA, tmp);
        Cv2.Max(tmp, scaledB, merged);
        return merged;
    }

    private static Mat ComputeSobelMagnitude(Mat singleChannel)
    {
        using var gx = new Mat();
        using var gy = new Mat();
        Cv2.Sobel(singleChannel, gx, MatType.CV_32F, 1, 0, ksize: 3);
        Cv2.Sobel(singleChannel, gy, MatType.CV_32F, 0, 1, ksize: 3);
        var mag = new Mat();
        Cv2.Magnitude(gx, gy, mag);
        return mag;
    }

    private static void ApplyAdaptiveCanny(Mat channel, Mat dst, double floorLow = 20.0)
    {
        double median = EstimateMedianValue(channel);
        double low = Math.Max(floorLow, median * 0.66);
        double high = Math.Max(low + 25.0, Math.Min(240.0, median * 1.33));
        Cv2.Canny(channel, dst, low, high);
    }

    private static double EstimateMedianValue(Mat singleChannel)
    {
        int[] hist = new int[256];
        int rows = singleChannel.Rows;
        int cols = singleChannel.Cols;
        int stepY = Math.Max(1, rows / 64);
        int stepX = Math.Max(1, cols / 64);
        int count = 0;

        for (int y = 0; y < rows; y += stepY)
        {
            for (int x = 0; x < cols; x += stepX)
            {
                hist[singleChannel.At<byte>(y, x)]++;
                count++;
            }
        }

        int half = count / 2;
        int acc = 0;
        for (int i = 0; i < 256; i++)
        {
            acc += hist[i];
            if (acc >= half)
            {
                return i;
            }
        }

        return 128.0;
    }

    private static Scalar EstimateMedianBorderLab(Mat labMat)
    {
        var lVals = new List<byte>();
        var aVals = new List<byte>();
        var bVals = new List<byte>();
        int h = labMat.Rows;
        int w = labMat.Cols;
        int margin = Math.Max(2, Math.Min(w, h) / 40);
        int step = Math.Max(1, Math.Min(w, h) / 48);

        void Sample(int x, int y)
        {
            Vec3b v = labMat.At<Vec3b>(y, x);
            lVals.Add(v.Item0);
            aVals.Add(v.Item1);
            bVals.Add(v.Item2);
        }

        for (int x = 0; x < w; x += step)
        {
            Sample(x, Math.Min(h - 1, margin));
            Sample(x, Math.Max(0, h - 1 - margin));
        }

        for (int y = 0; y < h; y += step)
        {
            Sample(Math.Min(w - 1, margin), y);
            Sample(Math.Max(0, w - 1 - margin), y);
        }

        if (lVals.Count == 0)
        {
            return new Scalar(128, 128, 128);
        }

        lVals.Sort();
        aVals.Sort();
        bVals.Sort();
        int mid = lVals.Count / 2;
        return new Scalar(lVals[mid], aVals[mid], bVals[mid]);
    }

    private static Mat BuildBorderDeltaEMask(Mat labMat, Scalar borderLab)
    {
        int h = labMat.Rows;
        int w = labMat.Cols;
        var distMat = new Mat(h, w, MatType.CV_32F);
        float bl = (float)borderLab.Val0;
        float ba = (float)borderLab.Val1;
        float bb = (float)borderLab.Val2;
        var samples = new List<float>((w / 4) * (h / 4));

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                Vec3b v = labMat.At<Vec3b>(y, x);
                float dl = v.Item0 - bl;
                float da = v.Item1 - ba;
                float db = v.Item2 - bb;
                float d = MathF.Sqrt((dl * dl) + (da * da * 1.44f) + (db * db * 1.44f));
                distMat.Set(y, x, d);

                if ((y & 3) == 0 && (x & 3) == 0)
                {
                    samples.Add(d);
                }
            }
        }

        float threshold = 22f;
        if (samples.Count > 16)
        {
            samples.Sort();
            float p35 = samples[(int)(samples.Count * 0.35)];
            float p80 = samples[(int)(samples.Count * 0.80)];
            threshold = Math.Clamp((p35 + p80) * 0.42f, 16f, 68f);
        }

        using var floatMask = new Mat(h, w, MatType.CV_32FC1);
        Cv2.Threshold(distMat, floatMask, threshold, 255.0, ThresholdTypes.Binary);
        distMat.Dispose();
        var mask = new Mat(h, w, MatType.CV_8UC1);
        floatMask.ConvertTo(mask, MatType.CV_8UC1);
        return mask;
    }

    private static void CollectQuadCandidates(
        Mat binary,
        Mat gradMag,
        Mat labMat,
        double detArea,
        double invScaleX,
        double invScaleY,
        double baseWeight,
        List<CandidateQuad> candidates,
        CancellationToken cancellationToken)
    {
        int gradCols = gradMag.Cols;
        int gradRows = gradMag.Rows;
        Point[][] contours = Cv2.FindContoursAsArray(
            binary,
            RetrievalModes.List,
            ContourApproximationModes.ApproxSimple);

        foreach (Point[] contour in contours)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (contour.Length < 4) { continue; }

            Point[] hull = Cv2.ConvexHull(contour);
            double hullArea = Cv2.ContourArea(hull);
            if (hullArea < detArea * 0.02 || hullArea > detArea * 0.94) { continue; }

            double contourArea = Math.Abs(Cv2.ContourArea(contour));
            double solidity = hullArea > 1.0 ? contourArea / hullArea : 0.0;
            if (solidity < 0.72) { continue; }

            double perimeter = Cv2.ArcLength(hull, closed: true);
            if (perimeter < 32.0) { continue; }

            Point2f[]? quadDet = null;
            bool isExactApprox = false;

            foreach (double factor in new[] { 0.02, 0.035, 0.05 })
            {
                Point[] approx = Cv2.ApproxPolyDP(hull, factor * perimeter, closed: true);
                if (approx.Length == 4 && Cv2.IsContourConvex(approx))
                {
                    quadDet = approx.Select(p => new Point2f(p.X, p.Y)).ToArray();
                    isExactApprox = true;
                    break;
                }
            }

            if (quadDet is null && solidity >= 0.78)
            {
                Point[] approx = Cv2.ApproxPolyDP(hull, 0.015 * perimeter, closed: true);
                if (approx.Length is >= 4 and <= 16)
                {
                    quadDet = TryFitQuadWithHuberLines(hull, gradCols, gradRows);
                }
            }

            if (quadDet is null && solidity >= 0.85)
            {
                Point[] approx = Cv2.ApproxPolyDP(hull, 0.018 * perimeter, closed: true);
                if (approx.Length is >= 4 and <= 10)
                {
                    quadDet = Cv2.MinAreaRect(hull).Points();
                }
            }

            if (quadDet is null || quadDet.Length != 4) { continue; }

            PointPx[] detCorners =
            [
                new PointPx(quadDet[0].X, quadDet[0].Y),
                new PointPx(quadDet[1].X, quadDet[1].Y),
                new PointPx(quadDet[2].X, quadDet[2].Y),
                new PointPx(quadDet[3].X, quadDet[3].Y),
            ];

            DocumentQuadPx orderedDet = DocumentQuadPx.OrderClockwise(detCorners);
            if (!orderedDet.IsValidConvexQuad(minCornerAngleDeg: 28.0, maxCornerAngleDeg: 152.0)) { continue; }

            double quadAreaDet = orderedDet.ComputeAreaPx();
            if (quadAreaDet < detArea * 0.02 || quadAreaDet > detArea * 0.95) { continue; }

            double fillMatch = Math.Clamp(hullArea / Math.Max(1.0, quadAreaDet), 0.0, 1.0);
            if (fillMatch < 0.78) { continue; }

            (double edgeScore, double contrastScore) = ScoreQuadPhotometric(orderedDet, gradMag, labMat);
            double areaRatio = quadAreaDet / detArea;
            double geomWeight = isExactApprox ? 0.95 : 0.84;
            double confidence = Math.Clamp(
                baseWeight * geomWeight * ((0.42 * fillMatch) + (0.30 * edgeScore) + (0.28 * contrastScore)),
                0.25,
                0.99);

            PointPx[] fullCorners =
            [
                new PointPx(orderedDet.TopLeft.X * invScaleX, orderedDet.TopLeft.Y * invScaleY),
                new PointPx(orderedDet.TopRight.X * invScaleX, orderedDet.TopRight.Y * invScaleY),
                new PointPx(orderedDet.BottomRight.X * invScaleX, orderedDet.BottomRight.Y * invScaleY),
                new PointPx(orderedDet.BottomLeft.X * invScaleX, orderedDet.BottomLeft.Y * invScaleY),
            ];

            candidates.Add(new CandidateQuad(DocumentQuadPx.OrderClockwise(fullCorners), orderedDet, areaRatio, confidence, edgeScore));
        }
    }
}
