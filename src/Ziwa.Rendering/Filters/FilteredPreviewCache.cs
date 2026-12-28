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
            image = node.Value.Handle.Image;
            return true;
        }
    }

    internal bool TryAcquire(FilteredPreviewKey key, out RefCountedSkImage? handle)
    {
        lock (_gate)
        {
            if (_disposed || !_entries.TryGetValue(key, out LinkedListNode<CacheEntry>? node) || !node.Value.Handle.TryAddRef())
            {
                handle = null;
                return false;
            }

            _lru.Remove(node);
            _lru.AddFirst(node);
            handle = node.Value.Handle;
            return true;
        }
    }

    public SKImage Put(FilteredPreviewKey key, SKImage image)
    {
        RefCountedSkImage handle = PutAndAcquire(key, image, out _);
        handle.Release();
        return handle.Image;
    }

    internal RefCountedSkImage PutAndAcquire(FilteredPreviewKey key, SKImage image, out bool ownedByCache)
    {
        long estimatedBytes = Math.Max(1L, (long)image.Width * image.Height * 4L);
        List<RefCountedSkImage>? evicted = null;
        RefCountedSkImage result;

        lock (_gate)
        {
            if (_disposed)
            {
                ownedByCache = false;
                return new RefCountedSkImage(image);
            }

            if (_entries.TryGetValue(key, out LinkedListNode<CacheEntry>? existing) && existing.Value.Handle.TryAddRef())
            {
                image.Dispose();
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                ownedByCache = true;
                return existing.Value.Handle;
            }

            var newHandle = new RefCountedSkImage(image);
            newHandle.TryAddRef(); // Caller lease ref (total = 2: 1 cache + 1 caller)
            var node = new LinkedListNode<CacheEntry>(new CacheEntry(key, newHandle, estimatedBytes));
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
                evicted ??= [];
                evicted.Add(oldest.Value.Handle);
            }

            ownedByCache = true;
            result = newHandle;
        }

        if (evicted is not null)
        {
            foreach (RefCountedSkImage handle in evicted)
            {
                handle.Release();
            }
        }

        return result;
    }

    public void Dispose()
    {
        List<RefCountedSkImage> toRelease;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            toRelease = _lru.Select(static e => e.Handle).ToList();
            _lru.Clear();
            _entries.Clear();
            _currentBytes = 0;
        }

        foreach (RefCountedSkImage handle in toRelease)
        {
            handle.Release();
        }
    }

    private sealed record CacheEntry(FilteredPreviewKey Key, RefCountedSkImage Handle, long ByteSize);
}
