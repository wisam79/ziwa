using SkiaSharp;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Assets;

public sealed class DisplayProxyCache : IDisposable
{
    private readonly long _maxBytes;
    private readonly Lock _gate = new();
    private readonly Dictionary<AssetId, LinkedListNode<CacheEntry>> _entries = new();
    private readonly LinkedList<CacheEntry> _lru = new();
    private long _currentBytes;
    private bool _disposed;

    public DisplayProxyCache(long maxBytes = 256L * 1024L * 1024L)
    {
        if (maxBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBytes), "Cache byte budget must be positive.");
        }

        _maxBytes = maxBytes;
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public long CurrentBytes
    {
        get
        {
            lock (_gate)
            {
                return _currentBytes;
            }
        }
    }

    public bool TryGet(AssetId id, out SKImage? image)
    {
        lock (_gate)
        {
            if (_disposed || !_entries.TryGetValue(id, out var node))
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

    internal bool TryAcquire(AssetId id, out RefCountedSkImage? handle)
    {
        lock (_gate)
        {
            if (_disposed || !_entries.TryGetValue(id, out var node) || !node.Value.Handle.TryAddRef())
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

    public SKImage Put(AssetId id, SKImage image)
    {
        RefCountedSkImage handle = PutAndAcquire(id, image);
        handle.Release();
        return handle.Image;
    }

    internal RefCountedSkImage PutAndAcquire(AssetId id, SKImage image)
    {
        long estimatedBytes = Math.Max(1L, (long)image.Width * image.Height * 4L);
        List<RefCountedSkImage>? evicted = null;
        RefCountedSkImage result;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_entries.TryGetValue(id, out var existing) && existing.Value.Handle.TryAddRef())
            {
                image.Dispose();
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                return existing.Value.Handle;
            }

            var newHandle = new RefCountedSkImage(image);
            newHandle.TryAddRef(); // Caller lease ref (total = 2: 1 cache + 1 caller)
            var entry = new CacheEntry(id, newHandle, estimatedBytes);
            var node = new LinkedListNode<CacheEntry>(entry);
            _lru.AddFirst(node);
            _entries[id] = node;
            _currentBytes += estimatedBytes;

            while (_currentBytes > _maxBytes && _lru.Count > 1)
            {
                LinkedListNode<CacheEntry>? oldest = _lru.Last;
                if (oldest is null)
                {
                    break;
                }

                _lru.RemoveLast();
                _entries.Remove(oldest.Value.Id);
                _currentBytes -= oldest.Value.ByteSize;
                evicted ??= [];
                evicted.Add(oldest.Value.Handle);
            }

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

    private sealed record CacheEntry(AssetId Id, RefCountedSkImage Handle, long ByteSize);
}
