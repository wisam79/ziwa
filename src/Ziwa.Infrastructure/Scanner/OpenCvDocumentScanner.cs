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

public sealed partial class OpenCvDocumentScanner : IDocumentScannerService, IDisposable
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
            double scale = Math.Max(fullW, fullH) > maxDetEdge ? (double)maxDetEdge / Math.Max(fullW, fullH) : 1.0;
            int detW = Math.Max(32, (int)Math.Round(fullW * scale));
            int detH = Math.Max(32, (int)Math.Round(fullH * scale));

            using SKBitmap detBitmap = detW != fullW || detH != fullH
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
            using var blurredL = new Mat();
            using var labClosedL = new Mat();
            Cv2.CvtColor(rgbaMat, bgrMat, ColorConversionCodes.RGBA2BGR);
            Cv2.CvtColor(bgrMat, labMat, ColorConversionCodes.BGR2Lab);
            Cv2.Split(labMat, out Mat[] labChannels);
            using Mat chL = labChannels[0];
            using Mat chA = labChannels[1];
            using Mat chB = labChannels[2];

            Cv2.GaussianBlur(chL, blurredL, new Size(5, 5), 0.0);
            using (var closeTextKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(9, 9)))
            {
                Cv2.MorphologyEx(blurredL, labClosedL, MorphTypes.Close, closeTextKernel);
            }

            using Mat gradMag = BuildMultiChannelGradientMagnitude(labClosedL, chA, chB);
            Scalar borderLab = EstimateMedianBorderLab(labMat);

            NeuralDocumentDetection? neuralFull = null;
            if (_options.EnableNeuralDetector)
            {
                NeuralDocumentDetection? neuralDet = null;
                try
                {
                    neuralDet = _neuralDetector.DetectPrimaryDocument(detBitmap, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // Fall back to classical OpenCV vision if an external ONNX model fails at inference time.
                }

                if (neuralDet is not null)
                {
                    neuralFull = neuralDet with { Quad = ScaleQuad(neuralDet.Quad, invScaleX, invScaleY, fullW, fullH) };
                }
            }

            var candidates = new List<CandidateQuad>();
            using var dilate3 = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
            using var close5 = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(5, 5));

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

            using (var cannyGray = new Mat())
            using (var closedGrayCanny = new Mat())
            {
                Cv2.Canny(blurredL, cannyGray, 25.0, 90.0);
                Cv2.Dilate(cannyGray, cannyGray, dilate3, iterations: 1);
                Cv2.MorphologyEx(cannyGray, closedGrayCanny, MorphTypes.Close, close5);
                CollectQuadCandidates(closedGrayCanny, gradMag, labMat, detArea, invScaleX, invScaleY, baseWeight: 0.98, candidates, cancellationToken);
            }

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
        if (items is null || items.Count == 0) { return []; }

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

                AssetId unfilteredId = _assetStore.RegisterAsset(EncodeBitmapPng(unfilteredBmp));
                AssetId filteredId = unfilteredId;
                if (item.Filter != DocumentScanFilterKind.None)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using SKBitmap filteredBmp = unfilteredBmp.Copy()
                        ?? throw new InvalidOperationException("Failed to clone warped scan bitmap.");
                    DocumentScanFilterEngine.ApplyInPlace(filteredBmp, item.Filter, cancellationToken);
                    filteredId = _assetStore.RegisterAsset(EncodeBitmapPng(filteredBmp));
                }

                results.Add(new ExtractedScanDocument(item.RegionId, item.LabelAr, filteredId, unfilteredId, unfilteredBmp.Width, unfilteredBmp.Height, item.Filter));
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
        if (_disposed) { return; }
        _disposed = true;
        _neuralDetector.Dispose();
    }
}
