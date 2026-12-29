using System.Collections.Immutable;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Collage;

public static partial class CollageOperations
{
    public static ZiwaDocument SplitSlot(
        ZiwaDocument doc,
        SlotId slotId,
        CollageSplitAxis axis,
        out SlotId? createdSlotId,
        double ratio = 0.5)
    {
        createdSlotId = null;
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int slotIndex = FindSlotIndex(layout.Slots, slotId);
        if (slotIndex < 0 || layout.Slots[slotIndex].IsLocked)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        if (materialized.CustomCells.Length != layout.Slots.Length)
        {
            return doc;
        }

        if (!CollageCellLayoutEngine.TrySplitCell(
            materialized.CustomCells,
            slotIndex,
            axis,
            ratio,
            out ImmutableArray<NormalizedCellSpec> nextCells,
            out int insertedIndex))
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
        AssetId? newSlotAsset = null;
        if (layout.AutoRepeatMode)
        {
            newSlotAsset = source.AssignedAssetId
                ?? layout.Slots.FirstOrDefault(s => s.AssignedAssetId is { IsEmpty: false })?.AssignedAssetId;
        }
        else if (!pending.IsDefaultOrEmpty)
        {
            newSlotAsset = pending[0];
            pending = pending.RemoveAt(0);
        }

        SlotId newId = SlotId.New();
        var newSlot = new CollageSlot(
            Id: newId,
            Index: insertedIndex,
            BoundsMm: nextRects[insertedIndex],
            AssignedAssetId: newSlotAsset,
            OriginalAssetId: newSlotAsset,
            Mask: source.Mask,
            CornerRadiusMm: source.CornerRadiusMm,
            Border: source.Border,
            FitMode: source.FitMode,
            BackgroundColor: source.BackgroundColor,
            Shadow: source.Shadow,
            InnerPaddingMm: source.InnerPaddingMm,
            BottomMatExtraMm: source.BottomMatExtraMm,
            MatColor: source.MatColor,
            CaptionColor: source.CaptionColor);

        var nextSlots = ImmutableArray.CreateBuilder<CollageSlot>(nextRects.Length);
        int oldCursor = 0;
        for (int i = 0; i < nextRects.Length; i++)
        {
            if (i == insertedIndex)
            {
                nextSlots.Add(newSlot);
            }
            else
            {
                nextSlots.Add(layout.Slots[oldCursor++] with { Index = i, BoundsMm = nextRects[i] });
            }
        }

        createdSlotId = newId;
        return ReplaceCollageLayout(doc, layout with
        {
            Spec = nextSpec,
            Slots = nextSlots.ToImmutable(),
            PendingAssets = pending,
        });
    }

    public static ZiwaDocument MergeSlotWithNeighbor(
        ZiwaDocument doc,
        SlotId slotId,
        CollageMergeDirection direction)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int slotIndex = FindSlotIndex(layout.Slots, slotId);
        if (slotIndex < 0 || layout.Slots[slotIndex].IsLocked)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        if (materialized.CustomCells.Length != layout.Slots.Length)
        {
            return doc;
        }

        if (!CollageCellLayoutEngine.TryMergeCells(
            materialized.CustomCells,
            slotIndex,
            direction,
            out ImmutableArray<NormalizedCellSpec> nextCells,
            out ImmutableArray<int> removedIndices))
        {
            return doc;
        }

        CollageGridSpec nextSpec = materialized with { PresetId = "custom", CustomCells = nextCells };
        ImmutableArray<RectMm> nextRects = PhysicalGridBuilder.BuildSlotRects(page.WidthMm, page.HeightMm, nextSpec);
        if (nextRects.Length != nextCells.Length)
        {
            return doc;
        }

        var removedSet = removedIndices.ToHashSet();
        var pendingBuilder = ImmutableArray.CreateBuilder<AssetId>();
        if (!layout.PendingAssets.IsDefaultOrEmpty)
        {
            pendingBuilder.AddRange(layout.PendingAssets);
        }

        CollageSlot surviving = layout.Slots[slotIndex];
        AssetId? promotedAsset = null;
        AssetId? promotedOriginal = null;
        foreach (int removedIdx in removedIndices)
        {
            CollageSlot removedSlot = layout.Slots[removedIdx];
            if (removedSlot.AssignedAssetId is { IsEmpty: false } removedAsset)
            {
                if (surviving.AssignedAssetId is null && promotedAsset is null)
                {
                    promotedAsset = removedAsset;
                    promotedOriginal = removedSlot.OriginalAssetId ?? removedAsset;
                }
                else if (!layout.AutoRepeatMode)
                {
                    pendingBuilder.Add(removedAsset);
                }
            }
        }

        var nextSlots = ImmutableArray.CreateBuilder<CollageSlot>(nextRects.Length);
        int outIndex = 0;
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            if (removedSet.Contains(i))
            {
                continue;
            }

            CollageSlot slot = layout.Slots[i];
            if (i == slotIndex && promotedAsset is { IsEmpty: false })
            {
                slot = slot with
                {
                    AssignedAssetId = promotedAsset,
                    OriginalAssetId = promotedOriginal ?? promotedAsset,
                    Crop = CropSpec.Identity,
                };
            }

            nextSlots.Add(slot with { Index = outIndex, BoundsMm = nextRects[outIndex] });
            outIndex++;
        }

        return ReplaceCollageLayout(doc, layout with
        {
            Spec = nextSpec,
            Slots = nextSlots.ToImmutable(),
            PendingAssets = pendingBuilder.ToImmutableArray(),
        });
    }

    public static ZiwaDocument DeleteSlot(ZiwaDocument doc, SlotId slotId)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || layout.Slots.Length <= 1)
        {
            return doc;
        }

        int slotIndex = FindSlotIndex(layout.Slots, slotId);
        if (slotIndex < 0 || layout.Slots[slotIndex].IsLocked)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        if (materialized.CustomCells.Length != layout.Slots.Length)
        {
            return doc;
        }

        if (!CollageCellLayoutEngine.TryDeleteCell(
            materialized.CustomCells,
            slotIndex,
            out ImmutableArray<NormalizedCellSpec> nextCells))
        {
            return doc;
        }

        CollageGridSpec nextSpec = materialized with { PresetId = "custom", CustomCells = nextCells };
        ImmutableArray<RectMm> nextRects = PhysicalGridBuilder.BuildSlotRects(page.WidthMm, page.HeightMm, nextSpec);
        if (nextRects.Length != nextCells.Length)
        {
            return doc;
        }

        var pendingBuilder = ImmutableArray.CreateBuilder<AssetId>();
        if (!layout.PendingAssets.IsDefaultOrEmpty)
        {
            pendingBuilder.AddRange(layout.PendingAssets);
        }

        if (!layout.AutoRepeatMode && layout.Slots[slotIndex].AssignedAssetId is { IsEmpty: false } removedAsset)
        {
            pendingBuilder.Add(removedAsset);
        }

        var nextSlots = ImmutableArray.CreateBuilder<CollageSlot>(nextRects.Length);
        int outIndex = 0;
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            if (i == slotIndex)
            {
                continue;
            }

            nextSlots.Add(layout.Slots[i] with { Index = outIndex, BoundsMm = nextRects[outIndex] });
            outIndex++;
        }

        return ReplaceCollageLayout(doc, layout with
        {
            Spec = nextSpec,
            Slots = nextSlots.ToImmutable(),
            PendingAssets = pendingBuilder.ToImmutableArray(),
        });
    }

    public static ZiwaDocument ResizeCollageDivider(
        ZiwaDocument doc,
        CollageDividerSegment divider,
        double targetPositionNorm,
        bool snapToGuides,
        out double? snapGuideNorm)
    {
        snapGuideNorm = null;
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        if (materialized.CustomCells.Length != layout.Slots.Length)
        {
            return doc;
        }

        ImmutableArray<CollageDividerSegment> allDividers = snapToGuides
            ? CollageCellLayoutEngine.FindDividers(page.WidthMm, page.HeightMm, materialized)
            : default;

        DividerMoveResult moved = CollageCellLayoutEngine.MoveDivider(
            materialized.CustomCells,
            divider,
            targetPositionNorm,
            snapToGuides,
            allDividers);
        snapGuideNorm = moved.SnapGuideNorm;

        return ApplyCustomCellsPreservingSlots(doc, layout, materialized with { PresetId = "custom", CustomCells = moved.Cells });
    }

    public static ZiwaDocument CenterCollageDivider(ZiwaDocument doc, CollageDividerSegment divider)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        if (materialized.CustomCells.Length != layout.Slots.Length)
        {
            return doc;
        }

        DividerMoveResult centered = CollageCellLayoutEngine.CenterDivider(materialized.CustomCells, divider);
        return ApplyCustomCellsPreservingSlots(doc, layout, materialized with { PresetId = "custom", CustomCells = centered.Cells });
    }

    public static ZiwaDocument ResizeSlotProportion(
        ZiwaDocument doc,
        SlotId slotId,
        CollageSplitAxis axis,
        double targetPercent)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || !double.IsFinite(targetPercent))
        {
            return doc;
        }

        int slotIndex = FindSlotIndex(layout.Slots, slotId);
        if (slotIndex < 0 || layout.Slots[slotIndex].IsLocked)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        if (materialized.CustomCells.Length != layout.Slots.Length)
        {
            return doc;
        }

        CellSizeRangeInfo range = CollageCellLayoutEngine.ComputeCellSizeRange(page.WidthMm, page.HeightMm, materialized, slotIndex, axis);
        if (!range.CanResize || range.ActiveDivider is null)
        {
            return doc;
        }

        double clampedFraction = DomainMath.Clamp(targetPercent, range.MinPercent, range.MaxPercent) / 100.0;
        NormalizedCellSpec cell = materialized.CustomCells[slotIndex];
        double targetPos = range.MovesEndEdge
            ? (axis == CollageSplitAxis.Vertical ? cell.Left : cell.Top) + clampedFraction
            : (axis == CollageSplitAxis.Vertical ? cell.Right : cell.Bottom) - clampedFraction;

        return ResizeCollageDivider(doc, range.ActiveDivider, targetPos, snapToGuides: false, out _);
    }
}
