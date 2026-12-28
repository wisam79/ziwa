using System.Collections.Immutable;
using OpenCvSharp;
using Ziwa.Domain.Scanner;

namespace Ziwa.Infrastructure.Scanner;

public sealed partial class OpenCvDocumentScanner
{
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

        if (mode == ScanDetectionMode.SingleDocument)
        {
            return ResolveSingleDocument(deduped, neuralFull, fullW, fullH);
        }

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

        List<CandidateQuad> strongCards = deduped
            .Where(c => c.Confidence >= 0.48 && c.AreaRatio >= 0.025)
            .ToList();

        if (strongCards.Count >= 2)
        {
            if (neuralFull is not null && neuralFull.Confidence >= 0.50)
            {
                int enclosedCount = strongCards.Count(c => IsQuadMostlyInside(c.Quad, neuralFull.Quad));
                if (enclosedCount >= 2 && !InterCardGapMatchesBackdrop(strongCards, labMat, borderLab, invScaleX, invScaleY))
                {
                    return (
                        [new DetectedDocumentRegion(Guid.NewGuid(), "المستند المكتشف #1", neuralFull.Quad, neuralFull.Confidence, DetectionEngine: ScanDetectionEngineKind.HybridNeuralAndVision)],
                        ScanDetectionEngineKind.HybridNeuralAndVision);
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
        if (topTwo.Count < 2) { return false; }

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
        for (int i = 0; i < 4; i++) { max = Math.Max(max, a.GetCorner(i).DistanceTo(b.GetCorner(i))); }
        return max;
    }

    private static double ComputeBoundingBoxIoU(DocumentQuadPx a, DocumentQuadPx b)
    {
        (double ax1, double ay1, double ax2, double ay2) = GetBounds(a);
        (double bx1, double by1, double bx2, double by2) = GetBounds(b);
        double interW = Math.Max(0.0, Math.Min(ax2, bx2) - Math.Max(ax1, bx1));
        double interH = Math.Max(0.0, Math.Min(ay2, by2) - Math.Max(ay1, by1));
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
}
