using System.Collections.Immutable;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Collage;

public static partial class CollageOperations
{
    public static ZiwaDocument CloneSlotToNextEmpty(ZiwaDocument doc, SlotId sourceSlotId, out SlotId? targetSlotId)
    {
        targetSlotId = null;
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int srcIdx = FindSlotIndex(layout.Slots, sourceSlotId);
        if (srcIdx < 0 || layout.Slots[srcIdx].AssignedAssetId is not { IsEmpty: false })
        {
            return doc;
        }

        CollageSlot source = layout.Slots[srcIdx];
        for (int offset = 1; offset < layout.Slots.Length; offset++)
        {
            int candidateIdx = (srcIdx + offset) % layout.Slots.Length;
            CollageSlot candidate = layout.Slots[candidateIdx];
            if (!candidate.IsLocked && candidate.AssignedAssetId is null)
            {
                targetSlotId = candidate.Id;
                CollageSlot filled = CopySlotContent(candidate, source);
                return ReplaceCollageLayout(doc, layout with { Slots = layout.Slots.SetItem(candidateIdx, filled) });
            }
        }

        return doc;
    }

    public static ZiwaDocument SwapSlotWithAdjacent(
        ZiwaDocument doc,
        SlotId slotId,
        CollageMergeDirection direction,
        out SlotId? targetSlotId)
    {
        targetSlotId = null;
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int curIdx = FindSlotIndex(layout.Slots, slotId);
        if (curIdx < 0 || layout.Slots[curIdx].IsLocked)
        {
            return doc;
        }

        ImmutableArray<RectMm> rects = [.. layout.Slots.Select(s => s.BoundsMm)];
        int adjIdx = CollageCellLayoutEngine.FindAdjacentCellIndex(rects, curIdx, direction);
        if (adjIdx < 0 || layout.Slots[adjIdx].IsLocked)
        {
            return doc;
        }

        targetSlotId = layout.Slots[adjIdx].Id;
        return SwapSlots(doc, slotId, targetSlotId.Value);
    }

    public static ZiwaDocument ExtractSlotToFreeform(
        ZiwaDocument doc,
        SlotId slotId,
        out NodeId? createdNodeId,
        bool clearSourceSlot = true)
    {
        createdNodeId = null;
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int slotIdx = FindSlotIndex(layout.Slots, slotId);
        if (slotIdx < 0)
        {
            return doc;
        }

        CollageSlot slot = layout.Slots[slotIdx];
        if (slot.AssignedAssetId is not { IsEmpty: false } assetId)
        {
            return doc;
        }

        RectMm contentBounds = slot.HasMatFrame ? CollageSlotMath.ComputeInnerContentRectMm(slot) : slot.BoundsMm;
        bool swapsAxes = slot.QuarterTurns is 1 or 3;
        RectMm nodeBounds = swapsAxes
            ? new RectMm(
                contentBounds.CenterX - (contentBounds.Height * 0.5),
                contentBounds.CenterY - (contentBounds.Width * 0.5),
                contentBounds.Height,
                contentBounds.Width)
            : contentBounds;

        var imgNode = new ImageNode(
            Id: NodeId.New(),
            Name: $"صورة مستخرجة #{slot.Index + 1}",
            BoundsMm: nodeBounds,
            CurrentAssetId: assetId,
            OriginalAssetId: slot.OriginalAssetId ?? assetId,
            Crop: slot.EffectiveCrop,
            Mask: slot.Mask,
            CornerRadiusMm: slot.CornerRadiusMm,
            Filters: slot.Filters,
            Border: slot.Border,
            Shadow: slot.Shadow,
            FlipHorizontal: slot.FlipHorizontal,
            FlipVertical: slot.FlipVertical,
            RotationDeg: slot.TotalRotationDeg,
            Opacity: slot.EffectiveOpacity);

        createdNodeId = imgNode.Id;
        PageModel page = doc.ActivePage;
        CollageLayoutModel nextLayout = clearSourceSlot && !slot.IsLocked
            ? layout with { Slots = layout.Slots.SetItem(slotIdx, ResetSlotContent(slot)) }
            : layout;
        ImmutableArray<SceneNode> nextNodes = page.Nodes.IsDefault ? [imgNode] : page.Nodes.Add(imgNode);
        return UpdateActivePage(doc, page with { Nodes = nextNodes, CollageLayout = nextLayout });
    }

    public static ZiwaDocument SmartCycleLayoutForPhotoCount(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int filledCount = layout.Slots.Count(s => s.AssignedAssetId is { IsEmpty: false });
        int pendingCount = layout.PendingAssets.IsDefaultOrEmpty ? 0 : layout.PendingAssets.Count(a => !a.IsEmpty);
        int totalPhotos = filledCount + pendingCount;
        if (totalPhotos <= 0)
        {
            totalPhotos = layout.Slots.Length;
        }

        ImmutableArray<CollageGridSpec> variants = CollageCellLayoutEngine.GetSmartVariantSpecsForPhotoCount(
            totalPhotos,
            doc.ActivePage.WidthMm,
            doc.ActivePage.HeightMm,
            layout.Spec);

        if (variants.IsDefaultOrEmpty)
        {
            return doc;
        }

        int currentIdx = -1;
        for (int i = 0; i < variants.Length; i++)
        {
            if (string.Equals(variants[i].PresetId, layout.Spec.PresetId, StringComparison.OrdinalIgnoreCase))
            {
                currentIdx = i;
                break;
            }
        }

        CollageGridSpec chosen = variants[(currentIdx + 1) % variants.Length];
        ZiwaDocument compacted = CompactFilledSlots(doc);
        ZiwaDocument updated = EnableOrUpdateCollageSpec(compacted, chosen);
        return AutoDistributePendingToSlots(updated);
    }

    public static ZiwaDocument ApplyStylePreset(ZiwaDocument doc, CollageStylePresetKind kind)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageStylePresetDefinition style = CollageStylePresets.Get(kind);
        CollageGridSpec nextSpec = layout.Spec with
        {
            GapXMm = style.GapMm,
            GapYMm = style.GapMm,
            MarginMm = style.MarginMm,
            CustomMargins = null,
            SheetBorder = style.SheetBorder,
            SheetBackgroundColor = style.SheetBackgroundColor,
            SheetCornerRadiusMm = style.SheetCornerRadiusMm,
            ShowPrintCutGuides = style.ShowPrintCutGuides,
            CutGuideStyle = style.CutGuideStyle,
        };

        PageModel page = doc.ActivePage;
        ImmutableArray<RectMm> nextRects = PhysicalGridBuilder.BuildSlotRects(page.WidthMm, page.HeightMm, nextSpec);
        ImmutableArray<CollageSlot> nextSlots = layout.Slots.Select((s, i) =>
        {
            RectMm bounds = i < nextRects.Length ? nextRects[i] : s.BoundsMm;
            return s.IsLocked
                ? s with { BoundsMm = bounds }
                : s with
                {
                    BoundsMm = bounds,
                    CornerRadiusMm = style.CornerRadiusMm,
                    InnerPaddingMm = style.InnerPaddingMm,
                    BottomMatExtraMm = style.BottomMatExtraMm,
                    MatColor = style.MatColor,
                    Border = style.SlotBorder,
                    Shadow = style.SlotShadow,
                    CaptionColor = style.MatColor is { A: > 0 } mc
                        ? CollageSlotMath.PickContrastingTextColor(mc)
                        : null,
                };
        }).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Spec = nextSpec, Slots = nextSlots });
    }

    public static ZiwaDocument PasteSlotStyle(ZiwaDocument doc, CollageSlot styleSource, SlotId targetSlotId)
    {
        ArgumentNullException.ThrowIfNull(styleSource);
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int idx = FindSlotIndex(layout.Slots, targetSlotId);
        if (idx < 0 || layout.Slots[idx].IsLocked)
        {
            return doc;
        }

        CollageSlot target = layout.Slots[idx];
        CollageSlot styled = target with
        {
            Mask = styleSource.Mask,
            Shape = styleSource.Shape,
            CustomCornerRadii = styleSource.CustomCornerRadii,
            CornerRadiusMm = styleSource.CornerRadiusMm,
            FrameRotationDeg = styleSource.FrameRotationDeg,
            FrameScale = styleSource.FrameScale,
            Filters = styleSource.Filters,
            Border = styleSource.Border,
            FitMode = styleSource.FitMode,
            BackgroundColor = styleSource.BackgroundColor,
            Shadow = styleSource.Shadow,
            InnerPaddingMm = styleSource.InnerPaddingMm,
            BottomMatExtraMm = styleSource.BottomMatExtraMm,
            MatColor = styleSource.MatColor,
            CaptionColor = styleSource.CaptionColor,
        };
        return ReplaceCollageLayout(doc, layout with { Slots = layout.Slots.SetItem(idx, styled) });
    }

    public static ZiwaDocument ApplyBackgroundToAllSlots(ZiwaDocument doc, ColorRgba? color)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        ColorRgba? normalized = color is { A: > 0 } c ? c : null;
        ImmutableArray<CollageSlot> next = layout.Slots
            .Select(s => s.IsLocked ? s : s with { BackgroundColor = normalized })
            .ToImmutableArray();
        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument SetSlotMatAndCaption(
        ZiwaDocument doc,
        SlotId slotId,
        double? innerPaddingMm = null,
        double? bottomMatExtraMm = null,
        ColorRgba? matColor = null,
        bool updateMatColor = false,
        string? caption = null,
        bool updateCaption = false,
        ColorRgba? captionColor = null,
        bool updateCaptionColor = false,
        bool applyToAllSlots = false)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        double? pad = innerPaddingMm is { } p && double.IsFinite(p) ? DomainMath.Clamp(p, 0.0, 25.0) : null;
        double? bottom = bottomMatExtraMm is { } b && double.IsFinite(b) ? DomainMath.Clamp(b, 0.0, 40.0) : null;
        string? normCaption = caption is null ? null : (caption.Trim().Length == 0 ? null : caption.Trim()[..Math.Min(200, caption.Trim().Length)]);

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
        {
            bool isTarget = applyToAllSlots ? !s.IsLocked : (s.Id == slotId && !s.IsLocked);
            if (!isTarget)
            {
                return s;
            }

            return s with
            {
                InnerPaddingMm = pad ?? s.InnerPaddingMm,
                BottomMatExtraMm = bottom ?? s.BottomMatExtraMm,
                MatColor = updateMatColor ? (matColor is { A: > 0 } mc ? mc : null) : s.MatColor,
                Caption = updateCaption ? normCaption : s.Caption,
                CaptionColor = updateCaptionColor ? (captionColor is { A: > 0 } cc ? cc : null) : s.CaptionColor,
            };
        }).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument UpdateSheetFrameStyle(
        ZiwaDocument doc,
        CollageCutGuideStyle? cutGuideStyle = null,
        MarginEdgesMm? customMargins = null,
        bool clearCustomMargins = false,
        StrokeSpec? sheetBorder = null,
        bool updateSheetBorder = false,
        ColorRgba? sheetBackgroundColor = null,
        bool updateSheetBackground = false,
        double? sheetCornerRadiusMm = null)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageGridSpec s = layout.Spec;
        StrokeSpec? normalizedBorder = sheetBorder is { } sb && double.IsFinite(sb.WidthMm) && sb.WidthMm > 0.0
            ? new StrokeSpec(sb.Color, DomainMath.Clamp(sb.WidthMm, 0.1, 12.0))
            : null;
        MarginEdgesMm? nextCustomMargins = clearCustomMargins
            ? null
            : customMargins is { } cm
                ? new MarginEdgesMm(
                    DomainMath.Clamp(double.IsFinite(cm.Top) ? cm.Top : 0.0, 0.0, 40.0),
                    DomainMath.Clamp(double.IsFinite(cm.Right) ? cm.Right : 0.0, 0.0, 40.0),
                    DomainMath.Clamp(double.IsFinite(cm.Bottom) ? cm.Bottom : 0.0, 0.0, 40.0),
                    DomainMath.Clamp(double.IsFinite(cm.Left) ? cm.Left : 0.0, 0.0, 40.0))
                : s.CustomMargins;

        CollageGridSpec nextSpec = s with
        {
            CutGuideStyle = cutGuideStyle is { } gs && Enum.IsDefined(gs) ? gs : s.CutGuideStyle,
            CustomMargins = nextCustomMargins,
            SheetBorder = updateSheetBorder ? normalizedBorder : s.SheetBorder,
            SheetBackgroundColor = updateSheetBackground ? (sheetBackgroundColor is { A: > 0 } bg ? bg : null) : s.SheetBackgroundColor,
            SheetCornerRadiusMm = sheetCornerRadiusMm is { } cr && double.IsFinite(cr) ? DomainMath.Clamp(cr, 0.0, 30.0) : s.SheetCornerRadiusMm,
        };

        return Equals(nextSpec, s) ? doc : EnableOrUpdateCollageSpec(doc, nextSpec);
    }

    public static ZiwaDocument AssignPendingAssetAt(ZiwaDocument doc, int pendingIndex, SlotId targetSlotId)
    {
        if (doc.ActivePage.CollageLayout is not { PendingAssets.IsDefaultOrEmpty: false } layout ||
            pendingIndex < 0 || pendingIndex >= layout.PendingAssets.Length)
        {
            return doc;
        }

        int slotIdx = FindSlotIndex(layout.Slots, targetSlotId);
        if (slotIdx < 0 || layout.Slots[slotIdx].IsLocked)
        {
            return doc;
        }

        AssetId chosen = layout.PendingAssets[pendingIndex];
        ImmutableArray<AssetId> nextPending = layout.PendingAssets.RemoveAt(pendingIndex);
        CollageSlot target = layout.Slots[slotIdx];
        if (!layout.AutoRepeatMode && target.AssignedAssetId is { IsEmpty: false } replaced)
        {
            nextPending = nextPending.Add(replaced);
        }

        CollageSlot nextSlot = target with
        {
            AssignedAssetId = chosen,
            OriginalAssetId = chosen,
            Crop = CropSpec.Identity,
        };
        return ReplaceCollageLayout(doc, layout with { Slots = layout.Slots.SetItem(slotIdx, nextSlot), PendingAssets = nextPending });
    }

    public static ZiwaDocument RemovePendingAssetAt(ZiwaDocument doc, int pendingIndex)
    {
        if (doc.ActivePage.CollageLayout is not { PendingAssets.IsDefaultOrEmpty: false } layout ||
            pendingIndex < 0 || pendingIndex >= layout.PendingAssets.Length)
        {
            return doc;
        }

        return ReplaceCollageLayout(doc, layout with { PendingAssets = layout.PendingAssets.RemoveAt(pendingIndex) });
    }

    public static ZiwaDocument PromotePendingAssetToFront(ZiwaDocument doc, int pendingIndex)
    {
        if (doc.ActivePage.CollageLayout is not { PendingAssets.IsDefaultOrEmpty: false } layout ||
            pendingIndex <= 0 || pendingIndex >= layout.PendingAssets.Length)
        {
            return doc;
        }

        AssetId item = layout.PendingAssets[pendingIndex];
        ImmutableArray<AssetId> nextPending = layout.PendingAssets.RemoveAt(pendingIndex).Insert(0, item);
        return ReplaceCollageLayout(doc, layout with { PendingAssets = nextPending });
    }
}
