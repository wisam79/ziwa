using SkiaSharp;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;

namespace Ziwa.Rendering.Filters;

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
    private readonly SkImageLruCache<FilteredPreviewKey> _cache;

    public FilteredPreviewCache(long maxBytes = 24L * 1024L * 1024L, int maxEntries = 16)
    {
        _cache = new SkImageLruCache<FilteredPreviewKey>(
            Math.Max(1024L * 1024L, maxBytes),
            Math.Max(2, maxEntries),
            throwOnDisposedPut: false);
    }

    public bool TryGet(FilteredPreviewKey key, out SKImage? image) => _cache.TryGet(key, out image);
    internal bool TryAcquire(FilteredPreviewKey key, out RefCountedSkImage? handle) => _cache.TryAcquire(key, out handle);
    public SKImage Put(FilteredPreviewKey key, SKImage image) => _cache.Put(key, image);
    internal RefCountedSkImage PutAndAcquire(FilteredPreviewKey key, SKImage image, out bool ownedByCache) =>
        _cache.PutAndAcquire(key, image, out ownedByCache);
    public void Dispose() => _cache.Dispose();
}
