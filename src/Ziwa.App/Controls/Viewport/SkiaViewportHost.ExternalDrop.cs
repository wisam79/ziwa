using Avalonia;
using SkiaSharp;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Geometry;

namespace Ziwa.App.Controls;

public sealed partial class SkiaViewportHost
{
    public CanvasDropTarget ResolveExternalDropTarget(Point viewportDip, bool altReplaceModifier)
    {
        PageModel? page = Session?.EffectiveDocument.ActivePage ?? Page;
        if (page is null)
        {
            return default;
        }

        (double xMm, double yMm) = Viewport.DipToPageMm(viewportDip.X, viewportDip.Y);
        SceneNode? hit = HitTestEngine.HitTestTopmostNode(page, xMm, yMm);
        if (hit is ShapeNode shape && shape.Kind != ShapeKind.Line && !shape.IsLocked)
        {
            return new CanvasDropTarget(
                CanvasDropTargetKind.ShapeImageFill,
                xMm,
                yMm,
                NodeId: shape.Id,
                HintAr: "إفلات لتعبئة الشكل بالصورة");
        }

        if (altReplaceModifier && hit is ImageNode img && !img.IsLocked)
        {
            return new CanvasDropTarget(
                CanvasDropTargetKind.ReplaceImage,
                xMm,
                yMm,
                NodeId: img.Id,
                HintAr: "إفلات لاستبدال الصورة");
        }

        if (HitTestCollageSlot(page, xMm, yMm) is { } slot)
        {
            return new CanvasDropTarget(
                CanvasDropTargetKind.CollageSlot,
                xMm,
                yMm,
                SlotId: slot.Id,
                HintAr: $"إفلات في الخانة #{slot.Index + 1}");
        }

        return new CanvasDropTarget(
            CanvasDropTargetKind.FreeformPoint,
            Math.Clamp(xMm, 0.0, page.WidthMm),
            Math.Clamp(yMm, 0.0, page.HeightMm),
            HintAr: "إفلات على الورقة");
    }

    public void SetExternalDragPreview(Point viewportDip, bool altReplaceModifier)
    {
        CanvasDropTarget next = ResolveExternalDropTarget(viewportDip, altReplaceModifier);
        if (!Equals(_externalDropTarget, next))
        {
            _externalDropTarget = next;
            InvalidateVisual();
        }
    }

    public void ClearExternalDragPreview()
    {
        if (_externalDropTarget is not null)
        {
            _externalDropTarget = null;
            InvalidateVisual();
        }
    }

    private sealed partial class ViewportDrawOperation
    {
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
    }
}
