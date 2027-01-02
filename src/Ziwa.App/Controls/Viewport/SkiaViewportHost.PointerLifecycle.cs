using System.Collections.Immutable;
using Avalonia;
using Avalonia.Input;
using Ziwa.Application.Collage;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Controls;

public sealed partial class SkiaViewportHost
{
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();

        if (_typePointer is not null || _dragMode != DragMode.None || _isPendingRightPan)
        {
            e.Handled = true;
            return;
        }

        PointerPoint point = e.GetCurrentPoint(this);
        _lastPointerDip = point.Position;

        if (point.Properties.IsMiddleButtonPressed)
        {
            _dragMouseButton = MouseButton.Middle;
            _dragMode = DragMode.ViewportPan;
            SetCursorIfChanged(SizeAllCursor);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (point.Properties.IsRightButtonPressed)
        {
            _dragMouseButton = MouseButton.Right;
            _isPendingRightPan = true;
            _rightPressOriginDip = point.Position;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed || Session is null)
        {
            return;
        }

        _dragMouseButton = MouseButton.Left;
        _activeDistanceGuides = [];

        if (_isSpacePressed)
        {
            _dragMode = DragMode.ViewportPan;
            SetCursorIfChanged(SizeAllCursor);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        PageModel page = Session.EffectiveDocument.ActivePage;
        (double xMm, double yMm) = Viewport.DipToPageMm(point.Position.X, point.Position.Y);
        _dragStartMm = (xMm, yMm);

        if (IsTypeToolActive)
        {
            if (xMm >= 0 && yMm >= 0 && xMm <= page.WidthMm && yMm <= page.HeightMm)
            {
                _typePointer = e.Pointer;
                e.Pointer.Capture(this);
            }
            e.Handled = true;
            return;
        }

        if (e.ClickCount >= 2)
        {
            if (Session.ActiveCropNodeId is { } activeCropId)
            {
                SceneNode? hit = HitTestEngine.HitTestTopmostNode(page, xMm, yMm);
                if (hit?.Id != activeCropId)
                {
                    Session.CommitCropMode();
                }
            }
            else if (Session.ActiveCropSlotId is { } activeSlotId)
            {
                CollageSlot? doubleClickSlot = HitTestCollageSlot(page, xMm, yMm);
                if (doubleClickSlot?.Id != activeSlotId)
                {
                    Session.CommitCropMode();
                }
            }

            if (TryHandleDoubleClickPress(page, xMm, yMm))
            {
                e.Handled = true;
                return;
            }
        }

        if (TryBeginActiveCropPress(page, xMm, yMm, out bool cropCapture))
        {
            if (cropCapture)
            {
                e.Pointer.Capture(this);
            }

            e.Handled = true;
            return;
        }

        double scale = Math.Max(0.1, Viewport.DipPerMm);
        double handleToleranceMm = HandleHitRadiusDip / scale;
        double rotateOffsetMm = RotateHandleOffsetDip / scale;

        SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(page, Session.SelectedNodeIds);
        if (selInfo.HasSelection)
        {
            TransformHandleKind handle = HitTestEngine.HitTestHandles(selInfo.BoundsMm, selInfo.RotationDeg, xMm, yMm, handleToleranceMm, rotateOffsetMm);

            if (handle == TransformHandleKind.Rotate)
            {
                _dragMode = DragMode.RotateSelection;
                Session.BeginInteraction("تدوير التحديد");
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }

            if (handle != TransformHandleKind.None)
            {
                _dragMode = DragMode.ResizeSelection;
                _activeHandle = handle;
                _dragSelectedSet = Session.SelectedNodeIds.ToHashSet();
                Session.BeginInteraction("تحجيم التحديد");
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }
        }

        if (TryBeginDirectNodeHandleDrag(page, point.Position))
        {
            if (_dragMode != DragMode.None)
            {
                e.Pointer.Capture(this);
            }

            InvalidateVisual();
            e.Handled = true;
            return;
        }

        SceneNode? hitNode = HitTestEngine.HitTestTopmostNode(page, xMm, yMm);
        bool shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (hitNode is not null)
        {
            if (shiftHeld)
            {
                ImmutableArray<NodeId> nextSel = Session.SelectedNodeIds.Contains(hitNode.Id)
                    ? Session.SelectedNodeIds.Remove(hitNode.Id)
                    : Session.SelectedNodeIds.Add(hitNode.Id);
                Session.SetSelection(nextSel);
            }
            else if (!Session.SelectedNodeIds.Contains(hitNode.Id))
            {
                Session.SetSelection([hitNode.Id]);
            }

            SelectionBoundsInfo moveBounds = HitTestEngine.ComputeSelectionBounds(page, Session.SelectedNodeIds);
            if (moveBounds.HasSelection)
            {
                _initialMoveBounds = moveBounds.BoundsMm;
                _dragSelectedSet = Session.SelectedNodeIds.ToHashSet();
                if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && !shiftHeld)
                {
                    TryPrepareCtrlDuplicateDrag();
                }

                _dragMode = DragMode.MoveSelection;
                Session.BeginInteraction(_ctrlDupBaseDoc is not null ? "نسخ بالسحب" : "تحريك التحديد");
                e.Pointer.Capture(this);
            }

            e.Handled = true;
            return;
        }

        if (TryBeginSelectedSlotHandleDrag(page, point.Position, xMm, yMm))
        {
            if (_dragMode != DragMode.None)
            {
                e.Pointer.Capture(this);
            }

            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (HitTestCollageDivider(page, xMm, yMm) is { } hitDivider)
        {
            CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, page.CollageLayout!.Spec);
            _activeDivider = hitDivider;
            _activeDividerVisual = hitDivider;
            _activeDividerFrame = PhysicalGridBuilder.ComputeCustomGridFrame(page.WidthMm, page.HeightMm, materialized);
            _activeDividerSnapGuideNorm = null;
            _dragMode = DragMode.CollageDividerResize;
            Session.BeginInteraction("تحجيم خلايا الكولاج");
            SetCursorIfChanged(hitDivider.Axis == CollageSplitAxis.Vertical ? SizeWestEastCursor : SizeNorthSouthCursor);
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        CollageSlot? hitSlot = HitTestCollageSlot(page, xMm, yMm);
        if (hitSlot is not null)
        {
            Session.SelectCollageSlot(hitSlot.Id);
            _sourceSlotId = hitSlot.Id;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && hitSlot.AssignedAssetId is { IsEmpty: false })
            {
                Session.BeginInteraction("تحريك قص الخانة");
                _dragMode = DragMode.SlotCropPan;
                SetCursorIfChanged(SizeAllCursor);
            }
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && !hitSlot.IsLocked)
            {
                _slotOffsetDragStart = (hitSlot.OffsetXMm, hitSlot.OffsetYMm);
                Session.BeginInteraction("إزاحة موضع الخانة");
                _dragMode = DragMode.CollageSlotOffset;
                SetCursorIfChanged(SizeAllCursor);
            }
            else if (!hitSlot.IsLocked || e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                _isSlotCopyDrag = e.KeyModifiers.HasFlag(KeyModifiers.Control) && hitSlot.AssignedAssetId is { IsEmpty: false };
                _dragMode = DragMode.CollageSlotSwap;
                SetCursorIfChanged(HandCursor);
            }
            else
            {
                e.Handled = true;
                return;
            }

            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        _marqueeBaseSelection = shiftHeld ? Session.SelectedNodeIds : [];
        if (!shiftHeld)
        {
            Session.ClearSelection();
        }

        _dragMode = DragMode.Marquee;
        _marqueeCurrentMm = (xMm, yMm);
        _activeMarqueeMm = new RectMm(xMm, yMm, 0.0, 0.0);
        SetCursorIfChanged(CrossCursor);
        e.Pointer.Capture(this);
        InvalidateVisual();
        e.Handled = true;
    }

    // Threshold is screen-space; geometry and edge limits are paper-space, independent of display DPI.
    private (RectMm Bounds, bool Wrap) GetTypeFrame(PageModel page, Point endDip)
    {
        Vector delta = endDip - _lastPointerDip;
        bool wrap = delta.Length >= TypeDragThresholdDip;
        (double x, double y) = _dragStartMm;
        double width = 60, height = 16;
        if (wrap)
        {
            (double endX, double endY) = Viewport.DipToPageMm(endDip.X, endDip.Y);
            endX = Math.Clamp(endX, 0, page.WidthMm);
            endY = Math.Clamp(endY, 0, page.HeightMm);
            width = Math.Max(2, Math.Abs(endX - x));
            height = Math.Max(2, Math.Abs(endY - y));
            x = Math.Min(x, endX);
            y = Math.Min(y, endY);
        }
        else
        {
            // Arabic point text starts at the click's right edge and runs to the left.
            width = Math.Min(width, Math.Max(2, x));
            x -= width;
        }

        width = Math.Min(width, page.WidthMm);
        height = Math.Min(height, page.HeightMm);
        return (new RectMm(Math.Clamp(x, 0, page.WidthMm - width), Math.Clamp(y, 0, page.HeightMm - height), width, height), wrap);
    }

    private void EndTypeGesture()
    {
        if (_typePointer is not { } pointer) { return; }
        _typePointer = null;
        _activeMarqueeMm = null;
        if (pointer.Captured == this) { pointer.Capture(null); }
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        CancelActivePointerGesture(e.Pointer);
    }

    private void CancelActivePointerGesture(IPointer? pointer)
    {
        if (_typePointer is not null && (pointer is null || _typePointer == pointer))
        {
            EndTypeGesture();
            TypeToolCancelRequested?.Invoke();
        }

        bool changed = false;
        if (_isPendingRightPan)
        {
            _isPendingRightPan = false;
            _dragMouseButton = MouseButton.None;
            changed = true;
        }

        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            _dragMouseButton = MouseButton.None;
            _activeHandle = TransformHandleKind.None;
            _cropDragImgW = 0;
            _cropDragImgH = 0;
            _dragSelectedSet = null;
            _activeSnapGuides = [];
            _activeMarqueeMm = null;
            _hoveredSwapTargetSlotId = null;
            _activeDivider = null;
            _activeDividerVisual = null;
            _activeDividerSnapGuideNorm = null;
            _isSlotCopyDrag = false;
            _activeSlotHandle = CollageSlotHandleKind.None;
            _sourceSlotId = SlotId.Empty;
            _marqueeBaseSelection = [];
            ClearDirectHandleAndDupState();
            if (Session is { IsInteracting: true, ActiveCropNodeId: null, ActiveCropSlotId: null })
            {
                Session.CancelInteraction();
            }

            changed = true;
        }

        if (changed)
        {
            SetCursorIfChanged(_isSpacePressed ? HandCursor : Cursor.Default);
            InvalidateVisual();
        }
    }

    internal Point? TextEditPressMm { get; private set; }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (_typePointer is not null)
        {
            if (e.Pointer == _typePointer && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && Session is not null)
            {
                var page = Session.EffectiveDocument.ActivePage;
                var (bounds, wrap) = GetTypeFrame(page, e.GetPosition(this));
                bool shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                TextNode? hit = (wrap || shiftHeld)
                    ? null
                    : HitTestEngine.HitTestTopmostNode(page, _dragStartMm.XMm, _dragStartMm.YMm) as TextNode;
                TextEditPressMm = hit is null ? null : new Point(_dragStartMm.XMm, _dragStartMm.YMm);
                EndTypeGesture();
                try { TextPlacementRequested?.Invoke(bounds, wrap, hit?.Id); }
                finally { TextEditPressMm = null; }
            }
            e.Handled = true;
            return;
        }

        if (_isPendingRightPan)
        {
            if (e.InitialPressMouseButton != MouseButton.Right)
            {
                return;
            }

            _isPendingRightPan = false;
            _dragMouseButton = MouseButton.None;
            e.Pointer.Capture(null);
            ContextMenu?.Open(this);
            e.Handled = true;
            return;
        }

        if (_dragMode == DragMode.None)
        {
            return;
        }

        if (_dragMouseButton != MouseButton.None && e.InitialPressMouseButton != _dragMouseButton)
        {
            return;
        }

        DragMode finishedMode = _dragMode;
        _dragMode = DragMode.None;
        _dragMouseButton = MouseButton.None;
        _activeHandle = TransformHandleKind.None;
        _dragSelectedSet = null;
        _activeSnapGuides = [];
        _hoveredSwapTargetSlotId = null;

        if (finishedMode == DragMode.Marquee && _activeMarqueeMm is { } marquee && Session is not null)
        {
            ImmutableArray<NodeId> hits = HitTestEngine.HitTestMarquee(Session.EffectiveDocument.ActivePage, marquee);
            ImmutableArray<NodeId> nextSelection = e.KeyModifiers.HasFlag(KeyModifiers.Shift) && !_marqueeBaseSelection.IsDefaultOrEmpty
                ? _marqueeBaseSelection.Concat(hits).Distinct().ToImmutableArray()
                : hits;
            Session.SetSelection(nextSelection);
            _activeMarqueeMm = null;
            _marqueeBaseSelection = [];
            InvalidateVisual();
        }
        else if (finishedMode == DragMode.CollageSlotSwap && Session is not null)
        {
            Point releaseDip = e.GetPosition(this);
            (double rxMm, double ryMm) = Viewport.DipToPageMm(releaseDip.X, releaseDip.Y);
            CollageSlot? targetSlot = HitTestCollageSlot(Session.EffectiveDocument.ActivePage, rxMm, ryMm);
            if (targetSlot is not null && targetSlot.Id != _sourceSlotId && !targetSlot.IsLocked)
            {
                if (_isSlotCopyDrag &&
                    Session.EffectiveDocument.ActivePage.CollageLayout?.Slots.FirstOrDefault(s => s.Id == _sourceSlotId) is { AssignedAssetId: { IsEmpty: false } } srcSlot)
                {
                    Session.ApplyCommand("نسخ صورة الخانة", doc => CollageOperations.CopySlotToSlot(doc, srcSlot, targetSlot.Id));
                }
                else
                {
                    Session.ApplyCommand("تبديل خانتي الكولاج", doc => CollageOperations.SwapSlots(doc, _sourceSlotId, targetSlot.Id));
                }

                Session.SelectCollageSlot(targetSlot.Id);
            }

            _isSlotCopyDrag = false;
        }
        else if (finishedMode == DragMode.SlotCropPan)
        {
            if (Session?.ActiveCropSlotId is null)
            {
                Session?.CommitInteraction();
            }
        }
        else if (finishedMode == DragMode.MoveSelection && _ctrlDupBaseDoc is not null && Session is not null)
        {
            if (_ctrlDupMoved && !_ctrlDupCreatedIds.IsDefaultOrEmpty)
            {
                ImmutableArray<NodeId> created = _ctrlDupCreatedIds;
                Session.CommitInteraction();
                Session.SetSelection(created);
            }
            else
            {
                Session.CancelInteraction();
            }
        }
        else if (finishedMode is DragMode.MoveSelection or DragMode.ResizeSelection or DragMode.RotateSelection or DragMode.CollageDividerResize or DragMode.CollageSlotOffset or DragMode.CollageSlotRotate or DragMode.CollageSlotScale or DragMode.NodeCornerRadius or DragMode.TextCurveBend)
        {
            Session?.CommitInteraction();
        }

        _activeSlotHandle = CollageSlotHandleKind.None;
        ClearDirectHandleAndDupState();
        _activeDivider = null;
        _activeDividerVisual = null;
        _activeDividerSnapGuideNorm = null;
        _sourceSlotId = SlotId.Empty;
        _marqueeBaseSelection = [];
        e.Pointer.Capture(null);
        Point endDip = e.GetPosition(this);
        (double endXMm, double endYMm) = Viewport.DipToPageMm(endDip.X, endDip.Y);
        UpdateHoverAndCursor(endDip, endXMm, endYMm, e.KeyModifiers.HasFlag(KeyModifiers.Alt), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        e.Handled = true;
    }
}
