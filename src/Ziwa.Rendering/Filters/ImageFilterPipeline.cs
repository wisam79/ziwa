using System.Runtime.InteropServices;
using SkiaSharp;
using Ziwa.Domain.Math;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;

namespace Ziwa.Rendering.Filters;

public sealed class ImageFilterPipeline : IDisposable
{
    public ImageFilterPipeline(
        SKImage image,
        SKRect sourceRect,
        SKFilterQuality filterQuality,
        SKColorFilter? colorFilter,
        SKImageFilter? imageFilter,
        bool ownsImage)
    {
        Image = image;
        SourceRect = sourceRect;
        FilterQuality = filterQuality;
        ColorFilter = colorFilter;
        ImageFilter = imageFilter;
        _ownsImage = ownsImage;
        _refHandle = null;
    }

    internal ImageFilterPipeline(
        RefCountedSkImage refHandle,
        SKRect sourceRect,
        SKFilterQuality filterQuality,
        SKColorFilter? colorFilter,
        SKImageFilter? imageFilter)
    {
        Image = refHandle.Image;
        SourceRect = sourceRect;
        FilterQuality = filterQuality;
        ColorFilter = colorFilter;
        ImageFilter = imageFilter;
        _ownsImage = false;
        _refHandle = refHandle;
    }

    private readonly bool _ownsImage;
    private readonly RefCountedSkImage? _refHandle;

    public SKImage Image { get; }
    public SKRect SourceRect { get; }
    public SKFilterQuality FilterQuality { get; }
    public SKColorFilter? ColorFilter { get; }
    public SKImageFilter? ImageFilter { get; }

    public static ImageFilterPipeline Prepare(
        SKImage sourceImage,
        SKRect sourceCropRect,
        double destWidthMm,
        double destHeightMm,
        double dpi,
        ImageFilterSpec filters,
        RenderQualityMode qualityMode = RenderQualityMode.PrintFullResolution,
        FilteredPreviewCache? previewCache = null)
    {
        bool isInteractive = qualityMode == RenderQualityMode.InteractivePreview;
        SKFilterQuality defaultFilterQuality = isInteractive ? SKFilterQuality.Medium : SKFilterQuality.High;

        SKColorFilter? colorFilter = BuildCombinedColorFilter(filters);
        double effectiveDpi = Math.Max(72.0, dpi);
        // Convert CSS/design blur px (at 96 DPI) into physical millimeters so blur matches across zoom, preview, PDF, export, and print.
        double blurSigmaMm = filters.BlurPx > 0.001
            ? filters.BlurPx * (DomainMath.MmPerInch / 96.0)
            : 0.0;

        bool needsPixelPass = filters.PixelateBlockSize > 1 ||
            filters.LuminanceThreshold is not null ||
            filters.Sharpen > 0.001 ||
            filters.ScanFilter != DocumentScanFilterKind.None;
        if (!needsPixelPass)
        {
            SKImageFilter? mmBlurFilter = blurSigmaMm > 0.0
                ? SKImageFilter.CreateBlur(
                    (float)Math.Clamp(blurSigmaMm, 0.01, 50.0),
                    (float)Math.Clamp(blurSigmaMm, 0.01, 50.0))
                : null;
            return new ImageFilterPipeline(
                sourceImage,
                sourceCropRect,
                defaultFilterQuality,
                colorFilter,
                mmBlurFilter,
                ownsImage: false);
        }

        double workDpi = isInteractive ? QuantizePreviewDpi(effectiveDpi) : effectiveDpi;
        float workDpiScale = (float)(workDpi / 96.0);
        int maxEdge = isInteractive ? 1536 : 4096;
        int destPxW = Math.Clamp(DomainMath.MmToPixelsRounded(Math.Max(1.0, destWidthMm), workDpi), 1, maxEdge);
        int destPxH = Math.Clamp(DomainMath.MmToPixelsRounded(Math.Max(1.0, destHeightMm), workDpi), 1, maxEdge);

        int workW = destPxW;
        int workH = destPxH;
        if (filters.PixelateBlockSize > 1)
        {
            int effectiveBlock = Math.Max(2, (int)Math.Round(filters.PixelateBlockSize * workDpiScale));
            workW = Math.Max(1, destPxW / effectiveBlock);
            workH = Math.Max(1, destPxH / effectiveBlock);
        }

        SKImageFilter? blurFilter = blurSigmaMm > 0.0
            ? SKImageFilter.CreateBlur(
                (float)Math.Clamp(blurSigmaMm * (workW / Math.Max(0.1, destWidthMm)), 0.01, 200.0),
                (float)Math.Clamp(blurSigmaMm * (workH / Math.Max(0.1, destHeightMm)), 0.01, 200.0))
            : null;

        bool keepCrispPixels = filters.PixelateBlockSize > 1 ||
            filters.LuminanceThreshold is not null ||
            filters.ScanFilter == DocumentScanFilterKind.OtsuBlackAndWhite;
        SKFilterQuality outputQuality = keepCrispPixels ? SKFilterQuality.None : defaultFilterQuality;

        FilteredPreviewKey cacheKey = default;
        if (isInteractive && previewCache is not null)
        {
            cacheKey = new FilteredPreviewKey(
                sourceImage.UniqueId,
                (int)Math.Round(sourceCropRect.Left * 10f),
                (int)Math.Round(sourceCropRect.Top * 10f),
                (int)Math.Round(sourceCropRect.Width * 10f),
                (int)Math.Round(sourceCropRect.Height * 10f),
                workW,
                workH,
                filters);

            if (previewCache.TryAcquire(cacheKey, out RefCountedSkImage? cached) && cached is not null)
            {
                colorFilter?.Dispose();
                blurFilter?.Dispose();
                return new ImageFilterPipeline(
                    cached,
                    SKRect.Create(0f, 0f, cached.Image.Width, cached.Image.Height),
                    outputQuality,
                    colorFilter: null,
                    imageFilter: null);
            }
        }

        var workInfo = new SKImageInfo(workW, workH, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var workBitmap = new SKBitmap(workInfo);
        using (var canvas = new SKCanvas(workBitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint
            {
                IsAntialias = filters.PixelateBlockSize <= 1,
                FilterQuality = filters.PixelateBlockSize > 1 ? SKFilterQuality.Low : defaultFilterQuality,
                ColorFilter = colorFilter,
                ImageFilter = blurFilter,
            };
            canvas.DrawImage(sourceImage, sourceCropRect, SKRect.Create(0f, 0f, workW, workH), paint);
        }

        colorFilter?.Dispose();
        blurFilter?.Dispose();

        if (filters.Sharpen > 0.001)
        {
            float sharpenAmount = (float)(DomainMath.Clamp(filters.Sharpen, 0.0, 1.0) * 1.15);
            DocumentScanFilterEngine.ApplyUnsharpMaskInPlace(workBitmap, sharpenAmount, threshold: 3f, maxDelta: 72f);
        }

        if (filters.LuminanceThreshold is double rawThreshold)
        {
            double threshold = DomainMath.Clamp(rawThreshold, 0.0, 1.0);
            ApplyLuminanceThresholdInPlace(workBitmap, threshold);
        }

        if (filters.ScanFilter != DocumentScanFilterKind.None)
        {
            DocumentScanFilterEngine.ApplyInPlace(workBitmap, filters.ScanFilter);
        }

        SKImage processed = SKImage.FromBitmap(workBitmap);
        if (isInteractive && previewCache is not null)
        {
            RefCountedSkImage cached = previewCache.PutAndAcquire(cacheKey, processed, out _);
            return new ImageFilterPipeline(
                cached,
                SKRect.Create(0f, 0f, cached.Image.Width, cached.Image.Height),
                outputQuality,
                colorFilter: null,
                imageFilter: null);
        }

        return new ImageFilterPipeline(
            processed,
            SKRect.Create(0f, 0f, processed.Width, processed.Height),
            outputQuality,
            colorFilter: null,
            imageFilter: null,
            ownsImage: true);
    }

    private static double QuantizePreviewDpi(double dpi) => dpi switch
    {
        <= 110.0 => 96.0,
        <= 175.0 => 150.0,
        <= 250.0 => 220.0,
        _ => 300.0,
    };

    public static SKColorFilter? BuildCombinedColorFilter(ImageFilterSpec filters)
    {
        double brightness = filters.Brightness;
        double contrast = filters.Contrast;
        double saturation = filters.Saturation;
        double temperature = filters.Temperature;
        bool applySepia = false;
        (float R, float G, float B) tint = (1f, 1f, 1f);

        switch (filters.Preset)
        {
            case PhotoFilterPreset.WarmStudio:
                brightness += 0.04;
                contrast += 0.08;
                saturation += 0.12;
                tint = (1.06f, 1.01f, 0.93f);
                break;

            case PhotoFilterPreset.CoolCrisp:
                brightness += 0.02;
                contrast += 0.12;
                saturation -= 0.08;
                tint = (0.94f, 0.99f, 1.07f);
                break;

            case PhotoFilterPreset.ClassicBw:
                contrast += 0.15;
                saturation = -1.0;
                break;

            case PhotoFilterPreset.HighKeyId:
                brightness += 0.12;
                contrast += 0.06;
                saturation -= 0.05;
                break;

            case PhotoFilterPreset.SepiaVintage:
                applySepia = true;
                break;

            case PhotoFilterPreset.VividPrint:
                brightness += 0.02;
                contrast += 0.14;
                saturation += 0.22;
                break;

            case PhotoFilterPreset.SoftPortrait:
                brightness += 0.06;
                contrast -= 0.06;
                saturation -= 0.06;
                temperature += 0.14;
                break;

            case PhotoFilterPreset.MatteFilm:
                brightness += 0.05;
                contrast -= 0.10;
                saturation -= 0.18;
                tint = (1.03f, 1.01f, 0.96f);
                break;
        }

        double clampedTemp = DomainMath.Clamp(temperature, -1.0, 1.0);
        if (Math.Abs(clampedTemp) > 0.0001)
        {
            if (clampedTemp > 0.0)
            {
                float warm = (float)clampedTemp;
                tint = (
                    tint.R * (1f + (0.18f * warm)),
                    tint.G * (1f + (0.03f * warm)),
                    tint.B * (1f - (0.18f * warm)));
            }
            else
            {
                float cool = (float)(-clampedTemp);
                tint = (
                    tint.R * (1f - (0.16f * cool)),
                    tint.G * (1f - (0.02f * cool)),
                    tint.B * (1f + (0.18f * cool)));
            }
        }

        bool hasBcs = Math.Abs(brightness) > 0.0001 ||
                       Math.Abs(contrast) > 0.0001 ||
                       Math.Abs(saturation) > 0.0001 ||
                       Math.Abs(clampedTemp) > 0.0001 ||
                       tint != (1f, 1f, 1f);

        if (!hasBcs && !applySepia)
        {
            return null;
        }

        float b = (float)DomainMath.Clamp(brightness, -1.0, 1.0);
        float c = (float)(1.0 + DomainMath.Clamp(contrast, -0.9, 2.0));
        float t = 0.5f * (1f - c);
        float s = (float)(1.0 + DomainMath.Clamp(saturation, -1.0, 2.0));

        const float rw = 0.2126f;
        const float gw = 0.7152f;
        const float bw = 0.0722f;
        float invS = 1f - s;

        float sr = invS * rw;
        float sg = invS * gw;
        float sb = invS * bw;

        float[] bcsMatrix =
        [
            c * (sr + s) * tint.R, c * sg * tint.R,       c * sb * tint.R,       0f, b + t,
            c * sr * tint.G,       c * (sg + s) * tint.G, c * sb * tint.G,       0f, b + t,
            c * sr * tint.B,       c * sg * tint.B,       c * (sb + s) * tint.B, 0f, b + t,
            0f,                    0f,                    0f,                    1f, 0f,
        ];

        if (!applySepia)
        {
            return SKColorFilter.CreateColorMatrix(bcsMatrix);
        }

        using SKColorFilter bcsFilter = SKColorFilter.CreateColorMatrix(bcsMatrix);

        float[] sepiaMatrix =
        [
            0.393f, 0.769f, 0.189f, 0f, 0f,
            0.349f, 0.686f, 0.168f, 0f, 0f,
            0.272f, 0.534f, 0.131f, 0f, 0f,
            0f,     0f,     0f,     1f, 0f,
        ];
        using SKColorFilter sepiaFilter = SKColorFilter.CreateColorMatrix(sepiaMatrix);
        return SKColorFilter.CreateCompose(bcsFilter, sepiaFilter);
    }

    private static void ApplyLuminanceThresholdInPlace(SKBitmap bitmap, double threshold)
    {
        IntPtr ptr = bitmap.GetPixels(out IntPtr byteLen);
        int count = (int)byteLen;
        if (ptr == IntPtr.Zero || count <= 0)
        {
            return;
        }

        byte[] buffer = new byte[count];
        Marshal.Copy(ptr, buffer, 0, count);

        for (int i = 0; i + 3 < count; i += 4)
        {
            byte r = buffer[i];
            byte g = buffer[i + 1];
            byte b = buffer[i + 2];
            double lum = ((0.2126 * r) + (0.7152 * g) + (0.0722 * b)) / 255.0;
            byte bw = lum >= threshold ? (byte)255 : (byte)0;
            buffer[i] = bw;
            buffer[i + 1] = bw;
            buffer[i + 2] = bw;
        }

        Marshal.Copy(buffer, 0, ptr, count);
    }

    public void Dispose()
    {
        ColorFilter?.Dispose();
        ImageFilter?.Dispose();
        if (_refHandle is not null)
        {
            _refHandle.Release();
        }
        else if (_ownsImage)
        {
            Image.Dispose();
        }
    }
}
