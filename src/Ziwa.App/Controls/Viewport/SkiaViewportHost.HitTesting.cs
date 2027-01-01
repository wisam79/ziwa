using System.Collections.Immutable;
using Avalonia;
using Avalonia.Input;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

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

    private void UpdateHoverAndCursor(Point currentDip, double curXMm, double curYMm, bool altHeld, bool shiftHeld = false)
    {
        if (_isSpacePressed)
        {
            SetCursorIfChanged(HandCursor);
            return;
        }

        PageModel? page = Session?.EffectiveDocument.ActivePage ?? Page;
        if (page is null || Session is null)
        {
            Cursor = Cursor.Default;
            return;
        }

        if (IsTypeToolActive)
        {
            SetCursorIfChanged(IbeamCursor);
            NodeId? hoverTextId = !shiftHeld && HitTestEngine.HitTestTopmostNode(page, curXMm, curYMm) is TextNode { IsLocked: false } txt
                ? txt.Id
                : null;
            if (hoverTextId != _hoveredNodeId || _hoveredHandle != TransformHandleKind.None || _hoveredSlotId is not null)
            {
                _hoveredNodeId = hoverTextId;
                _hoveredHandle = TransformHandleKind.None;
                _hoveredSlotId = null;
                InvalidateVisual();
            }

            return;
        }

        if (Session.ActiveCropNodeId is { } cropId)
        {
            if (TryGetCropTarget(page, cropId, out SceneNode? cropNode, out _, out _, out _, out _) && cropNode is not null)
            {
                double cropScale = Math.Max(0.1, Viewport.DipPerMm);
                double cropTolMm = Math.Max(HandleHitRadiusDip, 9.0) / cropScale;
                double cropRotOffsetMm = RotateHandleOffsetDip / cropScale;
                TransformHandleKind cropHover = HitTestEngine.HitTestHandles(
                    cropNode.BoundsMm,
                    cropNode.RotationDeg,
                    curXMm,
                    curYMm,
                    cropTolMm,
                    cropRotOffsetMm);
                if (cropHover == TransformHandleKind.Rotate)
                {
                    cropHover = TransformHandleKind.None;
                }

                if (cropHover != TransformHandleKind.None)
                {
                    SetCursorIfChanged(ResolveHandleCursor(cropHover, cropNode.RotationDeg));
                }
                else
                {
                    SetCursorIfChanged(HitTestNodeBoundsLocal(cropNode, curXMm, curYMm) ? SizeAllCursor : Cursor.Default);
                }

                if (cropHover != _hoveredHandle)
                {
                    _hoveredHandle = cropHover;
                    InvalidateVisual();
                }

                return;
            }

            SceneNode? overCrop = HitTestEngine.HitTestTopmostNode(page, curXMm, curYMm);
            SetCursorIfChanged(overCrop?.Id == cropId ? SizeAllCursor : Cursor.Default);
            return;
        }

        if (Session.ActiveCropSlotId is { } activeSlotCropId)
        {
            CollageSlot? overSlot = HitTestCollageSlot(page, curXMm, curYMm);
            SetCursorIfChanged(overSlot?.Id == activeSlotCropId ? SizeAllCursor : Cursor.Default);
            return;
        }

        double scale = Math.Max(0.1, Viewport.DipPerMm);
        double handleToleranceMm = HandleHitRadiusDip / scale;
        double rotateOffsetMm = RotateHandleOffsetDip / scale;

        TransformHandleKind nextHoveredHandle = TransformHandleKind.None;
        NodeId? nextHoveredNode = null;
        SlotId? nextHoveredSlot = null;
        CollageDividerSegment? nextHoveredDivider = null;
        CollageSlotHandleKind nextHoveredSlotHandle = CollageSlotHandleKind.None;
        DirectNodeHandleKind nextHoveredDirectHandle = DirectNodeHandleKind.None;

        SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(page, Session.SelectedNodeIds);
        if (selInfo.HasSelection)
        {
            nextHoveredHandle = HitTestEngine.HitTestHandles(
                selInfo.BoundsMm,
                selInfo.RotationDeg,
                curXMm,
                curYMm,
                handleToleranceMm,
                rotateOffsetMm);
        }

        if (nextHoveredHandle != TransformHandleKind.None)
        {
            SetCursorIfChanged(ResolveHandleCursor(nextHoveredHandle, selInfo.RotationDeg));
        }
        else if (HitTestDirectNodeHandle(page, currentDip, out _) is var directHandle && directHandle != DirectNodeHandleKind.None)
        {
            nextHoveredDirectHandle = directHandle;
            SetCursorIfChanged(directHandle == DirectNodeHandleKind.TextCurveBend ? SizeNorthSouthCursor : HandCursor);
        }
        else
        {
            SceneNode? hit = HitTestEngine.HitTestTopmostNode(page, curXMm, curYMm);
            if (hit is not null)
            {
                nextHoveredNode = hit.Id;
                SetCursorIfChanged(Session.SelectedNodeIds.Contains(hit.Id) ? SizeAllCursor : HandCursor);
            }
            else if (HitTestSelectedCollageSlotHandle(page, currentDip) is var slotHandle && slotHandle != CollageSlotHandleKind.None)
            {
                nextHoveredSlotHandle = slotHandle;
                SetCursorIfChanged(slotHandle switch
                {
                    CollageSlotHandleKind.Move => SizeAllCursor,
                    CollageSlotHandleKind.Rotate => HandCursor,
                    CollageSlotHandleKind.Scale => TopLeftCornerCursor,
                    _ => Cursor.Default,
                });
            }
            else if (HitTestCollageDivider(page, curXMm, curYMm) is { } divider)
            {
                nextHoveredDivider = divider;
                SetCursorIfChanged(divider.Axis == CollageSplitAxis.Vertical ? SizeWestEastCursor : SizeNorthSouthCursor);
            }
            else if (HitTestCollageSlot(page, curXMm, curYMm) is { } slot)
            {
                nextHoveredSlot = slot.Id;
                SetCursorIfChanged(altHeld && slot.AssignedAssetId is not null ? SizeAllCursor : HandCursor);
            }
            else
            {
                SetCursorIfChanged(Cursor.Default);
            }
        }

        ImmutableArray<DistanceGuideSegment> nextDistanceGuides = [];
        if (altHeld &&
            Session is { ActiveCropNodeId: null, ActiveCropSlotId: null, SelectedNodeIds.IsDefaultOrEmpty: false } &&
            selInfo.HasSelection)
        {
            RectMm selAabb = HitTestEngine.ComputeRotatedAabb(selInfo.BoundsMm, selInfo.RotationDeg);
            RectMm? targetAabb = null;
            if (nextHoveredNode is { } hId &&
                !Session.SelectedNodeIds.Contains(hId) &&
                page.Nodes.FirstOrDefault(n => n.Id == hId) is { } targetNode)
            {
                targetAabb = HitTestEngine.ComputeRotatedAabb(targetNode.BoundsMm, targetNode.RotationDeg);
            }

            nextDistanceGuides = DistanceGuideCalculator.Compute(selAabb, page.WidthMm, page.HeightMm, targetAabb);
        }

        bool distanceGuidesChanged = !nextDistanceGuides.SequenceEqual(_activeDistanceGuides);

        if (nextHoveredHandle != _hoveredHandle ||
            nextHoveredNode != _hoveredNodeId ||
            nextHoveredSlot != _hoveredSlotId ||
            nextHoveredSlotHandle != _hoveredSlotHandle ||
            nextHoveredDirectHandle != _hoveredDirectHandle ||
            !Equals(nextHoveredDivider, _hoveredDivider) ||
            distanceGuidesChanged)
        {
            _hoveredHandle = nextHoveredHandle;
            _hoveredNodeId = nextHoveredNode;
            _hoveredSlotId = nextHoveredSlot;
            _hoveredSlotHandle = nextHoveredSlotHandle;
            _hoveredDirectHandle = nextHoveredDirectHandle;
            _hoveredDivider = nextHoveredDivider;
            _activeDistanceGuides = nextDistanceGuides;
            InvalidateVisual();
        }
    }

    private static Cursor ResolveHandleCursor(TransformHandleKind handle, double rotationDeg)
    {
        if (handle == TransformHandleKind.Rotate)
        {
            return HandCursor;
        }

        double baseAngle = handle switch
        {
            TransformHandleKind.Top or TransformHandleKind.Bottom => 90.0,
            TransformHandleKind.Left or TransformHandleKind.Right => 0.0,
            TransformHandleKind.TopLeft or TransformHandleKind.BottomRight => 45.0,
            TransformHandleKind.TopRight or TransformHandleKind.BottomLeft => 135.0,
            _ => 0.0,
        };

        double effective = ((baseAngle + rotationDeg) % 180.0 + 180.0) % 180.0;
        return effective switch
        {
            < 22.5 or >= 157.5 => SizeWestEastCursor,
            < 67.5 => TopLeftCornerCursor,
            < 112.5 => SizeNorthSouthCursor,
            _ => TopRightCornerCursor,
        };
    }

    private string? BuildDragHudText(
        PageModel? page,
        ImmutableArray<NodeId> selectedIds,
        NodeId? activeCropId,
        SlotId? activeCropSlotId)
    {
        if (page is null)
        {
            return null;
        }

        if (activeCropId is { } cId &&
            TryGetCropTarget(page, cId, out SceneNode? cropNode, out CropSpec cropSpec, out AssetId cropAssetId, out _, out _) &&
            cropNode is not null)
        {
            return FormatCropHudText("Crop", cropSpec, cropAssetId, cropNode.BoundsMm.Width, cropNode.BoundsMm.Height);
        }

        SlotId? slotCropTargetId = activeCropSlotId ?? (_dragMode == DragMode.SlotCropPan ? _sourceSlotId : null);
        if (slotCropTargetId is { } sId &&
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == sId) is { AssignedAssetId: { IsEmpty: false } slotAssetId } cropSlot)
        {
            bool swapsAxes = cropSlot.QuarterTurns is 1 or 3;
            double logicalW = swapsAxes ? cropSlot.BoundsMm.Height : cropSlot.BoundsMm.Width;
            double logicalH = swapsAxes ? cropSlot.BoundsMm.Width : cropSlot.BoundsMm.Height;
            return FormatCropHudText($"Slot #{cropSlot.Index + 1}", cropSlot.EffectiveCrop, slotAssetId, logicalW, logicalH);
        }

        if (_dragMode == DragMode.CollageDividerResize &&
            _activeDividerVisual is { } activeDiv &&
            page.CollageLayout is { Slots.IsDefaultOrEmpty: false } divLayout)
        {
            int beforeIdx = activeDiv.BeforeCellIndices.IsDefaultOrEmpty ? -1 : activeDiv.BeforeCellIndices[0];
            int afterIdx = activeDiv.AfterCellIndices.IsDefaultOrEmpty ? -1 : activeDiv.AfterCellIndices[0];
            if (beforeIdx >= 0 && beforeIdx < divLayout.Slots.Length && afterIdx >= 0 && afterIdx < divLayout.Slots.Length)
            {
                RectMm b1 = divLayout.Slots[beforeIdx].BoundsMm;
                RectMm b2 = divLayout.Slots[afterIdx].BoundsMm;
                double d1 = activeDiv.Axis == CollageSplitAxis.Vertical ? b1.Width : b1.Height;
                double d2 = activeDiv.Axis == CollageSplitAxis.Vertical ? b2.Width : b2.Height;
                double sum = Math.Max(0.1, d1 + d2);
                int p1 = (int)Math.Round((d1 / sum) * 100.0);
                int p2 = 100 - p1;
                return $"{p1}% / {p2}% · {d1:0.#} | {d2:0.#} mm";
            }
        }

        if (_dragMode == DragMode.CollageSlotOffset &&
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == _sourceSlotId) is { } movedSlot)
        {
            return $"ΔX {movedSlot.OffsetXMm:+0.#;-0.#;0}  ΔY {movedSlot.OffsetYMm:+0.#;-0.#;0} mm";
        }

        if (_dragMode == DragMode.CollageSlotRotate &&
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == _sourceSlotId) is { } rotatedSlot)
        {
            return $"{rotatedSlot.FrameRotationDeg:+0.#;-0.#;0}°";
        }

        if (_dragMode == DragMode.CollageSlotScale &&
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == _sourceSlotId) is { } scaledSlot)
        {
            return $"{scaledSlot.FrameScale * 100.0:0}%";
        }

        if (_dragMode == DragMode.CollageSlotSwap &&
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == _sourceSlotId) is { } srcSlot &&
            _hoveredSwapTargetSlotId is { } targetId &&
            page.CollageLayout.Slots.FirstOrDefault(s => s.Id == targetId) is { } dstSlot)
        {
            return _isSlotCopyDrag
                ? $"#{srcSlot.Index + 1} -> #{dstSlot.Index + 1} (+)"
                : $"#{srcSlot.Index + 1} <-> #{dstSlot.Index + 1}";
        }

        if (_dragMode == DragMode.NodeCornerRadius)
        {
            return $"زوايا: {_directHandleLiveCornerMm:0.#} مم";
        }

        if (_dragMode == DragMode.TextCurveBend)
        {
            return $"انحناء: {_directHandleLiveCurveBend * 100.0:0}%";
        }

        if (_dragMode is not (DragMode.MoveSelection or DragMode.ResizeSelection or DragMode.RotateSelection))
        {
            return null;
        }

        SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(page, selectedIds);
        if (!selInfo.HasSelection)
        {
            return null;
        }

        if (_dragMode == DragMode.ResizeSelection &&
            selectedIds.Length == 1 &&
            page.Nodes.FirstOrDefault(n => n.Id == selectedIds[0]) is TextNode selText)
        {
            return $"{selText.FontSizePt:0.#} pt · {selInfo.BoundsMm.Width:0.#} × {selInfo.BoundsMm.Height:0.#} mm";
        }

        return _dragMode switch
        {
            DragMode.MoveSelection => $"X {selInfo.BoundsMm.X:0.#}  Y {selInfo.BoundsMm.Y:0.#} mm",
            DragMode.ResizeSelection => $"{selInfo.BoundsMm.Width:0.#} × {selInfo.BoundsMm.Height:0.#} mm",
            DragMode.RotateSelection => $"{((selInfo.RotationDeg % 360.0) + 360.0) % 360.0:0.#}°",
            _ => null,
        };
    }

    private static CollageSlot? HitTestCollageSlot(PageModel page, double xMm, double yMm)
    {
        if (page.CollageLayout is not { Slots.IsDefaultOrEmpty: false } layout)
        {
            return null;
        }

        CollageSlot? best = null;
        int bestZ = int.MinValue;
        int bestIdx = int.MinValue;
        foreach (CollageSlot slot in layout.Slots)
        {
            RectMm b = CollageSlotMath.ComputeEffectiveBoundsMm(slot);
            (double lx, double ly) = RotatePointAround(xMm, yMm, b.CenterX, b.CenterY, -slot.FrameRotationDeg);
            if (lx >= b.X && lx <= b.Right && ly >= b.Y && ly <= b.Bottom)
            {
                if (best is null || slot.ZOrder > bestZ || (slot.ZOrder == bestZ && slot.Index > bestIdx))
                {
                    best = slot;
                    bestZ = slot.ZOrder;
                    bestIdx = slot.Index;
                }
            }
        }

        return best;
    }

    private CollageDividerSegment? HitTestCollageDivider(PageModel page, double xMm, double yMm)
    {
        if (page.CollageLayout is not { Slots.Length: >= 2 } layout)
        {
            return null;
        }

        ImmutableArray<CollageDividerSegment> dividers = CollageCellLayoutEngine.FindDividers(
            page.WidthMm,
            page.HeightMm,
            layout.Spec);
        if (dividers.IsDefaultOrEmpty)
        {
            return null;
        }

        double scale = Math.Max(0.1, Viewport.DipPerMm);
        double hitTolMm = DividerHitHalfWidthDip / scale;

        CollageDividerSegment? best = null;
        double bestDist = double.PositiveInfinity;

        foreach (CollageDividerSegment d in dividers)
        {
            if (d.Axis == CollageSplitAxis.Vertical)
            {
                double tolX = Math.Max(hitTolMm, (layout.Spec.GapXMm * 0.5) + (2.0 / scale));
                if (yMm < Math.Min(d.Y1Mm, d.Y2Mm) - (hitTolMm * 0.35) ||
                    yMm > Math.Max(d.Y1Mm, d.Y2Mm) + (hitTolMm * 0.35))
                {
                    continue;
                }

                double dist = Math.Abs(xMm - d.X1Mm);
                if (dist <= tolX && dist < bestDist)
                {
                    bestDist = dist;
                    best = d;
                }
            }
            else
            {
                double tolY = Math.Max(hitTolMm, (layout.Spec.GapYMm * 0.5) + (2.0 / scale));
                if (xMm < Math.Min(d.X1Mm, d.X2Mm) - (hitTolMm * 0.35) ||
                    xMm > Math.Max(d.X1Mm, d.X2Mm) + (hitTolMm * 0.35))
                {
                    continue;
                }

                double dist = Math.Abs(yMm - d.Y1Mm);
                if (dist <= tolY && dist < bestDist)
                {
                    bestDist = dist;
                    best = d;
                }
            }
        }

        return best;
    }

    private static bool HitTestNodeBoundsLocal(SceneNode node, double xMm, double yMm)
    {
        (double lx, double ly) = RotatePointAround(xMm, yMm, node.BoundsMm.CenterX, node.BoundsMm.CenterY, -node.RotationDeg);
        return lx >= node.BoundsMm.X && lx <= node.BoundsMm.Right && ly >= node.BoundsMm.Y && ly <= node.BoundsMm.Bottom;
    }

    private static (double X, double Y) RotatePointAround(double px, double py, double cx, double cy, double angleDeg)
    {
        if (Math.Abs(angleDeg) <= 0.0001)
        {
            return (px, py);
        }

        double rad = angleDeg * (Math.PI / 180.0);
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);
        double dx = px - cx;
        double dy = py - cy;
        return (cx + (dx * cos) - (dy * sin), cy + (dx * sin) + (dy * cos));
    }
}
