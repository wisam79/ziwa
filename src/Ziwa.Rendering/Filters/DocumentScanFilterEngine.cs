using System.Runtime.InteropServices;
using SkiaSharp;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Filters;

public static class DocumentScanFilterEngine
{
    public static byte ComputeOtsuThreshold(ReadOnlySpan<int> histogram256, int totalPixels)
    {
        if (histogram256.Length != 256)
        {
            throw new ArgumentException("Histogram must contain 256 bins.", nameof(histogram256));
        }

        if (totalPixels <= 0)
        {
            return 128;
        }

        double totalSum = 0.0;
        for (int i = 0; i < 256; i++)
        {
            totalSum += (double)i * histogram256[i];
        }

        double sumB = 0.0;
        int wB = 0;
        double maxVariance = -1.0;
        int bestThreshold = 128;

        for (int t = 0; t < 256; t++)
        {
            wB += histogram256[t];
            if (wB == 0)
            {
                continue;
            }

            int wF = totalPixels - wB;
            if (wF == 0)
            {
                break;
            }

            sumB += (double)t * histogram256[t];
            double mB = sumB / wB;
            double mF = (totalSum - sumB) / wF;
            double diff = mB - mF;
            double betweenVariance = (double)wB * wF * diff * diff;

            if (betweenVariance > maxVariance)
            {
                maxVariance = betweenVariance;
                bestThreshold = t;
            }
        }

        return (byte)Math.Clamp(bestThreshold, 24, 235);
    }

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

    private static void ApplyOtsuBlackAndWhite(
        byte[] buffer,
        int w,
        int h,
        int rowBytes,
        CancellationToken cancellationToken)
    {
        float[] luma = ExtractLuminance(buffer, w, h, rowBytes);
        float[] bg = EstimatePaperBackgroundSurfaceLuma(luma, w, h, cancellationToken);

        int totalPixels = w * h;
        float[] normLuma = new float[totalPixels];
        int[] histogram = new int[256];

        for (int i = 0; i < totalPixels; i++)
        {
            float n = Math.Clamp(luma[i] * (250f / MathF.Max(42f, bg[i])), 0f, 255f);
            normLuma[i] = n;
            histogram[Math.Clamp((int)MathF.Round(n), 0, 255)]++;
        }

        byte otsuT = ComputeOtsuThreshold(histogram, totalPixels);

        int radius = Math.Clamp(Math.Min(w, h) / 22, 6, 32);
        ComputeIntegralImages(normLuma, w, h, out double[] sumImg, out double[] sumSqImg);
        int stride = w + 1;

        for (int y = 0; y < h; y++)
        {
            if ((y & 31) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            int y0 = Math.Max(0, y - radius);
            int y1 = Math.Min(h - 1, y + radius);
            int r0 = y0 * stride;
            int r1 = (y1 + 1) * stride;
            int rowOffset = y * rowBytes;
            int idxRow = y * w;

            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - radius);
                int x1 = Math.Min(w - 1, x + radius);
                double area = (x1 - x0 + 1) * (y1 - y0 + 1);

                double s1 = sumImg[r1 + x1 + 1] - sumImg[r0 + x1 + 1] - sumImg[r1 + x0] + sumImg[r0 + x0];
                double s2 = sumSqImg[r1 + x1 + 1] - sumSqImg[r0 + x1 + 1] - sumSqImg[r1 + x0] + sumSqImg[r0 + x0];
                float mean = (float)(s1 / area);
                double variance = Math.Max(0.0, (s2 / area) - (mean * mean));
                float stdDev = (float)Math.Sqrt(variance);

                float val = normLuma[idxRow + x];
                float sauvolaT = mean * (1f + (0.22f * ((stdDev / 128f) - 1f)));
                bool isPaper = stdDev < 12f
                    ? val >= otsuT * 0.88f
                    : val >= MathF.Min(otsuT + 14f, sauvolaT);
                byte bw = isPaper ? (byte)255 : (byte)0;

                int px = rowOffset + (x * 4);
                buffer[px] = bw;
                buffer[px + 1] = bw;
                buffer[px + 2] = bw;
            }
        }
    }

    private static void ApplyEnhancedGrayscale(
        byte[] buffer,
        int w,
        int h,
        int rowBytes,
        CancellationToken cancellationToken)
    {
        float[] luma = ExtractLuminance(buffer, w, h, rowBytes);
        float[] bg = EstimatePaperBackgroundSurfaceLuma(luma, w, h, cancellationToken);

        int totalPixels = w * h;
        float[] normLuma = new float[totalPixels];
        int[] hist = new int[256];
        for (int i = 0; i < totalPixels; i++)
        {
            float n = Math.Clamp(luma[i] * (250f / MathF.Max(42f, bg[i])), 0f, 255f);
            normLuma[i] = n;
            hist[Math.Clamp((int)MathF.Round(n), 0, 255)]++;
        }

        float pLow = FindPercentileBin(hist, totalPixels, 0.02);
        float pHigh = MathF.Max(pLow + 20f, FindPercentileBin(hist, totalPixels, 0.96));
        float scale = 255f / (pHigh - pLow);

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
                byte gray = ClampByte((normLuma[idxRow + x] - pLow) * scale);
                int px = rowOffset + (x * 4);
                buffer[px] = gray;
                buffer[px + 1] = gray;
                buffer[px + 2] = gray;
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

    private static float FindPercentileBin(int[] hist, int totalPixels, double fraction)
    {
        int target = Math.Clamp((int)(totalPixels * fraction), 0, totalPixels);
        int acc = 0;
        for (int i = 0; i < 256; i++)
        {
            acc += hist[i];
            if (acc >= target)
            {
                return i;
            }
        }

        return 255f;
    }

    private static float[] ExtractLuminance(byte[] buffer, int w, int h, int rowBytes)
    {
        float[] luma = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int rowOffset = y * rowBytes;
            int outRow = y * w;
            for (int x = 0; x < w; x++)
            {
                int px = rowOffset + (x * 4);
                luma[outRow + x] = (0.299f * buffer[px]) + (0.587f * buffer[px + 1]) + (0.114f * buffer[px + 2]);
            }
        }

        return luma;
    }

    private static void ComputeIntegralImages(
        float[] src,
        int w,
        int h,
        out double[] sum,
        out double[] sumSq)
    {
        int stride = w + 1;
        sum = new double[(w + 1) * (h + 1)];
        sumSq = new double[(w + 1) * (h + 1)];

        for (int y = 0; y < h; y++)
        {
            double rowSum = 0.0;
            double rowSumSq = 0.0;
            int srcRow = y * w;
            int intRow = (y + 1) * stride;
            int prevRow = y * stride;
            for (int x = 0; x < w; x++)
            {
                double v = src[srcRow + x];
                rowSum += v;
                rowSumSq += v * v;
                sum[intRow + x + 1] = sum[prevRow + x + 1] + rowSum;
                sumSq[intRow + x + 1] = sumSq[prevRow + x + 1] + rowSumSq;
            }
        }
    }

    private static byte ClampByte(float v) => (byte)Math.Clamp((int)MathF.Round(v), 0, 255);
}
