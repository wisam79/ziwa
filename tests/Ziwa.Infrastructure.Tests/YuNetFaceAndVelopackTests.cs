using System.Net;
using System.Text;
using SkiaSharp;
using Xunit;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Platform;
using Ziwa.Domain.Scanner;
using Ziwa.Infrastructure.Ai;
using Ziwa.Infrastructure.Updates;

namespace Ziwa.Infrastructure.Tests;

public sealed class YuNetFaceAndVelopackTests
{
    [Fact]
    public void BundledYuNetModel_IsPresent_LoadsCleanly_AndRejectsBlankImage()
    {
        string? modelPath = YuNetFaceDetector.ResolveBundledModelPath();
        Assert.NotNull(modelPath);
        Assert.True(File.Exists(modelPath));
        Assert.Equal(232589L, new FileInfo(modelPath!).Length);

        using var detector = new YuNetFaceDetector();
        Assert.True(detector.IsModelAvailable);

        using var blank = new SKBitmap(new SKImageInfo(240, 240, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(blank))
        {
            canvas.Clear(SKColors.White);
        }

        FaceRectPx? found = detector.TryDetectPrimaryFace(blank);
        Assert.Null(found);
    }

    [Fact]
    public void IdPhotoFramingCatalog_ComputesLandmarkRoll_IcaoReport_AndStraightenAngle()
    {
        // Head tilted slightly clockwise (~4.8 deg)
        var landmarks = new FaceLandmarksPx(
            RightEye: new PointPx(160, 180),
            LeftEye: new PointPx(260, 188.4),
            NoseTip: new PointPx(210, 232),
            RightMouth: new PointPx(176, 275),
            LeftMouth: new PointPx(244, 280));

        var face = new FaceRectPx(130, 140, 160, 190, Confidence: 0.94, Landmarks: landmarks);

        Assert.InRange(landmarks.HeadRollDeg, 4.5, 5.2);
        IcaoComplianceReport report = IdPhotoFramingCatalog.EvaluateIcaoCompliance(face);
        Assert.True(report.HasLandmarks);
        Assert.False(report.IsHeadLevel);
        Assert.False(report.IsCompliant);

        double straighten = IdPhotoFramingCatalog.ComputeRecommendedStraightenDeg(face);
        Assert.InRange(straighten, -5.2, -4.5);

        var crop = IdPhotoFramingCatalog.ComputeFramingCrop(420, 560, 35, 45, face, IdPhotoFramingPreset.PassportIcao35x45);
        Assert.InRange(crop.Zoom, 1.0, 20.0);
        Assert.InRange(crop.PanX, -1.0, 1.0);
        Assert.InRange(crop.PanY, -1.0, 1.0);
    }

    [Fact]
    public async Task VelopackAppUpdaterService_FallsBackToFailClosedHttpsUpdater_WhenNotVelopackInstalled()
    {
        using var handler = new TestStubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"tag_name":"v1.9.0","body":"Notes","download_url":"https://example.test/setup.exe"}""", Encoding.UTF8, "application/json"),
        }));

        var options = new AppUpdaterOptions
        {
            CurrentVersion = "1.5.1",
            ReleaseFeedUrl = "https://example.test/latest",
            CustomHttpHandler = handler,
        };

        using var fallback = new SecureAppUpdaterService(options);
        using var hybrid = new VelopackAppUpdaterService(options, fallback);

        Assert.False(hybrid.IsVelopackActive);
        AppUpdateInfo info = await hybrid.CheckForUpdateAsync();
        Assert.True(info.HasUpdate);
        Assert.Equal("HttpsSha256", info.EngineName);
        Assert.False(info.IsDeltaUpdate);

        // Missing SHA-256 still fails closed through the fallback updater.
        var ex = await Assert.ThrowsAsync<AppUpdateVerificationException>(() => hybrid.DownloadAndVerifyUpdateAsync(info));
        Assert.Equal(AppUpdateErrorCode.MissingChecksum, ex.ErrorCode);
    }

    private sealed class TestStubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request);
    }
}
