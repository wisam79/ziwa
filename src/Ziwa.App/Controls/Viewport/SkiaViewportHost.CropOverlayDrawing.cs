using SkiaSharp;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Geometry;

namespace Ziwa.App.Controls;

public sealed partial class SkiaViewportHost
{
    private sealed partial class ViewportDrawOperation
    {
        private void DrawNodeCropGhost(
            SKCanvas canvas,
            NodeId cropId,
            SKRect selRectDip,
            double cxDip,
            double cyDip,
            float scale)
        {
            if (_page is null ||
                _renderer is null ||
                !TryGetCropTarget(_page, cropId, out SceneNode? cropNode, out CropSpec cropSpec, out AssetId cropAssetId, out bool flipH, out bool flipV) ||
                cropNode is null)
            {
                return;
            }

            using AssetImageLease ghostLease = _renderer.AcquirePreviewImage(cropAssetId);
            if (ghostLease.Image is null)
            {
                return;
            }

            RectMm ghostMm = CropViewportMath.ComputeFullImageGhostRect(
                ghostLease.Image.Width,
                ghostLease.Image.Height,
                cropNode.BoundsMm,
                cropSpec);
            (double gx, double gy) = _viewport.PageMmToDip(ghostMm.X, ghostMm.Y);
            var ghostRectDip = SKRect.Create(
                (float)gx,
                (float)gy,
                (float)(ghostMm.Width * scale),
                (float)(ghostMm.Height * scale));

            int ghostSave = canvas.Save();
            try
            {
                if (Math.Abs(cropNode.RotationDeg) > 0.0001)
                {
                    canvas.RotateDegrees((float)cropNode.RotationDeg, (float)cxDip, (float)cyDip);
                }

                using SKPath frameClipPath = BuildCropFrameDipPath(cropNode, selRectDip, scale);
                canvas.ClipPath(frameClipPath, SKClipOperation.Difference, antialias: true);

                SKRect drawGhostRect = ghostRectDip;
                if (flipH || flipV)
                {
                    canvas.Translate(selRectDip.MidX, selRectDip.MidY);
                    canvas.Scale(flipH ? -1f : 1f, flipV ? -1f : 1f);
                    drawGhostRect = SKRect.Create(
                        ghostRectDip.Left - selRectDip.MidX,
                        ghostRectDip.Top - selRectDip.MidY,
                        ghostRectDip.Width,
                        ghostRectDip.Height);
                }

                using var scrimPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = new SKColor(0, 0, 0, 96),
                    IsAntialias = false,
                };
                canvas.DrawRect(drawGhostRect, scrimPaint);

                using var ghostPaint = new SKPaint
                {
                    Color = new SKColor(255, 255, 255, 110),
                    FilterQuality = SKFilterQuality.Medium,
                    IsAntialias = true,
                };
                canvas.DrawImage(ghostLease.Image, drawGhostRect, ghostPaint);

                using SKPathEffect ghostDash = SKPathEffect.CreateDash([4f, 4f], 0f);
                using var ghostBorderPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = new SKColor(245, 158, 11, 165),
                    StrokeWidth = 1f,
                    PathEffect = ghostDash,
                    IsAntialias = false,
                };
                canvas.DrawRect(drawGhostRect, ghostBorderPaint);
            }
            finally
            {
                canvas.RestoreToCount(ghostSave);
            }
        }

        private SKPath BuildCropFrameDipPath(SceneNode cropNode, SKRect frameRectDip, float scale)
        {
            if (cropNode is ImageNode img)
            {
                return MaskPathBuilder.BuildMaskPath(img.Mask, frameRectDip, img.CornerRadiusMm * scale);
            }

            if (cropNode is ShapeNode shape)
            {
                SKPath path = MaskPathBuilder.BuildShapePath(shape);
                path.Transform(SKMatrix.CreateScaleTranslation(scale, scale, (float)_viewport.PanXDip, (float)_viewport.PanYDip));
                return path;
            }

            var fallback = new SKPath();
            fallback.AddRect(frameRectDip);
            return fallback;
        }

        private static void DrawCropGuides(SKCanvas canvas, SKRect rect, SKColor cropColor, TransformHandleKind hotHandle)
        {
            if (rect.Width < 18f || rect.Height < 18f)
            {
                return;
            }

            using var gridPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = new SKColor(255, 255, 255, 160),
                StrokeWidth = 1f,
                IsAntialias = false,
            };

            float thirdW = rect.Width / 3f;
            float thirdH = rect.Height / 3f;
            canvas.DrawLine(rect.Left + thirdW, rect.Top, rect.Left + thirdW, rect.Bottom, gridPaint);
            canvas.DrawLine(rect.Left + (thirdW * 2f), rect.Top, rect.Left + (thirdW * 2f), rect.Bottom, gridPaint);
            canvas.DrawLine(rect.Left, rect.Top + thirdH, rect.Right, rect.Top + thirdH, gridPaint);
            canvas.DrawLine(rect.Left, rect.Top + (thirdH * 2f), rect.Right, rect.Top + (thirdH * 2f), gridPaint);

            float bracket = Math.Min(14f, Math.Min(rect.Width, rect.Height) * 0.25f);
            float edgeBarLen = Math.Min(18f, Math.Min(rect.Width, rect.Height) * 0.30f);

            SKPaint MakeGripPaint(TransformHandleKind kind) => new()
            {
                Style = SKPaintStyle.Stroke,
                Color = hotHandle == kind ? SKColors.White : cropColor,
                StrokeWidth = hotHandle == kind ? 4f : 3.2f,
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = true,
            };

            using (SKPaint p = MakeGripPaint(TransformHandleKind.TopLeft))
            {
                canvas.DrawLine(rect.Left, rect.Top + bracket, rect.Left, rect.Top, p);
                canvas.DrawLine(rect.Left, rect.Top, rect.Left + bracket, rect.Top, p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.TopRight))
            {
                canvas.DrawLine(rect.Right - bracket, rect.Top, rect.Right, rect.Top, p);
                canvas.DrawLine(rect.Right, rect.Top, rect.Right, rect.Top + bracket, p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.BottomLeft))
            {
                canvas.DrawLine(rect.Left, rect.Bottom - bracket, rect.Left, rect.Bottom, p);
                canvas.DrawLine(rect.Left, rect.Bottom, rect.Left + bracket, rect.Bottom, p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.BottomRight))
            {
                canvas.DrawLine(rect.Right - bracket, rect.Bottom, rect.Right, rect.Bottom, p);
                canvas.DrawLine(rect.Right, rect.Bottom - bracket, rect.Right, rect.Bottom, p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.Top))
            {
                canvas.DrawLine(rect.MidX - (edgeBarLen * 0.5f), rect.Top, rect.MidX + (edgeBarLen * 0.5f), rect.Top, p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.Bottom))
            {
                canvas.DrawLine(rect.MidX - (edgeBarLen * 0.5f), rect.Bottom, rect.MidX + (edgeBarLen * 0.5f), rect.Bottom, p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.Left))
            {
                canvas.DrawLine(rect.Left, rect.MidY - (edgeBarLen * 0.5f), rect.Left, rect.MidY + (edgeBarLen * 0.5f), p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.Right))
            {
                canvas.DrawLine(rect.Right, rect.MidY - (edgeBarLen * 0.5f), rect.Right, rect.MidY + (edgeBarLen * 0.5f), p);
            }
        }

        private void DrawHudBadge(SKCanvas canvas, string text, float centerX, float topY)
        {
            using var font = new SKFont(SKTypeface.Default, 11f)
            {
                Subpixel = true,
                Edging = SKFontEdging.Antialias,
            };

            using SKTextBlob? blob = SKTextBlob.Create(text, font);
            if (blob is null)
            {
                return;
            }

            SKRect textBounds = blob.Bounds;
            float padX = 10f;
            float pillW = Math.Max(40f, textBounds.Width + (padX * 2f));
            float pillH = 22f;

            float x = Math.Clamp(centerX - (pillW * 0.5f), 8f, Math.Max(8f, (float)Bounds.Width - pillW - 8f));
            float y = Math.Clamp(topY, 8f, Math.Max(8f, (float)Bounds.Height - pillH - 8f));
            var pillRect = SKRect.Create(x, y, pillW, pillH);

            using var bgPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = new SKColor(20, 22, 26, 232),
                IsAntialias = true,
            };
            using var borderPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = new SKColor(255, 255, 255, 52),
                StrokeWidth = 1f,
                IsAntialias = true,
            };
            using var textPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = SKColors.White,
                IsAntialias = true,
            };

            canvas.DrawRoundRect(pillRect, 11f, 11f, bgPaint);
            canvas.DrawRoundRect(pillRect, 11f, 11f, borderPaint);
            canvas.DrawText(blob, pillRect.MidX - textBounds.MidX, pillRect.MidY - textBounds.MidY, textPaint);
        }
    }
}
