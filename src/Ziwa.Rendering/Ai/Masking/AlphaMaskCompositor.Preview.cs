using SkiaSharp;
using Ziwa.Domain.Ai;

namespace Ziwa.Rendering.Ai;

public static partial class AlphaMaskCompositor
{
    public static void RenderPreview(
        SKCanvas canvas,
        SKRect destRect,
        SKBitmap originalBitmap,
        SKBitmap cutoutBitmap,
        MaskPreviewMode mode,
        float splitRatio)
    {
        ArgumentNullException.ThrowIfNull(originalBitmap);
        ArgumentNullException.ThrowIfNull(cutoutBitmap);
        using SKImage originalImage = SKImage.FromBitmap(originalBitmap);
        using SKImage cutoutImage = SKImage.FromBitmap(cutoutBitmap);
        RenderPreview(canvas, destRect, originalImage, cutoutImage, mode, splitRatio);
    }

    public static void RenderPreview(
        SKCanvas canvas,
        SKRect destRect,
        SKImage originalImage,
        SKImage cutoutImage,
        MaskPreviewMode mode,
        float splitRatio)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(originalImage);
        ArgumentNullException.ThrowIfNull(cutoutImage);

        if (destRect.Width <= 0f || destRect.Height <= 0f)
        {
            return;
        }

        DrawCheckerboard(canvas, destRect);

        using var imagePaint = new SKPaint
        {
            IsAntialias = true,
            FilterQuality = SKFilterQuality.Medium,
        };

        switch (mode)
        {
            case MaskPreviewMode.BeforeOriginal:
                canvas.DrawImage(originalImage, destRect, imagePaint);
                break;

            case MaskPreviewMode.AfterCheckerboard:
                canvas.DrawImage(cutoutImage, destRect, imagePaint);
                break;

            case MaskPreviewMode.SplitBeforeAfter:
                {
                    float ratio = Math.Clamp(splitRatio, 0.02f, 0.98f);
                    float splitX = destRect.Left + (destRect.Width * ratio);

                    int beforeSave = canvas.Save();
                    canvas.ClipRect(new SKRect(destRect.Left, destRect.Top, splitX, destRect.Bottom));
                    canvas.DrawImage(originalImage, destRect, imagePaint);
                    canvas.RestoreToCount(beforeSave);

                    int afterSave = canvas.Save();
                    canvas.ClipRect(new SKRect(splitX, destRect.Top, destRect.Right, destRect.Bottom));
                    canvas.DrawImage(cutoutImage, destRect, imagePaint);
                    canvas.RestoreToCount(afterSave);

                    using var linePaint = new SKPaint
                    {
                        Style = SKPaintStyle.Stroke,
                        Color = new SKColor(255, 255, 255, 235),
                        StrokeWidth = 2.0f,
                        IsAntialias = true,
                    };
                    canvas.DrawLine(splitX, destRect.Top, splitX, destRect.Bottom, linePaint);

                    float knobY = destRect.MidY;
                    using var knobFill = new SKPaint
                    {
                        Style = SKPaintStyle.Fill,
                        Color = new SKColor(0, 102, 204, 240),
                        IsAntialias = true,
                    };
                    canvas.DrawCircle(splitX, knobY, 9f, knobFill);
                    canvas.DrawCircle(splitX, knobY, 9f, linePaint);
                    break;
                }

            case MaskPreviewMode.RubyOverlay:
                {
                    canvas.DrawImage(originalImage, destRect, imagePaint);
                    using var rubyTint = new SKPaint
                    {
                        Style = SKPaintStyle.Fill,
                        Color = new SKColor(215, 0, 21, 128),
                        IsAntialias = false,
                    };
                    canvas.DrawRect(destRect, rubyTint);
                    canvas.DrawImage(cutoutImage, destRect, imagePaint);
                    break;
                }
        }
    }

    private static void DrawCheckerboard(SKCanvas canvas, SKRect destRect)
    {
        int save = canvas.Save();
        try
        {
            canvas.ClipRect(destRect);
            using var light = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(228, 228, 232, 255) };
            using var dark = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(196, 196, 202, 255) };
            canvas.DrawRect(destRect, light);

            const float cell = 10f;
            int cols = (int)MathF.Ceiling(destRect.Width / cell);
            int rows = (int)MathF.Ceiling(destRect.Height / cell);
            for (int r = 0; r < rows; r++)
            {
                for (int c = (r & 1); c < cols; c += 2)
                {
                    var sq = SKRect.Create(destRect.Left + (c * cell), destRect.Top + (r * cell), cell, cell);
                    canvas.DrawRect(sq, dark);
                }
            }
        }
        finally
        {
            canvas.RestoreToCount(save);
        }
    }

    public static SKBitmap DecodeNormalizedBytesToBitmap(ReadOnlySpan<byte> encodedBytes, int? maxEdgePx = null)
    {
        if (encodedBytes.IsEmpty)
        {
            throw new ArgumentException("Encoded bytes cannot be empty.", nameof(encodedBytes));
        }

        using SKData data = SKData.CreateCopy(encodedBytes.ToArray());
        using SKCodec codec = SKCodec.Create(data) ?? throw new InvalidDataException("Invalid raster image bytes.");
        SKImageInfo info = codec.Info.WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Unpremul);
        using var decoded = new SKBitmap(info);
        SKCodecResult result = codec.GetPixels(info, decoded.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            throw new InvalidDataException($"Failed to decode raster image ({result}).");
        }

        SKEncodedOrigin origin = codec.EncodedOrigin;
        int srcW = decoded.Width;
        int srcH = decoded.Height;
        int targetW = srcW;
        int targetH = srcH;
        if (maxEdgePx is int maxEdge && maxEdge > 0 && Math.Max(srcW, srcH) > maxEdge)
        {
            double scale = (double)maxEdge / Math.Max(srcW, srcH);
            targetW = Math.Max(1, (int)Math.Round(srcW * scale));
            targetH = Math.Max(1, (int)Math.Round(srcH * scale));
        }

        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
        {
            if (targetW == srcW && targetH == srcH)
            {
                return EnsureUnpremulRgba8888(decoded, out bool ownsCopy) is var bmp && ownsCopy
                    ? bmp
                    : decoded.Copy() ?? throw new InvalidOperationException("Failed to copy bitmap.");
            }

            return decoded.Resize(new SKImageInfo(targetW, targetH, SKColorType.Rgba8888, SKAlphaType.Unpremul), SKFilterQuality.High)
                ?? throw new InvalidOperationException("Failed to resize bitmap.");
        }

        bool swaps = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int outW = swaps ? targetH : targetW;
        int outH = swaps ? targetW : targetH;
        var oriented = new SKBitmap(new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var canvas = new SKCanvas(oriented))
        {
            canvas.Clear(SKColors.Transparent);
            SKMatrix m = origin switch
            {
                SKEncodedOrigin.TopRight => new SKMatrix(-1f, 0f, targetW, 0f, 1f, 0f, 0f, 0f, 1f),
                SKEncodedOrigin.BottomRight => new SKMatrix(-1f, 0f, targetW, 0f, -1f, targetH, 0f, 0f, 1f),
                SKEncodedOrigin.BottomLeft => new SKMatrix(1f, 0f, 0f, 0f, -1f, targetH, 0f, 0f, 1f),
                SKEncodedOrigin.LeftTop => new SKMatrix(0f, 1f, 0f, 1f, 0f, 0f, 0f, 0f, 1f),
                SKEncodedOrigin.RightTop => new SKMatrix(0f, -1f, targetH, 1f, 0f, 0f, 0f, 0f, 1f),
                SKEncodedOrigin.RightBottom => new SKMatrix(0f, -1f, targetH, -1f, 0f, targetW, 0f, 0f, 1f),
                SKEncodedOrigin.LeftBottom => new SKMatrix(0f, 1f, 0f, -1f, 0f, targetW, 0f, 0f, 1f),
                _ => SKMatrix.Identity,
            };

            if (targetW != srcW || targetH != srcH)
            {
                m = m.PreConcat(SKMatrix.CreateScale((float)targetW / srcW, (float)targetH / srcH));
            }

            canvas.SetMatrix(m);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.High };
            canvas.DrawBitmap(decoded, 0f, 0f, paint);
        }

        return oriented;
    }

    public static SKBitmap CreatePremulCopy(SKBitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var copy = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKImageInfo targetInfo = copy.Info;
        bool converted = source.PeekPixels() is { } srcPixmap &&
            srcPixmap.ReadPixels(targetInfo, copy.GetPixels(), copy.RowBytes, 0, 0);
        if (!converted)
        {
            using var canvas = new SKCanvas(copy);
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(source, 0f, 0f);
        }

        return copy;
    }

    public static void ReadRgbaPixels(SKBitmap bitmap, Span<byte> destinationRgba)
    {
        SKBitmap rgba = EnsureUnpremulRgba8888(bitmap, out bool ownsCopy);
        try
        {
            ReadOnlySpan<byte> src = rgba.GetPixelSpan();
            int widthBytes = bitmap.Width * 4;
            int rowBytes = rgba.RowBytes;
            for (int y = 0; y < bitmap.Height; y++)
            {
                src.Slice(y * rowBytes, widthBytes).CopyTo(destinationRgba.Slice(y * widthBytes, widthBytes));
            }
        }
        finally
        {
            if (ownsCopy)
            {
                rgba.Dispose();
            }
        }
    }

    private static SKBitmap EnsureUnpremulRgba8888(SKBitmap source, out bool ownsCopy)
    {
        if (source.ColorType == SKColorType.Rgba8888 && source.AlphaType == SKAlphaType.Unpremul)
        {
            ownsCopy = false;
            return source;
        }

        var copy = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        SKImageInfo targetInfo = copy.Info;
        bool converted = source.PeekPixels() is { } srcPixmap &&
            srcPixmap.ReadPixels(targetInfo, copy.GetPixels(), copy.RowBytes, 0, 0);
        if (!converted)
        {
            using var canvas = new SKCanvas(copy);
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(source, 0f, 0f);
        }

        ownsCopy = true;
        return copy;
    }
}
