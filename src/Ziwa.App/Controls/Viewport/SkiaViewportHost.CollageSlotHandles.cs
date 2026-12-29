using Avalonia;
using SkiaSharp;
using Ziwa.Application.Collage;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.Controls;

public sealed partial class SkiaViewportHost
{
    private const double SlotHandleHitRadiusDip = 9.0;
    private const double SlotMoveHandleInsetDip = 7.0;
    private const double SlotRotateHandleOffsetDip = 16.0;
    private const double SlotScaleHandleInsetDip = 7.0;

    private CollageSlotHandleKind _activeSlotHandle;
    private CollageSlotHandleKind _hoveredSlotHandle;
    private double _slotHandleOrigScale = 1.0;
    private double _slotHandleOrigRotationDeg;
    private double _slotHandleStartDistMm = 1.0;
    private double _slotHandleStartAngleDeg;

    private readonly record struct SelectedSlotHandlesDip(
        CollageSlot Slot,
        SKPoint CenterDip,
        SKPoint TopMidDip,
        SKPoint MoveCenterDip,
        SKPoint RotateCenterDip,
        SKPoint ScaleCenterDip,
        bool ShowMove,
        bool ShowScale);

    public bool TryGetSelectedSlotHandlePointsDip(out Point moveDip, out Point rotateDip, out Point scaleDip)
    {
        if (Session is not null &&
            TryComputeSelectedSlotHandlesDip(
                Session.EffectiveDocument.ActivePage,
                Viewport,
                Session.SelectedCollageSlotId,
                Session.ActiveCropSlotId,
                _dragMode == DragMode.SlotCropPan,
                !Session.SelectedNodeIds.IsDefaultOrEmpty,
                out SelectedSlotHandlesDip h))
        {
            moveDip = new Point(h.MoveCenterDip.X, h.MoveCenterDip.Y);
            rotateDip = new Point(h.RotateCenterDip.X, h.RotateCenterDip.Y);
            scaleDip = new Point(h.ScaleCenterDip.X, h.ScaleCenterDip.Y);
            return true;
        }

        moveDip = default;
        rotateDip = default;
        scaleDip = default;
        return false;
    }

    private static bool TryComputeSelectedSlotHandlesDip(
        PageModel page,
        ViewportTransform viewport,
        SlotId? selectedSlotId,
        SlotId? activeCropSlotId,
        bool isSlotCropActive,
        bool hasNodeSelection,
        out SelectedSlotHandlesDip handles)
    {
        handles = default;
        if (hasNodeSelection || isSlotCropActive || activeCropSlotId is not null || selectedSlotId is not { } sid)
        {
            return false;
        }

        CollageSlot? slot = page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == sid);
        if (slot is null || slot.IsLocked)
        {
            return false;
        }

        float scale = (float)Math.Max(0.1, viewport.DipPerMm);
        RectMm effMm = CollageSlotMath.ComputeEffectiveBoundsMm(slot);
        (double slx, double sly) = viewport.PageMmToDip(effMm.X, effMm.Y);
        var slRect = SKRect.Create(
            (float)slx,
            (float)sly,
            (float)(effMm.Width * scale),
            (float)(effMm.Height * scale));

        if (slRect.Width < 18f || slRect.Height < 18f)
        {
            return false;
        }

        var center = new SKPoint(slRect.MidX, slRect.MidY);
        float rotDeg = (float)slot.FrameRotationDeg;
        SKPoint topMid = RotateDip(new SKPoint(slRect.MidX, slRect.Top), center, rotDeg);
        SKPoint moveCenter = RotateDip(new SKPoint(slRect.MidX, slRect.Top + (float)SlotMoveHandleInsetDip), center, rotDeg);
        SKPoint rotateCenter = RotateDip(new SKPoint(slRect.MidX, slRect.Top - (float)SlotRotateHandleOffsetDip), center, rotDeg);
        SKPoint scaleCenter = RotateDip(new SKPoint(slRect.Right - (float)SlotScaleHandleInsetDip, slRect.Bottom - (float)SlotScaleHandleInsetDip), center, rotDeg);

        bool showMove = slRect.Width >= 36f && slRect.Height >= 36f;
        bool showScale = slRect.Width >= 28f && slRect.Height >= 28f;
        handles = new SelectedSlotHandlesDip(slot, center, topMid, moveCenter, rotateCenter, scaleCenter, showMove, showScale);
        return true;
    }

    private CollageSlotHandleKind HitTestSelectedCollageSlotHandle(PageModel page, Point viewportDip)
    {
        if (Session is null ||
            !TryComputeSelectedSlotHandlesDip(
                page,
                Viewport,
                Session.SelectedCollageSlotId,
                Session.ActiveCropSlotId,
                _dragMode == DragMode.SlotCropPan,
                !Session.SelectedNodeIds.IsDefaultOrEmpty,
                out SelectedSlotHandlesDip h))
        {
            return CollageSlotHandleKind.None;
        }

        double radSq = SlotHandleHitRadiusDip * SlotHandleHitRadiusDip;
        if (DistSq(viewportDip, h.RotateCenterDip) <= radSq)
        {
            return CollageSlotHandleKind.Rotate;
        }

        if (h.ShowScale && DistSq(viewportDip, h.ScaleCenterDip) <= radSq)
        {
            return CollageSlotHandleKind.Scale;
        }

        if (h.ShowMove &&
            Math.Abs(viewportDip.X - h.MoveCenterDip.X) <= 13.0 &&
            Math.Abs(viewportDip.Y - h.MoveCenterDip.Y) <= 7.0)
        {
            return CollageSlotHandleKind.Move;
        }

        return CollageSlotHandleKind.None;
    }

    private bool TryResetSelectedSlotHandleOnDoubleClick(PageModel page, Point viewportDip)
    {
        if (Session is null)
        {
            return false;
        }

        CollageSlotHandleKind handle = HitTestSelectedCollageSlotHandle(page, viewportDip);
        if (handle == CollageSlotHandleKind.None ||
            Session.SelectedCollageSlotId is not { } sid ||
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == sid) is not { IsLocked: false })
        {
            return false;
        }

        switch (handle)
        {
            case CollageSlotHandleKind.Rotate:
                Session.ApplyCommand("تصفير إمالة الخانة", doc => CollageOperations.SetSlotFrameGeometry(doc, sid, frameRotationDeg: 0.0));
                return true;
            case CollageSlotHandleKind.Scale:
                Session.ApplyCommand("إعادة مقياس الخانة", doc => CollageOperations.SetSlotFrameGeometry(doc, sid, frameScale: 1.0));
                return true;
            case CollageSlotHandleKind.Move:
                Session.ApplyCommand("إعادة موضع الخانة", doc => CollageOperations.SetSlotFrameGeometry(doc, sid, offsetXMm: 0.0, offsetYMm: 0.0));
                return true;
            default:
                return false;
        }
    }

    private bool TryBeginSelectedSlotHandleDrag(PageModel page, Point viewportDip, double xMm, double yMm)
    {
        if (Session is null)
        {
            return false;
        }

        CollageSlotHandleKind handle = HitTestSelectedCollageSlotHandle(page, viewportDip);
        if (handle == CollageSlotHandleKind.None)
        {
            return false;
        }

        if (Session.SelectedCollageSlotId is not { } sid ||
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == sid) is not { IsLocked: false } slot)
        {
            return false;
        }

        _activeSlotHandle = handle;
        _sourceSlotId = sid;

        RectMm effMm = CollageSlotMath.ComputeEffectiveBoundsMm(slot);
        double dx = xMm - effMm.CenterX;
        double dy = yMm - effMm.CenterY;

        switch (handle)
        {
            case CollageSlotHandleKind.Move:
                _slotOffsetDragStart = (slot.OffsetXMm, slot.OffsetYMm);
                Session.BeginInteraction("إزاحة موضع الخانة");
                _dragMode = DragMode.CollageSlotOffset;
                SetCursorIfChanged(SizeAllCursor);
                return true;

            case CollageSlotHandleKind.Rotate:
                _slotHandleOrigRotationDeg = slot.FrameRotationDeg;
                _slotHandleStartAngleDeg = Math.Atan2(dy, dx) * (180.0 / Math.PI);
                Session.BeginInteraction("إمالة الخانة");
                _dragMode = DragMode.CollageSlotRotate;
                SetCursorIfChanged(HandCursor);
                return true;

            case CollageSlotHandleKind.Scale:
                _slotHandleOrigScale = slot.EffectiveFrameScale;
                _slotHandleStartDistMm = Math.Max(2.0, Math.Sqrt((dx * dx) + (dy * dy)));
                Session.BeginInteraction("تحجيم إطار الخانة");
                _dragMode = DragMode.CollageSlotScale;
                SetCursorIfChanged(TopLeftCornerCursor);
                return true;

            default:
                return false;
        }
    }

    private void ApplyCollageSlotRotateDrag(double curXMm, double curYMm, bool altHeld)
    {
        if (Session is null ||
            Session.CommittedDocument.ActivePage.CollageLayout?.Slots.FirstOrDefault(s => s.Id == _sourceSlotId) is not { } slot)
        {
            return;
        }

        RectMm effMm = CollageSlotMath.ComputeEffectiveBoundsMm(slot);
        double curAngleDeg = Math.Atan2(curYMm - effMm.CenterY, curXMm - effMm.CenterX) * (180.0 / Math.PI);
        double delta = curAngleDeg - _slotHandleStartAngleDeg;
        while (delta > 180.0) { delta -= 360.0; }
        while (delta < -180.0) { delta += 360.0; }

        double nextRot = Math.Clamp(_slotHandleOrigRotationDeg + delta, -45.0, 45.0);
        if (!altHeld && Math.Abs(nextRot) < 2.0)
        {
            nextRot = 0.0;
        }

        Session.UpdateTransientPreview(_ => CollageOperations.SetSlotFrameGeometry(
            Session.CommittedDocument,
            _sourceSlotId,
            frameRotationDeg: nextRot));
    }

    private void ApplyCollageSlotScaleDrag(double curXMm, double curYMm, bool altHeld)
    {
        if (Session is null ||
            Session.CommittedDocument.ActivePage.CollageLayout?.Slots.FirstOrDefault(s => s.Id == _sourceSlotId) is not { } slot)
        {
            return;
        }

        RectMm effMm = CollageSlotMath.ComputeEffectiveBoundsMm(slot);
        double dx = curXMm - effMm.CenterX;
        double dy = curYMm - effMm.CenterY;
        double distMm = Math.Sqrt((dx * dx) + (dy * dy));
        double nextScale = Math.Clamp(_slotHandleOrigScale * (distMm / _slotHandleStartDistMm), 0.35, 1.80);
        if (!altHeld && Math.Abs(nextScale - 1.0) < 0.03)
        {
            nextScale = 1.0;
        }

        Session.UpdateTransientPreview(_ => CollageOperations.SetSlotFrameGeometry(
            Session.CommittedDocument,
            _sourceSlotId,
            frameScale: nextScale));
    }

    private static SKPoint RotateDip(SKPoint pt, SKPoint center, float angleDeg)
    {
        if (Math.Abs(angleDeg) < 0.0001f)
        {
            return pt;
        }

        double rad = angleDeg * (Math.PI / 180.0);
        float cos = (float)Math.Cos(rad);
        float sin = (float)Math.Sin(rad);
        float dx = pt.X - center.X;
        float dy = pt.Y - center.Y;
        return new SKPoint(center.X + (dx * cos) - (dy * sin), center.Y + (dx * sin) + (dy * cos));
    }

    private static double DistSq(Point a, SKPoint b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return (dx * dx) + (dy * dy);
    }

    private sealed partial class ViewportDrawOperation
    {
        private void DrawSelectedSlotHandles(SKCanvas canvas, PageModel page)
        {
            if (!TryComputeSelectedSlotHandlesDip(
                    page,
                    _viewport,
                    _selectedSlotId,
                    _activeCropSlotId,
                    _isSlotCropActive,
                    !_selectedIds.IsDefaultOrEmpty,
                    out SelectedSlotHandlesDip h))
            {
                return;
            }

            using var stemPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = _accentColor,
                StrokeWidth = 1.25f,
                IsAntialias = true,
            };
            using var fillWhite = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = SKColors.White,
                IsAntialias = true,
            };
            using var fillAccent = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = _accentColor,
                IsAntialias = true,
            };
            using var strokeAccent = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = _accentColor,
                StrokeWidth = 1.6f,
                IsAntialias = true,
            };

            // Stem + Rotate knob outside top-center
            canvas.DrawLine(h.TopMidDip, h.RotateCenterDip, stemPaint);
            bool rotActive = _hoveredSlotHandle == CollageSlotHandleKind.Rotate;
            canvas.DrawCircle(h.RotateCenterDip, 4.5f, rotActive ? fillAccent : fillWhite);
            canvas.DrawCircle(h.RotateCenterDip, 4.5f, strokeAccent);

            // Top-inner Move grip pill
            if (h.ShowMove)
            {
                int save = canvas.Save();
                try
                {
                    canvas.RotateDegrees((float)h.Slot.FrameRotationDeg, h.MoveCenterDip.X, h.MoveCenterDip.Y);
                    var pill = SKRect.Create(h.MoveCenterDip.X - 9f, h.MoveCenterDip.Y - 2.5f, 18f, 5f);
                    bool moveActive = _hoveredSlotHandle == CollageSlotHandleKind.Move;
                    canvas.DrawRoundRect(pill, 2.5f, 2.5f, moveActive ? fillAccent : fillWhite);
                    canvas.DrawRoundRect(pill, 2.5f, 2.5f, strokeAccent);
                }
                finally
                {
                    canvas.RestoreToCount(save);
                }
            }

            // Bottom-right inset Scale square
            if (h.ShowScale)
            {
                int save = canvas.Save();
                try
                {
                    canvas.RotateDegrees((float)h.Slot.FrameRotationDeg, h.ScaleCenterDip.X, h.ScaleCenterDip.Y);
                    var sq = SKRect.Create(h.ScaleCenterDip.X - 4f, h.ScaleCenterDip.Y - 4f, 8f, 8f);
                    bool scaleActive = _hoveredSlotHandle == CollageSlotHandleKind.Scale;
                    canvas.DrawRoundRect(sq, 2f, 2f, scaleActive ? fillAccent : fillWhite);
                    canvas.DrawRoundRect(sq, 2f, 2f, strokeAccent);
                }
                finally
                {
                    canvas.RestoreToCount(save);
                }
            }
        }
    }
}
