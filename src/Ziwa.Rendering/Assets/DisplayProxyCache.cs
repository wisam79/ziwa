using SkiaSharp;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Assets;

public sealed class DisplayProxyCache : IDisposable
{
    private readonly SkImageLruCache<AssetId> _cache;

    public DisplayProxyCache(long maxBytes = 256L * 1024L * 1024L)
    {
        _cache = new SkImageLruCache<AssetId>(maxBytes, throwOnDisposedPut: true);
    }

    public int Count => _cache.Count;
    public long CurrentBytes => _cache.CurrentBytes;

    public bool TryGet(AssetId id, out SKImage? image) => _cache.TryGet(id, out image);
    internal bool TryAcquire(AssetId id, out RefCountedSkImage? handle) => _cache.TryAcquire(id, out handle);
    public SKImage Put(AssetId id, SKImage image) => _cache.Put(id, image);
    internal RefCountedSkImage PutAndAcquire(AssetId id, SKImage image) => _cache.PutAndAcquire(id, image, out _);
    public void Dispose() => _cache.Dispose();
}
