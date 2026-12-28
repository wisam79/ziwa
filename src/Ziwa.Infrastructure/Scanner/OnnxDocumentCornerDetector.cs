using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;
using Ziwa.Domain.Scanner;
using Ziwa.Rendering.Ai;

namespace Ziwa.Infrastructure.Scanner;

public sealed record NeuralDocumentDetection(
    DocumentQuadPx Quad,
    double Confidence,
    double MinCornerPeak,
    double MeanCornerPeak,
    bool UsedExternalModel);

public sealed class OnnxDocumentCornerDetector : IDisposable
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
        if (session is null)
        {
            return null;
        }

        int imgW = sourceBitmap.Width;
        int imgH = sourceBitmap.Height;

        NeuralDocumentDetection? firstPass = RunSinglePass(
            session,
            usedExternal,
            sourceBitmap,
            padX: 0,
            padY: 0,
            originalW: imgW,
            originalH: imgH,
            cancellationToken);

        bool needsPaddingPass = firstPass is null
            || firstPass.MinCornerPeak < 0.45
            || (IsNearBorder(firstPass.Quad, imgW, imgH, marginRatio: 0.02) && firstPass.Confidence < 0.65);

        if (!needsPaddingPass)
        {
            return firstPass;
        }

        cancellationToken.ThrowIfCancellationRequested();
        int padX = Math.Max(8, (int)Math.Round(imgW * 0.12));
        int padY = Math.Max(8, (int)Math.Round(imgH * 0.12));
        using SKBitmap padded = CreateEdgeClampedPaddedBitmap(sourceBitmap, padX, padY);

        NeuralDocumentDetection? secondPass = RunSinglePass(
            session,
            usedExternal,
            padded,
            padX: padX,
            padY: padY,
            originalW: imgW,
            originalH: imgH,
            cancellationToken);

        if (firstPass is null)
        {
            return secondPass;
        }

        if (secondPass is null)
        {
            return firstPass;
        }

        return secondPass.Confidence > firstPass.Confidence + 0.03
            ? secondPass
            : firstPass;
    }

    internal static bool VerifyModelSha256(string filePath, string expectedHex)
    {
        if (!File.Exists(filePath))
        {
            return false;
        }

        using FileStream stream = File.OpenRead(filePath);
        byte[] hashBytes = SHA256.HashData(stream);
        string actualHex = Convert.ToHexString(hashBytes);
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

                if (_externalSession is not null)
                {
                    return (_externalSession, true);
                }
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

    private NeuralDocumentDetection? RunSinglePass(
        InferenceSession session,
        bool usedExternal,
        SKBitmap inputBitmap,
        int padX,
        int padY,
        int originalW,
        int originalH,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string inputName = session.InputMetadata.Keys.First();
        NodeMetadata inputMeta = session.InputMetadata[inputName];
        int[] dims = inputMeta.Dimensions;

        int inH = dims.Length >= 4 && dims[2] > 0 ? dims[2] : 256;
        int inW = dims.Length >= 4 && dims[3] > 0 ? dims[3] : 256;
        int channels = dims.Length >= 2 && dims[1] > 0 ? dims[1] : 3;
        if (channels != 3)
        {
            return null;
        }

        using SKBitmap resized = inputBitmap.Resize(
            new SKImageInfo(inW, inH, SKColorType.Rgba8888, SKAlphaType.Unpremul),
            SKFilterQuality.Medium)
            ?? throw new InvalidOperationException("Failed to resize image for document corner model.");

        byte[] rgba = new byte[checked(inW * inH * 4)];
        AlphaMaskCompositor.ReadRgbaPixels(resized, rgba);

        // DocAligner (heatmap_reg) expects BGR float32 normalized to [0..1] in NCHW layout.
        var inputTensor = new DenseTensor<float>([1, 3, inH, inW]);
        for (int y = 0; y < inH; y++)
        {
            int row = y * inW;
            for (int x = 0; x < inW; x++)
            {
                int px = (row + x) * 4;
                float r = rgba[px] * (1f / 255f);
                float g = rgba[px + 1] * (1f / 255f);
                float b = rgba[px + 2] * (1f / 255f);
                inputTensor[0, 0, y, x] = b;
                inputTensor[0, 1, y, x] = g;
                inputTensor[0, 2, y, x] = r;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        using var runOptions = new RunOptions();
        using CancellationTokenRegistration cancelReg = cancellationToken.Register(() =>
        {
            try
            {
                runOptions.Terminate = true;
            }
            catch (ObjectDisposedException)
            {
            }
        });

        try
        {
            using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> outputs = session.Run(
                [NamedOnnxValue.CreateFromTensor(inputName, inputTensor)],
                session.OutputMetadata.Keys.ToArray(),
                runOptions);

            cancellationToken.ThrowIfCancellationRequested();

            DisposableNamedOnnxValue? chosen = outputs.FirstOrDefault(o =>
                o.Name.Contains("heatmap", StringComparison.OrdinalIgnoreCase))
                ?? outputs.FirstOrDefault();

            if (chosen is null)
            {
                return null;
            }

            Tensor<float> outTensor = chosen.AsTensor<float>();
            return DecodeOutputTensor(
                outTensor,
                inputBitmap.Width,
                inputBitmap.Height,
                padX,
                padY,
                originalW,
                originalH,
                usedExternal);
        }
        catch (OnnxRuntimeException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private static NeuralDocumentDetection? DecodeOutputTensor(
        Tensor<float> tensor,
        int workW,
        int workH,
        int padX,
        int padY,
        int originalW,
        int originalH,
        bool usedExternal)
    {
        int rank = tensor.Dimensions.Length;
        if (rank == 4 && tensor.Dimensions[1] >= 4)
        {
            return DecodeHeatmapTensor(tensor, workW, workH, padX, padY, originalW, originalH, usedExternal);
        }

        if ((rank == 2 && tensor.Dimensions[1] >= 8) || (rank == 3 && tensor.Dimensions[1] >= 4 && tensor.Dimensions[2] >= 2))
        {
            return DecodePointRegressionTensor(tensor, workW, workH, padX, padY, originalW, originalH, usedExternal);
        }

        return null;
    }

    private static NeuralDocumentDetection? DecodeHeatmapTensor(
        Tensor<float> tensor,
        int workW,
        int workH,
        int padX,
        int padY,
        int originalW,
        int originalH,
        bool usedExternal)
    {
        int outH = tensor.Dimensions[2];
        int outW = tensor.Dimensions[3];
        if (outW < 4 || outH < 4)
        {
            return null;
        }

        int total = outW * outH;
        float[] channel = new float[total];
        int[] visited = new int[total];
        int[] queue = new int[total];
        PointPx[] corners = new PointPx[4];
        double minPeak = double.MaxValue;
        double sumPeak = 0.0;

        for (int c = 0; c < 4; c++)
        {
            float peak = 0f;
            for (int y = 0; y < outH; y++)
            {
                int row = y * outW;
                for (int x = 0; x < outW; x++)
                {
                    float v = tensor[0, c, y, x];
                    if (!float.IsFinite(v))
                    {
                        v = 0f;
                    }

                    channel[row + x] = v;
                    if (v > peak)
                    {
                        peak = v;
                    }
                }
            }

            if (peak < 0.22f)
            {
                return null;
            }

            float threshold = MathF.Max(0.28f, peak * 0.45f);
            int stamp = c + 1;

            double bestMass = -1.0;
            int bestCount = -1;
            double bestSumX = 0.0;
            double bestSumY = 0.0;

            for (int i = 0; i < total; i++)
            {
                if (channel[i] < threshold || visited[i] == stamp)
                {
                    continue;
                }

                int head = 0;
                int tail = 0;
                queue[tail++] = i;
                visited[i] = stamp;

                double mass = 0.0;
                double sumX = 0.0;
                double sumY = 0.0;

                while (head < tail)
                {
                    int idx = queue[head++];
                    int py = idx / outW;
                    int px = idx - (py * outW);
                    float w = channel[idx];

                    mass += w;
                    sumX += (px + 0.5) * w;
                    sumY += (py + 0.5) * w;

                    if (px > 0)
                    {
                        int n = idx - 1;
                        if (channel[n] >= threshold && visited[n] != stamp)
                        {
                            visited[n] = stamp;
                            queue[tail++] = n;
                        }
                    }

                    if (px + 1 < outW)
                    {
                        int n = idx + 1;
                        if (channel[n] >= threshold && visited[n] != stamp)
                        {
                            visited[n] = stamp;
                            queue[tail++] = n;
                        }
                    }

                    if (py > 0)
                    {
                        int n = idx - outW;
                        if (channel[n] >= threshold && visited[n] != stamp)
                        {
                            visited[n] = stamp;
                            queue[tail++] = n;
                        }
                    }

                    if (py + 1 < outH)
                    {
                        int n = idx + outW;
                        if (channel[n] >= threshold && visited[n] != stamp)
                        {
                            visited[n] = stamp;
                            queue[tail++] = n;
                        }
                    }
                }

                if (mass > bestMass || (Math.Abs(mass - bestMass) < 1e-6 && tail > bestCount))
                {
                    bestMass = mass;
                    bestCount = tail;
                    bestSumX = sumX;
                    bestSumY = sumY;
                }
            }

            if (bestMass <= 1e-6)
            {
                return null;
            }

            double cx = ((bestSumX / bestMass) / outW) * workW;
            double cy = ((bestSumY / bestMass) / outH) * workH;
            double origX = Math.Clamp(cx - padX, 0.0, originalW);
            double origY = Math.Clamp(cy - padY, 0.0, originalH);
            corners[c] = new PointPx(origX, origY);

            minPeak = Math.Min(minPeak, peak);
            sumPeak += peak;
        }

        return FinalizeNeuralDetection(corners, minPeak, sumPeak * 0.25, originalW, originalH, usedExternal);
    }

    private static NeuralDocumentDetection? DecodePointRegressionTensor(
        Tensor<float> tensor,
        int workW,
        int workH,
        int padX,
        int padY,
        int originalW,
        int originalH,
        bool usedExternal)
    {
        PointPx[] corners = new PointPx[4];
        bool is3D = tensor.Dimensions.Length == 3;
        for (int c = 0; c < 4; c++)
        {
            float nx = is3D ? tensor[0, c, 0] : tensor[0, c * 2];
            float ny = is3D ? tensor[0, c, 1] : tensor[0, (c * 2) + 1];
            if (!float.IsFinite(nx) || !float.IsFinite(ny))
            {
                return null;
            }

            double x = Math.Clamp((nx * workW) - padX, 0.0, originalW);
            double y = Math.Clamp((ny * workH) - padY, 0.0, originalH);
            corners[c] = new PointPx(x, y);
        }

        return FinalizeNeuralDetection(corners, minPeak: 0.72, meanPeak: 0.78, originalW, originalH, usedExternal);
    }

    private static NeuralDocumentDetection? FinalizeNeuralDetection(
        PointPx[] corners,
        double minPeak,
        double meanPeak,
        int originalW,
        int originalH,
        bool usedExternal)
    {
        DocumentQuadPx ordered = DocumentQuadPx.OrderClockwise(corners);
        double imgArea = originalW * (double)originalH;
        double quadArea = ordered.ComputeAreaPx();
        if (quadArea < imgArea * 0.02 || !ordered.IsValidConvexQuad(minCornerAngleDeg: 24.0, maxCornerAngleDeg: 156.0))
        {
            return null;
        }

        double confidence = Math.Clamp((0.55 * meanPeak) + (0.45 * minPeak), 0.20, 0.99);
        return new NeuralDocumentDetection(ordered, confidence, minPeak, meanPeak, usedExternal);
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
        using SKShader clamped = srcImg.ToShader(
            SKShaderTileMode.Clamp,
            SKShaderTileMode.Clamp,
            SKMatrix.CreateTranslation(padX, padY));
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
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _bundledSession?.Dispose();
            _bundledSession = null;
            _externalSession?.Dispose();
            _externalSession = null;
            _externalModelPath = null;
        }
    }
}
