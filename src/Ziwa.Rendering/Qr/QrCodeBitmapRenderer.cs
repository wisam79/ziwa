using System.Collections;
using System.Text;
using QRCoder;
using SkiaSharp;

namespace Ziwa.Rendering.Qr;

/// <summary>
/// ISO/IEC 18004 QR encoder backed by QRCoder (ECC Level M) and SkiaSharp renderer.
/// </summary>
public static class QrCodeBitmapRenderer
{
    private const int MaxSupportedByteCount = 256;
    private const int QrCoderDefaultQuietZoneModules = 4;

    public static QrCodeMatrix Encode(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);

        if (Encoding.UTF8.GetByteCount(text) > MaxSupportedByteCount)
        {
            throw new ArgumentException($"QR payload exceeds supported {MaxSupportedByteCount}-byte limit.", nameof(text));
        }

        using var generator = new QRCodeGenerator();
        using QRCodeData data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        List<BitArray> moduleMatrix = data.ModuleMatrix;
        int rawSize = moduleMatrix.Count - (QrCoderDefaultQuietZoneModules * 2);
        bool[] modules = new bool[rawSize * rawSize];

        for (int y = 0; y < rawSize; y++)
        {
            BitArray row = moduleMatrix[y + QrCoderDefaultQuietZoneModules];
            int rowOffset = y * rawSize;
            for (int x = 0; x < rawSize; x++)
            {
                modules[rowOffset + x] = row[x + QrCoderDefaultQuietZoneModules];
            }
        }

        return new QrCodeMatrix(rawSize, modules);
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
