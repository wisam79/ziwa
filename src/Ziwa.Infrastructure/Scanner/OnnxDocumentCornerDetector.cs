using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;
using SkiaSharp;
using Ziwa.Domain.Scanner;

namespace Ziwa.Infrastructure.Scanner;

public sealed record NeuralDocumentDetection(
    DocumentQuadPx Quad,
    double Confidence,
    double MinCornerPeak,
    double MeanCornerPeak,
    bool UsedExternalModel);

public sealed partial class OnnxDocumentCornerDetector : IDisposable
{
    public const string BundledModelExpectedSha256 = "f4117b786e3a18470f3865c93f3c2bd69d9b998edd60f385574a5c665e79594e";

    private readonly DocumentScannerOptions _options;
    private readonly object _sessionLock = new();
    private InferenceSession? _bundledSession;
    private bool _bundledCheckAttempted;
    private InferenceSession? _externalSession;
    private string? _externalModelPath;
    private bool _disposed;

    public OnnxDocumentCornerDetector(DocumentScannerOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public NeuralDocumentDetection? DetectPrimaryDocument(
        SKBitmap sourceBitmap,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(sourceBitmap);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_options.EnableNeuralDetector || sourceBitmap.Width < 16 || sourceBitmap.Height < 16)
        {
            return null;
        }

        (InferenceSession? session, bool usedExternal) = ResolveSession();
        if (session is null) { return null; }

        int imgW = sourceBitmap.Width;
        int imgH = sourceBitmap.Height;

        NeuralDocumentDetection? firstPass = RunSinglePass(session, usedExternal, sourceBitmap, 0, 0, imgW, imgH, cancellationToken);
        bool needsPaddingPass = firstPass is null
            || firstPass.MinCornerPeak < 0.45
            || (IsNearBorder(firstPass.Quad, imgW, imgH, marginRatio: 0.02) && firstPass.Confidence < 0.65);

        if (!needsPaddingPass) { return firstPass; }

        cancellationToken.ThrowIfCancellationRequested();
        int padX = Math.Max(8, (int)Math.Round(imgW * 0.12));
        int padY = Math.Max(8, (int)Math.Round(imgH * 0.12));
        using SKBitmap padded = CreateEdgeClampedPaddedBitmap(sourceBitmap, padX, padY);
        NeuralDocumentDetection? secondPass = RunSinglePass(session, usedExternal, padded, padX, padY, imgW, imgH, cancellationToken);

        if (firstPass is null) { return secondPass; }
        if (secondPass is null) { return firstPass; }
        return secondPass.Confidence > firstPass.Confidence + 0.03 ? secondPass : firstPass;
    }

    internal static bool VerifyModelSha256(string filePath, string expectedHex)
    {
        if (!File.Exists(filePath)) { return false; }
        using FileStream stream = File.OpenRead(filePath);
        string actualHex = Convert.ToHexString(SHA256.HashData(stream));
        return string.Equals(actualHex, expectedHex, StringComparison.OrdinalIgnoreCase);
    }

    private (InferenceSession? Session, bool UsedExternal) ResolveSession()
    {
        string? externalPath = string.IsNullOrWhiteSpace(_options.ModelsDirectory)
            ? null
            : Path.Combine(_options.ModelsDirectory, _options.ExternalModelFileName);

        lock (_sessionLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!string.IsNullOrWhiteSpace(externalPath) && File.Exists(externalPath))
            {
                if (_externalSession is null || !string.Equals(_externalModelPath, externalPath, StringComparison.Ordinal))
                {
                    _externalSession?.Dispose();
                    _externalSession = null;
                    try
                    {
                        using var opts = CreateSessionOptions();
                        _externalSession = new InferenceSession(externalPath, opts);
                        _externalModelPath = externalPath;
                    }
                    catch
                    {
                        _externalModelPath = null;
                    }
                }

                if (_externalSession is not null) { return (_externalSession, true); }
            }

            if (!_bundledCheckAttempted)
            {
                _bundledCheckAttempted = true;
                string bundledPath = Path.Combine(AppContext.BaseDirectory, "Models", _options.BundledModelFileName);
                if (File.Exists(bundledPath))
                {
                    bool hashValid = !_options.VerifyBundledModelHash
                        || !string.Equals(_options.BundledModelFileName, "docaligner-lcnet100.onnx", StringComparison.OrdinalIgnoreCase)
                        || VerifyModelSha256(bundledPath, BundledModelExpectedSha256);

                    if (hashValid)
                    {
                        try
                        {
                            using var opts = CreateSessionOptions();
                            _bundledSession = new InferenceSession(bundledPath, opts);
                        }
                        catch
                        {
                            _bundledSession?.Dispose();
                            _bundledSession = null;
                        }
                    }
                }
            }

            return (_bundledSession, false);
        }
    }

    private static bool IsNearBorder(DocumentQuadPx quad, int width, int height, double marginRatio)
    {
        double mx = width * marginRatio;
        double my = height * marginRatio;
        for (int i = 0; i < 4; i++)
        {
            PointPx p = quad.GetCorner(i);
            if (p.X <= mx || p.X >= width - mx || p.Y <= my || p.Y >= height - my)
            {
                return true;
            }
        }

        return false;
    }

    private static SKBitmap CreateEdgeClampedPaddedBitmap(SKBitmap source, int padX, int padY)
    {
        int outW = source.Width + (padX * 2);
        int outH = source.Height + (padY * 2);
        var padded = new SKBitmap(new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var canvas = new SKCanvas(padded);
        using SKImage srcImg = SKImage.FromBitmap(source);
        using SKShader clamped = srcImg.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, SKMatrix.CreateTranslation(padX, padY));
        using var paint = new SKPaint { Shader = clamped };
        canvas.DrawRect(0, 0, outW, outH, paint);
        return padded;
    }

    private static SessionOptions CreateSessionOptions() =>
        new()
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            InterOpNumThreads = 1,
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
        };

    public void Dispose()
    {
        lock (_sessionLock)
        {
            if (_disposed) { return; }
            _disposed = true;
            _bundledSession?.Dispose();
            _bundledSession = null;
            _externalSession?.Dispose();
            _externalSession = null;
            _externalModelPath = null;
        }
    }
}
