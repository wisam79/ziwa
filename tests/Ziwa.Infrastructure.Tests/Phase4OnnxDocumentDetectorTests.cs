using SkiaSharp;
using Xunit;
using Ziwa.Infrastructure.Scanner;

namespace Ziwa.Infrastructure.Tests;

public sealed class Phase4OnnxDocumentDetectorTests
{
    [Fact]
    public void BundledDocAlignerModel_ExistsPassesSha256_AndDetectsSkewedDocumentOnDesk()
    {
        string bundledPath = Path.Combine(AppContext.BaseDirectory, "Models", "docaligner-lcnet100.onnx");
        Assert.True(File.Exists(bundledPath), $"Expected bundled model at '{bundledPath}'.");
        Assert.True(
            OnnxDocumentCornerDetector.VerifyModelSha256(bundledPath, OnnxDocumentCornerDetector.BundledModelExpectedSha256),
            "Bundled DocAligner ONNX model SHA-256 mismatch.");

        using var detector = new OnnxDocumentCornerDetector(new DocumentScannerOptions());
        using SKBitmap scene = CreateRealisticSkewedDocumentBitmap(640, 480);

        NeuralDocumentDetection? result = detector.DetectPrimaryDocument(scene);
        Assert.NotNull(result);
        Assert.False(result!.UsedExternalModel);
        Assert.True(result.Quad.IsValidConvexQuad());
        Assert.True(result.Confidence >= 0.35);

        // Sanity check that the predicted quad wraps the skewed document sheet region
        Assert.InRange(result.Quad.TopLeft.X, 40, 210);
        Assert.InRange(result.Quad.TopLeft.Y, 30, 180);
        Assert.InRange(result.Quad.BottomRight.X, 420, 600);
        Assert.InRange(result.Quad.BottomRight.Y, 300, 455);
    }

    [Fact]
    public void ExternalOverrideModel_TakesPriorityOverBundledModel()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ziwa-doc-onnx-ext-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // Place a verified copy of the bundled model as external override to verify priority cleanly
            string bundledPath = Path.Combine(AppContext.BaseDirectory, "Models", "docaligner-lcnet100.onnx");
            string overridePath = Path.Combine(tempDir, "document-scanner.onnx");
            File.Copy(bundledPath, overridePath, overwrite: true);

            using var detector = new OnnxDocumentCornerDetector(new DocumentScannerOptions(ModelsDirectory: tempDir));
            using SKBitmap scene = CreateRealisticSkewedDocumentBitmap(480, 360);

            NeuralDocumentDetection? result = detector.DetectPrimaryDocument(scene);
            Assert.NotNull(result);
            Assert.True(result!.UsedExternalModel);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void DetectPrimaryDocument_HonorsPreCancelledToken()
    {
        using var detector = new OnnxDocumentCornerDetector(new DocumentScannerOptions());
        using SKBitmap scene = CreateRealisticSkewedDocumentBitmap(320, 240);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            detector.DetectPrimaryDocument(scene, new CancellationToken(canceled: true)));
    }

    private static SKBitmap CreateRealisticSkewedDocumentBitmap(int w, int h)
    {
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var c = new SKCanvas(bmp);

        // Warm textured wooden desk background gradient
        using (var deskShader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0),
            new SKPoint(w, h),
            [new SKColor(78, 56, 42, 255), new SKColor(52, 36, 26, 255)],
            SKShaderTileMode.Clamp))
        using (var deskPaint = new SKPaint { Shader = deskShader })
        {
            c.DrawRect(0, 0, w, h, deskPaint);
        }

        // Skewed white document sheet
        using var path = new SKPath();
        path.MoveTo(w * 0.18f, h * 0.14f);
        path.LineTo(w * 0.84f, h * 0.10f);
        path.LineTo(w * 0.80f, h * 0.88f);
        path.LineTo(w * 0.13f, h * 0.84f);
        path.Close();

        using (var shadow = new SKPaint { Color = new SKColor(20, 14, 10, 110), IsAntialias = true })
        {
            c.Save();
            c.Translate(6f, 8f);
            c.DrawPath(path, shadow);
            c.Restore();
        }

        using (var paper = new SKPaint { Color = new SKColor(246, 244, 236, 255), IsAntialias = true })
        {
            c.DrawPath(path, paper);
        }

        // Interior text lines and stamp
        using var ink = new SKPaint { Color = new SKColor(34, 38, 46, 255), IsAntialias = true };
        for (int i = 0; i < 6; i++)
        {
            float y = h * (0.26f + (i * 0.08f));
            float lineW = i % 2 == 0 ? w * 0.48f : w * 0.36f;
            c.DrawRect(w * 0.24f, y, lineW, h * 0.022f, ink);
        }

        using var stamp = new SKPaint { Color = new SKColor(22, 86, 178, 255), IsAntialias = true };
        c.DrawCircle(w * 0.66f, h * 0.72f, h * 0.06f, stamp);

        return bmp;
    }
}
