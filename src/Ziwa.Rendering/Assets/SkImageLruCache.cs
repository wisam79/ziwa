using SkiaSharp;

namespace Ziwa.Rendering.Assets;

internal sealed class SkImageLruCache<TKey> : IDisposable where TKey : notnull
{
    private readonly long _maxBytes;
    private readonly int? _maxEntries;
    private readonly bool _throwOnDisposedPut;
    private readonly Lock _gate = new();
    private readonly Dictionary<TKey, LinkedListNode<CacheEntry>> _entries = new();
    private readonly LinkedList<CacheEntry> _lru = new();
    private long _currentBytes;
    private bool _disposed;

    public SkImageLruCache(long maxBytes, int? maxEntries = null, bool throwOnDisposedPut = false)
    {
        if (maxBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBytes), "Cache byte budget must be positive.");
        }

        _maxBytes = maxBytes;
        _maxEntries = maxEntries;
        _throwOnDisposedPut = throwOnDisposedPut;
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

    public bool TryGet(TKey key, out SKImage? image)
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

    public bool TryAcquire(TKey key, out RefCountedSkImage? handle)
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

    public SKImage Put(TKey key, SKImage image)
    {
        RefCountedSkImage handle = PutAndAcquire(key, image, out _);
        handle.Release();
        return handle.Image;
    }

    public RefCountedSkImage PutAndAcquire(TKey key, SKImage image, out bool ownedByCache)
    {
        long estimatedBytes = Math.Max(1L, (long)image.Width * image.Height * 4L);
        List<RefCountedSkImage>? evicted = null;
        RefCountedSkImage result;

        lock (_gate)
        {
            if (_disposed)
            {
                if (_throwOnDisposedPut)
                {
                    ObjectDisposedException.ThrowIf(true, this);
                }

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

            while ((_currentBytes > _maxBytes || (_maxEntries is int maxE && _lru.Count > maxE)) && _lru.Count > 1)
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

    private sealed record CacheEntry(TKey Key, RefCountedSkImage Handle, long ByteSize);
}
