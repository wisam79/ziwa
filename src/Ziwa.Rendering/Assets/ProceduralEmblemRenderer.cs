using SkiaSharp;

namespace Ziwa.Rendering.Assets;

public static class ProceduralEmblemRenderer
{
    public static byte[] BuildEmblemPngBytes(int size = 256)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);

        var info = new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info)
            ?? throw new InvalidOperationException($"Unable to allocate emblem surface ({size}x{size}).");
        SKCanvas canvas = surface.Canvas;

        using (var bgShader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0),
            new SKPoint(size, size),
            [new SKColor(11, 92, 171, 255), new SKColor(39, 170, 236, 255)],
            SKShaderTileMode.Clamp))
        using (var bgPaint = new SKPaint { Shader = bgShader, IsAntialias = true })
        {
            canvas.DrawRect(0, 0, size, size, bgPaint);
        }

        float center = size * 0.5f;
        float outerRadius = size * 0.36f;
        float innerRadius = size * 0.31f;
        using (var ringPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = outerRadius - innerRadius,
            Color = new SKColor(242, 204, 96, 255),
            IsAntialias = true,
        })
        {
            canvas.DrawCircle(center, center, (outerRadius + innerRadius) * 0.5f, ringPaint);
        }

        float d = size * 0.24f;
        using (var diamond = new SKPath())
        using (var diamondPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = SKColors.White,
            IsAntialias = true,
        })
        {
            diamond.MoveTo(center, center - d);
            diamond.LineTo(center + d, center);
            diamond.LineTo(center, center + d);
            diamond.LineTo(center - d, center);
            diamond.Close();
            canvas.DrawPath(diamond, diamondPaint);
        }

        using SKImage snapshot = surface.Snapshot();
        using SKData encoded = snapshot.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("Failed to encode emblem PNG.");
        return encoded.ToArray();
    }
}
