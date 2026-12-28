using System.Runtime.InteropServices;
using SkiaSharp;

namespace Ziwa.Rendering.Ai;

public static partial class AlphaMaskCompositor
{
    public static SKColor EstimateBorderBackdropColor(SKBitmap sourceBitmap)
    {
        ArgumentNullException.ThrowIfNull(sourceBitmap);

        int w = sourceBitmap.Width;
        int h = sourceBitmap.Height;
        if (w <= 0 || h <= 0)
        {
            return SKColors.White;
        }

        long sumR = 0;
        long sumG = 0;
        long sumB = 0;
        int count = 0;

        int stripX = Math.Max(1, w / 24);
        int stripY = Math.Max(1, h / 24);
        int step = Math.Max(1, Math.Min(w, h) / 64);

        for (int y = 0; y < h; y += step)
        {
            bool isTopStrip = y < stripY;
            for (int x = 0; x < w; x += step)
            {
                bool isSideUpper = y < (int)(h * 0.75) && (x < stripX || x >= w - stripX);
                if (!isTopStrip && !isSideUpper)
                {
                    continue;
                }

                SKColor c = sourceBitmap.GetPixel(x, y);
                if (c.Alpha < 16)
                {
                    continue;
                }

                sumR += c.Red;
                sumG += c.Green;
                sumB += c.Blue;
                count++;
            }
        }

        if (count == 0)
        {
            return SKColors.White;
        }

        return new SKColor(
            (byte)(sumR / count),
            (byte)(sumG / count),
            (byte)(sumB / count),
            255);
    }

    public static void ApplyAlphaToBitmapInPlace(
        SKBitmap targetPremulRgba,
        SKBitmap originalBitmap,
        ReadOnlySpan<byte> alphaMask,
        SKRectI dirtyRect,
        SKColor? estimatedBackdrop = null,
        bool decontaminateEdges = true)
    {
        ArgumentNullException.ThrowIfNull(targetPremulRgba);
        ArgumentNullException.ThrowIfNull(originalBitmap);

        int w = originalBitmap.Width;
        int h = originalBitmap.Height;
        if (targetPremulRgba.Width != w || targetPremulRgba.Height != h)
        {
            throw new ArgumentException("Target bitmap dimensions must match original bitmap.", nameof(targetPremulRgba));
        }

        if (alphaMask.Length != checked(w * h))
        {
            throw new ArgumentException("Alpha mask length must match bitmap pixel count.", nameof(alphaMask));
        }

        int minX = Math.Clamp(dirtyRect.Left, 0, w);
        int minY = Math.Clamp(dirtyRect.Top, 0, h);
        int maxX = Math.Clamp(dirtyRect.Right, 0, w);
        int maxY = Math.Clamp(dirtyRect.Bottom, 0, h);
        if (minX >= maxX || minY >= maxY)
        {
            return;
        }

        SKColor bg = estimatedBackdrop ?? EstimateBorderBackdropColor(originalBitmap);
        SKBitmap tempOriginalRgba = EnsureUnpremulRgba8888(originalBitmap, out bool ownsOriginalCopy);
        try
        {
            ReadOnlySpan<byte> srcBytes = tempOriginalRgba.GetPixelSpan();
            using SKPixmap dstPixmap = targetPremulRgba.PeekPixels()
                ?? throw new InvalidOperationException("Target bitmap pixels are not accessible.");
            IntPtr dstPtr = dstPixmap.GetPixels();
            bool targetPremul = targetPremulRgba.AlphaType == SKAlphaType.Premul;

            int srcRowBytes = tempOriginalRgba.RowBytes;
            int dstRowBytes = dstPixmap.RowBytes;
            int patchCols = maxX - minX;
            byte[] rowBuffer = new byte[patchCols * 4];

            for (int y = minY; y < maxY; y++)
            {
                int srcRow = y * srcRowBytes;
                int alphaRow = y * w;

                for (int i = 0; i < patchCols; i++)
                {
                    int x = minX + i;
                    int srcIdx = srcRow + (x * 4);
                    int dstIdx = i * 4;
                    byte maskAlpha = alphaMask[alphaRow + x];
                    byte srcAlpha = srcBytes[srcIdx + 3];
                    byte a = (byte)((maskAlpha * srcAlpha + 127) / 255);

                    byte r = srcBytes[srcIdx];
                    byte g = srcBytes[srcIdx + 1];
                    byte b = srcBytes[srcIdx + 2];

                    if (decontaminateEdges && a is >= 8 and <= 245)
                    {
                        // Pull color slightly away from border backdrop on hair fringe pixels.
                        float af = a / 255f;
                        float inv = 1f - af;
                        float pull = Math.Clamp(inv * 0.45f / Math.Max(0.25f, af), 0f, 0.55f);
                        r = (byte)Math.Clamp((int)MathF.Round(r + ((r - bg.Red) * pull)), 0, 255);
                        g = (byte)Math.Clamp((int)MathF.Round(g + ((g - bg.Green) * pull)), 0, 255);
                        b = (byte)Math.Clamp((int)MathF.Round(b + ((b - bg.Blue) * pull)), 0, 255);
                    }

                    if (a == 0)
                    {
                        rowBuffer[dstIdx] = 0;
                        rowBuffer[dstIdx + 1] = 0;
                        rowBuffer[dstIdx + 2] = 0;
                        rowBuffer[dstIdx + 3] = 0;
                    }
                    else if (targetPremul && a < 255)
                    {
                        rowBuffer[dstIdx] = (byte)((r * a + 127) / 255);
                        rowBuffer[dstIdx + 1] = (byte)((g * a + 127) / 255);
                        rowBuffer[dstIdx + 2] = (byte)((b * a + 127) / 255);
                        rowBuffer[dstIdx + 3] = a;
                    }
                    else
                    {
                        rowBuffer[dstIdx] = r;
                        rowBuffer[dstIdx + 1] = g;
                        rowBuffer[dstIdx + 2] = b;
                        rowBuffer[dstIdx + 3] = a;
                    }
                }

                IntPtr rowDest = IntPtr.Add(dstPtr, (y * dstRowBytes) + (minX * 4));
                Marshal.Copy(rowBuffer, 0, rowDest, rowBuffer.Length);
            }

            targetPremulRgba.NotifyPixelsChanged();
        }
        finally
        {
            if (ownsOriginalCopy)
            {
                tempOriginalRgba.Dispose();
            }
        }
    }

    public static byte[] EncodeCutoutPngBytes(
        SKBitmap originalBitmap,
        ReadOnlySpan<byte> alphaMask,
        SKColor? estimatedBackdrop = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(originalBitmap);
        int w = originalBitmap.Width;
        int h = originalBitmap.Height;
        if (alphaMask.Length != checked(w * h))
        {
            throw new ArgumentException("Alpha mask length must match bitmap pixel count.", nameof(alphaMask));
        }

        using var cutoutBitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        const int stripRows = 32;
        for (int y = 0; y < h; y += stripRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int endY = Math.Min(h, y + stripRows);
            ApplyAlphaToBitmapInPlace(
                cutoutBitmap,
                originalBitmap,
                alphaMask,
                new SKRectI(0, y, w, endY),
                estimatedBackdrop,
                decontaminateEdges: true);
        }

        cancellationToken.ThrowIfCancellationRequested();
        using SKImage image = SKImage.FromBitmap(cutoutBitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static byte[] ExtractAlphaChannel(SKBitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        int w = bitmap.Width;
        int h = bitmap.Height;
        byte[] alpha = new byte[checked(w * h)];

        SKBitmap rgba = EnsureUnpremulRgba8888(bitmap, out bool ownsCopy);
        try
        {
            ReadOnlySpan<byte> bytes = rgba.GetPixelSpan();
            int rowBytes = rgba.RowBytes;
            for (int y = 0; y < h; y++)
            {
                int rowStart = y * rowBytes;
                int outRow = y * w;
                for (int x = 0; x < w; x++)
                {
                    alpha[outRow + x] = bytes[rowStart + (x * 4) + 3];
                }
            }
        }
        finally
        {
            if (ownsCopy)
            {
                rgba.Dispose();
            }
        }

        return alpha;
    }

    public static void NormalizeToBuffer(ReadOnlySpan<byte> sourceAlpha, Span<byte> destAlpha)
    {
        sourceAlpha.CopyTo(destAlpha);
    }

    public static SKBitmap BuildCutoutPreviewBitmap(SKBitmap originalBitmap, ReadOnlySpan<byte> alphaMask, SKColor? estimatedBackdrop = null)
    {
        ArgumentNullException.ThrowIfNull(originalBitmap);
        var target = new SKBitmap(new SKImageInfo(originalBitmap.Width, originalBitmap.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        ApplyAlphaToBitmapInPlace(
            target,
            originalBitmap,
            alphaMask,
            new SKRectI(0, 0, originalBitmap.Width, originalBitmap.Height),
            estimatedBackdrop,
            decontaminateEdges: true);
        return target;
    }

    public static bool HasTransparentPixels(ReadOnlySpan<byte> alphaMask, byte threshold = 240)
    {
        for (int i = 0; i < alphaMask.Length; i++)
        {
            if (alphaMask[i] < threshold)
            {
                return true;
            }
        }

        return false;
    }
}
