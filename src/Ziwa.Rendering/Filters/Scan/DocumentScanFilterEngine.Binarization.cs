namespace Ziwa.Rendering.Filters;

public static partial class DocumentScanFilterEngine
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
}
