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
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        Point currentDip = e.GetPosition(this);
        (double curXMm, double curYMm) = Viewport.DipToPageMm(currentDip.X, currentDip.Y);
        UpdatePointerReadoutMm(curXMm, curYMm);

        if (_typePointer is not null)
        {
            if (_typePointer == e.Pointer && Session is not null)
            {
                (RectMm bounds, bool wrap) = GetTypeFrame(Session.EffectiveDocument.ActivePage, currentDip);
                _activeMarqueeMm = wrap ? bounds : null;
                InvalidateVisual();
            }
            e.Handled = true;
            return;
        }

        if (_isPendingRightPan)
        {
            double distSq = Math.Pow(currentDip.X - _rightPressOriginDip.X, 2) + Math.Pow(currentDip.Y - _rightPressOriginDip.Y, 2);
            if (distSq > 16.0)
            {
                _isPendingRightPan = false;
                _dragMode = DragMode.ViewportPan;
                SetCursorIfChanged(SizeAllCursor);
            }
            else
            {
                return;
            }
        }

        if (_dragMode == DragMode.None)
        {
            UpdateHoverAndCursor(
                currentDip,
                curXMm,
                curYMm,
                e.KeyModifiers.HasFlag(KeyModifiers.Alt),
                e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            return;
        }

        if (_dragMode == DragMode.ViewportPan)
        {
            double dx = currentDip.X - _lastPointerDip.X;
            double dy = currentDip.Y - _lastPointerDip.Y;
            _lastPointerDip = currentDip;
            SetCurrentValue(ViewportProperty, Viewport.PanBy(dx, dy));
            e.Handled = true;
            return;
        }

        if (Session is null)
        {
            return;
        }

        bool shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool altHeld = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        bool ctrlHeld = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        switch (_dragMode)
        {
            case DragMode.MoveSelection:
                ApplyMoveDrag(curXMm, curYMm, altHeld);
                break;

            case DragMode.ResizeSelection:
                ApplyResizeDrag(curXMm, curYMm, shiftHeld, altHeld, ctrlHeld);
                break;

            case DragMode.RotateSelection:
                {
                    ImmutableArray<NodeId> selected = Session.SelectedNodeIds;
                    Session.UpdateTransientPreview(_ => FreeformSceneOperations.RotateSelection(
                        Session.CommittedDocument,
                        selected,
                        curXMm,
                        curYMm,
                        snap15Degrees: shiftHeld));
                    break;
                }

            case DragMode.CropHandleResize:
                ApplyCropHandleResizeDrag(curXMm, curYMm, shiftHeld);
                break;

            case DragMode.CropPan:
                ApplyCropPanDrag(curXMm, curYMm);
                break;

            case DragMode.SlotCropPan:
                {
                    CollageSlot? slot = Session.EffectiveDocument.ActivePage.CollageLayout?.Slots
                        .FirstOrDefault(s => s.Id == _sourceSlotId);
                    if (slot is not null)
                    {
                        double dx = curXMm - _dragStartMm.XMm;
                        double dy = curYMm - _dragStartMm.YMm;
                        _dragStartMm = (curXMm, curYMm);
                        CropSpec next = ComputeCursorLockedSlotPan(slot, dx, dy);
                        Session.UpdateTransientPreview(doc => CollageOperations.TransformSlotContent(doc, _sourceSlotId, crop: next));
                    }

                    break;
                }

            case DragMode.CollageSlotOffset:
                {
                    double nextDx = _slotOffsetDragStart.OffsetXMm + (curXMm - _dragStartMm.XMm);
                    double nextDy = _slotOffsetDragStart.OffsetYMm + (curYMm - _dragStartMm.YMm);
                    if (!altHeld)
                    {
                        if (Math.Abs(nextDx) < 1.2) { nextDx = 0.0; }
                        if (Math.Abs(nextDy) < 1.2) { nextDy = 0.0; }
                    }

                    Session.UpdateTransientPreview(_ => CollageOperations.SetSlotFrameGeometry(
                        Session.CommittedDocument,
                        _sourceSlotId,
                        offsetXMm: nextDx,
                        offsetYMm: nextDy));
                    break;
                }

            case DragMode.CollageSlotRotate:
                ApplyCollageSlotRotateDrag(curXMm, curYMm, altHeld);
                break;

            case DragMode.CollageSlotScale:
                ApplyCollageSlotScaleDrag(curXMm, curYMm, altHeld);
                break;

            case DragMode.NodeCornerRadius:
                ApplyNodeCornerRadiusDrag(curXMm, curYMm, altHeld);
                break;

            case DragMode.TextCurveBend:
                ApplyTextCurveBendDrag(curXMm, curYMm, altHeld);
                break;

            case DragMode.CollageSlotSwap:
                {
                    _isSlotCopyDrag = ctrlHeld &&
                        Session.EffectiveDocument.ActivePage.CollageLayout?.Slots
                            .FirstOrDefault(s => s.Id == _sourceSlotId)?.AssignedAssetId is { IsEmpty: false };
                    CollageSlot? hoverSlot = HitTestCollageSlot(Session.EffectiveDocument.ActivePage, curXMm, curYMm);
                    SlotId? nextTarget = hoverSlot is not null && hoverSlot.Id != _sourceSlotId && !hoverSlot.IsLocked
                        ? hoverSlot.Id
                        : null;
                    if (nextTarget != _hoveredSwapTargetSlotId)
                    {
                        _hoveredSwapTargetSlotId = nextTarget;
                        InvalidateVisual();
                    }

                    break;
                }

            case DragMode.CollageDividerResize:
                ApplyCollageDividerDrag(curXMm, curYMm, altHeld);
                break;

            case DragMode.Marquee:
                {
                    _marqueeCurrentMm = (curXMm, curYMm);
                    _activeMarqueeMm = new RectMm(
                        _dragStartMm.XMm,
                        _dragStartMm.YMm,
                        _marqueeCurrentMm.XMm - _dragStartMm.XMm,
                        _marqueeCurrentMm.YMm - _dragStartMm.YMm);
                    InvalidateVisual();
                    break;
                }
        }

        e.Handled = true;
    }

    private void ApplyMoveDrag(double curXMm, double curYMm, bool altHeld)
    {
        if (Session is null)
        {
            return;
        }

        double rawDx = curXMm - _dragStartMm.XMm;
        double rawDy = curYMm - _dragStartMm.YMm;
        RectMm candidate = _initialMoveBounds with
        {
            X = _initialMoveBounds.X + rawDx,
            Y = _initialMoveBounds.Y + rawDy,
        };

        PageModel committedPage = Session.CommittedDocument.ActivePage;
        HashSet<NodeId> selectedSet = _dragSelectedSet ?? Session.SelectedNodeIds.ToHashSet();
        double snapTolMm = 6.0 / Math.Max(0.1, Viewport.DipPerMm);
        SnapResult snap = SnapEngine.ComputeMoveSnap(candidate, committedPage, selectedSet, snapTolMm, bypassSnap: altHeld);

        double finalDx = snap.SnappedBoundsMm.X - _initialMoveBounds.X;
        double finalDy = snap.SnappedBoundsMm.Y - _initialMoveBounds.Y;
        _activeSnapGuides = snap.Guides;

        if (_ctrlDupBaseDoc is { } dupBase && _ctrlDupCreatedSet is { } dupSet)
        {
            _ctrlDupMoved = Math.Abs(finalDx) > 0.05 || Math.Abs(finalDy) > 0.05;
            Session.UpdateTransientPreview(_ => FreeformSceneOperations.TranslateNodes(dupBase, dupSet, finalDx, finalDy));
            return;
        }

        Session.UpdateTransientPreview(_ =>
            FreeformSceneOperations.TranslateNodes(Session.CommittedDocument, selectedSet, finalDx, finalDy));
    }

    private void ApplyResizeDrag(double curXMm, double curYMm, bool shiftHeld, bool altHeld, bool ctrlHeld)
    {
        if (Session is null)
        {
            return;
        }

        ImmutableArray<NodeId> selected = Session.SelectedNodeIds;
        PageModel committedPage = Session.CommittedDocument.ActivePage;
        SceneNode? singleTarget = selected.Length == 1
            ? committedPage.Nodes.FirstOrDefault(n => n.Id == selected[0])
            : null;
        bool isCornerHandle = _activeHandle is TransformHandleKind.TopLeft
            or TransformHandleKind.TopRight
            or TransformHandleKind.BottomLeft
            or TransformHandleKind.BottomRight;
        bool isPointTextCorner = isCornerHandle &&
            singleTarget is TextNode { WrapToFrame: false } ptText &&
            (ptText.Curve is null || ptText.Curve.Kind == TextCurveKind.None);
        bool defaultAspectLock = isCornerHandle && (singleTarget is ImageNode or SvgNode || isPointTextCorner);
        bool lockAspect = defaultAspectLock ? !shiftHeld : shiftHeld;

        ZiwaDocument resizedDoc = FreeformSceneOperations.ResizeSelection(
            Session.CommittedDocument,
            selected,
            _activeHandle,
            curXMm,
            curYMm,
            lockAspectRatio: lockAspect,
            fromCenter: ctrlHeld,
            scalePointTextFontSize: isPointTextCorner);

        _activeSnapGuides = [];
        if (!altHeld && !lockAspect && (singleTarget is null || Math.Abs(singleTarget.RotationDeg) < 0.0001))
        {
            SelectionBoundsInfo resizedBounds = HitTestEngine.ComputeSelectionBounds(resizedDoc.ActivePage, selected);
            if (resizedBounds.HasSelection)
            {
                double snapTolMm = 6.0 / Math.Max(0.1, Viewport.DipPerMm);
                SnapResult snap = SnapEngine.ComputeResizeSnap(
                    resizedBounds.BoundsMm,
                    _activeHandle,
                    committedPage,
                    _dragSelectedSet ?? selected.ToHashSet(),
                    snapTolMm,
                    bypassSnap: false);
                _activeSnapGuides = snap.Guides;
                if (!snap.Guides.IsDefaultOrEmpty)
                {
                    double snappedX = _activeHandle is TransformHandleKind.TopLeft or TransformHandleKind.Left or TransformHandleKind.BottomLeft
                        ? snap.SnappedBoundsMm.X
                        : (_activeHandle is TransformHandleKind.TopRight or TransformHandleKind.Right or TransformHandleKind.BottomRight
                            ? snap.SnappedBoundsMm.Right
                            : curXMm);
                    double snappedY = _activeHandle is TransformHandleKind.TopLeft or TransformHandleKind.Top or TransformHandleKind.TopRight
                        ? snap.SnappedBoundsMm.Y
                        : (_activeHandle is TransformHandleKind.BottomLeft or TransformHandleKind.Bottom or TransformHandleKind.BottomRight
                            ? snap.SnappedBoundsMm.Bottom
                            : curYMm);
                    resizedDoc = FreeformSceneOperations.ResizeSelection(
                        Session.CommittedDocument,
                        selected,
                        _activeHandle,
                        snappedX,
                        snappedY,
                        lockAspectRatio: false,
                        fromCenter: ctrlHeld,
                        scalePointTextFontSize: isPointTextCorner);
                }
            }
        }

        Session.UpdateTransientPreview(_ => resizedDoc);
    }

    private void ApplyCropHandleResizeDrag(double curXMm, double curYMm, bool shiftHeld)
    {
        if (Session?.ActiveCropNodeId is not { } cropId || _cropDragImgW <= 0 || _cropDragImgH <= 0)
        {
            return;
        }

        (double lx, double ly) = RotatePointAround(
            curXMm,
            curYMm,
            _cropDragOrigBounds.CenterX,
            _cropDragOrigBounds.CenterY,
            -_cropDragRotDeg);

        double? lockedRatio = CropAspectRatio;
        if (lockedRatio is null && shiftHeld && _activeHandle is TransformHandleKind.TopLeft or TransformHandleKind.TopRight or TransformHandleKind.BottomLeft or TransformHandleKind.BottomRight)
        {
            lockedRatio = _cropDragOrigBounds.Width / Math.Max(0.001, _cropDragOrigBounds.Height);
        }

        RectMm proposedLocal = ComputeProposedCropLocalFrame(_cropDragOrigBounds, _activeHandle, lx, ly, lockedRatio);
        (RectMm nextBounds, CropSpec nextCrop) = CropGeometryMath.ComputeCropFrameTrim(
            _cropDragOrigBounds,
            _cropDragOrigCrop,
            _cropDragImgW,
            _cropDragImgH,
            _cropDragRotDeg,
            _cropDragFlipH,
            _cropDragFlipV,
            proposedLocal);

        Session.UpdateTransientPreview(doc => FreeformSceneOperations.UpdateImageCropFrame(doc, cropId, nextBounds, nextCrop));
    }

    private void ApplyCropPanDrag(double curXMm, double curYMm)
    {
        if (Session?.ActiveCropNodeId is not { } cropId ||
            !TryGetCropTarget(Session.EffectiveDocument.ActivePage, cropId, out SceneNode? cropNode, out CropSpec currentCrop, out AssetId cropAssetId, out bool flipH, out bool flipV) ||
            cropNode is null)
        {
            return;
        }

        double dx = curXMm - _dragStartMm.XMm;
        double dy = curYMm - _dragStartMm.YMm;
        _dragStartMm = (curXMm, curYMm);
        (int imgW, int imgH) = ResolveAssetDimensionsForCrop(cropAssetId);
        CropSpec next = CropGeometryMath.ComputeCursorLockedPan(
            cropNode.BoundsMm,
            currentCrop,
            imgW,
            imgH,
            cropNode.RotationDeg,
            flipH,
            flipV,
            dx,
            dy);
        Session.UpdateTransientPreview(doc => FreeformSceneOperations.UpdateImageCrop(doc, cropId, next));
    }

    private void ApplyCollageDividerDrag(double curXMm, double curYMm, bool altHeld)
    {
        if (Session is null || _activeDivider is not { } div)
        {
            return;
        }

        double targetNorm = div.Axis == CollageSplitAxis.Vertical
            ? (curXMm - _activeDividerFrame.OriginXMm + (_activeDividerFrame.GapXMm * 0.5)) /
              Math.Max(1.0, _activeDividerFrame.SpanWidthMm + _activeDividerFrame.GapXMm)
            : (curYMm - _activeDividerFrame.OriginYMm + (_activeDividerFrame.GapYMm * 0.5)) /
              Math.Max(1.0, _activeDividerFrame.SpanHeightMm + _activeDividerFrame.GapYMm);

        double? snapGuide = null;
        Session.UpdateTransientPreview(_ => CollageOperations.ResizeCollageDivider(
            Session.CommittedDocument,
            div,
            targetNorm,
            snapToGuides: !altHeld,
            out snapGuide));
        _activeDividerSnapGuideNorm = snapGuide;

        double appliedNorm = snapGuide ?? Math.Clamp(targetNorm, div.MinPositionNorm, div.MaxPositionNorm);
        if (div.Axis == CollageSplitAxis.Vertical)
        {
            double xMm = _activeDividerFrame.OriginXMm + (appliedNorm * (_activeDividerFrame.SpanWidthMm + _activeDividerFrame.GapXMm)) - (_activeDividerFrame.GapXMm * 0.5);
            _activeDividerVisual = div with { PositionNorm = appliedNorm, X1Mm = xMm, X2Mm = xMm };
        }
        else
        {
            double yMm = _activeDividerFrame.OriginYMm + (appliedNorm * (_activeDividerFrame.SpanHeightMm + _activeDividerFrame.GapYMm)) - (_activeDividerFrame.GapYMm * 0.5);
            _activeDividerVisual = div with { PositionNorm = appliedNorm, Y1Mm = yMm, Y2Mm = yMm };
        }
    }
}
