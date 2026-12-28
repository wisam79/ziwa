using System.Runtime.InteropServices;
using SkiaSharp;

namespace Ziwa.Rendering.Filters;

public static partial class DocumentScanFilterEngine
{
    private static void ApplyMagicColor(
        byte[] buffer,
        int w,
        int h,
        int rowBytes,
        CancellationToken cancellationToken)
    {
        (float[] bgR, float[] bgG, float[] bgB) = EstimatePaperBackgroundSurfaceRgb(buffer, w, h, rowBytes, cancellationToken);

        for (int y = 0; y < h; y++)
        {
            if ((y & 31) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            int rowOffset = y * rowBytes;
            int idxRow = y * w;
            for (int x = 0; x < w; x++)
            {
                int px = rowOffset + (x * 4);
                int idx = idxRow + x;

                float gainR = Math.Clamp(252f / MathF.Max(42f, bgR[idx]), 0.85f, 3.0f);
                float gainG = Math.Clamp(252f / MathF.Max(42f, bgG[idx]), 0.85f, 3.0f);
                float gainB = Math.Clamp(252f / MathF.Max(42f, bgB[idx]), 0.85f, 3.0f);

                float nr = buffer[px] * gainR;
                float ng = buffer[px + 1] * gainG;
                float nb = buffer[px + 2] * gainB;

                float lum = (0.299f * nr) + (0.587f * ng) + (0.114f * nb);
                float maxC = MathF.Max(nr, MathF.Max(ng, nb));
                float minC = MathF.Min(nr, MathF.Min(ng, nb));
                float chroma = maxC - minC;

                if (lum > 228f && chroma < 24f)
                {
                    buffer[px] = 255;
                    buffer[px + 1] = 255;
                    buffer[px + 2] = 255;
                    continue;
                }

                // Smooth ink contrast + vivid stamp/pen chroma boost
                nr = ((nr - 128f) * 1.24f) + 128f;
                ng = ((ng - 128f) * 1.24f) + 128f;
                nb = ((nb - 128f) * 1.24f) + 128f;

                float cLum = (0.299f * nr) + (0.587f * ng) + (0.114f * nb);
                nr = cLum + ((nr - cLum) * 1.24f);
                ng = cLum + ((ng - cLum) * 1.24f);
                nb = cLum + ((nb - cLum) * 1.24f);

                buffer[px] = ClampByte(nr);
                buffer[px + 1] = ClampByte(ng);
                buffer[px + 2] = ClampByte(nb);
            }
        }
    }

    private static void ApplyRemoveYellowing(
        byte[] buffer,
        int w,
        int h,
        int rowBytes,
        CancellationToken cancellationToken)
    {
        (float globalR, float globalG, float globalB) = EstimatePaperWhiteBalanceGains(buffer, w, h, rowBytes);
        (float[] bgR, float[] bgG, float[] bgB) = EstimatePaperBackgroundSurfaceRgb(buffer, w, h, rowBytes, cancellationToken);

        for (int y = 0; y < h; y++)
        {
            if ((y & 31) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            int rowOffset = y * rowBytes;
            int idxRow = y * w;
            for (int x = 0; x < w; x++)
            {
                int px = rowOffset + (x * 4);
                int idx = idxRow + x;

                float localR = Math.Clamp(250f / MathF.Max(48f, bgR[idx]), 0.85f, 2.35f);
                float localG = Math.Clamp(250f / MathF.Max(48f, bgG[idx]), 0.85f, 2.35f);
                float localB = Math.Clamp(250f / MathF.Max(45f, bgB[idx]), 0.85f, 2.65f);

                float r = buffer[px] * ((0.75f * localR) + (0.25f * globalR));
                float g = buffer[px + 1] * ((0.75f * localG) + (0.25f * globalG));
                float b = buffer[px + 2] * ((0.75f * localB) + (0.25f * globalB));

                float lum = (0.299f * r) + (0.587f * g) + (0.114f * b);
                if (lum > 234f && MathF.Max(r, MathF.Max(g, b)) - MathF.Min(r, MathF.Min(g, b)) < 26f)
                {
                    buffer[px] = 255;
                    buffer[px + 1] = 255;
                    buffer[px + 2] = 255;
                }
                else
                {
                    buffer[px] = ClampByte(r);
                    buffer[px + 1] = ClampByte(g);
                    buffer[px + 2] = ClampByte(b);
                }
            }
        }
    }

    private static void ApplySharpen(
        byte[] buffer,
        int w,
        int h,
        int rowBytes,
        CancellationToken cancellationToken) =>
        ApplyUnsharpMask(buffer, w, h, rowBytes, amount: 0.85f, threshold: 4f, maxDelta: 65f, cancellationToken);

    internal static void ApplyUnsharpMaskInPlace(
        SKBitmap bitmap,
        float amount,
        float threshold = 3f,
        float maxDelta = 72f,
        CancellationToken cancellationToken = default)
    {
        if (amount <= 0.001f || bitmap.Width < 5 || bitmap.Height < 5)
        {
            return;
        }

        using SKPixmap? pixmap = bitmap.PeekPixels();
        if (pixmap is null)
        {
            return;
        }

        IntPtr ptr = pixmap.GetPixels();
        int rowBytes = pixmap.RowBytes;
        int totalBytes = rowBytes * bitmap.Height;
        if (ptr == IntPtr.Zero || totalBytes <= 0)
        {
            return;
        }

        byte[] buffer = new byte[totalBytes];
        Marshal.Copy(ptr, buffer, 0, totalBytes);
        ApplyUnsharpMask(buffer, bitmap.Width, bitmap.Height, rowBytes, amount, threshold, maxDelta, cancellationToken);
        Marshal.Copy(buffer, 0, ptr, totalBytes);
        bitmap.NotifyPixelsChanged();
    }

    internal static void ApplyUnsharpMask(
        byte[] buffer,
        int w,
        int h,
        int rowBytes,
        float amount,
        float threshold,
        float maxDelta,
        CancellationToken cancellationToken)
    {
        if (w < 5 || h < 5 || amount <= 0.001f)
        {
            return;
        }

        // Separable 5-tap Gaussian [1, 4, 6, 4, 1] / 16 Unsharp Mask
        float[] temp = new float[w * h * 3];
        for (int y = 0; y < h; y++)
        {
            if ((y & 31) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            int rowOffset = y * rowBytes;
            int outRow = y * w * 3;
            for (int x = 0; x < w; x++)
            {
                int xm2 = Math.Max(0, x - 2) * 4;
                int xm1 = Math.Max(0, x - 1) * 4;
                int x0 = x * 4;
                int xp1 = Math.Min(w - 1, x + 1) * 4;
                int xp2 = Math.Min(w - 1, x + 2) * 4;
                int o = outRow + (x * 3);

                for (int c = 0; c < 3; c++)
                {
                    temp[o + c] = (
                        buffer[rowOffset + xm2 + c] +
                        (4f * buffer[rowOffset + xm1 + c]) +
                        (6f * buffer[rowOffset + x0 + c]) +
                        (4f * buffer[rowOffset + xp1 + c]) +
                        buffer[rowOffset + xp2 + c]) * (1f / 16f);
                }
            }
        }

        int stride3 = w * 3;
        for (int y = 0; y < h; y++)
        {
            if ((y & 31) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            int ym2 = Math.Max(0, y - 2) * stride3;
            int ym1 = Math.Max(0, y - 1) * stride3;
            int y0 = y * stride3;
            int yp1 = Math.Min(h - 1, y + 1) * stride3;
            int yp2 = Math.Min(h - 1, y + 2) * stride3;
            int rowOffset = y * rowBytes;

            for (int x = 0; x < w; x++)
            {
                int col = x * 3;
                int px = rowOffset + (x * 4);
                for (int c = 0; c < 3; c++)
                {
                    float blurred = (
                        temp[ym2 + col + c] +
                        (4f * temp[ym1 + col + c]) +
                        (6f * temp[y0 + col + c]) +
                        (4f * temp[yp1 + col + c]) +
                        temp[yp2 + col + c]) * (1f / 16f);

                    float orig = buffer[px + c];
                    float detail = orig - blurred;
                    if (MathF.Abs(detail) >= threshold)
                    {
                        float delta = Math.Clamp(amount * detail, -maxDelta, maxDelta);
                        buffer[px + c] = ClampByte(orig + delta);
                    }
                }
            }
        }
    }

    private static (float GainR, float GainG, float GainB) EstimatePaperWhiteBalanceGains(
        byte[] buffer,
        int w,
        int h,
        int rowBytes)
    {
        int[] hist = new int[256];
        int totalPixels = w * h;
        for (int y = 0; y < h; y++)
        {
            int rowOffset = y * rowBytes;
            for (int x = 0; x < w; x++)
            {
                int px = rowOffset + (x * 4);
                int lum = Math.Clamp(((77 * buffer[px]) + (150 * buffer[px + 1]) + (29 * buffer[px + 2])) >> 8, 0, 255);
                hist[lum]++;
            }
        }

        int targetRank = (int)(totalPixels * 0.75);
        int acc = 0;
        int p75 = 180;
        for (int i = 0; i < 256; i++)
        {
            acc += hist[i];
            if (acc >= targetRank)
            {
                p75 = i;
                break;
            }
        }

        double sumR = 0;
        double sumG = 0;
        double sumB = 0;
        int paperCount = 0;
        for (int y = 0; y < h; y++)
        {
            int rowOffset = y * rowBytes;
            for (int x = 0; x < w; x++)
            {
                int px = rowOffset + (x * 4);
                int lum = ((77 * buffer[px]) + (150 * buffer[px + 1]) + (29 * buffer[px + 2])) >> 8;
                if (lum >= p75)
                {
                    sumR += buffer[px];
                    sumG += buffer[px + 1];
                    sumB += buffer[px + 2];
                    paperCount++;
                }
            }
        }

        float meanR = paperCount > 0 ? (float)(sumR / paperCount) : 240f;
        float meanG = paperCount > 0 ? (float)(sumG / paperCount) : 235f;
        float meanB = paperCount > 0 ? (float)(sumB / paperCount) : 210f;

        float targetWhite = MathF.Max(244f, MathF.Max(meanR, meanG));
        float gainR = Math.Clamp(targetWhite / MathF.Max(70f, meanR), 0.85f, 1.90f);
        float gainG = Math.Clamp(targetWhite / MathF.Max(70f, meanG), 0.85f, 1.90f);
        float gainB = Math.Clamp(targetWhite / MathF.Max(55f, meanB), 0.85f, 2.25f);
        return (gainR, gainG, gainB);
    }
}
