using SkiaSharp;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Geometry;

namespace Ziwa.App.Controls;

public sealed partial class SkiaViewportHost
{
    private sealed partial class ViewportDrawOperation
    {
        private void DrawCollageSlotOverlays(SKCanvas canvas, CollageLayoutModel layout, float scale)
        {
            using SKPathEffect slotDash = SKPathEffect.CreateDash([4f, 3f], 0f);
            using var emptySlotPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = new SKColor(148, 163, 184, 145),
                StrokeWidth = 1f,
                PathEffect = slotDash,
            };
            using var cutTickPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = new SKColor(100, 116, 139, 130),
                StrokeWidth = 1f,
                IsAntialias = false,
            };
            using var selectedSlotPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = _accentColor,
                StrokeWidth = 2f,
            };
            using var hoverSlotPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = _accentColor.WithAlpha(125),
                StrokeWidth = 1.25f,
                IsAntialias = true,
            };
            using var swapFillPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = _isSlotCopyDrag ? new SKColor(16, 185, 129, 54) : _accentColor.WithAlpha(48),
            };
            using var swapSourceFillPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = _accentColor.WithAlpha(22),
            };
            using var emptyHintFont = new SKFont(SKTypeface.Default, 11f)
            {
                Subpixel = true,
                Edging = SKFontEdging.Antialias,
            };
            using var emptySubFont = new SKFont(SKTypeface.Default, 9.5f)
            {
                Subpixel = true,
                Edging = SKFontEdging.Antialias,
            };
            using var emptyHintTextPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = new SKColor(100, 116, 139, 200),
                IsAntialias = true,
            };

            bool drawCutTicks = layout.Slots.Length > 1;
            SKRect? activeSlotHudRect = null;

            foreach (CollageSlot slot in layout.Slots.OrderBy(s => s.ZOrder).ThenBy(s => s.Index))
            {
                RectMm effMm = CollageSlotMath.ComputeEffectiveBoundsMm(slot);
                (double slx, double sly) = _viewport.PageMmToDip(effMm.X, effMm.Y);
                var slRect = SKRect.Create(
                    (float)slx,
                    (float)sly,
                    (float)(effMm.Width * scale),
                    (float)(effMm.Height * scale));

                using SKPath slotShapePath = MaskPathBuilder.BuildSlotMaskPath(
                    slot,
                    slRect,
                    slot.CornerRadiusMm * scale);

                int overlaySave = canvas.Save();
                try
                {
                    if (Math.Abs(slot.FrameRotationDeg) > 0.0001)
                    {
                        canvas.RotateDegrees((float)slot.FrameRotationDeg, slRect.MidX, slRect.MidY);
                    }

                    if (drawCutTicks && slRect.Width >= 16f && slRect.Height >= 16f && !slot.HasCustomFramePlacement)
                    {
                        float tick = Math.Min(4.5f, Math.Min(slRect.Width, slRect.Height) * 0.14f);
                        canvas.DrawLine(slRect.Left, slRect.Top + tick, slRect.Left, slRect.Top, cutTickPaint);
                        canvas.DrawLine(slRect.Left, slRect.Top, slRect.Left + tick, slRect.Top, cutTickPaint);
                        canvas.DrawLine(slRect.Right - tick, slRect.Top, slRect.Right, slRect.Top, cutTickPaint);
                        canvas.DrawLine(slRect.Right, slRect.Top, slRect.Right, slRect.Top + tick, cutTickPaint);
                        canvas.DrawLine(slRect.Left, slRect.Bottom - tick, slRect.Left, slRect.Bottom, cutTickPaint);
                        canvas.DrawLine(slRect.Left, slRect.Bottom, slRect.Left + tick, slRect.Bottom, cutTickPaint);
                        canvas.DrawLine(slRect.Right - tick, slRect.Bottom, slRect.Right, slRect.Bottom, cutTickPaint);
                        canvas.DrawLine(slRect.Right, slRect.Bottom - tick, slRect.Right, slRect.Bottom, cutTickPaint);
                    }

                    if (_swapSourceSlotId == slot.Id)
                    {
                        canvas.DrawPath(slotShapePath, swapSourceFillPaint);
                    }

                    if (_swapTargetSlotId == slot.Id)
                    {
                        canvas.DrawPath(slotShapePath, swapFillPaint);
                        canvas.DrawPath(slotShapePath, selectedSlotPaint);
                        activeSlotHudRect = slRect;
                    }
                    else if (_selectedSlotId == slot.Id || _activeCropSlotId == slot.Id)
                    {
                        if (_isSlotCropActive || _activeCropSlotId == slot.Id)
                        {
                            DrawSlotCropGhost(canvas, slot, slRect, scale);
                            SKColor amberCrop = new(245, 158, 11, 240);
                            using var slotCropPaint = new SKPaint
                            {
                                Style = SKPaintStyle.Stroke,
                                Color = amberCrop,
                                StrokeWidth = 2f,
                                IsAntialias = true,
                            };
                            canvas.DrawPath(slotShapePath, slotCropPaint);
                            DrawCropGuides(canvas, slRect, amberCrop, TransformHandleKind.None);
                        }
                        else
                        {
                            canvas.DrawPath(slotShapePath, selectedSlotPaint);
                        }

                        activeSlotHudRect ??= slRect;
                    }
                    else if (_hoveredSlotId == slot.Id)
                    {
                        canvas.DrawPath(slotShapePath, hoverSlotPaint);
                    }
                    else if (slot.AssignedAssetId is null)
                    {
                        canvas.DrawPath(slotShapePath, emptySlotPaint);
                    }

                    if (slot.AssignedAssetId is null && slRect.Width >= 42f && slRect.Height >= 26f)
                    {
                        using SKTextBlob? badge = SKTextBlob.Create($"+ #{slot.Index + 1}", emptyHintFont);
                        if (badge is not null)
                        {
                            SKRect b = badge.Bounds;
                            float labelY = slRect.Height >= 46f
                                ? slRect.MidY - 5f - b.MidY
                                : slRect.MidY - b.MidY;
                            canvas.DrawText(badge, slRect.MidX - b.MidX, labelY, emptyHintTextPaint);
                        }

                        if (slRect.Width >= 56f && slRect.Height >= 46f)
                        {
                            using SKTextBlob? sizeBlob = SKTextBlob.Create(
                                $"{effMm.Width:0.#}x{effMm.Height:0.#} mm",
                                emptySubFont);
                            if (sizeBlob is not null)
                            {
                                SKRect sb = sizeBlob.Bounds;
                                canvas.DrawText(sizeBlob, slRect.MidX - sb.MidX, slRect.MidY + 9f - sb.MidY, emptyHintTextPaint);
                            }
                        }
                    }

                    if (slot.IsLocked && slRect.Width >= 22f && slRect.Height >= 22f)
                    {
                        DrawSlotLockBadge(canvas, slRect.Right - 14f, slRect.Top + 6f);
                    }

                    if (slot.AssignedAssetId is { IsEmpty: false } aid &&
                        _assetRegistrar?.TryGetAssetDimensions(aid) is { WidthPx: > 0, HeightPx: > 0 } slotDims &&
                        CollageSlotMath.ComputeEffectiveDpi(slotDims, slot) < CollageSlotMath.MinimumRecommendedPrintDpi &&
                        slRect.Width >= 20f && slRect.Height >= 20f)
                    {
                        using var warnDotFill = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(245, 158, 11, 240), IsAntialias = true };
                        using var warnDotStroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.White, StrokeWidth = 1.2f, IsAntialias = true };
                        canvas.DrawCircle(slRect.Left + 9f, slRect.Top + 9f, 4f, warnDotFill);
                        canvas.DrawCircle(slRect.Left + 9f, slRect.Top + 9f, 4f, warnDotStroke);
                    }
                }
                finally
                {
                    canvas.RestoreToCount(overlaySave);
                }
            }

            if (_displayDivider is { } div)
            {
                DrawCollageDividerHandle(canvas, div, _isDraggingDivider, _dividerSnapGuideNorm, _dividerFrame, _dragHudText);
            }

            if (_page is not null)
            {
                DrawSelectedSlotHandles(canvas, _page);
            }

            if (!string.IsNullOrWhiteSpace(_dragHudText) && !_isDraggingDivider && activeSlotHudRect is { } hudRect && _selectedIds.IsDefaultOrEmpty)
            {
                DrawHudBadge(canvas, _dragHudText, hudRect.MidX, hudRect.Bottom + 10f);
            }
        }

        private void DrawSlotCropGhost(SKCanvas canvas, CollageSlot slot, SKRect slRect, float scale)
        {
            if (_renderer is null || slot.AssignedAssetId is not { IsEmpty: false } slotAssetId)
            {
                return;
            }

            using AssetImageLease ghostLease = _renderer.AcquirePreviewImage(slotAssetId);
            if (ghostLease.Image is null)
            {
                return;
            }

            RectMm effMm = CollageSlotMath.ComputeEffectiveBoundsMm(slot);
            bool swapsAxes = slot.QuarterTurns is 1 or 3;
            RectMm logicalMm = swapsAxes
                ? new RectMm(
                    effMm.CenterX - (effMm.Height * 0.5),
                    effMm.CenterY - (effMm.Width * 0.5),
                    effMm.Height,
                    effMm.Width)
                : effMm;
            RectMm ghostMm = CropViewportMath.ComputeFullImageGhostRect(
                ghostLease.Image.Width,
                ghostLease.Image.Height,
                logicalMm,
                slot.EffectiveCrop);
            (double gx, double gy) = _viewport.PageMmToDip(ghostMm.X, ghostMm.Y);
            var ghostRectDip = SKRect.Create(
                (float)gx,
                (float)gy,
                (float)(ghostMm.Width * scale),
                (float)(ghostMm.Height * scale));

            int ghostSave = canvas.Save();
            try
            {
                using SKPath slotFrameClip = MaskPathBuilder.BuildSlotMaskPath(
                    slot,
                    slRect,
                    slot.CornerRadiusMm * scale);
                canvas.ClipPath(slotFrameClip, SKClipOperation.Difference, antialias: true);
                canvas.Translate(slRect.MidX, slRect.MidY);
                if (slot.FlipHorizontal || slot.FlipVertical)
                {
                    canvas.Scale(slot.FlipHorizontal ? -1f : 1f, slot.FlipVertical ? -1f : 1f);
                }

                if (slot.QuarterTurns != 0)
                {
                    canvas.RotateDegrees(slot.QuarterTurns * 90f);
                }

                double fineRot = double.IsFinite(slot.RotationDeg) ? slot.RotationDeg : 0.0;
                if (Math.Abs(fineRot) > 0.0001)
                {
                    float expand = (float)CollageSlotMath.ComputeRotationCoverExpand(logicalMm.Width, logicalMm.Height, fineRot);
                    canvas.RotateDegrees((float)fineRot);
                    canvas.Scale(expand, expand);
                }

                var drawGhostRect = SKRect.Create(
                    ghostRectDip.Left - slRect.MidX,
                    ghostRectDip.Top - slRect.MidY,
                    ghostRectDip.Width,
                    ghostRectDip.Height);
                using var ghostPaint = new SKPaint
                {
                    Color = new SKColor(255, 255, 255, 84),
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

        private static void DrawSlotLockBadge(SKCanvas canvas, float x, float y)
        {
            var pill = SKRect.Create(x - 4f, y - 2f, 14f, 14f);
            using var bg = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(15, 23, 42, 195), IsAntialias = true };
            canvas.DrawRoundRect(pill, 4f, 4f, bg);

            using var iconPaint = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.White, StrokeWidth = 1.2f, IsAntialias = true };
            canvas.DrawRoundRect(SKRect.Create(x - 0.5f, y + 4.5f, 7f, 5f), 1.2f, 1.2f, iconPaint);
            using var shackle = new SKPath();
            shackle.AddArc(SKRect.Create(x + 1f, y + 1f, 4f, 6f), 180f, 180f);
            canvas.DrawPath(shackle, iconPaint);
        }

        private void DrawCollageDividerHandle(
            SKCanvas canvas,
            CollageDividerSegment divider,
            bool isDragging,
            double? snapGuideNorm,
            CollageGridFrameMm frame,
            string? hudText)
        {
            (double x1d, double y1d) = _viewport.PageMmToDip(divider.X1Mm, divider.Y1Mm);
            (double x2d, double y2d) = _viewport.PageMmToDip(divider.X2Mm, divider.Y2Mm);
            float x1 = (float)x1d;
            float y1 = (float)y1d;
            float x2 = (float)x2d;
            float y2 = (float)y2d;

            if (isDragging && snapGuideNorm is { } snapNorm && frame.SpanWidthMm > 0.0 && frame.SpanHeightMm > 0.0)
            {
                using SKPathEffect snapDash = SKPathEffect.CreateDash([4f, 3f], 0f);
                using var snapPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = new SKColor(245, 158, 11, 220),
                    StrokeWidth = 1.25f,
                    PathEffect = snapDash,
                    IsAntialias = false,
                };
                if (divider.Axis == CollageSplitAxis.Vertical)
                {
                    double sxMm = frame.OriginXMm + (snapNorm * (frame.SpanWidthMm + frame.GapXMm)) - (frame.GapXMm * 0.5);
                    (double sxd, double syd0) = _viewport.PageMmToDip(sxMm, frame.OriginYMm);
                    (_, double syd1) = _viewport.PageMmToDip(sxMm, frame.OriginYMm + frame.SpanHeightMm);
                    canvas.DrawLine((float)sxd, (float)syd0, (float)sxd, (float)syd1, snapPaint);
                }
                else
                {
                    double syMm = frame.OriginYMm + (snapNorm * (frame.SpanHeightMm + frame.GapYMm)) - (frame.GapYMm * 0.5);
                    (double sxd0, double syd) = _viewport.PageMmToDip(frame.OriginXMm, syMm);
                    (double sxd1, _) = _viewport.PageMmToDip(frame.OriginXMm + frame.SpanWidthMm, syMm);
                    canvas.DrawLine((float)sxd0, (float)syd, (float)sxd1, (float)syd, snapPaint);
                }
            }

            using var linePaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = isDragging ? _accentColor : _accentColor.WithAlpha(185),
                StrokeWidth = isDragging ? 2.4f : 1.8f,
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = true,
            };
            canvas.DrawLine(x1, y1, x2, y2, linePaint);

            float mx = (x1 + x2) * 0.5f;
            float my = (y1 + y2) * 0.5f;
            float segLen = MathF.Sqrt(((x2 - x1) * (x2 - x1)) + ((y2 - y1) * (y2 - y1)));
            float pillLong = Math.Clamp(segLen * 0.28f, 16f, 32f);
            float pillShort = isDragging ? 7f : 6f;

            SKRect pillRect = divider.Axis == CollageSplitAxis.Vertical
                ? SKRect.Create(mx - (pillShort * 0.5f), my - (pillLong * 0.5f), pillShort, pillLong)
                : SKRect.Create(mx - (pillLong * 0.5f), my - (pillShort * 0.5f), pillLong, pillShort);

            using var shadowPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = new SKColor(0, 0, 0, 60),
                IsAntialias = true,
            };
            var shadowRect = pillRect;
            shadowRect.Offset(0f, 1f);
            canvas.DrawRoundRect(shadowRect, pillShort * 0.5f, pillShort * 0.5f, shadowPaint);

            using var pillFill = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = isDragging ? _accentColor : SKColors.White,
                IsAntialias = true,
            };
            using var pillBorder = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = _accentColor,
                StrokeWidth = 1.5f,
                IsAntialias = true,
            };
            canvas.DrawRoundRect(pillRect, pillShort * 0.5f, pillShort * 0.5f, pillFill);
            canvas.DrawRoundRect(pillRect, pillShort * 0.5f, pillShort * 0.5f, pillBorder);

            if (isDragging && !string.IsNullOrWhiteSpace(hudText))
            {
                float hudX = mx;
                float hudY = divider.Axis == CollageSplitAxis.Vertical ? (y2 + 12f) : (my - 18f);
                DrawHudBadge(canvas, hudText, hudX, hudY);
            }
        }
    }
}
