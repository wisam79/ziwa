using System.Runtime.InteropServices;
using SkiaSharp;
using Ziwa.Domain.Math;
using Ziwa.Domain.Primitives;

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
    }

    private readonly bool _ownsImage;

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
        float dpiScale = (float)(effectiveDpi / 96.0);
        SKImageFilter? blurFilter = filters.BlurPx > 0.001
            ? SKImageFilter.CreateBlur(
                (float)Math.Clamp(filters.BlurPx * dpiScale, 0.01, 200.0),
                (float)Math.Clamp(filters.BlurPx * dpiScale, 0.01, 200.0))
            : null;

        bool needsPixelPass = filters.PixelateBlockSize > 1 ||
            filters.LuminanceThreshold is not null ||
            filters.Sharpen > 0.001 ||
            filters.ScanFilter != DocumentScanFilterKind.None;
        if (!needsPixelPass)
        {
            return new ImageFilterPipeline(
                sourceImage,
                sourceCropRect,
                defaultFilterQuality,
                colorFilter,
                blurFilter,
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

            if (previewCache.TryGet(cacheKey, out SKImage? cached) && cached is not null)
            {
                colorFilter?.Dispose();
                blurFilter?.Dispose();
                return new ImageFilterPipeline(
                    cached,
                    SKRect.Create(0f, 0f, cached.Width, cached.Height),
                    outputQuality,
                    colorFilter: null,
                    imageFilter: null,
                    ownsImage: false);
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
            SKImage cached = previewCache.Put(cacheKey, processed, out bool ownedByCache);
            return new ImageFilterPipeline(
                cached,
                SKRect.Create(0f, 0f, cached.Width, cached.Height),
                outputQuality,
                colorFilter: null,
                imageFilter: null,
                ownsImage: !ownedByCache);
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
        if (_ownsImage)
        {
            Image.Dispose();
        }
    }
}

public readonly record struct FilteredPreviewKey(
    uint SourceImageUniqueId,
    int CropLeftTenth,
    int CropTopTenth,
    int CropWidthTenth,
    int CropHeightTenth,
    int WorkWidth,
    int WorkHeight,
    ImageFilterSpec Filters);

public sealed class FilteredPreviewCache : IDisposable
{
    private readonly long _maxBytes;
    private readonly int _maxEntries;
    private readonly Lock _gate = new();
    private readonly Dictionary<FilteredPreviewKey, LinkedListNode<CacheEntry>> _entries = new();
    private readonly LinkedList<CacheEntry> _lru = new();
    private long _currentBytes;
    private bool _disposed;

    public FilteredPreviewCache(long maxBytes = 24L * 1024L * 1024L, int maxEntries = 16)
    {
        _maxBytes = Math.Max(1024L * 1024L, maxBytes);
        _maxEntries = Math.Max(2, maxEntries);
    }

    public bool TryGet(FilteredPreviewKey key, out SKImage? image)
    {
        lock (_gate)
        {
            if (_disposed || !_entries.TryGetValue(key, out LinkedListNode<CacheEntry>? node))
            {
                image = null;
                return false;
            }

            _lru.Remove(node);
            _lru.AddFirst(node);
            image = node.Value.Image;
            return true;
        }
    }

    public SKImage Put(FilteredPreviewKey key, SKImage image) => Put(key, image, out _);

    internal SKImage Put(FilteredPreviewKey key, SKImage image, out bool ownedByCache)
    {
        long estimatedBytes = Math.Max(1L, (long)image.Width * image.Height * 4L);
        lock (_gate)
        {
            if (_disposed)
            {
                // The cache no longer accepts entries, so ownership stays with the caller.
                ownedByCache = false;
                return image;
            }

            if (_entries.TryGetValue(key, out LinkedListNode<CacheEntry>? existing))
            {
                image.Dispose();
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                ownedByCache = true;
                return existing.Value.Image;
            }

            var node = new LinkedListNode<CacheEntry>(new CacheEntry(key, image, estimatedBytes));
            _lru.AddFirst(node);
            _entries[key] = node;
            _currentBytes += estimatedBytes;

            while ((_currentBytes > _maxBytes || _lru.Count > _maxEntries) && _lru.Count > 1)
            {
                LinkedListNode<CacheEntry>? oldest = _lru.Last;
                if (oldest is null)
                {
                    break;
                }

                _lru.RemoveLast();
                _entries.Remove(oldest.Value.Key);
                _currentBytes -= oldest.Value.ByteSize;
                oldest.Value.Image.Dispose();
            }

            ownedByCache = true;
            return image;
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
            foreach (CacheEntry entry in _lru)
            {
                entry.Image.Dispose();
            }

            _lru.Clear();
            _entries.Clear();
            _currentBytes = 0;
        }
    }

    private sealed record CacheEntry(FilteredPreviewKey Key, SKImage Image, long ByteSize);
}
