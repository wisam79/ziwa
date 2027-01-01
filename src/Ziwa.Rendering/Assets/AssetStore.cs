using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;
using Svg.Skia;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Stickers;
using Ziwa.Rendering.Svg;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Assets;

public sealed record AssetMetadata(AssetId Id, int WidthPx, int HeightPx, SKEncodedOrigin Origin);

public readonly struct AssetImageLease : IDisposable
{
    private readonly bool _ownsDisposal;
    private readonly RefCountedSkImage? _refHandle;

    public AssetImageLease(SKImage? image, bool ownsDisposal)
    {
        Image = image;
        _ownsDisposal = ownsDisposal;
        _refHandle = null;
    }

    internal AssetImageLease(RefCountedSkImage refHandle)
    {
        Image = refHandle.Image;
        _ownsDisposal = false;
        _refHandle = refHandle;
    }

    public SKImage? Image { get; }

    public void Dispose()
    {
        if (_refHandle is not null)
        {
            _refHandle.Release();
        }
        else if (_ownsDisposal)
        {
            Image?.Dispose();
        }
    }
}

public interface IRenderAssetProvider
{
    AssetImageLease AcquireImage(AssetId assetId, RenderQualityMode qualityMode);
    SKPicture? AcquireSvgPicture(AssetId svgAssetId);
    SKPicture? GetOrBuildSvgPicture(string rawSvgXml);
}

public sealed class AssetStore : IRenderAssetProvider, IDisposable
{
    public const int MaxPreviewEdgePx = 2048;
    public const int MaxImageEdgePx = 32768;
    public const long MaxImagePixels = 100_000_000L;

    private readonly ConcurrentDictionary<AssetId, StoredAsset> _assets = new();
    private readonly ConcurrentDictionary<AssetId, StoredSvgAsset> _svgAssets = new();
    private readonly DisplayProxyCache _previewCache;
    private readonly FontRegistry _fontRegistry;
    private readonly HarfBuzzArabicShaper _shaper;
    private readonly bool _ownsFontRegistry;
    private bool _disposed;

    public AssetStore(long previewCacheMaxBytes = 256L * 1024L * 1024L)
    {
        _previewCache = new DisplayProxyCache(previewCacheMaxBytes);
        _fontRegistry = new FontRegistry();
        _shaper = new HarfBuzzArabicShaper(_fontRegistry);
        _ownsFontRegistry = true;
    }

    public AssetStore(
        FontRegistry fontRegistry,
        HarfBuzzArabicShaper shaper,
        long previewCacheMaxBytes = 256L * 1024L * 1024L)
    {
        _previewCache = new DisplayProxyCache(previewCacheMaxBytes);
        _fontRegistry = fontRegistry;
        _shaper = shaper;
        _ownsFontRegistry = false;
    }

    private readonly AssetStore? _parent;
    private long _remainingOriginalBytes = long.MaxValue;

    private AssetStore(AssetStore parent, long maxOriginalBytes)
        : this(parent._fontRegistry, parent._shaper, previewCacheMaxBytes: 32L * 1024 * 1024)
    {
        _parent = parent;
        _remainingOriginalBytes = Math.Min(maxOriginalBytes, parent._remainingOriginalBytes);
    }

    // A batch can itself be staged under a dialog. Only promoted originals survive disposal.
    public AssetStore CreateStage(long maxOriginalBytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(maxOriginalBytes);
        return new AssetStore(this, maxOriginalBytes);
    }

    private StoredAsset? FindOriginal(AssetId id) =>
        _assets.TryGetValue(id, out StoredAsset? stored) ? stored : _parent?.FindOriginal(id);

    public void Promote(IEnumerable<AssetId> ids)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        AssetStore parent = _parent ?? throw new InvalidOperationException("Not a staging store.");
        lock (parent._assets)
        {
            ObjectDisposedException.ThrowIf(parent._disposed, parent);
            // Preflight the entire selection before publishing any immutable records.
            StoredAsset[] additions = ids.Distinct().Where(id => parent.FindOriginal(id) is null)
                .Select(id => FindOriginal(id) ?? throw new InvalidOperationException("Missing staged image."))
                .ToArray();
            parent.CheckCapacity(additions.Sum(asset => asset.EncodedBytes.LongLength));
            foreach (StoredAsset asset in additions)
            {
                if (parent._assets.TryAdd(asset.Metadata.Id, asset) && parent._parent is not null)
                    parent._remainingOriginalBytes -= asset.EncodedBytes.Length;
            }
        }
    }

    private void CheckCapacity(long size)
    {
        if (size > _remainingOriginalBytes)
            throw new InvalidDataException("Staged image byte limit exceeded.");
    }

    // A thumbnail must not populate or evict the workspace's larger display proxies.
    public SKBitmap CreateThumbnail(AssetId id)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        StoredAsset asset = FindOriginal(id) ?? throw new InvalidDataException("Missing image.");
        using SKImage image = DecodeNormalized(asset.EncodedBytes, maxEdgePx: 80, requireComplete: true);
        return SKBitmap.FromImage(image) ?? throw new InvalidDataException("Could not create thumbnail.");
    }

    public int AssetCount => _assets.Count;
    public int SvgAssetCount => _svgAssets.Count;
    public int CachedPreviewCount => _previewCache.Count;

    public AssetId RegisterAsset(ReadOnlySpan<byte> encodedBytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (encodedBytes.IsEmpty)
        {
            throw new ArgumentException("Asset payload cannot be empty.", nameof(encodedBytes));
        }

        byte[] hash = SHA256.HashData(encodedBytes);
        var id = new AssetId(Convert.ToHexStringLower(hash));

        if (FindOriginal(id) is not null)
        {
            return id;
        }

        CheckCapacity(encodedBytes.Length);
        byte[] copy = encodedBytes.ToArray();
        using SKData data = SKData.CreateCopy(copy);
        using SKCodec? codec = SKCodec.Create(data);
        if (codec is null)
        {
            throw new InvalidDataException("Encoded bytes do not represent a valid raster image.");
        }

        if (codec.Info.Width <= 0 || codec.Info.Height <= 0 ||
            codec.Info.Width > MaxImageEdgePx || codec.Info.Height > MaxImageEdgePx ||
            (long)codec.Info.Width * codec.Info.Height > MaxImagePixels)
        {
            throw new InvalidDataException(
                $"Image dimensions ({codec.Info.Width}x{codec.Info.Height}) exceed allowed limits ({MaxImageEdgePx}px edge, {MaxImagePixels} pixels).");
        }

        SKEncodedOrigin origin = codec.EncodedOrigin;
        bool swapsAxes = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int logicalWidth = swapsAxes ? codec.Info.Height : codec.Info.Width;
        int logicalHeight = swapsAxes ? codec.Info.Width : codec.Info.Height;

        var metadata = new AssetMetadata(id, logicalWidth, logicalHeight, origin);
        lock (_assets)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (FindOriginal(id) is null)
            {
                CheckCapacity(copy.Length);
                if (_assets.TryAdd(id, new StoredAsset(copy, metadata)) && _parent is not null)
                    _remainingOriginalBytes -= copy.Length;
            }
        }
        return id;
    }

    public AssetId RegisterSvgAsset(string rawSvgXml)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        string sanitized = SvgSanitizer.Sanitize(rawSvgXml);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sanitized));
        var id = new AssetId($"svg-{Convert.ToHexStringLower(hash)}");

        if (_svgAssets.ContainsKey(id))
        {
            return id;
        }

        string expandedSvg = StickerVectorCodeExpander.ExpandCodeElements(sanitized);
        string outlinedSvg = SvgArabicTextOutliner.OutlineTextElements(expandedSvg, _fontRegistry, _shaper);
        byte[] renderBytes = Encoding.UTF8.GetBytes(outlinedSvg);

        var skSvg = new SKSvg();
        using var stream = new MemoryStream(renderBytes, writable: false);
        skSvg.Load(stream);
        if (skSvg.Picture is null)
        {
            skSvg.Dispose();
            throw new InvalidDataException("Sanitized SVG failed to parse into a vector picture.");
        }

        if (!_svgAssets.TryAdd(id, new StoredSvgAsset(sanitized, skSvg)))
        {
            skSvg.Dispose();
        }

        return id;
    }

    public bool TryGetEncodedBytes(AssetId assetId, out byte[]? bytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (FindOriginal(assetId) is { } stored)
        {
            bytes = (byte[])stored.EncodedBytes.Clone();
            return true;
        }

        bytes = null;
        return false;
    }

    public bool TryGetMetadata(AssetId assetId, out AssetMetadata? metadata)
    {
        if (FindOriginal(assetId) is { } stored)
        {
            metadata = stored.Metadata;
            return true;
        }

        metadata = null;
        return false;
    }

    public bool TryGetSanitizedSvg(AssetId svgAssetId, out string? sanitizedXml)
    {
        if (_svgAssets.TryGetValue(svgAssetId, out StoredSvgAsset? stored))
        {
            sanitizedXml = stored.SanitizedXml;
            return true;
        }

        sanitizedXml = null;
        return false;
    }

    public AssetImageLease AcquireImage(AssetId assetId, RenderQualityMode qualityMode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_assets.TryGetValue(assetId, out StoredAsset? stored))
        {
            return _parent?.AcquireImage(assetId, qualityMode) ?? default;
        }

        if (qualityMode == RenderQualityMode.InteractivePreview)
        {
            if (_previewCache.TryAcquire(assetId, out RefCountedSkImage? cached) && cached is not null)
            {
                return new AssetImageLease(cached);
            }

            SKImage decodedPreview = DecodeNormalized(stored.EncodedBytes, _parent is null ? MaxPreviewEdgePx : 1024);
            RefCountedSkImage cachedInstance = _previewCache.PutAndAcquire(assetId, decodedPreview);
            return new AssetImageLease(cachedInstance);
        }

        SKImage fullRes = DecodeNormalized(stored.EncodedBytes, maxEdgePx: null);
        return new AssetImageLease(fullRes, ownsDisposal: true);
    }

    public SKPicture? AcquireSvgPicture(AssetId svgAssetId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _svgAssets.TryGetValue(svgAssetId, out StoredSvgAsset? stored)
            ? stored.Svg.Picture
            : _parent?.AcquireSvgPicture(svgAssetId);
    }

    public SKPicture? GetOrBuildSvgPicture(string rawSvgXml)
    {
        AssetId id = RegisterSvgAsset(rawSvgXml);
        return AcquireSvgPicture(id);
    }

    private static SKImage DecodeNormalized(byte[] encodedBytes, int? maxEdgePx, bool requireComplete = false)
    {
        using SKData data = SKData.CreateCopy(encodedBytes);
        using SKCodec? codec = SKCodec.Create(data);
        if (codec is null)
        {
            throw new InvalidDataException("Unable to create SKCodec for registered asset.");
        }

        SKImageInfo decodeInfo = codec.Info;
        if (maxEdgePx is int maxEdge && maxEdge > 0)
        {
            int longest = Math.Max(decodeInfo.Width, decodeInfo.Height);
            if (longest > maxEdge)
            {
                float desiredScale = (float)maxEdge / longest;
                SKSizeI scaled = codec.GetScaledDimensions(desiredScale);
                if (scaled.Width > 0 && scaled.Height > 0)
                {
                    decodeInfo = decodeInfo.WithSize(scaled.Width, scaled.Height);
                }
            }
        }

        decodeInfo = decodeInfo.WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Premul);
        using var decodedBitmap = new SKBitmap(decodeInfo);
        SKCodecResult result = codec.GetPixels(decodeInfo, decodedBitmap.GetPixels());
        if (result != SKCodecResult.Success && (requireComplete || result != SKCodecResult.IncompleteInput))
        {
            throw new InvalidDataException($"Failed to decode raster asset ({result}).");
        }

        SKEncodedOrigin origin = codec.EncodedOrigin;
        int srcW = decodedBitmap.Width;
        int srcH = decodedBitmap.Height;
        int targetW = srcW;
        int targetH = srcH;

        if (maxEdgePx is int targetMaxEdge && targetMaxEdge > 0)
        {
            int longest = Math.Max(srcW, srcH);
            if (longest > targetMaxEdge)
            {
                double scale = (double)targetMaxEdge / longest;
                targetW = Math.Max(1, (int)Math.Round(srcW * scale));
                targetH = Math.Max(1, (int)Math.Round(srcH * scale));
            }
        }

        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
        {
            if (targetW == srcW && targetH == srcH)
            {
                return SKImage.FromBitmap(decodedBitmap);
            }

            using SKBitmap? resized = decodedBitmap.Resize(
                new SKImageInfo(targetW, targetH, SKColorType.Rgba8888, SKAlphaType.Premul),
                SKFilterQuality.Medium)
                ?? throw new InvalidOperationException("Failed to resize preview bitmap.");
            return SKImage.FromBitmap(resized);
        }

        bool swapsAxes = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int outWidth = swapsAxes ? targetH : targetW;
        int outHeight = swapsAxes ? targetW : targetH;

        using var orientedBitmap = new SKBitmap(new SKImageInfo(outWidth, outHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(orientedBitmap))
        {
            canvas.Clear(SKColors.Transparent);
            SKMatrix orientationMatrix = CreateExifOrientationMatrix(origin, targetW, targetH);
            if (targetW != srcW || targetH != srcH)
            {
                SKMatrix downscale = SKMatrix.CreateScale((float)targetW / srcW, (float)targetH / srcH);
                orientationMatrix = orientationMatrix.PreConcat(downscale);
            }

            canvas.SetMatrix(orientationMatrix);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.High };
            canvas.DrawBitmap(decodedBitmap, 0f, 0f, paint);
        }

        return SKImage.FromBitmap(orientedBitmap);
    }

    private static SKMatrix CreateExifOrientationMatrix(SKEncodedOrigin origin, int srcWidth, int srcHeight)
    {
        return origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1f, 0f, srcWidth, 0f, 1f, 0f, 0f, 0f, 1f),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1f, 0f, srcWidth, 0f, -1f, srcHeight, 0f, 0f, 1f),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1f, 0f, 0f, 0f, -1f, srcHeight, 0f, 0f, 1f),
            SKEncodedOrigin.LeftTop => new SKMatrix(0f, 1f, 0f, 1f, 0f, 0f, 0f, 0f, 1f),
            SKEncodedOrigin.RightTop => new SKMatrix(0f, -1f, srcHeight, 1f, 0f, 0f, 0f, 0f, 1f),
            SKEncodedOrigin.RightBottom => new SKMatrix(0f, -1f, srcHeight, -1f, 0f, srcWidth, 0f, 0f, 1f),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0f, 1f, 0f, -1f, 0f, srcWidth, 0f, 0f, 1f),
            _ => SKMatrix.Identity,
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (_assets)
        {
            _disposed = true;
            _assets.Clear();
        }
        _previewCache.Dispose();

        foreach (StoredSvgAsset svg in _svgAssets.Values)
        {
            svg.Svg.Dispose();
        }

        _svgAssets.Clear();

        if (_ownsFontRegistry)
        {
            _fontRegistry.Dispose();
        }
    }

    private sealed record StoredAsset(byte[] EncodedBytes, AssetMetadata Metadata);
    private sealed record StoredSvgAsset(string SanitizedXml, SKSvg Svg);
}
