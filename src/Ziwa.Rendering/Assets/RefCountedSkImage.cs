using SkiaSharp;

namespace Ziwa.Rendering.Assets;

/// <summary>
/// غلاف عدّاد مراجع خفيف لـ <see cref="SKImage"/> لمنع تحرير الذاكرة الأصلية
/// أثناء استخدامها في خيط رسم أو تصدير آخر عند طردها من الـ LRU cache.
/// </summary>
internal sealed class RefCountedSkImage
{
    private int _refCount = 1;

    public RefCountedSkImage(SKImage image)
    {
        Image = image ?? throw new ArgumentNullException(nameof(image));
    }

    public SKImage Image { get; }

    public bool TryAddRef()
    {
        while (true)
        {
            int current = Volatile.Read(ref _refCount);
            if (current <= 0)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _refCount, current + 1, current) == current)
            {
                return true;
            }
        }
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref _refCount) == 0)
        {
            Image.Dispose();
        }
    }
}
