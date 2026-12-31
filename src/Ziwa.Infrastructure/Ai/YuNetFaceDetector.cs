using System.Runtime.InteropServices;
using OpenCvSharp;
using SkiaSharp;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Scanner;
using Ziwa.Rendering.Ai;

namespace Ziwa.Infrastructure.Ai;

public sealed class YuNetFaceDetector : IDisposable
{
    public const string BundledModelFileName = "face_detection_yunet_2023mar.onnx";
    private const int MaxInferenceEdgePx = 640;
    private const float ScoreThreshold = 0.65f;
    private const float NmsThreshold = 0.30f;

    private readonly Func<string?> _resolveCustomModelPath;
    private readonly Lock _gate = new();
    private FaceDetectorYN? _detector;
    private string? _loadedModelPath;
    private int _configuredWidth;
    private int _configuredHeight;
    private bool _disposed;

    public YuNetFaceDetector(Func<string?>? resolveCustomModelPath = null)
    {
        _resolveCustomModelPath = resolveCustomModelPath ?? (() => null);
    }

    public static string? ResolveBundledModelPath()
    {
        string candidate = Path.Combine(AppContext.BaseDirectory, "Models", BundledModelFileName);
        return File.Exists(candidate) ? candidate : null;
    }

    public string? ResolveActiveModelPath()
    {
        string? custom = _resolveCustomModelPath();
        if (!string.IsNullOrWhiteSpace(custom) &&
            File.Exists(custom) &&
            Path.GetFileName(custom).Contains("yunet", StringComparison.OrdinalIgnoreCase))
        {
            return custom;
        }

        return ResolveBundledModelPath();
    }

    public bool IsModelAvailable => ResolveActiveModelPath() is not null;

    public FaceRectPx? TryDetectPrimaryFace(SKBitmap logicalBitmap)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(logicalBitmap);

        string? modelPath = ResolveActiveModelPath();
        if (string.IsNullOrWhiteSpace(modelPath))
        {
            return null;
        }

        int fullW = logicalBitmap.Width;
        int fullH = logicalBitmap.Height;
        if (fullW < 16 || fullH < 16)
        {
            return null;
        }

        double scale = Math.Max(fullW, fullH) > MaxInferenceEdgePx
            ? (double)MaxInferenceEdgePx / Math.Max(fullW, fullH)
            : 1.0;
        int workW = Math.Max(32, (int)Math.Round(fullW * scale));
        int workH = Math.Max(32, (int)Math.Round(fullH * scale));

        using SKBitmap resized = logicalBitmap.Resize(
            new SKImageInfo(workW, workH, SKColorType.Rgba8888, SKAlphaType.Unpremul),
            SKFilterQuality.Medium)
            ?? throw new InvalidOperationException("Failed to resize bitmap for YuNet face detection.");

        byte[] rgba = new byte[checked(workW * workH * 4)];
        AlphaMaskCompositor.ReadRgbaPixels(resized, rgba);

        try
        {
            using var bgr = ConvertRgbaToBgrMat(rgba, workW, workH);
            using var faces = new Mat();

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (!EnsureDetector(modelPath, workW, workH))
                {
                    return null;
                }

                _detector!.Detect(bgr, faces);
            }

            if (faces.Empty() || faces.Rows <= 0 || faces.Cols < 15)
            {
                return null;
            }

            double invScaleX = (double)fullW / workW;
            double invScaleY = (double)fullH / workH;

            int rowCount = faces.Rows;
            int bestRow = -1;
            double bestPriority = double.NegativeInfinity;
            for (int r = 0; r < rowCount; r++)
            {
                float w = faces.At<float>(r, 2);
                float h = faces.At<float>(r, 3);
                float score = faces.At<float>(r, 14);
                if (w <= 1f || h <= 1f || !float.IsFinite(score) || score < ScoreThreshold)
                {
                    continue;
                }

                double priority = w * h * score;
                if (priority > bestPriority)
                {
                    bestPriority = priority;
                    bestRow = r;
                }
            }

            if (bestRow < 0)
            {
                return null;
            }

            double x = Math.Clamp(faces.At<float>(bestRow, 0) * invScaleX, 0.0, fullW);
            double y = Math.Clamp(faces.At<float>(bestRow, 1) * invScaleY, 0.0, fullH);
            double boxW = Math.Clamp(faces.At<float>(bestRow, 2) * invScaleX, 1.0, fullW - x);
            double boxH = Math.Clamp(faces.At<float>(bestRow, 3) * invScaleY, 1.0, fullH - y);

            var rightEye = new PointPx(faces.At<float>(bestRow, 4) * invScaleX, faces.At<float>(bestRow, 5) * invScaleY);
            var leftEye = new PointPx(faces.At<float>(bestRow, 6) * invScaleX, faces.At<float>(bestRow, 7) * invScaleY);
            var nose = new PointPx(faces.At<float>(bestRow, 8) * invScaleX, faces.At<float>(bestRow, 9) * invScaleY);
            var rightMouth = new PointPx(faces.At<float>(bestRow, 10) * invScaleX, faces.At<float>(bestRow, 11) * invScaleY);
            var leftMouth = new PointPx(faces.At<float>(bestRow, 12) * invScaleX, faces.At<float>(bestRow, 13) * invScaleY);
            double confidence = Math.Clamp(faces.At<float>(bestRow, 14), 0.0, 1.0);

            var landmarks = new FaceLandmarksPx(rightEye, leftEye, nose, rightMouth, leftMouth);
            return new FaceRectPx(x, y, boxW, boxH, confidence, landmarks);
        }
        catch (Exception ex) when (ex is DllNotFoundException or TypeInitializationException or OpenCVException)
        {
            return null;
        }
    }

    private bool EnsureDetector(string modelPath, int width, int height)
    {
        if (_detector is not null &&
            string.Equals(_loadedModelPath, modelPath, StringComparison.Ordinal) &&
            _configuredWidth == width &&
            _configuredHeight == height)
        {
            return true;
        }

        _detector?.Dispose();
        _detector = null;
        _loadedModelPath = null;

        try
        {
            _detector = FaceDetectorYN.Create(
                model: modelPath,
                config: string.Empty,
                inputSize: new Size(width, height),
                scoreThreshold: ScoreThreshold,
                nmsThreshold: NmsThreshold,
                topK: 5000);
            _loadedModelPath = modelPath;
            _configuredWidth = width;
            _configuredHeight = height;
            return true;
        }
        catch
        {
            _detector?.Dispose();
            _detector = null;
            return false;
        }
    }

    private static Mat ConvertRgbaToBgrMat(byte[] rgba, int width, int height)
    {
        var rgbaMat = new Mat(height, width, MatType.CV_8UC4);
        try
        {
            Marshal.Copy(rgba, 0, rgbaMat.Data, rgba.Length);
            var bgrMat = new Mat();
            Cv2.CvtColor(rgbaMat, bgrMat, ColorConversionCodes.RGBA2BGR);
            return bgrMat;
        }
        finally
        {
            rgbaMat.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _detector?.Dispose();
            _detector = null;
        }
    }
}
