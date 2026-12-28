using System.Collections.Immutable;
using System.Runtime.InteropServices;
using OpenCvSharp;
using SkiaSharp;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Scanner;
using Ziwa.Rendering.Ai;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Filters;

namespace Ziwa.Infrastructure.Scanner;

public sealed class OpenCvDocumentScanner : IDocumentScannerService, IDisposable
{
    private readonly AssetStore _assetStore;
    private readonly DocumentScannerOptions _options;
    private readonly OnnxDocumentCornerDetector _neuralDetector;
    private bool _disposed;

    public OpenCvDocumentScanner(AssetStore assetStore, DocumentScannerOptions? options = null)
    {
        _assetStore = assetStore;
        _options = options ?? new DocumentScannerOptions();
        _neuralDetector = new OnnxDocumentCornerDetector(_options);
    }

    public async Task<ScanDetectionResult> DetectDocumentsAsync(
        AssetId sourceAssetId,
        ScanDetectionMode mode = ScanDetectionMode.AutoSingleOrMulti,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_assetStore.TryGetEncodedBytes(sourceAssetId, out byte[]? encodedBytes) || encodedBytes is null)
        {
            throw new InvalidDataException($"Source asset '{sourceAssetId.Value}' was not found in AssetStore.");
        }

        return await Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using SKBitmap fullBitmap = AlphaMaskCompositor.DecodeNormalizedBytesToBitmap(encodedBytes);
            if (_options.AfterSourceDecodedAsync is { } afterDecode)
            {
                await afterDecode(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            int fullW = fullBitmap.Width;
            int fullH = fullBitmap.Height;

            int maxDetEdge = Math.Max(128, _options.MaxDetectionEdgePx);
            double scale = Math.Max(fullW, fullH) > maxDetEdge
                ? (double)maxDetEdge / Math.Max(fullW, fullH)
                : 1.0;
            int detW = Math.Max(32, (int)Math.Round(fullW * scale));
            int detH = Math.Max(32, (int)Math.Round(fullH * scale));

            using SKBitmap detBitmap = scale < 0.999
                ? fullBitmap.Resize(new SKImageInfo(detW, detH, SKColorType.Rgba8888, SKAlphaType.Unpremul), SKFilterQuality.Medium)
                  ?? throw new InvalidOperationException("Failed to resize scan image for detection.")
                : fullBitmap.Copy() ?? throw new InvalidOperationException("Failed to copy scan image.");

            double invScaleX = (double)fullW / detW;
            double invScaleY = (double)fullH / detH;
            double detArea = detW * (double)detH;

            byte[] detRgba = new byte[checked(detW * detH * 4)];
            AlphaMaskCompositor.ReadRgbaPixels(detBitmap, detRgba);

            using var rgbaMat = new Mat(detH, detW, MatType.CV_8UC4);
            Marshal.Copy(detRgba, 0, rgbaMat.Data, detRgba.Length);

            using var bgrMat = new Mat();
            using var labMat = new Mat();
            using var gray = new Mat();
            using var blurredL = new Mat();
            using var labClosedL = new Mat();
            Cv2.CvtColor(rgbaMat, bgrMat, ColorConversionCodes.RGBA2BGR);
            Cv2.CvtColor(bgrMat, labMat, ColorConversionCodes.BGR2Lab);
            Cv2.Split(labMat, out Mat[] labChannels);
            using Mat chL = labChannels[0];
            using Mat chA = labChannels[1];
            using Mat chB = labChannels[2];

            Cv2.CvtColor(rgbaMat, gray, ColorConversionCodes.RGBA2GRAY);
            Cv2.GaussianBlur(chL, blurredL, new Size(5, 5), 0.0);

            using (var closeTextKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(9, 9)))
            {
                Cv2.MorphologyEx(blurredL, labClosedL, MorphTypes.Close, closeTextKernel);
            }

            using Mat gradMag = BuildMultiChannelGradientMagnitude(labClosedL, chA, chB);
            Scalar borderLab = EstimateMedianBorderLab(labMat);

            // Step 1: Run neural detector (cross-platform ONNX Runtime) when enabled.
            NeuralDocumentDetection? neuralFull = null;
            if (_options.EnableNeuralDetector)
            {
                NeuralDocumentDetection? neuralDet = _neuralDetector.DetectPrimaryDocument(detBitmap, cancellationToken);
                if (neuralDet is not null)
                {
                    DocumentQuadPx scaledQuad = ScaleQuad(neuralDet.Quad, invScaleX, invScaleY, fullW, fullH);
                    neuralFull = neuralDet with { Quad = scaledQuad };
                }
            }

            // Step 2: Gather multi-cue OpenCV proposals.
            var candidates = new List<CandidateQuad>();
            using var dilate3 = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
            using var close5 = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(5, 5));

            // Map 1: Multi-channel Lab adaptive-median Canny
            using (var cannyL = new Mat())
            using (var cannyA = new Mat())
            using (var cannyB = new Mat())
            using (var merged = new Mat())
            using (var merged2 = new Mat())
            using (var dilated = new Mat())
            {
                ApplyAdaptiveCanny(labClosedL, cannyL);
                ApplyAdaptiveCanny(chA, cannyA, floorLow: 16.0);
                ApplyAdaptiveCanny(chB, cannyB, floorLow: 16.0);
                Cv2.Max(cannyL, cannyA, merged);
                Cv2.Max(merged, cannyB, merged2);
                Cv2.Dilate(merged2, dilated, dilate3, iterations: 1);
                CollectQuadCandidates(dilated, gradMag, labMat, detArea, invScaleX, invScaleY, baseWeight: 1.04, candidates, cancellationToken);
            }

            // Map 2: Sensitive grayscale Canny + closing for subtle light-on-light edges
            using (var cannyGray = new Mat())
            using (var closedGrayCanny = new Mat())
            {
                Cv2.Canny(blurredL, cannyGray, 25.0, 90.0);
                Cv2.Dilate(cannyGray, cannyGray, dilate3, iterations: 1);
                Cv2.MorphologyEx(cannyGray, closedGrayCanny, MorphTypes.Close, close5);
                CollectQuadCandidates(closedGrayCanny, gradMag, labMat, detArea, invScaleX, invScaleY, baseWeight: 0.98, candidates, cancellationToken);
            }

            // Map 3 & 4: Closed Otsu + Inverted Otsu on text-suppressed L channel
            using (var otsu = new Mat())
            using (var invOtsu = new Mat())
            using (var closed = new Mat())
            using (var invClosed = new Mat())
            {
                Cv2.Threshold(labClosedL, otsu, 0.0, 255.0, ThresholdTypes.Binary | ThresholdTypes.Otsu);
                Cv2.MorphologyEx(otsu, closed, MorphTypes.Close, close5);
                CollectQuadCandidates(closed, gradMag, labMat, detArea, invScaleX, invScaleY, baseWeight: 1.02, candidates, cancellationToken);

                Cv2.BitwiseNot(otsu, invOtsu);
                Cv2.MorphologyEx(invOtsu, invClosed, MorphTypes.Close, close5);
                CollectQuadCandidates(invClosed, gradMag, labMat, detArea, invScaleX, invScaleY, baseWeight: 0.92, candidates, cancellationToken);
            }

            // Map 5: Adaptive threshold + border-backdrop Lab Delta-E mask
            using (var adaptive = new Mat())
            using (var adaptiveClosed = new Mat())
            using (var deltaEMask = BuildBorderDeltaEMask(labMat, borderLab))
            using (var deltaEClosed = new Mat())
            {
                Cv2.AdaptiveThreshold(labClosedL, adaptive, 255.0, AdaptiveThresholdTypes.GaussianC, ThresholdTypes.BinaryInv, 31, 7.0);
                Cv2.MorphologyEx(adaptive, adaptiveClosed, MorphTypes.Close, close5);
                CollectQuadCandidates(adaptiveClosed, gradMag, labMat, detArea, invScaleX, invScaleY, baseWeight: 0.90, candidates, cancellationToken);

                Cv2.MorphologyEx(deltaEMask, deltaEClosed, MorphTypes.Close, close5);
                CollectQuadCandidates(deltaEClosed, gradMag, labMat, detArea, invScaleX, invScaleY, baseWeight: 1.05, candidates, cancellationToken);
            }

            (ImmutableArray<DetectedDocumentRegion> resolved, ScanDetectionEngineKind engineUsed) = SelectFinalRegionsHybrid(
                candidates,
                neuralFull,
                labMat,
                borderLab,
                mode,
                fullW,
                fullH,
                invScaleX,
                invScaleY);

            return new ScanDetectionResult(fullW, fullH, resolved, engineUsed);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ImmutableArray<ExtractedScanDocument>> ExtractDocumentsAsync(
        AssetId sourceAssetId,
        IReadOnlyList<ScanExtractionRequestItem> items,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (items is null || items.Count == 0)
        {
            return [];
        }

        if (!_assetStore.TryGetEncodedBytes(sourceAssetId, out byte[]? encodedBytes) || encodedBytes is null)
        {
            throw new InvalidDataException($"Source asset '{sourceAssetId.Value}' was not found in AssetStore.");
        }

        return await Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using SKBitmap fullBitmap = AlphaMaskCompositor.DecodeNormalizedBytesToBitmap(encodedBytes);
            if (_options.AfterSourceDecodedAsync is { } afterDecode)
            {
                await afterDecode(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            int fullW = fullBitmap.Width;
            int fullH = fullBitmap.Height;
            byte[] fullRgba = new byte[checked(fullW * fullH * 4)];
            AlphaMaskCompositor.ReadRgbaPixels(fullBitmap, fullRgba);

            using var srcMat = new Mat(fullH, fullW, MatType.CV_8UC4);
            Marshal.Copy(fullRgba, 0, srcMat.Data, fullRgba.Length);

            var results = ImmutableArray.CreateBuilder<ExtractedScanDocument>(items.Count);
            foreach (ScanExtractionRequestItem item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                DocumentScanFilterCatalog.ValidateQuadWithinBounds(item.Quad, fullW, fullH);

                (int warpW, int warpH) = item.Quad.ComputeOutputDimensionsPx(_options.MaxOutputEdgePx);
                using SKBitmap warpedBmp = WarpQuadToSkBitmap(srcMat, item.Quad, warpW, warpH);
                using SKBitmap unfilteredBmp = (item.RotationQuarterTurns % 4) != 0
                    ? DocumentScanFilterEngine.RotateQuarterTurns(warpedBmp, item.RotationQuarterTurns)
                    : warpedBmp.Copy() ?? throw new InvalidOperationException("Failed to clone warped scan bitmap.");

                byte[] unfilteredPng = EncodeBitmapPng(unfilteredBmp);
                AssetId unfilteredId = _assetStore.RegisterAsset(unfilteredPng);

                AssetId filteredId = unfilteredId;
                if (item.Filter != DocumentScanFilterKind.None)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using SKBitmap filteredBmp = unfilteredBmp.Copy()
                        ?? throw new InvalidOperationException("Failed to clone warped scan bitmap.");
                    DocumentScanFilterEngine.ApplyInPlace(filteredBmp, item.Filter, cancellationToken);
                    byte[] filteredPng = EncodeBitmapPng(filteredBmp);
                    filteredId = _assetStore.RegisterAsset(filteredPng);
                }

                results.Add(new ExtractedScanDocument(
                    RegionId: item.RegionId,
                    LabelAr: item.LabelAr,
                    FilteredAssetId: filteredId,
                    UnfilteredAssetId: unfilteredId,
                    WidthPx: unfilteredBmp.Width,
                    HeightPx: unfilteredBmp.Height,
                    AppliedFilter: item.Filter));
            }

            return results.ToImmutable();
        }, cancellationToken).ConfigureAwait(false);
    }

    public static SKBitmap RenderLiveRectifiedPreviewBitmap(
        SKBitmap sourcePreviewBitmap,
        DocumentQuadPx fullResQuad,
        int fullWidthPx,
        int fullHeightPx,
        DocumentScanFilterKind filterKind,
        int maxPreviewEdgePx = 640,
        int rotationQuarterTurns = 0)
    {
        ArgumentNullException.ThrowIfNull(sourcePreviewBitmap);
        int srcW = sourcePreviewBitmap.Width;
        int srcH = sourcePreviewBitmap.Height;
        double sx = (double)srcW / Math.Max(1, fullWidthPx);
        double sy = (double)srcH / Math.Max(1, fullHeightPx);

        var previewQuad = new DocumentQuadPx(
            new PointPx(fullResQuad.TopLeft.X * sx, fullResQuad.TopLeft.Y * sy),
            new PointPx(fullResQuad.TopRight.X * sx, fullResQuad.TopRight.Y * sy),
            new PointPx(fullResQuad.BottomRight.X * sx, fullResQuad.BottomRight.Y * sy),
            new PointPx(fullResQuad.BottomLeft.X * sx, fullResQuad.BottomLeft.Y * sy));

        (int outW, int outH) = previewQuad.ComputeOutputDimensionsPx(Math.Max(64, maxPreviewEdgePx));
        byte[] srcRgba = new byte[checked(srcW * srcH * 4)];
        AlphaMaskCompositor.ReadRgbaPixels(sourcePreviewBitmap, srcRgba);

        using var srcMat = new Mat(srcH, srcW, MatType.CV_8UC4);
        Marshal.Copy(srcRgba, 0, srcMat.Data, srcRgba.Length);

        SKBitmap rectified = WarpQuadToSkBitmap(srcMat, previewQuad, outW, outH);
        if ((rotationQuarterTurns % 4) != 0)
        {
            using SKBitmap unrotated = rectified;
            rectified = DocumentScanFilterEngine.RotateQuarterTurns(unrotated, rotationQuarterTurns);
        }

        if (filterKind != DocumentScanFilterKind.None)
        {
            DocumentScanFilterEngine.ApplyInPlace(rectified, filterKind);
        }

        return rectified;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _neuralDetector.Dispose();
    }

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

        double sum = 0.0;
        double sumSq = 0.0;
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
                    sum += d;
                    sumSq += d * d;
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
        Point[][] contours = Cv2.FindContoursAsArray(
            binary,
            RetrievalModes.List,
            ContourApproximationModes.ApproxSimple);

        foreach (Point[] contour in contours)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (contour.Length < 4)
            {
                continue;
            }

            Point[] hull = Cv2.ConvexHull(contour);
            double hullArea = Cv2.ContourArea(hull);
            if (hullArea < detArea * 0.02 || hullArea > detArea * 0.94)
            {
                continue;
            }

            double contourArea = Math.Abs(Cv2.ContourArea(contour));
            double solidity = hullArea > 1.0 ? contourArea / hullArea : 0.0;
            if (solidity < 0.72)
            {
                continue;
            }

            double perimeter = Cv2.ArcLength(hull, closed: true);
            if (perimeter < 32.0)
            {
                continue;
            }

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

            // Rounded-corner ID card Huber line-fitting fallback
            if (quadDet is null && solidity >= 0.78)
            {
                Point[] approx = Cv2.ApproxPolyDP(hull, 0.015 * perimeter, closed: true);
                if (approx.Length is >= 4 and <= 16)
                {
                    quadDet = TryFitQuadWithHuberLines(hull, gradMag.Cols, gradMag.Rows);
                }
            }

            if (quadDet is null && solidity >= 0.85)
            {
                Point[] approx = Cv2.ApproxPolyDP(hull, 0.018 * perimeter, closed: true);
                if (approx.Length is >= 4 and <= 10)
                {
                    RotatedRect minRect = Cv2.MinAreaRect(hull);
                    quadDet = minRect.Points();
                }
            }

            if (quadDet is null || quadDet.Length != 4)
            {
                continue;
            }

            PointPx[] detCorners =
            [
                new PointPx(quadDet[0].X, quadDet[0].Y),
                new PointPx(quadDet[1].X, quadDet[1].Y),
                new PointPx(quadDet[2].X, quadDet[2].Y),
                new PointPx(quadDet[3].X, quadDet[3].Y),
            ];

            DocumentQuadPx orderedDet = DocumentQuadPx.OrderClockwise(detCorners);
            if (!orderedDet.IsValidConvexQuad(minCornerAngleDeg: 28.0, maxCornerAngleDeg: 152.0))
            {
                continue;
            }

            double quadAreaDet = orderedDet.ComputeAreaPx();
            if (quadAreaDet < detArea * 0.02 || quadAreaDet > detArea * 0.95)
            {
                continue;
            }

            double fillMatch = Math.Clamp(hullArea / Math.Max(1.0, quadAreaDet), 0.0, 1.0);
            if (fillMatch < 0.78)
            {
                continue;
            }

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

            candidates.Add(new CandidateQuad(
                DocumentQuadPx.OrderClockwise(fullCorners),
                orderedDet,
                areaRatio,
                confidence,
                edgeScore));
        }
    }

    private static Point2f[]? TryFitQuadWithHuberLines(Point[] hull, int imgW, int imgH)
    {
        RotatedRect rect = Cv2.MinAreaRect(hull);
        Point2f[] rectPts = rect.Points();
        if (rectPts.Length != 4)
        {
            return null;
        }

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
            if (sideBuckets[s].Count < 4)
            {
                return null;
            }

            lines[s] = Cv2.FitLine(sideBuckets[s], DistanceTypes.Huber, 0.0, 0.01, 0.01);
        }

        Point2f[] corners = new Point2f[4];
        double pad = Math.Max(imgW, imgH) * 0.06;
        for (int s = 0; s < 4; s++)
        {
            if (!TryIntersectLines(lines[s], lines[(s + 1) % 4], out Point2f pt))
            {
                return null;
            }

            if (pt.X < -pad || pt.X > imgW + pad || pt.Y < -pad || pt.Y > imgH + pad)
            {
                return null;
            }

            corners[s] = new Point2f(
                Math.Clamp(pt.X, 0f, imgW - 1f),
                Math.Clamp(pt.Y, 0f, imgH - 1f));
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
            if (len < 2.0)
            {
                continue;
            }

            // Outward normal away from quad centroid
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

        if (sampleCount == 0)
        {
            return (0.0, 0.0);
        }

        double meanGrad = totalGrad / sampleCount;
        double meanContrast = totalContrast / sampleCount;
        return (Math.Clamp(meanGrad / 100.0, 0.0, 1.0), Math.Clamp(meanContrast / 45.0, 0.0, 1.0));
    }

    private static (ImmutableArray<DetectedDocumentRegion> Regions, ScanDetectionEngineKind Engine) SelectFinalRegionsHybrid(
        List<CandidateQuad> candidates,
        NeuralDocumentDetection? neuralFull,
        Mat labMat,
        Scalar borderLab,
        ScanDetectionMode mode,
        int fullW,
        int fullH,
        double invScaleX,
        double invScaleY)
    {
        List<CandidateQuad> deduped = DeduplicateCandidates(candidates, iouThreshold: 0.45);
        if (deduped.Count >= 3)
        {
            deduped.RemoveAll(outer =>
                deduped.Count(inner => !ReferenceEquals(inner, outer) && IsQuadMostlyInside(inner.Quad, outer.Quad)) >= 2);
        }

        // Single document mode: prioritize neural model with optional CV straight-line snap/fusion
        if (mode == ScanDetectionMode.SingleDocument)
        {
            return ResolveSingleDocument(deduped, neuralFull, fullW, fullH);
        }

        // Multi-cards mode: prioritize distinct OpenCV detections
        if (mode == ScanDetectionMode.MultiCards)
        {
            if (deduped.Count > 0)
            {
                return (BuildOrderedRegions(deduped, ScanDetectionEngineKind.ClassicalVision, fullH), ScanDetectionEngineKind.ClassicalVision);
            }

            if (neuralFull is not null)
            {
                return (
                    [new DetectedDocumentRegion(Guid.NewGuid(), "المستند المكتشف #1", neuralFull.Quad, neuralFull.Confidence, DetectionEngine: ScanDetectionEngineKind.NeuralOnnx)],
                    ScanDetectionEngineKind.NeuralOnnx);
            }

            return (
                [new DetectedDocumentRegion(Guid.NewGuid(), "المستند المكتشف #1", DocumentQuadPx.CreateInsetDefault(fullW, fullH), Confidence: 0.35, DetectionEngine: ScanDetectionEngineKind.FallbackDefault)],
                ScanDetectionEngineKind.FallbackDefault);
        }

        // AutoSingleOrMulti: disambiguate separate multi-cards vs single document with internal boxes
        List<CandidateQuad> strongCards = deduped
            .Where(c => c.Confidence >= 0.48 && c.AreaRatio >= 0.025)
            .ToList();

        if (strongCards.Count >= 2)
        {
            if (neuralFull is not null && neuralFull.Confidence >= 0.50)
            {
                int enclosedCount = strongCards.Count(c => IsQuadMostlyInside(c.Quad, neuralFull.Quad));
                if (enclosedCount >= 2)
                {
                    // Check inter-card gap to tell apart separate cards on desk vs interior photos on one page
                    bool gapLooksLikeDesk = InterCardGapMatchesBackdrop(
                        strongCards,
                        labMat,
                        borderLab,
                        invScaleX,
                        invScaleY);

                    if (!gapLooksLikeDesk)
                    {
                        return (
                            [new DetectedDocumentRegion(Guid.NewGuid(), "المستند المكتشف #1", neuralFull.Quad, neuralFull.Confidence, DetectionEngine: ScanDetectionEngineKind.HybridNeuralAndVision)],
                            ScanDetectionEngineKind.HybridNeuralAndVision);
                    }
                }
            }

            return (BuildOrderedRegions(strongCards, ScanDetectionEngineKind.ClassicalVision, fullH), ScanDetectionEngineKind.ClassicalVision);
        }

        return ResolveSingleDocument(deduped, neuralFull, fullW, fullH);
    }

    private static (ImmutableArray<DetectedDocumentRegion> Regions, ScanDetectionEngineKind Engine) ResolveSingleDocument(
        List<CandidateQuad> deduped,
        NeuralDocumentDetection? neuralFull,
        int fullW,
        int fullH)
    {
        if (neuralFull is not null && neuralFull.Confidence >= 0.35)
        {
            double diag = Math.Sqrt((fullW * (double)fullW) + (fullH * (double)fullH));
            CandidateQuad? alignedCv = deduped
                .Where(c => ComputeBoundingBoxIoU(c.Quad, neuralFull.Quad) >= 0.88 && c.EdgeScore >= 0.45)
                .OrderByDescending(c => c.EdgeScore + c.Confidence)
                .FirstOrDefault(c => MaxCornerDistance(c.Quad, neuralFull.Quad) <= diag * 0.045);

            if (alignedCv is not null)
            {
                double fusedConf = Math.Clamp((0.55 * neuralFull.Confidence) + (0.45 * alignedCv.Confidence), 0.35, 0.99);
                return (
                    [new DetectedDocumentRegion(Guid.NewGuid(), "المستند المكتشف #1", alignedCv.Quad, fusedConf, DetectionEngine: ScanDetectionEngineKind.HybridNeuralAndVision)],
                    ScanDetectionEngineKind.HybridNeuralAndVision);
            }

            return (
                [new DetectedDocumentRegion(Guid.NewGuid(), "المستند المكتشف #1", neuralFull.Quad, neuralFull.Confidence, DetectionEngine: ScanDetectionEngineKind.NeuralOnnx)],
                ScanDetectionEngineKind.NeuralOnnx);
        }

        if (deduped.Count > 0)
        {
            CandidateQuad best = deduped.OrderByDescending(c => c.Confidence + (c.AreaRatio * 0.30)).First();
            return (
                [new DetectedDocumentRegion(Guid.NewGuid(), "المستند المكتشف #1", best.Quad, best.Confidence, DetectionEngine: ScanDetectionEngineKind.ClassicalVision)],
                ScanDetectionEngineKind.ClassicalVision);
        }

        return (
            [new DetectedDocumentRegion(Guid.NewGuid(), "المستند المكتشف #1", DocumentQuadPx.CreateInsetDefault(fullW, fullH), Confidence: 0.35, DetectionEngine: ScanDetectionEngineKind.FallbackDefault)],
            ScanDetectionEngineKind.FallbackDefault);
    }

    private static bool InterCardGapMatchesBackdrop(
        List<CandidateQuad> cards,
        Mat labMat,
        Scalar borderLab,
        double invScaleX,
        double invScaleY)
    {
        List<CandidateQuad> topTwo = cards.OrderByDescending(c => c.AreaRatio).Take(2).ToList();
        if (topTwo.Count < 2)
        {
            return false;
        }

        (double ax1, double ay1, double ax2, double ay2) = GetBounds(topTwo[0].DetQuad);
        (double bx1, double by1, double bx2, double by2) = GetBounds(topTwo[1].DetQuad);

        double acx = (ax1 + ax2) * 0.5;
        double acy = (ay1 + ay2) * 0.5;
        double bcx = (bx1 + bx2) * 0.5;
        double bcy = (by1 + by2) * 0.5;

        double midX = (acx + bcx) * 0.5;
        double midY = (acy + bcy) * 0.5;
        int w = labMat.Cols;
        int h = labMat.Rows;

        Vec3b gapLab = labMat.At<Vec3b>(Math.Clamp((int)Math.Round(midY), 0, h - 1), Math.Clamp((int)Math.Round(midX), 0, w - 1));
        Vec3b cardALab = labMat.At<Vec3b>(Math.Clamp((int)Math.Round(acy), 0, h - 1), Math.Clamp((int)Math.Round(acx), 0, w - 1));
        Vec3b cardBLab = labMat.At<Vec3b>(Math.Clamp((int)Math.Round(bcy), 0, h - 1), Math.Clamp((int)Math.Round(bcx), 0, w - 1));

        double dGapToBorder = LabDist(gapLab, borderLab);
        double dGapToCards = Math.Min(LabDist(gapLab, cardALab), LabDist(gapLab, cardBLab));
        _ = invScaleX;
        _ = invScaleY;
        return dGapToBorder < 24.0 && dGapToBorder <= dGapToCards * 0.85;
    }

    private static double LabDist(Vec3b p, Scalar s)
    {
        double dl = p.Item0 - s.Val0;
        double da = p.Item1 - s.Val1;
        double db = p.Item2 - s.Val2;
        return Math.Sqrt((dl * dl) + (da * da) + (db * db));
    }

    private static double LabDist(Vec3b a, Vec3b b)
    {
        double dl = a.Item0 - b.Item0;
        double da = a.Item1 - b.Item1;
        double db = a.Item2 - b.Item2;
        return Math.Sqrt((dl * dl) + (da * da) + (db * db));
    }

    private static List<CandidateQuad> DeduplicateCandidates(List<CandidateQuad> candidates, double iouThreshold)
    {
        List<CandidateQuad> ordered = candidates
            .OrderByDescending(c => c.Confidence + (c.AreaRatio * 0.25))
            .ToList();

        var kept = new List<CandidateQuad>();
        foreach (CandidateQuad cand in ordered)
        {
            if (!kept.Any(existing => ComputeBoundingBoxIoU(existing.Quad, cand.Quad) > iouThreshold))
            {
                kept.Add(cand);
            }
        }

        return kept;
    }

    private static ImmutableArray<DetectedDocumentRegion> BuildOrderedRegions(
        List<CandidateQuad> kept,
        ScanDetectionEngineKind engine,
        int fullH)
    {
        List<CandidateQuad> sorted = kept
            .OrderBy(c => Math.Round(c.Quad.TopLeft.Y / Math.Max(1.0, fullH * 0.12)))
            .ThenBy(c => c.Quad.TopLeft.X)
            .Take(8)
            .ToList();

        var regions = ImmutableArray.CreateBuilder<DetectedDocumentRegion>(sorted.Count);
        for (int i = 0; i < sorted.Count; i++)
        {
            string label = sorted.Count > 1 ? $"بطاقة / مستند #{i + 1}" : "المستند المكتشف #1";
            regions.Add(new DetectedDocumentRegion(Guid.NewGuid(), label, sorted[i].Quad, sorted[i].Confidence, DetectionEngine: engine));
        }

        return regions.ToImmutable();
    }

    private static DocumentQuadPx ScaleQuad(DocumentQuadPx detQuad, double invScaleX, double invScaleY, int fullW, int fullH) =>
        DocumentQuadPx.OrderClockwise(
        [
            new PointPx(Math.Clamp(detQuad.TopLeft.X * invScaleX, 0.0, fullW), Math.Clamp(detQuad.TopLeft.Y * invScaleY, 0.0, fullH)),
            new PointPx(Math.Clamp(detQuad.TopRight.X * invScaleX, 0.0, fullW), Math.Clamp(detQuad.TopRight.Y * invScaleY, 0.0, fullH)),
            new PointPx(Math.Clamp(detQuad.BottomRight.X * invScaleX, 0.0, fullW), Math.Clamp(detQuad.BottomRight.Y * invScaleY, 0.0, fullH)),
            new PointPx(Math.Clamp(detQuad.BottomLeft.X * invScaleX, 0.0, fullW), Math.Clamp(detQuad.BottomLeft.Y * invScaleY, 0.0, fullH)),
        ]);

    private static double MaxCornerDistance(DocumentQuadPx a, DocumentQuadPx b)
    {
        double max = 0.0;
        for (int i = 0; i < 4; i++)
        {
            max = Math.Max(max, a.GetCorner(i).DistanceTo(b.GetCorner(i)));
        }

        return max;
    }

    private static byte[] EncodeBitmapPng(SKBitmap bitmap)
    {
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static double ComputeBoundingBoxIoU(DocumentQuadPx a, DocumentQuadPx b)
    {
        (double ax1, double ay1, double ax2, double ay2) = GetBounds(a);
        (double bx1, double by1, double bx2, double by2) = GetBounds(b);

        double ix1 = Math.Max(ax1, bx1);
        double iy1 = Math.Max(ay1, by1);
        double ix2 = Math.Min(ax2, bx2);
        double iy2 = Math.Min(ay2, by2);

        double interW = Math.Max(0.0, ix2 - ix1);
        double interH = Math.Max(0.0, iy2 - iy1);
        double interArea = interW * interH;
        double unionArea = ((ax2 - ax1) * (ay2 - ay1)) + ((bx2 - bx1) * (by2 - by1)) - interArea;
        return unionArea > 1.0 ? interArea / unionArea : 0.0;
    }

    private static bool IsQuadMostlyInside(DocumentQuadPx inner, DocumentQuadPx outer)
    {
        (double ix1, double iy1, double ix2, double iy2) = GetBounds(inner);
        (double ox1, double oy1, double ox2, double oy2) = GetBounds(outer);
        double cx = (ix1 + ix2) * 0.5;
        double cy = (iy1 + iy2) * 0.5;
        double innerArea = Math.Max(1.0, (ix2 - ix1) * (iy2 - iy1));
        double outerArea = Math.Max(1.0, (ox2 - ox1) * (oy2 - oy1));
        return outerArea > innerArea * 1.35 && cx >= ox1 && cx <= ox2 && cy >= oy1 && cy <= oy2;
    }

    private static (double MinX, double MinY, double MaxX, double MaxY) GetBounds(DocumentQuadPx q)
    {
        double minX = Math.Min(Math.Min(q.TopLeft.X, q.TopRight.X), Math.Min(q.BottomRight.X, q.BottomLeft.X));
        double maxX = Math.Max(Math.Max(q.TopLeft.X, q.TopRight.X), Math.Max(q.BottomRight.X, q.BottomLeft.X));
        double minY = Math.Min(Math.Min(q.TopLeft.Y, q.TopRight.Y), Math.Min(q.BottomRight.Y, q.BottomLeft.Y));
        double maxY = Math.Max(Math.Max(q.TopLeft.Y, q.TopRight.Y), Math.Max(q.BottomRight.Y, q.BottomLeft.Y));
        return (minX, minY, maxX, maxY);
    }

    private sealed record CandidateQuad(
        DocumentQuadPx Quad,
        DocumentQuadPx DetQuad,
        double AreaRatio,
        double Confidence,
        double EdgeScore);
}
