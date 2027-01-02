using Avalonia;
using Avalonia.Input;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.Controls;

public sealed partial class SkiaViewportHost
{
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        PageModel? page = Session?.EffectiveDocument.ActivePage ?? Page;
        if (page is null)
        {
            return;
        }

        if (_typePointer is not null)
        {
            // Don't change the transform or start a second gesture while the frame is captured.
            e.Handled = true;
            return;
        }

        if (Session is { ActiveCropNodeId: { } cropId } &&
            TryGetCropTarget(page, cropId, out _, out CropSpec currentCrop, out _, out _, out _))
        {
            double cropFactor = ComputeWheelZoomFactor(e.Delta.Y);
            CropSpec nextCrop = currentCrop with
            {
                Zoom = Math.Clamp(currentCrop.Zoom * cropFactor, 1.0, 20.0),
            };
            Session.UpdateTransientPreview(doc => FreeformSceneOperations.UpdateImageCrop(doc, cropId, nextCrop));
            e.Handled = true;
            return;
        }

        if (Session is { ActiveCropSlotId: { } activeSlotCropId } &&
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == activeSlotCropId) is { AssignedAssetId: not null } activeCropSlot)
        {
            double slotFactor = ComputeWheelZoomFactor(e.Delta.Y);
            CropSpec nextSlotCrop = activeCropSlot.EffectiveCrop with
            {
                Zoom = Math.Clamp(activeCropSlot.EffectiveCrop.Zoom * slotFactor, 1.0, 20.0),
            };
            Session.UpdateTransientPreview(doc =>
                CollageOperations.TransformSlotContent(doc, activeSlotCropId, crop: nextSlotCrop));
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) &&
            Session is { SelectedCollageSlotId: { } slotId } &&
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == slotId) is { AssignedAssetId: not null } slot)
        {
            double slotFactor = ComputeWheelZoomFactor(e.Delta.Y);
            CropSpec nextSlotCrop = slot.EffectiveCrop with
            {
                Zoom = Math.Clamp(slot.EffectiveCrop.Zoom * slotFactor, 1.0, 20.0),
            };
            Session.ApplyCommand(
                "تكبير قص الخانة",
                doc => CollageOperations.TransformSlotContent(doc, slotId, crop: nextSlotCrop),
                coalesceKey: $"slotcropzoom:{slotId.Value}");
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ||
            (Math.Abs(e.Delta.X) > 0.01 && Math.Abs(e.Delta.Y) < 0.01))
        {
            double panX = Math.Abs(e.Delta.X) > 0.01 ? e.Delta.X * 42.0 : e.Delta.Y * 42.0;
            double panY = Math.Abs(e.Delta.X) > 0.01 ? e.Delta.Y * 42.0 : 0.0;
            SetCurrentValue(ViewportProperty, Viewport.PanBy(panX, panY));
            e.Handled = true;
            return;
        }

        Point cursor = e.GetPosition(this);
        (double cxMm, double cyMm) = Viewport.DipToPageMm(cursor.X, cursor.Y);
        UpdatePointerReadoutMm(cxMm, cyMm);
        double factor = ComputeWheelZoomFactor(e.Delta.Y);
        ViewportTransform updated = Viewport.ZoomAroundCursor(cursor.X, cursor.Y, Viewport.Zoom * factor);
        SetCurrentValue(ViewportProperty, updated);
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);

        UpdatePointerReadoutMm(null, null);

        if (_dragMode == DragMode.None &&
            (_hoveredNodeId is not null || _hoveredSlotId is not null || _hoveredHandle != TransformHandleKind.None || _hoveredDivider is not null || !_activeDistanceGuides.IsDefaultOrEmpty))
        {
            _hoveredNodeId = null;
            _hoveredSlotId = null;
            _hoveredHandle = TransformHandleKind.None;
            _hoveredDivider = null;
            _activeDistanceGuides = [];
            SetCursorIfChanged(_isSpacePressed ? HandCursor : Cursor.Default);
            InvalidateVisual();
        }
    }

    private bool TryHandleDoubleClickPress(PageModel page, double xMm, double yMm)
    {
        if (Session is null)
        {
            return false;
        }

        if (SceneRenderer is not null &&
            Session.SelectedNodeIds.Length == 1 &&
            page.Nodes.FirstOrDefault(n => n.Id == Session.SelectedNodeIds[0]) is TextNode { IsLocked: false } selectedTextNode)
        {
            double hScale = Math.Max(0.1, Viewport.DipPerMm);
            TransformHandleKind handleHit = HitTestEngine.HitTestHandles(
                selectedTextNode.BoundsMm,
                selectedTextNode.RotationDeg,
                xMm,
                yMm,
                HandleHitRadiusDip / hScale,
                RotateHandleOffsetDip / hScale);
            if (handleHit is not (TransformHandleKind.None or TransformHandleKind.Rotate))
            {
                MeasuredTextMetrics metrics = SceneRenderer.MeasureTextMetrics(selectedTextNode);
                Session.ApplyCommand(
                    "ملاءمة إطار النص",
                    doc => FreeformSceneOperations.FitTextFrameToContent(
                        doc,
                        selectedTextNode.Id,
                        metrics.TightWidthMm,
                        metrics.TightHeightMm));
                return true;
            }
        }

        (double doubleDipX, double doubleDipY) = Viewport.PageMmToDip(xMm, yMm);
        if (TryResetDirectNodeHandleOnDoubleClick(page, new Point(doubleDipX, doubleDipY)))
        {
            return true;
        }

        SceneNode? doubleHit = HitTestEngine.HitTestTopmostNode(page, xMm, yMm);
        if (doubleHit is ImageNode or ShapeNode { Fill: ImageShapeFill })
        {
            Session.EnterCropMode(doubleHit.Id);
            return true;
        }

        if (doubleHit is TextNode txt)
        {
            TextEditPressMm = new Point(xMm, yMm);
            try { Session.EnterTextEditMode(txt.Id); }
            finally { TextEditPressMm = null; }
            return true;
        }

        if (doubleHit is StickerNode sticker)
        {
            Session.OpenStickerEditor(sticker.Id);
            return true;
        }

        if (doubleHit is null)
        {
            (double dipX, double dipY) = Viewport.PageMmToDip(xMm, yMm);
            if (TryResetSelectedSlotHandleOnDoubleClick(page, new Point(dipX, dipY)))
            {
                return true;
            }
        }

        if (doubleHit is null && HitTestCollageDivider(page, xMm, yMm) is { } doubleDivider)
        {
            Session.ApplyCommand(
                "توسيط فاصل الكولاج",
                doc => CollageOperations.CenterCollageDivider(doc, doubleDivider));
            return true;
        }

        if (doubleHit is null && HitTestCollageSlot(page, xMm, yMm) is { } doubleSlot)
        {
            if (doubleSlot.AssignedAssetId is { IsEmpty: false })
            {
                Session.EnterSlotCropMode(doubleSlot.Id);
                return true;
            }

            if (CommandRegistry is not null)
            {
                Session.SelectCollageSlot(doubleSlot.Id);
                _ = CommandRegistry.TryExecuteAsync(new CommandId("collage.insertIntoSelectedSlot"));
                return true;
            }
        }

        return false;
    }

    private bool TryBeginActiveCropPress(PageModel page, double xMm, double yMm, out bool capturePointer)
    {
        capturePointer = false;
        if (Session is null)
        {
            return false;
        }

        if (Session.ActiveCropNodeId is { } cropNodeId)
        {
            if (TryGetCropTarget(page, cropNodeId, out SceneNode? cropNode, out CropSpec currentCrop, out AssetId cropAssetId, out bool flipH, out bool flipV) &&
                cropNode is not null)
            {
                double cropScale = Math.Max(0.1, Viewport.DipPerMm);
                double cropTolMm = Math.Max(HandleHitRadiusDip, 9.0) / cropScale;
                double cropRotOffsetMm = RotateHandleOffsetDip / cropScale;
                TransformHandleKind cropHandle = HitTestEngine.HitTestHandles(
                    cropNode.BoundsMm,
                    cropNode.RotationDeg,
                    xMm,
                    yMm,
                    cropTolMm,
                    cropRotOffsetMm);

                if (cropHandle is not (TransformHandleKind.None or TransformHandleKind.Rotate))
                {
                    (int imgW, int imgH) = ResolveAssetDimensionsForCrop(cropAssetId);
                    if (imgW > 0 && imgH > 0)
                    {
                        _cropDragOrigBounds = cropNode.BoundsMm;
                        _cropDragOrigCrop = currentCrop;
                        _cropDragImgW = imgW;
                        _cropDragImgH = imgH;
                        _cropDragFlipH = flipH;
                        _cropDragFlipV = flipV;
                        _cropDragRotDeg = cropNode.RotationDeg;
                        _activeHandle = cropHandle;
                        _dragMode = DragMode.CropHandleResize;
                        SetCursorIfChanged(ResolveHandleCursor(cropHandle, cropNode.RotationDeg));
                        capturePointer = true;
                        return true;
                    }
                }

                if (HitTestNodeBoundsLocal(cropNode, xMm, yMm))
                {
                    _dragMode = DragMode.CropPan;
                    SetCursorIfChanged(SizeAllCursor);
                    capturePointer = true;
                    return true;
                }
            }

            SceneNode? cropTarget = HitTestEngine.HitTestTopmostNode(page, xMm, yMm);
            if (cropTarget?.Id == cropNodeId)
            {
                _dragMode = DragMode.CropPan;
                SetCursorIfChanged(SizeAllCursor);
                capturePointer = true;
                return true;
            }

            Session.CommitCropMode();
        }

        if (Session.ActiveCropSlotId is { } activeCropSlotId)
        {
            CollageSlot? targetCropSlot = HitTestCollageSlot(page, xMm, yMm);
            if (targetCropSlot?.Id == activeCropSlotId)
            {
                _sourceSlotId = activeCropSlotId;
                _dragMode = DragMode.SlotCropPan;
                SetCursorIfChanged(SizeAllCursor);
                capturePointer = true;
                return true;
            }

            Session.CommitCropMode();
        }

        return false;
    }
}
