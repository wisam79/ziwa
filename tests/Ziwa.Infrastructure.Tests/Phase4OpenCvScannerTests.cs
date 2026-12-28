using System.Collections.Immutable;
using SkiaSharp;
using Xunit;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Scanner;
using Ziwa.Infrastructure.Scanner;
using Ziwa.Rendering.Ai;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Filters;

namespace Ziwa.Infrastructure.Tests;

public sealed class Phase4OpenCvScannerTests
{
    [Fact]
    public async Task OpenCvDocumentScanner_DetectsSkewedSingleDocument_AndMultipleIdCards()
    {
        using var store = new AssetStore();
        var scanner = new OpenCvDocumentScanner(store);

        // 1. Skewed single document on dark wood desk
        AssetId singleDocAsset = store.RegisterAsset(CreateSkewedSingleDocumentPng(480, 360));
        ScanDetectionResult singleDetection = await scanner.DetectDocumentsAsync(singleDocAsset, ScanDetectionMode.AutoSingleOrMulti);
        Assert.Single(singleDetection.Regions);
        DocumentQuadPx detectedQuad = singleDetection.Regions[0].Quad;
        Assert.True(detectedQuad.TopLeft.X is >= 35 and <= 125);
        Assert.True(detectedQuad.BottomRight.X is >= 355 and <= 445);

        ImmutableArray<ExtractedScanDocument> extractedSingle = await scanner.ExtractDocumentsAsync(
            singleDocAsset,
            [new ScanExtractionRequestItem(singleDetection.Regions[0].Id, "مستند", detectedQuad, DocumentScanFilterKind.MagicColor)]);
        Assert.Single(extractedSingle);
        Assert.NotEqual(extractedSingle[0].UnfilteredAssetId, extractedSingle[0].FilteredAssetId);

        // 2. Two tilted ID cards on the same photo -> detects both cards
        AssetId multiCardAsset = store.RegisterAsset(CreateTwoIdCardsPhotoPng(600, 420));
        ScanDetectionResult multiDetection = await scanner.DetectDocumentsAsync(multiCardAsset, ScanDetectionMode.AutoSingleOrMulti);
        Assert.Equal(2, multiDetection.Regions.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Scan_HonorsCancellationBeforeAndDuringProcessing(bool extract)
    {
        using var store = new AssetStore();
        AssetId asset = store.RegisterAsset(CreateRectifiedSampleCardPng(160, 100));
        var decoded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scanner = new OpenCvDocumentScanner(store, new DocumentScannerOptions(AfterSourceDecodedAsync: _ =>
        {
            decoded.SetResult();
            return resume.Task;
        }));
        Task RunScan(CancellationToken token) => extract
            ? scanner.ExtractDocumentsAsync(asset, [new(Guid.NewGuid(), "بطاقة", DocumentQuadPx.CreateInsetDefault(160, 100), DocumentScanFilterKind.None)], token)
            : scanner.DetectDocumentsAsync(asset, cancellationToken: token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunScan(new CancellationToken(canceled: true)));
        Assert.False(decoded.Task.IsCompleted);

        using var cts = new CancellationTokenSource();
        Task pending = RunScan(cts.Token);
        try
        {
            await decoded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cts.Cancel();
        }
        finally
        {
            resume.TrySetResult();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(1, store.AssetCount);
    }

    [Fact]
    public async Task OpenCvDocumentScanner_FilterOutputs_MatchImageFilterPipeline_PixelForPixel()
    {
        using var store = new AssetStore();
        var scanner = new OpenCvDocumentScanner(store);

        AssetId cardAsset = store.RegisterAsset(CreateRectifiedSampleCardPng(160, 100));
        var fullQuad = new DocumentQuadPx(
            new PointPx(0, 0),
            new PointPx(159, 0),
            new PointPx(159, 99),
            new PointPx(0, 99));

        foreach (DocumentScanFilterKind kind in DocumentScanFilterCatalog.All.Where(k => k != DocumentScanFilterKind.None))
        {
            ImmutableArray<ExtractedScanDocument> extracted = await scanner.ExtractDocumentsAsync(
                cardAsset,
                [new ScanExtractionRequestItem(Guid.NewGuid(), "بطاقة", fullQuad, kind)]);

            ExtractedScanDocument doc = Assert.Single(extracted);
            Assert.True(store.TryGetEncodedBytes(doc.UnfilteredAssetId, out byte[]? unfilteredBytes));
            Assert.True(store.TryGetEncodedBytes(doc.FilteredAssetId, out byte[]? filteredBytes));

            using SKBitmap unfilteredBmp = AlphaMaskCompositor.DecodeNormalizedBytesToBitmap(unfilteredBytes!);
            using SKBitmap scannerFilteredBmp = AlphaMaskCompositor.DecodeNormalizedBytesToBitmap(filteredBytes!);

            using SKBitmap pipelineBmp = unfilteredBmp.Copy()!;
            DocumentScanFilterEngine.ApplyInPlace(pipelineBmp, kind);

            Assert.Equal(pipelineBmp.Width, scannerFilteredBmp.Width);
            Assert.Equal(pipelineBmp.Height, scannerFilteredBmp.Height);

            byte[] expectedRgba = new byte[pipelineBmp.Width * pipelineBmp.Height * 4];
            byte[] actualRgba = new byte[scannerFilteredBmp.Width * scannerFilteredBmp.Height * 4];
            AlphaMaskCompositor.ReadRgbaPixels(pipelineBmp, expectedRgba);
            AlphaMaskCompositor.ReadRgbaPixels(scannerFilteredBmp, actualRgba);
            Assert.Equal(expectedRgba, actualRgba);
        }
    }

    private static byte[] CreateSkewedSingleDocumentPng(int w, int h)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas c = surface.Canvas;
        c.Clear(new SKColor(28, 34, 44, 255));

        using var path = new SKPath();
        path.MoveTo(90f, 55f);
        path.LineTo(410f, 38f);
        path.LineTo(395f, 315f);
        path.LineTo(62f, 295f);
        path.Close();

        using var paper = new SKPaint { Color = new SKColor(246, 240, 212, 255), IsAntialias = true };
        c.DrawPath(path, paper);

        using var ink = new SKPaint { Color = new SKColor(28, 32, 38, 255), IsAntialias = true };
        c.DrawRect(150f, 110f, 160f, 18f, ink);
        c.DrawRect(150f, 150f, 120f, 14f, ink);

        using SKImage img = surface.Snapshot();
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] CreateTwoIdCardsPhotoPng(int w, int h)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas c = surface.Canvas;
        c.Clear(new SKColor(24, 28, 36, 255));

        DrawTiltedCard(c, 165f, 210f, 190f, 120f, -8f, new SKColor(244, 246, 250, 255));
        DrawTiltedCard(c, 435f, 210f, 190f, 120f, 7f, new SKColor(242, 244, 248, 255));

        using SKImage img = surface.Snapshot();
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void DrawTiltedCard(SKCanvas c, float cx, float cy, float cardW, float cardH, float angleDeg, SKColor fill)
    {
        c.Save();
        c.Translate(cx, cy);
        c.RotateDegrees(angleDeg);
        using var cardPaint = new SKPaint { Color = fill, IsAntialias = true };
        c.DrawRoundRect(SKRect.Create(-cardW * 0.5f, -cardH * 0.5f, cardW, cardH), 8f, 8f, cardPaint);
        using var stripePaint = new SKPaint { Color = new SKColor(18, 86, 164, 255), IsAntialias = true };
        c.DrawRect(-cardW * 0.4f, -cardH * 0.3f, cardW * 0.8f, 14f, stripePaint);
        c.Restore();
    }

    private static byte[] CreateRectifiedSampleCardPng(int w, int h)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas c = surface.Canvas;
        c.Clear(new SKColor(242, 230, 178, 255));
        using var ink = new SKPaint { Color = new SKColor(24, 30, 42, 255), IsAntialias = true };
        c.DrawRect(24, 24, 80, 12, ink);
        c.DrawCircle(120, 62, 16, ink);
        using SKImage img = surface.Snapshot();
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public async Task HybridScanner_DetectsLowContrastDocument_RoundedCard_SingleDocWithBoxes_AndRotates90()
    {
        using var store = new AssetStore();
        using var scanner = new OpenCvDocumentScanner(store);

        // 1. Low-contrast light paper on beige desk
        AssetId lowContrastAsset = store.RegisterAsset(CreateLowContrastDocumentPng(520, 380));
        ScanDetectionResult lowDet = await scanner.DetectDocumentsAsync(lowContrastAsset, ScanDetectionMode.SingleDocument);
        Assert.Single(lowDet.Regions);
        Assert.True(lowDet.Regions[0].Quad.IsValidConvexQuad());
        Assert.InRange(lowDet.Regions[0].Quad.TopLeft.X, 40, 160);
        Assert.InRange(lowDet.Regions[0].Quad.BottomRight.X, 360, 480);

        // 2. Colored rounded-corner ID card on similar-luminance desk
        AssetId roundedCardAsset = store.RegisterAsset(CreateColoredRoundedCardPng(520, 360));
        ScanDetectionResult cardDet = await scanner.DetectDocumentsAsync(roundedCardAsset, ScanDetectionMode.SingleDocument);
        Assert.Single(cardDet.Regions);
        Assert.True(cardDet.Regions[0].Quad.IsValidConvexQuad());
        Assert.True(cardDet.Regions[0].Quad.ComputeAreaPx() >= 520 * 360 * 0.10);

        // 3. Single document containing 2 dark interior photo boxes -> AutoSingleOrMulti stays 1 document
        AssetId docWithBoxesAsset = store.RegisterAsset(CreateDocumentWithTwoInteriorBoxesPng(600, 440));
        ScanDetectionResult boxesDet = await scanner.DetectDocumentsAsync(docWithBoxesAsset, ScanDetectionMode.AutoSingleOrMulti);
        Assert.Single(boxesDet.Regions);

        // 4. Rotated 90° extraction swaps width and height
        var rectQuad = new DocumentQuadPx(new PointPx(0, 0), new PointPx(159, 0), new PointPx(159, 99), new PointPx(0, 99));
        AssetId sampleCard = store.RegisterAsset(CreateRectifiedSampleCardPng(160, 100));
        ImmutableArray<ExtractedScanDocument> rotExtracted = await scanner.ExtractDocumentsAsync(
            sampleCard,
            [new ScanExtractionRequestItem(Guid.NewGuid(), "بطاقة", rectQuad, DocumentScanFilterKind.None, RotationQuarterTurns: 1)]);
        ExtractedScanDocument rotDoc = Assert.Single(rotExtracted);
        Assert.Equal(99, rotDoc.WidthPx);
        Assert.Equal(159, rotDoc.HeightPx);
    }

    private static byte[] CreateLowContrastDocumentPng(int w, int h)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas c = surface.Canvas;
        c.Clear(new SKColor(198, 184, 158, 255)); // beige desk
        using var path = new SKPath();
        path.MoveTo(90f, 54f);
        path.LineTo(438f, 44f);
        path.LineTo(426f, 330f);
        path.LineTo(76f, 316f);
        path.Close();
        using var paper = new SKPaint { Color = new SKColor(238, 234, 224, 255), IsAntialias = true };
        c.DrawPath(path, paper);
        using var ink = new SKPaint { Color = new SKColor(65, 65, 70, 255), IsAntialias = true };
        c.DrawRect(145f, 118f, 210f, 14f, ink);
        c.DrawRect(145f, 156f, 165f, 12f, ink);
        using SKImage img = surface.Snapshot();
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] CreateColoredRoundedCardPng(int w, int h)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas c = surface.Canvas;
        c.Clear(new SKColor(148, 142, 132, 255)); // gray desk similar luminance to card
        c.Save();
        c.Translate(w * 0.5f, h * 0.5f);
        c.RotateDegrees(-6f);
        using var card = new SKPaint { Color = new SKColor(72, 156, 178, 255), IsAntialias = true };
        c.DrawRoundRect(SKRect.Create(-145f, -92f, 290f, 184f), 22f, 22f, card);
        using var stripe = new SKPaint { Color = new SKColor(246, 248, 250, 255), IsAntialias = true };
        c.DrawRect(-120f, -45f, 240f, 24f, stripe);
        c.Restore();
        using SKImage img = surface.Snapshot();
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] CreateDocumentWithTwoInteriorBoxesPng(int w, int h)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas c = surface.Canvas;
        c.Clear(new SKColor(34, 38, 46, 255)); // dark desk
        using var paper = new SKPaint { Color = new SKColor(246, 246, 244, 255), IsAntialias = true };
        c.DrawRect(72, 48, 456, 344, paper); // outer single document
        using var box1 = new SKPaint { Color = new SKColor(42, 72, 118, 255), IsAntialias = true };
        c.DrawRect(118, 108, 155, 190, box1);
        using var box2 = new SKPaint { Color = new SKColor(68, 92, 66, 255), IsAntialias = true };
        c.DrawRect(326, 108, 155, 190, box2);
        using SKImage img = surface.Snapshot();
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
