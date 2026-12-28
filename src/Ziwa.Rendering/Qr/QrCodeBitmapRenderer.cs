using System.Text;
using SkiaSharp;

namespace Ziwa.Rendering.Qr;

/// <summary>
/// Pure ISO/IEC 18004 Byte-mode (ECC Level M, Versions 1..12) QR encoder and SkiaSharp renderer.
/// </summary>
public static class QrCodeBitmapRenderer
{
    public static QrCodeMatrix Encode(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);

        byte[] payload = Encoding.UTF8.GetBytes(text);
        QrVersionSpec spec = QrCodeMatrixEncoder.SelectVersion(payload.Length);
        byte[] dataCodewords = QrCodeMatrixEncoder.BuildDataCodewords(payload, spec);
        byte[] interleaved = QrCodeMatrixEncoder.BuildInterleavedCodewords(dataCodewords, spec);

        int size = 17 + (4 * spec.Version);
        var functionMask = new bool[size * size];
        var baseModules = new bool[size * size];

        QrCodeMatrixEncoder.DrawFunctionPatterns(spec, size, baseModules, functionMask);
        QrCodeMatrixEncoder.PlaceDataBits(size, baseModules, functionMask, interleaved);

        int bestPenalty = int.MaxValue;
        bool[] bestModules = baseModules;

        for (int mask = 0; mask < 8; mask++)
        {
            var candidate = (bool[])baseModules.Clone();
            QrCodeMatrixEncoder.ApplyMask(size, candidate, functionMask, mask);
            QrCodeMatrixEncoder.DrawFormatInfo(size, candidate, mask);
            if (spec.Version >= 7)
            {
                QrCodeMatrixEncoder.DrawVersionInfo(size, candidate, spec.Version);
            }

            int penalty = QrCodeMatrixEncoder.ComputePenalty(size, candidate);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestModules = candidate;
            }
        }

        return new QrCodeMatrix(size, bestModules);
    }

    public static SKBitmap RenderBitmap(string text, int pixelSize = 360, int quietZoneModules = 4)
    {
        QrCodeMatrix matrix = Encode(text);
        int totalModules = matrix.Size + (quietZoneModules * 2);
        int scale = Math.Max(2, pixelSize / totalModules);
        int bitmapSize = totalModules * scale;

        var bitmap = new SKBitmap(bitmapSize, bitmapSize, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);

        using var darkPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(17, 24, 39, 255),
            IsAntialias = false,
        };

        for (int y = 0; y < matrix.Size; y++)
        {
            for (int x = 0; x < matrix.Size; x++)
            {
                if (!matrix[x, y])
                {
                    continue;
                }

                float left = (x + quietZoneModules) * scale;
                float top = (y + quietZoneModules) * scale;
                canvas.DrawRect(left, top, scale, scale, darkPaint);
            }
        }

        return bitmap;
    }
}
