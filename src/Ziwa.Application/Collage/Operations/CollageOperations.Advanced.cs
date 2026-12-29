using System.Collections.Immutable;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Collage;

public static partial class CollageOperations
{
    /// <summary>المصدر الموحّد لنسخ محتوى الخانة (الصورة، التأطير، التحويلات، المرشحات، الخلفية، والتعليق).</summary>
    internal static CollageSlot CopySlotContent(CollageSlot targetFrame, CollageSlot src) => targetFrame with
    {
        AssignedAssetId = src.AssignedAssetId,
        OriginalAssetId = src.OriginalAssetId,
        Crop = src.Crop,
        QuarterTurns = ((src.QuarterTurns % 4) + 4) % 4,
        FlipHorizontal = src.FlipHorizontal,
        FlipVertical = src.FlipVertical,
        RotationDeg = src.RotationDeg,
        Opacity = src.Opacity,
        Filters = src.Filters,
        FitMode = src.FitMode,
        BackgroundColor = src.BackgroundColor,
        Caption = src.Caption,
        CaptionColor = src.CaptionColor,
    };

    public static ZiwaDocument ToggleSlotLock(ZiwaDocument doc, SlotId slotId)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageSlot? slot = layout.Slots.FirstOrDefault(s => s.Id == slotId);
        return slot is null ? doc : SetSlotLock(doc, slotId, !slot.IsLocked);
    }

    public static ZiwaDocument SetSlotLock(ZiwaDocument doc, SlotId slotId, bool locked)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        bool changed = false;
        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
        {
            if (s.Id == slotId && s.IsLocked != locked)
            {
                changed = true;
                return s with { IsLocked = locked };
            }

            return s;
        }).ToImmutableArray();

        return changed ? ReplaceCollageLayout(doc, layout with { Slots = next }) : doc;
    }

    public static ZiwaDocument UnlockAllSlots(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || !layout.Slots.Any(s => s.IsLocked))
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s => s.IsLocked ? s with { IsLocked = false } : s).ToImmutableArray();
        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument SplitSlotInto(
        ZiwaDocument doc,
        SlotId slotId,
        CollageSplitAxis axis,
        int parts,
        out ImmutableArray<SlotId> createdSlotIds)
    {
        createdSlotIds = [];
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int slotIndex = FindSlotIndex(layout.Slots, slotId);
        if (slotIndex < 0)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        if (materialized.CustomCells.Length != layout.Slots.Length)
        {
            return doc;
        }

        if (!CollageCellLayoutEngine.TrySplitCellInto(
                materialized.CustomCells,
                slotIndex,
                axis,
                parts,
                out ImmutableArray<NormalizedCellSpec> nextCells,
                out ImmutableArray<int> insertedIndices))
        {
            return doc;
        }

        CollageGridSpec nextSpec = materialized with { PresetId = "custom", CustomCells = nextCells };
        ImmutableArray<RectMm> nextRects = PhysicalGridBuilder.BuildSlotRects(page.WidthMm, page.HeightMm, nextSpec);
        if (nextRects.Length != nextCells.Length)
        {
            return doc;
        }

        CollageSlot source = layout.Slots[slotIndex];
        ImmutableArray<AssetId> pending = layout.PendingAssets.IsDefault ? [] : layout.PendingAssets;
        var insertedSet = insertedIndices.ToHashSet();
        var addedIds = ImmutableArray.CreateBuilder<SlotId>(insertedIndices.Length);
        var nextSlots = ImmutableArray.CreateBuilder<CollageSlot>(nextRects.Length);

        int oldCursor = 0;
        for (int i = 0; i < nextRects.Length; i++)
        {
            if (insertedSet.Contains(i))
            {
                AssetId? newAsset = null;
                if (layout.AutoRepeatMode)
                {
                    newAsset = source.AssignedAssetId
                        ?? layout.Slots.FirstOrDefault(s => s.AssignedAssetId is { IsEmpty: false })?.AssignedAssetId;
                }
                else if (!pending.IsDefaultOrEmpty)
                {
                    newAsset = pending[0];
                    pending = pending.RemoveAt(0);
                }

                SlotId newId = SlotId.New();
                addedIds.Add(newId);
                nextSlots.Add(new CollageSlot(
                    Id: newId,
                    Index: i,
                    BoundsMm: nextRects[i],
                    AssignedAssetId: newAsset,
                    OriginalAssetId: newAsset,
                    Mask: source.Mask,
                    CornerRadiusMm: source.CornerRadiusMm,
                    Border: source.Border,
                    FitMode: source.FitMode,
                    BackgroundColor: source.BackgroundColor,
                    Shadow: source.Shadow,
                    InnerPaddingMm: source.InnerPaddingMm,
                    BottomMatExtraMm: source.BottomMatExtraMm,
                    MatColor: source.MatColor,
                    CaptionColor: source.CaptionColor));
            }
            else
            {
                nextSlots.Add(layout.Slots[oldCursor++] with { Index = i, BoundsMm = nextRects[i] });
            }
        }

        createdSlotIds = addedIds.ToImmutable();
        return ReplaceCollageLayout(doc, layout with { Spec = nextSpec, Slots = nextSlots.ToImmutable(), PendingAssets = pending });
    }

    public static ZiwaDocument RotateCollageLayout90(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || layout.Slots.Length < 2)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        ImmutableArray<NormalizedCellSpec> rotated = CollageCellLayoutEngine.RotateCells90Cw(materialized.CustomCells);
        CollageGridSpec nextSpec = materialized with
        {
            PresetId = "custom",
            GapXMm = layout.Spec.GapYMm,
            GapYMm = layout.Spec.GapXMm,
            CustomCells = rotated,
        };
        return ApplyCustomCellsPreservingSlots(doc, layout, nextSpec);
    }

    public static ZiwaDocument AppendCustomGridRow(ZiwaDocument doc, double newBandFraction = 0.28)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        if (!CollageCellLayoutEngine.TryAppendRow(materialized.CustomCells, newBandFraction, out ImmutableArray<NormalizedCellSpec> nextCells, out int insertedIndex))
        {
            return doc;
        }

        return ApplyAppendedCustomSlot(doc, layout, materialized with { PresetId = "custom", CustomCells = nextCells }, insertedIndex);
    }

    public static ZiwaDocument AppendCustomGridColumn(ZiwaDocument doc, double newBandFraction = 0.28)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        if (!CollageCellLayoutEngine.TryAppendColumn(materialized.CustomCells, newBandFraction, out ImmutableArray<NormalizedCellSpec> nextCells, out int insertedIndex))
        {
            return doc;
        }

        return ApplyAppendedCustomSlot(doc, layout, materialized with { PresetId = "custom", CustomCells = nextCells }, insertedIndex);
    }

    private static ZiwaDocument ApplyAppendedCustomSlot(ZiwaDocument doc, CollageLayoutModel layout, CollageGridSpec nextSpec, int insertedIndex)
    {
        PageModel page = doc.ActivePage;
        ImmutableArray<RectMm> nextRects = PhysicalGridBuilder.BuildSlotRects(page.WidthMm, page.HeightMm, nextSpec);
        if (nextRects.Length != nextSpec.CustomCells.Length)
        {
            return doc;
        }

        CollageSlot template = layout.Slots[0];
        ImmutableArray<AssetId> pending = layout.PendingAssets.IsDefault ? [] : layout.PendingAssets;
        AssetId? newAsset = null;
        if (layout.AutoRepeatMode)
        {
            newAsset = layout.Slots.FirstOrDefault(s => s.AssignedAssetId is { IsEmpty: false })?.AssignedAssetId;
        }
        else if (!pending.IsDefaultOrEmpty)
        {
            newAsset = pending[0];
            pending = pending.RemoveAt(0);
        }

        var nextSlots = ImmutableArray.CreateBuilder<CollageSlot>(nextRects.Length);
        int oldCursor = 0;
        for (int i = 0; i < nextRects.Length; i++)
        {
            if (i == insertedIndex)
            {
                nextSlots.Add(new CollageSlot(
                    Id: SlotId.New(),
                    Index: i,
                    BoundsMm: nextRects[i],
                    AssignedAssetId: newAsset,
                    OriginalAssetId: newAsset,
                    Mask: template.Mask,
                    CornerRadiusMm: template.CornerRadiusMm,
                    Border: template.Border,
                    FitMode: template.FitMode,
                    BackgroundColor: template.BackgroundColor,
                    Shadow: template.Shadow,
                    InnerPaddingMm: template.InnerPaddingMm,
                    BottomMatExtraMm: template.BottomMatExtraMm,
                    MatColor: template.MatColor,
                    CaptionColor: template.CaptionColor));
            }
            else
            {
                nextSlots.Add(layout.Slots[oldCursor++] with { Index = i, BoundsMm = nextRects[i] });
            }
        }

        return ReplaceCollageLayout(doc, layout with { Spec = nextSpec, Slots = nextSlots.ToImmutable(), PendingAssets = pending });
    }

    public static ZiwaDocument ReverseFilledSlots(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        List<int> indices = [];
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            if (!layout.Slots[i].IsLocked && layout.Slots[i].AssignedAssetId is { IsEmpty: false })
            {
                indices.Add(i);
            }
        }

        if (indices.Count < 2)
        {
            return doc;
        }

        ImmutableArray<CollageSlot>.Builder builder = layout.Slots.ToBuilder();
        int n = indices.Count;
        for (int k = 0; k < n; k++)
        {
            int dstIdx = indices[k];
            int srcIdx = indices[n - 1 - k];
            builder[dstIdx] = CopySlotContent(layout.Slots[dstIdx], layout.Slots[srcIdx]);
        }

        return ReplaceCollageLayout(doc, layout with { Slots = builder.ToImmutable() });
    }

    public static ZiwaDocument OptimizeSlotPlacementByAspect(
        ZiwaDocument doc,
        Func<AssetId, AssetPixelDimensions?> dimResolver)
    {
        ArgumentNullException.ThrowIfNull(dimResolver);
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        var unlockedFilled = layout.Slots
            .Select((slot, idx) => (Slot: slot, Index: idx))
            .Where(x => !x.Slot.IsLocked && x.Slot.AssignedAssetId is { IsEmpty: false })
            .ToList();

        if (unlockedFilled.Count < 2)
        {
            return doc;
        }

        var contents = unlockedFilled
            .Select(x =>
            {
                AssetPixelDimensions? dims = dimResolver(x.Slot.AssignedAssetId!.Value);
                double imgAspect = dims is { WidthPx: > 0, HeightPx: > 0 } d
                    ? (double)d.WidthPx / d.HeightPx
                    : 1.0;
                if (x.Slot.QuarterTurns is 1 or 3)
                {
                    imgAspect = 1.0 / imgAspect;
                }

                return (x.Slot, LogAspect: Math.Log(Math.Max(0.05, imgAspect)));
            })
            .OrderBy(c => c.LogAspect)
            .ToList();

        var orderedTargets = unlockedFilled
            .OrderBy(x => Math.Log(Math.Max(0.05, x.Slot.BoundsMm.Width / Math.Max(0.1, x.Slot.BoundsMm.Height))))
            .ToList();

        ImmutableArray<CollageSlot>.Builder builder = layout.Slots.ToBuilder();
        bool anyChanged = false;
        for (int i = 0; i < orderedTargets.Count; i++)
        {
            int dstIdx = orderedTargets[i].Index;
            CollageSlot src = contents[i].Slot;
            if (layout.Slots[dstIdx].Id != src.Id)
            {
                anyChanged = true;
            }

            builder[dstIdx] = CopySlotContent(layout.Slots[dstIdx], src);
        }

        return anyChanged ? ReplaceCollageLayout(doc, layout with { Slots = builder.ToImmutable() }) : doc;
    }

    public static ZiwaDocument AutoOrientSlotToMatchBounds(
        ZiwaDocument doc,
        SlotId slotId,
        Func<AssetId, AssetPixelDimensions?> dimResolver)
    {
        ArgumentNullException.ThrowIfNull(dimResolver);
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int idx = FindSlotIndex(layout.Slots, slotId);
        if (idx < 0 || layout.Slots[idx].IsLocked)
        {
            return doc;
        }

        CollageSlot updated = AutoOrientSingleSlot(layout.Slots[idx], dimResolver);
        if (updated.QuarterTurns == layout.Slots[idx].QuarterTurns)
        {
            return doc;
        }

        return ReplaceCollageLayout(doc, layout with { Slots = layout.Slots.SetItem(idx, updated) });
    }

    public static ZiwaDocument AutoOrientAllSlots(
        ZiwaDocument doc,
        Func<AssetId, AssetPixelDimensions?> dimResolver)
    {
        ArgumentNullException.ThrowIfNull(dimResolver);
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        bool changed = false;
        var next = ImmutableArray.CreateBuilder<CollageSlot>(layout.Slots.Length);
        foreach (CollageSlot slot in layout.Slots)
        {
            if (slot.IsLocked || slot.AssignedAssetId is not { IsEmpty: false })
            {
                next.Add(slot);
                continue;
            }

            CollageSlot oriented = AutoOrientSingleSlot(slot, dimResolver);
            if (oriented.QuarterTurns != slot.QuarterTurns)
            {
                changed = true;
            }

            next.Add(oriented);
        }

        return changed ? ReplaceCollageLayout(doc, layout with { Slots = next.ToImmutable() }) : doc;
    }

    private static CollageSlot AutoOrientSingleSlot(CollageSlot slot, Func<AssetId, AssetPixelDimensions?> dimResolver)
    {
        if (slot.AssignedAssetId is not { IsEmpty: false } aid ||
            dimResolver(aid) is not { WidthPx: > 0, HeightPx: > 0 } dims)
        {
            return slot;
        }

        RectMm contentRect = CollageSlotMath.ComputeInnerContentRectMm(slot);
        double slotAspect = contentRect.Width / Math.Max(0.1, contentRect.Height);
        bool swaps = slot.QuarterTurns is 1 or 3;
        double currentImgAspect = swaps
            ? (double)dims.HeightPx / dims.WidthPx
            : (double)dims.WidthPx / dims.HeightPx;
        double rotatedImgAspect = 1.0 / currentImgAspect;

        double errCurrent = Math.Abs(Math.Log(currentImgAspect / slotAspect));
        double errRotated = Math.Abs(Math.Log(rotatedImgAspect / slotAspect));

        if (errRotated + 0.14 < errCurrent)
        {
            return slot with { QuarterTurns = (slot.QuarterTurns + 1) % 4 };
        }

        return slot;
    }
}
