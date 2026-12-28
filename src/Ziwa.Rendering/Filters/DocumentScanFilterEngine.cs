using System.Runtime.InteropServices;
using SkiaSharp;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Filters;

public static partial class DocumentScanFilterEngine
{
    public static SKBitmap RotateQuarterTurns(SKBitmap source, int quarterTurns)
    {
        ArgumentNullException.ThrowIfNull(source);
        int turns = ((quarterTurns % 4) + 4) % 4;
        if (turns == 0)
        {
            return source.Copy() ?? throw new InvalidOperationException("Failed to copy scan bitmap.");
        }

        bool swap = (turns % 2) == 1;
        int dstW = swap ? source.Height : source.Width;
        int dstH = swap ? source.Width : source.Height;

        var rotated = new SKBitmap(new SKImageInfo(dstW, dstH, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var canvas = new SKCanvas(rotated);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(dstW * 0.5f, dstH * 0.5f);
        canvas.RotateDegrees(turns * 90f);
        canvas.Translate(-source.Width * 0.5f, -source.Height * 0.5f);
        canvas.DrawBitmap(source, 0f, 0f);
        return rotated;
    }

    public static void ApplyInPlace(
        SKBitmap bitmap,
        DocumentScanFilterKind filterKind,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        if (filterKind == DocumentScanFilterKind.None || bitmap.Width <= 0 || bitmap.Height <= 0)
        {
            return;
        }

        int w = bitmap.Width;
        int h = bitmap.Height;
        using SKPixmap? pixmap = bitmap.PeekPixels();
        if (pixmap is null)
        {
            return;
        }

        IntPtr ptr = pixmap.GetPixels();
        int rowBytes = pixmap.RowBytes;
        int totalBytes = rowBytes * h;
        if (ptr == IntPtr.Zero || totalBytes <= 0)
        {
            return;
        }

        byte[] buffer = new byte[totalBytes];
        Marshal.Copy(ptr, buffer, 0, totalBytes);

        switch (filterKind)
        {
            case DocumentScanFilterKind.MagicColor:
                ApplyMagicColor(buffer, w, h, rowBytes, cancellationToken);
                break;
            case DocumentScanFilterKind.OtsuBlackAndWhite:
                ApplyOtsuBlackAndWhite(buffer, w, h, rowBytes, cancellationToken);
                break;
            case DocumentScanFilterKind.EnhancedGrayscale:
                ApplyEnhancedGrayscale(buffer, w, h, rowBytes, cancellationToken);
                break;
            case DocumentScanFilterKind.RemoveYellowing:
                ApplyRemoveYellowing(buffer, w, h, rowBytes, cancellationToken);
                break;
            case DocumentScanFilterKind.Sharpen:
                ApplySharpen(buffer, w, h, rowBytes, cancellationToken);
                break;
        }

        Marshal.Copy(buffer, 0, ptr, totalBytes);
        bitmap.NotifyPixelsChanged();
    }

    private static (float[] BgR, float[] BgG, float[] BgB) EstimatePaperBackgroundSurfaceRgb(
        byte[] buffer,
        int w,
        int h,
        int rowBytes,
        CancellationToken cancellationToken)
    {
        const int maxSurfaceEdge = 180;
        double scale = Math.Max(w, h) > maxSurfaceEdge ? (double)maxSurfaceEdge / Math.Max(w, h) : 1.0;
        int sw = Math.Max(8, (int)Math.Round(w * scale));
        int sh = Math.Max(8, (int)Math.Round(h * scale));

        float[] sr = new float[sw * sh];
        float[] sg = new float[sw * sh];
        float[] sb = new float[sw * sh];

        // Block max-pooling bridges over tiny ink strokes cleanly before morphological dilation.
        for (int sy = 0; sy < sh; sy++)
        {
            if ((sy & 31) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            int yStart = (sy * h) / sh;
            int yEnd = Math.Max(yStart + 1, ((sy + 1) * h) / sh);
            int sRow = sy * sw;

            for (int sx = 0; sx < sw; sx++)
            {
                int xStart = (sx * w) / sw;
                int xEnd = Math.Max(xStart + 1, ((sx + 1) * w) / sw);

                float maxLum = -1f;
                float bestR = 0f;
                float bestG = 0f;
                float bestB = 0f;

                for (int y = yStart; y < yEnd; y++)
                {
                    int row = y * rowBytes;
                    for (int x = xStart; x < xEnd; x++)
                    {
                        int px = row + (x * 4);
                        float r = buffer[px];
                        float g = buffer[px + 1];
                        float b = buffer[px + 2];
                        float lum = (0.299f * r) + (0.587f * g) + (0.114f * b);
                        if (lum > maxLum)
                        {
                            maxLum = lum;
                            bestR = r;
                            bestG = g;
                            bestB = b;
                        }
                    }
                }

                sr[sRow + sx] = bestR;
                sg[sRow + sx] = bestG;
                sb[sRow + sx] = bestB;
            }
        }

        int dilateRadius = Math.Clamp(Math.Min(sw, sh) / 10, 6, 18);
        int smoothRadius = Math.Clamp(Math.Min(sw, sh) / 18, 4, 12);

        sr = SeparableBoxBlur(SeparableMaxFilter(sr, sw, sh, dilateRadius), sw, sh, smoothRadius);
        sg = SeparableBoxBlur(SeparableMaxFilter(sg, sw, sh, dilateRadius), sw, sh, smoothRadius);
        sb = SeparableBoxBlur(SeparableMaxFilter(sb, sw, sh, dilateRadius), sw, sh, smoothRadius);

        return (
            BilinearUpsample(sr, sw, sh, w, h, cancellationToken),
            BilinearUpsample(sg, sw, sh, w, h, cancellationToken),
            BilinearUpsample(sb, sw, sh, w, h, cancellationToken));
    }

    private static float[] EstimatePaperBackgroundSurfaceLuma(
        float[] luma,
        int w,
        int h,
        CancellationToken cancellationToken)
    {
        const int maxSurfaceEdge = 180;
        double scale = Math.Max(w, h) > maxSurfaceEdge ? (double)maxSurfaceEdge / Math.Max(w, h) : 1.0;
        int sw = Math.Max(8, (int)Math.Round(w * scale));
        int sh = Math.Max(8, (int)Math.Round(h * scale));

        float[] small = new float[sw * sh];
        for (int sy = 0; sy < sh; sy++)
        {
            if ((sy & 31) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            int yStart = (sy * h) / sh;
            int yEnd = Math.Max(yStart + 1, ((sy + 1) * h) / sh);
            int sRow = sy * sw;
            for (int sx = 0; sx < sw; sx++)
            {
                int xStart = (sx * w) / sw;
                int xEnd = Math.Max(xStart + 1, ((sx + 1) * w) / sw);
                float maxVal = 0f;
                for (int y = yStart; y < yEnd; y++)
                {
                    int row = y * w;
                    for (int x = xStart; x < xEnd; x++)
                    {
                        float v = luma[row + x];
                        if (v > maxVal)
                        {
                            maxVal = v;
                        }
                    }
                }

                small[sRow + sx] = maxVal;
            }
        }

        int dilateRadius = Math.Clamp(Math.Min(sw, sh) / 10, 6, 18);
        int smoothRadius = Math.Clamp(Math.Min(sw, sh) / 18, 4, 12);

        small = SeparableMaxFilter(small, sw, sh, dilateRadius);
        small = SeparableBoxBlur(small, sw, sh, smoothRadius);
        return BilinearUpsample(small, sw, sh, w, h, cancellationToken);
    }

    private static float[] SeparableMaxFilter(float[] src, int w, int h, int radius)
    {
        float[] temp = new float[w * h];
        float[] dst = new float[w * h];

        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - radius);
                int x1 = Math.Min(w - 1, x + radius);
                float m = 0f;
                for (int k = x0; k <= x1; k++)
                {
                    float v = src[row + k];
                    if (v > m)
                    {
                        m = v;
                    }
                }

                temp[row + x] = m;
            }
        }

        for (int y = 0; y < h; y++)
        {
            int y0 = Math.Max(0, y - radius);
            int y1 = Math.Min(h - 1, y + radius);
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                float m = 0f;
                for (int k = y0; k <= y1; k++)
                {
                    float v = temp[(k * w) + x];
                    if (v > m)
                    {
                        m = v;
                    }
                }

                dst[row + x] = m;
            }
        }

        return dst;
    }

    private static float[] SeparableBoxBlur(float[] src, int w, int h, int radius)
    {
        float[] temp = new float[w * h];
        float[] dst = new float[w * h];

        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - radius);
                int x1 = Math.Min(w - 1, x + radius);
                float sum = 0f;
                for (int k = x0; k <= x1; k++)
                {
                    sum += src[row + k];
                }

                temp[row + x] = sum / (x1 - x0 + 1);
            }
        }

        for (int y = 0; y < h; y++)
        {
            int y0 = Math.Max(0, y - radius);
            int y1 = Math.Min(h - 1, y + radius);
            int row = y * w;
            int count = y1 - y0 + 1;
            for (int x = 0; x < w; x++)
            {
                float sum = 0f;
                for (int k = y0; k <= y1; k++)
                {
                    sum += temp[(k * w) + x];
                }

                dst[row + x] = sum / count;
            }
        }

        return dst;
    }

    private static float[] BilinearUpsample(
        float[] src,
        int sw,
        int sh,
        int dw,
        int dh,
        CancellationToken cancellationToken)
    {
        if (sw == dw && sh == dh)
        {
            return src;
        }

        float[] dst = new float[dw * dh];
        float scaleX = sw > 1 && dw > 1 ? (float)(sw - 1) / (dw - 1) : 0f;
        float scaleY = sh > 1 && dh > 1 ? (float)(sh - 1) / (dh - 1) : 0f;

        for (int y = 0; y < dh; y++)
        {
            if ((y & 63) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            float gy = y * scaleY;
            int y0 = Math.Min(sh - 1, (int)gy);
            int y1 = Math.Min(sh - 1, y0 + 1);
            float fy = gy - y0;
            int row0 = y0 * sw;
            int row1 = y1 * sw;
            int dstRow = y * dw;

            for (int x = 0; x < dw; x++)
            {
                float gx = x * scaleX;
                int x0 = Math.Min(sw - 1, (int)gx);
                int x1 = Math.Min(sw - 1, x0 + 1);
                float fx = gx - x0;

                float top = src[row0 + x0] + ((src[row0 + x1] - src[row0 + x0]) * fx);
                float bot = src[row1 + x0] + ((src[row1 + x1] - src[row1 + x0]) * fx);
                dst[dstRow + x] = top + ((bot - top) * fy);
            }
        }

        return dst;
    }

    private static byte ClampByte(float v) => (byte)Math.Clamp((int)MathF.Round(v), 0, 255);
}
