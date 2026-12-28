using System.Runtime.InteropServices;
using SkiaSharp;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Filters;

public static class ImageAutoEnhanceAnalyzer
{
    public static ImageFilterSpec AnalyzeImage(SKImage sourceImage, SKRect? cropRectPx = null)
    {
        ArgumentNullException.ThrowIfNull(sourceImage);
        if (sourceImage.Width <= 0 || sourceImage.Height <= 0)
        {
            return ImageFilterSpec.None;
        }

        SKRect srcRect = cropRectPx is { Width: > 1f, Height: > 1f } cr
            ? cr
            : SKRect.Create(0f, 0f, sourceImage.Width, sourceImage.Height);

        const int maxSampleEdge = 256;
        double scale = Math.Max(srcRect.Width, srcRect.Height) > maxSampleEdge
            ? maxSampleEdge / Math.Max(srcRect.Width, srcRect.Height)
            : 1.0;
        int w = Math.Max(8, (int)Math.Round(srcRect.Width * scale));
        int h = Math.Max(8, (int)Math.Round(srcRect.Height * scale));

        using var sampleBmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var canvas = new SKCanvas(sampleBmp))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = true };
            canvas.DrawImage(sourceImage, srcRect, SKRect.Create(0f, 0f, w, h), paint);
        }

        using SKPixmap? pixmap = sampleBmp.PeekPixels();
        if (pixmap is null)
        {
            return ImageFilterSpec.None;
        }

        IntPtr ptr = pixmap.GetPixels();
        int rowBytes = pixmap.RowBytes;
        byte[] buffer = new byte[rowBytes * h];
        Marshal.Copy(ptr, buffer, 0, buffer.Length);

        int[] lumaHist = new int[256];
        double sumR = 0.0;
        double sumG = 0.0;
        double sumB = 0.0;
        double sumChroma = 0.0;
        int opaqueCount = 0;

        for (int y = 0; y < h; y++)
        {
            int row = y * rowBytes;
            for (int x = 0; x < w; x++)
            {
                int px = row + (x * 4);
                byte a = buffer[px + 3];
                if (a < 16)
                {
                    continue;
                }

                byte r = buffer[px];
                byte g = buffer[px + 1];
                byte b = buffer[px + 2];
                int luma = Math.Clamp((int)Math.Round((0.2126 * r) + (0.7152 * g) + (0.0722 * b)), 0, 255);
                lumaHist[luma]++;

                sumR += r;
                sumG += g;
                sumB += b;
                sumChroma += Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
                opaqueCount++;
            }
        }

        if (opaqueCount < 16)
        {
            return ImageFilterSpec.None;
        }

        int p2 = FindPercentile(lumaHist, opaqueCount, 0.02);
        int p50 = FindPercentile(lumaHist, opaqueCount, 0.50);
        int p98 = FindPercentile(lumaHist, opaqueCount, 0.98);
        int dynamicRange = Math.Max(1, p98 - p2);

        double meanR = sumR / opaqueCount;
        double meanB = sumB / opaqueCount;
        double meanChroma = sumChroma / opaqueCount;

        double brightness = Math.Clamp((132.0 - p50) / 360.0, -0.18, 0.22);
        double contrast = dynamicRange < 210
            ? Math.Clamp((210.0 - dynamicRange) / 380.0, 0.04, 0.24)
            : 0.0;
        double temperature = Math.Clamp(((meanB - meanR) / 255.0) * 0.65, -0.28, 0.28);
        double saturation = meanChroma < 52.0
            ? Math.Clamp((52.0 - meanChroma) / 280.0, 0.06, 0.14)
            : 0.0;
        double sharpen = 0.22;

        return new ImageFilterSpec(
            Brightness: Math.Round(brightness, 2),
            Contrast: Math.Round(contrast, 2),
            Saturation: Math.Round(saturation, 2),
            Temperature: Math.Round(temperature, 2),
            Sharpen: Math.Round(sharpen, 2));
    }

    private static int FindPercentile(int[] hist, int total, double fraction)
    {
        int target = Math.Clamp((int)Math.Round(total * fraction), 0, total);
        int acc = 0;
        for (int i = 0; i < 256; i++)
        {
            acc += hist[i];
            if (acc >= target)
            {
                return i;
            }
        }

        return 255;
    }
}
