using SkiaSharp;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Filters;
using Ziwa.Rendering.Geometry;

namespace Ziwa.Rendering;

public sealed partial class SceneRenderer
{
    private void DrawShapeNode(SKCanvas canvas, ShapeNode shape, RenderQualityMode qualityMode, double dpi)
    {
        SKRect rect = ToSkRect(shape.BoundsMm);
        using SKPath path = MaskPathBuilder.BuildShapePath(shape);
        bool isOpenStrokeShape = shape.Kind is ShapeKind.Line or ShapeKind.Arc;

        if (!isOpenStrokeShape && shape.Shadow is { Color.A: > 0 } shadow)
        {
            DrawOuterDropShadow(canvas, path, shadow);
        }

        if (!isOpenStrokeShape)
        {
            switch (shape.Fill)
            {
                case SolidShapeFill solid when solid.Color.A > 0:
                    {
                        using var fillPaint = new SKPaint
                        {
                            Style = SKPaintStyle.Fill,
                            Color = ToSkColor(solid.Color),
                            IsAntialias = true,
                        };
                        canvas.DrawPath(path, fillPaint);
                        break;
                    }

                case LinearGradientShapeFill linear:
                    {
                        using SKShader shader = CreateLinearGradientShader(rect, linear.StartColor, linear.EndColor, linear.AngleDeg);
                        using var fillPaint = new SKPaint
                        {
                            Style = SKPaintStyle.Fill,
                            Shader = shader,
                            IsAntialias = true,
                        };
                        canvas.DrawPath(path, fillPaint);
                        break;
                    }

                case ImageShapeFill imgFill:
                    {
                        using AssetImageLease lease = _assetProvider.AcquireImage(imgFill.CurrentAssetId, qualityMode);
                        if (lease.Image is not null)
                        {
                            SKRect srcRect = CropViewportMath.ComputeCoverSourceRect(
                                lease.Image.Width,
                                lease.Image.Height,
                                shape.BoundsMm.Width,
                                shape.BoundsMm.Height,
                                imgFill.Crop);

                            using ImageFilterPipeline filtered = ImageFilterPipeline.Prepare(
                                lease.Image,
                                srcRect,
                                shape.BoundsMm.Width,
                                shape.BoundsMm.Height,
                                dpi,
                                imgFill.EffectiveFilters,
                                qualityMode,
                                _filteredPreviewCache);

                            DrawClippedImage(canvas, path, rect, filtered, imgFill.FlipHorizontal, imgFill.FlipVertical);
                        }

                        break;
                    }
            }
        }

        if (VisibleStroke(shape.Stroke) is { } stroke)
        {
            using var strokePaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = ToSkColor(stroke.Color),
                StrokeWidth = (float)stroke.WidthMm,
                StrokeCap = isOpenStrokeShape ? SKStrokeCap.Round : SKStrokeCap.Butt,
                StrokeJoin = SKStrokeJoin.Round,
                IsAntialias = true,
            };
            canvas.DrawPath(path, strokePaint);
        }
    }

    private void DrawImageNode(SKCanvas canvas, ImageNode imageNode, RenderQualityMode qualityMode, double dpi)
    {
        SKRect destRect = ToSkRect(imageNode.BoundsMm);

        // Sacred pipeline order:
        // 1) Pixel & Color filters -> 2) Geometric mask clip + CropViewportMath ->
        // 3) Border stroke -> 4) Single unclipped outer DropShadow
        using SKPath maskPath = MaskPathBuilder.BuildMaskPath(imageNode.Mask, destRect, imageNode.CornerRadiusMm);

        using AssetImageLease lease = _assetProvider.AcquireImage(imageNode.CurrentAssetId, qualityMode);
        if (lease.Image is not null)
        {
            SKRect srcRect = CropViewportMath.ComputeCoverSourceRect(
                lease.Image.Width,
                lease.Image.Height,
                imageNode.BoundsMm.Width,
                imageNode.BoundsMm.Height,
                imageNode.Crop);

            using ImageFilterPipeline filtered = ImageFilterPipeline.Prepare(
                lease.Image,
                srcRect,
                imageNode.BoundsMm.Width,
                imageNode.BoundsMm.Height,
                dpi,
                imageNode.EffectiveFilters,
                qualityMode,
                _filteredPreviewCache);

            DrawClippedImage(canvas, maskPath, destRect, filtered, imageNode.FlipHorizontal, imageNode.FlipVertical);
        }

        if (VisibleStroke(imageNode.Border) is { } border)
        {
            using var borderPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = ToSkColor(border.Color),
                StrokeWidth = (float)border.WidthMm,
                StrokeJoin = SKStrokeJoin.Round,
                IsAntialias = true,
            };
            canvas.DrawPath(maskPath, borderPaint);
        }

        if (imageNode.Shadow is { Color.A: > 0 } shadow)
        {
            DrawOuterDropShadow(canvas, maskPath, shadow);
        }
    }

    private static void DrawClippedImage(
        SKCanvas canvas,
        SKPath clipPath,
        SKRect destRect,
        ImageFilterPipeline filtered,
        bool flipHorizontal,
        bool flipVertical)
    {
        int clipSave = canvas.Save();
        try
        {
            canvas.ClipPath(clipPath, SKClipOperation.Intersect, antialias: true);
            SKRect drawRect = destRect;
            if (flipHorizontal || flipVertical)
            {
                canvas.Translate(destRect.MidX, destRect.MidY);
                canvas.Scale(flipHorizontal ? -1f : 1f, flipVertical ? -1f : 1f);
                drawRect = SKRect.Create(
                    -(destRect.Width * 0.5f),
                    -(destRect.Height * 0.5f),
                    destRect.Width,
                    destRect.Height);
            }

            using var imagePaint = new SKPaint
            {
                IsAntialias = filtered.FilterQuality != SKFilterQuality.None,
                FilterQuality = filtered.FilterQuality,
                ColorFilter = filtered.ColorFilter,
                ImageFilter = filtered.ImageFilter,
            };
            canvas.DrawImage(filtered.Image, filtered.SourceRect, drawRect, imagePaint);
        }
        finally
        {
            canvas.RestoreToCount(clipSave);
        }
    }

    private static void DrawSvgPicture(
        SKCanvas canvas,
        SKPicture? picture,
        RectMm boundsMm,
        ColorRgba? tintColor,
        ShadowSpec? shadow)
    {
        if (picture is null)
        {
            return;
        }

        SKRect cull = picture.CullRect;
        if (cull.Width <= 0f || cull.Height <= 0f)
        {
            return;
        }

        SKRect dest = ToSkRect(boundsMm);
        if (shadow is { Color.A: > 0 } s)
        {
            DrawSvgDropShadow(canvas, picture, cull, dest, s);
        }

        int save = canvas.Save();
        try
        {
            if (tintColor is ColorRgba tint)
            {
                using SKColorFilter tintFilter = SKColorFilter.CreateBlendMode(ToSkColor(tint), SKBlendMode.SrcIn);
                using var layerPaint = new SKPaint { ColorFilter = tintFilter };
                canvas.SaveLayer(dest, layerPaint);
            }

            float scaleX = dest.Width / cull.Width;
            float scaleY = dest.Height / cull.Height;
            canvas.Translate(dest.Left, dest.Top);
            canvas.Scale(scaleX, scaleY);
            canvas.Translate(-cull.Left, -cull.Top);
            canvas.DrawPicture(picture);
        }
        finally
        {
            canvas.RestoreToCount(save);
        }
    }

    private static void DrawSvgDropShadow(
        SKCanvas canvas,
        SKPicture picture,
        SKRect cull,
        SKRect dest,
        ShadowSpec shadow)
    {
        float sigma = (float)Math.Max(0.0, shadow.BlurRadiusMm * 0.5);
        using SKImageFilter? blur = sigma > 0.001f ? SKImageFilter.CreateBlur(sigma, sigma) : null;
        using SKColorFilter tint = SKColorFilter.CreateBlendMode(ToSkColor(shadow.Color), SKBlendMode.SrcIn);
        using var shadowPaint = new SKPaint
        {
            ColorFilter = tint,
            ImageFilter = blur,
            IsAntialias = true,
        };

        int save = canvas.Save();
        try
        {
            canvas.Translate((float)shadow.OffsetXMm, (float)shadow.OffsetYMm);
            canvas.SaveLayer(shadowPaint);
            try
            {
                canvas.Translate(dest.Left, dest.Top);
                canvas.Scale(dest.Width / cull.Width, dest.Height / cull.Height);
                canvas.Translate(-cull.Left, -cull.Top);
                canvas.DrawPicture(picture);
            }
            finally
            {
                canvas.Restore();
            }
        }
        finally
        {
            canvas.RestoreToCount(save);
        }
    }
}
