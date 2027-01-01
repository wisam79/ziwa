using SkiaSharp;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Geometry;
using Ziwa.Rendering.Typography;

namespace Ziwa.App.Controls;

public sealed partial class SkiaViewportHost
{
    private sealed partial class ViewportDrawOperation
    {
        private void DrawOverlays(SKCanvas canvas, float scale)
        {
            if (_page is null)
            {
                return;
            }

            if (_page.CollageLayout is { Slots.IsDefaultOrEmpty: false } layout)
            {
                DrawCollageSlotOverlays(canvas, layout, scale);
            }

            if (_page.SafeMarginMm > 0.0)
            {
                (double sx, double sy) = _viewport.PageMmToDip(_page.SafeMarginMm, _page.SafeMarginMm);
                float sw = (float)(_page.WidthMm - (_page.SafeMarginMm * 2.0)) * scale;
                float sh = (float)(_page.HeightMm - (_page.SafeMarginMm * 2.0)) * scale;
                if (sw > 4f && sh > 4f)
                {
                    using SKPathEffect dash = SKPathEffect.CreateDash([4f, 4f], 0f);
                    using var safePaint = new SKPaint
                    {
                        Style = SKPaintStyle.Stroke,
                        Color = new SKColor(148, 163, 184, 95),
                        StrokeWidth = 1f,
                        PathEffect = dash,
                    };
                    canvas.DrawRect(SKRect.Create((float)sx, (float)sy, sw, sh), safePaint);
                }
            }

            if (_page.BleedMm > 0.0)
            {
                (double bx, double by) = _viewport.PageMmToDip(-_page.BleedMm, -_page.BleedMm);
                float bw = (float)(_page.WidthMm + (_page.BleedMm * 2.0)) * scale;
                float bh = (float)(_page.HeightMm + (_page.BleedMm * 2.0)) * scale;
                if (bw > 4f && bh > 4f)
                {
                    using SKPathEffect bleedDash = SKPathEffect.CreateDash([5f, 4f], 0f);
                    using var bleedPaint = new SKPaint
                    {
                        Style = SKPaintStyle.Stroke,
                        Color = new SKColor(239, 68, 68, 115),
                        StrokeWidth = 1f,
                        PathEffect = bleedDash,
                    };
                    canvas.DrawRect(SKRect.Create((float)bx, (float)by, bw, bh), bleedPaint);
                }
            }

            if (!_snapGuides.IsDefaultOrEmpty)
            {
                using var snapPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = new SKColor(236, 72, 153, 220),
                    StrokeWidth = 1.25f,
                    IsAntialias = false,
                };
                foreach (SnapGuideLine guide in _snapGuides)
                {
                    if (guide.IsVertical)
                    {
                        (double x, double y1) = _viewport.PageMmToDip(guide.PositionMm, guide.StartMm);
                        (_, double y2) = _viewport.PageMmToDip(guide.PositionMm, guide.EndMm);
                        canvas.DrawLine((float)x, (float)y1, (float)x, (float)y2, snapPaint);
                    }
                    else
                    {
                        (double x1, double y) = _viewport.PageMmToDip(guide.StartMm, guide.PositionMm);
                        (double x2, _) = _viewport.PageMmToDip(guide.EndMm, guide.PositionMm);
                        canvas.DrawLine((float)x1, (float)y, (float)x2, (float)y, snapPaint);
                    }
                }
            }

            if (_hoveredNodeId is { } hoverId &&
                (_selectedIds.IsDefaultOrEmpty || !_selectedIds.Contains(hoverId)) &&
                _page.Nodes.FirstOrDefault(n => n.Id == hoverId) is { } hoverNode)
            {
                (double hlx, double hly) = _viewport.PageMmToDip(hoverNode.BoundsMm.X, hoverNode.BoundsMm.Y);
                (double hcx, double hcy) = _viewport.PageMmToDip(hoverNode.BoundsMm.CenterX, hoverNode.BoundsMm.CenterY);
                int hoverSave = canvas.Save();
                try
                {
                    if (Math.Abs(hoverNode.RotationDeg) > 0.0001)
                    {
                        canvas.RotateDegrees((float)hoverNode.RotationDeg, (float)hcx, (float)hcy);
                    }

                    var hRect = SKRect.Create(
                        (float)hlx,
                        (float)hly,
                        (float)(hoverNode.BoundsMm.Width * scale),
                        (float)(hoverNode.BoundsMm.Height * scale));
                    using var hoverPaint = new SKPaint
                    {
                        Style = SKPaintStyle.Stroke,
                        Color = _accentColor.WithAlpha(120),
                        StrokeWidth = 1f,
                        IsAntialias = true,
                    };
                    canvas.DrawRect(hRect, hoverPaint);
                }
                finally
                {
                    canvas.RestoreToCount(hoverSave);
                }
            }

            SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(_page, _selectedIds);
            if (selInfo.HasSelection)
            {
                DrawSelectionOverlay(canvas, selInfo, scale);
            }

            if (_marqueeMm is { } m)
            {
                double x0 = m.Width < 0 ? m.X + m.Width : m.X;
                double y0 = m.Height < 0 ? m.Y + m.Height : m.Y;
                (double mx, double my) = _viewport.PageMmToDip(x0, y0);
                var mRect = SKRect.Create((float)mx, (float)my, (float)(Math.Abs(m.Width) * scale), (float)(Math.Abs(m.Height) * scale));
                using var mFill = new SKPaint { Style = SKPaintStyle.Fill, Color = _accentColor.WithAlpha(35) };
                using var mStroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = _accentColor, StrokeWidth = 1f };
                canvas.DrawRect(mRect, mFill);
                canvas.DrawRect(mRect, mStroke);
            }

            if (_renderer is not null)
            {
                DrawTextOversetIndicators(canvas, scale);
            }

            if (_externalDropTarget is { Kind: not CanvasDropTargetKind.None } drop)
            {
                DrawExternalDropTargetOverlay(canvas, scale, drop);
            }

            if (!_distanceGuides.IsDefaultOrEmpty)
            {
                DrawDistanceGuides(canvas);
            }
        }

        private void DrawDistanceGuides(SKCanvas canvas)
        {
            SKColor guideColor = new(255, 96, 0, 235);
            using var linePaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = guideColor,
                StrokeWidth = 1.1f,
                IsAntialias = false,
            };
            using var pillPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = guideColor,
                IsAntialias = true,
            };
            using var labelPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = SKColors.White,
                IsAntialias = true,
            };
            using var font = new SKFont(SKTypeface.Default, 10f)
            {
                Subpixel = true,
                Edging = SKFontEdging.Antialias,
            };

            foreach (DistanceGuideSegment seg in _distanceGuides)
            {
                (double x1, double y1) = _viewport.PageMmToDip(seg.X1Mm, seg.Y1Mm);
                (double x2, double y2) = _viewport.PageMmToDip(seg.X2Mm, seg.Y2Mm);
                float fx1 = (float)x1;
                float fy1 = (float)y1;
                float fx2 = (float)x2;
                float fy2 = (float)y2;
                float lengthDip = seg.IsVertical ? Math.Abs(fy2 - fy1) : Math.Abs(fx2 - fx1);
                if (lengthDip < 12f)
                {
                    continue;
                }

                canvas.DrawLine(fx1, fy1, fx2, fy2, linePaint);
                const float tick = 3.5f;
                if (seg.IsVertical)
                {
                    canvas.DrawLine(fx1 - tick, fy1, fx1 + tick, fy1, linePaint);
                    canvas.DrawLine(fx2 - tick, fy2, fx2 + tick, fy2, linePaint);
                }
                else
                {
                    canvas.DrawLine(fx1, fy1 - tick, fx1, fy1 + tick, linePaint);
                    canvas.DrawLine(fx2, fy2 - tick, fx2, fy2 + tick, linePaint);
                }

                string text = $"{seg.DistanceMm:0.#} mm";
                using SKTextBlob? blob = SKTextBlob.Create(text, font);
                if (blob is null)
                {
                    continue;
                }

                SKRect tb = blob.Bounds;
                float padX = 5f;
                float pillW = tb.Width + (padX * 2f);
                float pillH = 15f;
                float midX = (fx1 + fx2) * 0.5f;
                float midY = (fy1 + fy2) * 0.5f;
                var pillRect = SKRect.Create(midX - (pillW * 0.5f), midY - (pillH * 0.5f), pillW, pillH);
                canvas.DrawRoundRect(pillRect, 4f, 4f, pillPaint);
                canvas.DrawText(blob, pillRect.MidX - tb.MidX, pillRect.MidY - tb.MidY, labelPaint);
            }
        }

        private void DrawSelectionOverlay(SKCanvas canvas, SelectionBoundsInfo selInfo, float scale)
        {
            if (_page is null)
            {
                return;
            }

            RectMm b = selInfo.BoundsMm;
            (double tlx, double tly) = _viewport.PageMmToDip(b.X, b.Y);
            (double cxDip, double cyDip) = _viewport.PageMmToDip(b.CenterX, b.CenterY);
            var selRectDip = SKRect.Create((float)tlx, (float)tly, (float)(b.Width * scale), (float)(b.Height * scale));

            if (_activeCropId is { } cropId)
            {
                DrawNodeCropGhost(canvas, cropId, selRectDip, cxDip, cyDip, scale);
            }

            int selSave = canvas.Save();
            try
            {
                if (Math.Abs(selInfo.RotationDeg) > 0.0001)
                {
                    canvas.RotateDegrees((float)selInfo.RotationDeg, (float)cxDip, (float)cyDip);
                }

                SKColor amberCrop = new(245, 158, 11, 240);
                using var selPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = _activeCropId is not null ? amberCrop : _accentColor,
                    StrokeWidth = _activeCropId is not null ? 2f : 1.5f,
                    IsAntialias = true,
                };
                canvas.DrawRect(selRectDip, selPaint);

                if (_activeCropId is not null)
                {
                    DrawCropGuides(canvas, selRectDip, amberCrop, _hoveredHandle);
                }
                else
                {
                    if (_selectedIds.Length == 1 &&
                        _page.Nodes.FirstOrDefault(n => n.Id == _selectedIds[0]) is TextNode selectedText)
                    {
                        DrawSelectedTextGuides(canvas, selectedText, selRectDip, (float)tlx, (float)tly, b, scale);
                    }

                    float rotStemTop = selRectDip.Top - (float)RotateHandleOffsetDip;
                    canvas.DrawLine(selRectDip.MidX, selRectDip.Top, selRectDip.MidX, rotStemTop, selPaint);

                    bool rotHovered = _hoveredHandle == TransformHandleKind.Rotate;
                    float rotRadius = rotHovered ? 5.8f : 4.6f;
                    using var handleShadow = new SKPaint
                    {
                        Style = SKPaintStyle.Fill,
                        Color = new SKColor(0, 0, 0, 55),
                        IsAntialias = true,
                    };
                    using var handleFill = new SKPaint
                    {
                        Style = SKPaintStyle.Fill,
                        Color = rotHovered ? _accentColor : SKColors.White,
                        IsAntialias = true,
                    };
                    canvas.DrawCircle(selRectDip.MidX, rotStemTop + 1f, rotRadius, handleShadow);
                    canvas.DrawCircle(selRectDip.MidX, rotStemTop, rotRadius, handleFill);
                    canvas.DrawCircle(selRectDip.MidX, rotStemTop, rotRadius, selPaint);

                    (TransformHandleKind Kind, float HX, float HY)[] handlePoints =
                    [
                        (TransformHandleKind.TopLeft, selRectDip.Left, selRectDip.Top),
                        (TransformHandleKind.Top, selRectDip.MidX, selRectDip.Top),
                        (TransformHandleKind.TopRight, selRectDip.Right, selRectDip.Top),
                        (TransformHandleKind.Right, selRectDip.Right, selRectDip.MidY),
                        (TransformHandleKind.BottomRight, selRectDip.Right, selRectDip.Bottom),
                        (TransformHandleKind.Bottom, selRectDip.MidX, selRectDip.Bottom),
                        (TransformHandleKind.BottomLeft, selRectDip.Left, selRectDip.Bottom),
                        (TransformHandleKind.Left, selRectDip.Left, selRectDip.MidY),
                    ];

                    using var normalFill = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.White, IsAntialias = true };
                    using var hotFill = new SKPaint { Style = SKPaintStyle.Fill, Color = _accentColor, IsAntialias = true };
                    foreach ((TransformHandleKind kind, float hx, float hy) in handlePoints)
                    {
                        bool isHot = _hoveredHandle == kind;
                        float half = isHot ? 4.6f : 3.6f;
                        var shadowRect = SKRect.Create(hx - half, hy - half + 1f, half * 2f, half * 2f);
                        var hRect = SKRect.Create(hx - half, hy - half, half * 2f, half * 2f);
                        canvas.DrawRoundRect(shadowRect, 2.2f, 2.2f, handleShadow);
                        canvas.DrawRoundRect(hRect, 2.2f, 2.2f, isHot ? hotFill : normalFill);
                        canvas.DrawRoundRect(hRect, 2.2f, 2.2f, selPaint);
                    }
                }
            }
            finally
            {
                canvas.RestoreToCount(selSave);
            }

            if (_activeCropId is null)
            {
                DrawDirectNodeHandles(canvas, scale);
            }

            if (!string.IsNullOrWhiteSpace(_dragHudText))
            {
                RectMm aabb = HitTestEngine.ComputeRotatedAabb(b, selInfo.RotationDeg);
                (double hcx, double hBottom) = _viewport.PageMmToDip(aabb.CenterX, aabb.Bottom);
                DrawHudBadge(canvas, _dragHudText, (float)hcx, (float)hBottom + 10f);
            }
        }

        private void DrawExternalDropTargetOverlay(SKCanvas canvas, float scale, CanvasDropTarget drop)
        {
            if (_page is null)
            {
                return;
            }

            using var fillPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = _accentColor.WithAlpha(42),
                IsAntialias = true,
            };
            using var strokePaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = _accentColor,
                StrokeWidth = 2f,
                IsAntialias = true,
            };

            if (drop.Kind == CanvasDropTargetKind.CollageSlot &&
                drop.SlotId is { } sid &&
                _page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == sid) is { } slot)
            {
                RectMm effMm = CollageSlotMath.ComputeEffectiveBoundsMm(slot);
                (double x, double y) = _viewport.PageMmToDip(effMm.X, effMm.Y);
                var rect = SKRect.Create((float)x, (float)y, (float)(effMm.Width * scale), (float)(effMm.Height * scale));
                using SKPath slotPath = MaskPathBuilder.BuildSlotMaskPath(slot, rect, slot.CornerRadiusMm * scale);
                int save = canvas.Save();
                try
                {
                    if (Math.Abs(slot.FrameRotationDeg) > 0.0001)
                    {
                        canvas.RotateDegrees((float)slot.FrameRotationDeg, rect.MidX, rect.MidY);
                    }

                    canvas.DrawPath(slotPath, fillPaint);
                    canvas.DrawPath(slotPath, strokePaint);
                }
                finally
                {
                    canvas.RestoreToCount(save);
                }

                if (!string.IsNullOrWhiteSpace(drop.HintAr))
                {
                    RectMm aabb = HitTestEngine.ComputeRotatedAabb(effMm, slot.FrameRotationDeg);
                    (double hcx, double hBottom) = _viewport.PageMmToDip(aabb.CenterX, aabb.Bottom);
                    DrawHudBadge(canvas, drop.HintAr, (float)hcx, (float)hBottom + 8f);
                }

                return;
            }

            if (drop.Kind is CanvasDropTargetKind.ShapeImageFill or CanvasDropTargetKind.ReplaceImage &&
                drop.NodeId is { } nid &&
                _page.Nodes.FirstOrDefault(n => n.Id == nid) is { } node)
            {
                (double nx, double ny) = _viewport.PageMmToDip(node.BoundsMm.X, node.BoundsMm.Y);
                (double ncx, double ncy) = _viewport.PageMmToDip(node.BoundsMm.CenterX, node.BoundsMm.CenterY);
                var rect = SKRect.Create((float)nx, (float)ny, (float)(node.BoundsMm.Width * scale), (float)(node.BoundsMm.Height * scale));
                int save = canvas.Save();
                try
                {
                    if (Math.Abs(node.RotationDeg) > 0.0001)
                    {
                        canvas.RotateDegrees((float)node.RotationDeg, (float)ncx, (float)ncy);
                    }

                    canvas.DrawRect(rect, fillPaint);
                    canvas.DrawRect(rect, strokePaint);
                }
                finally
                {
                    canvas.RestoreToCount(save);
                }

                if (!string.IsNullOrWhiteSpace(drop.HintAr))
                {
                    DrawHudBadge(canvas, drop.HintAr, (float)ncx, rect.Bottom + 8f);
                }

                return;
            }

            if (drop.Kind == CanvasDropTargetKind.FreeformPoint)
            {
                (double px, double py) = _viewport.PageMmToDip(drop.PageXMm, drop.PageYMm);
                canvas.DrawCircle((float)px, (float)py, 6f, fillPaint);
                canvas.DrawCircle((float)px, (float)py, 6f, strokePaint);
                if (!string.IsNullOrWhiteSpace(drop.HintAr))
                {
                    DrawHudBadge(canvas, drop.HintAr, (float)px, (float)py + 12f);
                }
            }
        }

        private void DrawSelectedTextGuides(
            SKCanvas canvas,
            TextNode textNode,
            SKRect selRectDip,
            float tlx,
            float tly,
            RectMm boxMm,
            float scale)
        {
            if (textNode.Curve is { Kind: not TextCurveKind.None } curve)
            {
                using SKPath guidePath = TextOnCurveRenderer.BuildCurvePreviewPath(
                    textNode.BoundsMm,
                    curve,
                    textNode.FontSizePt,
                    textNode.EffectiveEffects.Outline?.WidthMm ?? 0.0);
                using SKPathEffect dash = SKPathEffect.CreateDash([4f / scale, 3f / scale], 0f);
                using var guidePaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = _accentColor.WithAlpha(165),
                    StrokeWidth = 1.15f / scale,
                    PathEffect = dash,
                    IsAntialias = true,
                };
                int guideSave = canvas.Save();
                try
                {
                    canvas.Translate(tlx, tly);
                    canvas.Scale(scale, scale);
                    canvas.Translate((float)-boxMm.X, (float)-boxMm.Y);
                    canvas.DrawPath(guidePath, guidePaint);
                }
                finally
                {
                    canvas.RestoreToCount(guideSave);
                }

                return;
            }

            if (textNode.WrapToFrame && selRectDip.Width > 18f && selRectDip.Height > 18f)
            {
                float inset = 4f;
                float tick = Math.Min(6f, Math.Min(selRectDip.Width, selRectDip.Height) * 0.2f);
                using var frameGuidePaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = _accentColor.WithAlpha(115),
                    StrokeWidth = 1f,
                    IsAntialias = false,
                };
                canvas.DrawLine(selRectDip.Left + inset, selRectDip.Top + inset, selRectDip.Left + inset + tick, selRectDip.Top + inset, frameGuidePaint);
                canvas.DrawLine(selRectDip.Left + inset, selRectDip.Top + inset, selRectDip.Left + inset, selRectDip.Top + inset + tick, frameGuidePaint);
                canvas.DrawLine(selRectDip.Right - inset - tick, selRectDip.Bottom - inset, selRectDip.Right - inset, selRectDip.Bottom - inset, frameGuidePaint);
                canvas.DrawLine(selRectDip.Right - inset, selRectDip.Bottom - inset - tick, selRectDip.Right - inset, selRectDip.Bottom - inset, frameGuidePaint);
            }
        }

        private void DrawTextOversetIndicators(SKCanvas canvas, float scale)
        {
            if (_page is null || _renderer is null)
            {
                return;
            }

            foreach (SceneNode node in _page.Nodes)
            {
                if (node is not TextNode { IsVisible: true, WrapToFrame: true } textNode ||
                    textNode.Curve is { Kind: not TextCurveKind.None } ||
                    !_renderer.HasTextOverflow(textNode))
                {
                    continue;
                }

                (double nx, double ny) = _viewport.PageMmToDip(textNode.BoundsMm.X, textNode.BoundsMm.Y);
                (double ncx, double ncy) = _viewport.PageMmToDip(textNode.BoundsMm.CenterX, textNode.BoundsMm.CenterY);
                var nRect = SKRect.Create(
                    (float)nx,
                    (float)ny,
                    (float)(textNode.BoundsMm.Width * scale),
                    (float)(textNode.BoundsMm.Height * scale));
                if (nRect.Width < 12f || nRect.Height < 12f)
                {
                    continue;
                }

                int save = canvas.Save();
                try
                {
                    if (Math.Abs(textNode.RotationDeg) > 0.0001)
                    {
                        canvas.RotateDegrees((float)textNode.RotationDeg, (float)ncx, (float)ncy);
                    }

                    const float boxSize = 10f;
                    float bx = nRect.Width > 22f ? nRect.Right - boxSize - 3f : nRect.Right - (boxSize * 0.5f);
                    float by = nRect.Height > 22f ? nRect.Bottom - boxSize - 3f : nRect.Bottom - (boxSize * 0.5f);
                    var badgeRect = SKRect.Create(bx, by, boxSize, boxSize);

                    using var fillPaint = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.White, IsAntialias = true };
                    using var redStroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = new SKColor(220, 38, 38, 255), StrokeWidth = 1.4f, IsAntialias = false };
                    canvas.DrawRect(badgeRect, fillPaint);
                    canvas.DrawRect(badgeRect, redStroke);
                    canvas.DrawLine(badgeRect.MidX - 2.6f, badgeRect.MidY, badgeRect.MidX + 2.6f, badgeRect.MidY, redStroke);
                    canvas.DrawLine(badgeRect.MidX, badgeRect.MidY - 2.6f, badgeRect.MidX, badgeRect.MidY + 2.6f, redStroke);
                }
                finally
                {
                    canvas.RestoreToCount(save);
                }
            }
        }
    }
}
