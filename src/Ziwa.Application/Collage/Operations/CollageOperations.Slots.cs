using System.Collections.Immutable;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Collage;

public static partial class CollageOperations
{
    public static ZiwaDocument EnqueuePendingAssets(ZiwaDocument doc, IEnumerable<AssetId> assets)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        List<AssetId> incoming = assets.Where(a => !a.IsEmpty).ToList();
        if (incoming.Count == 0)
        {
            return doc;
        }

        if (layout.AutoRepeatMode)
        {
            return SetAutoRepeatMode(doc, enabled: true, seedAsset: incoming[0]);
        }

        ImmutableArray<AssetId> pending = layout.PendingAssets.IsDefault
            ? [.. incoming]
            : [.. layout.PendingAssets, .. incoming];

        return ReplaceCollageLayout(doc, layout with { PendingAssets = pending });
    }

    public static ZiwaDocument AutoDistributePendingToSlots(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        if (layout.AutoRepeatMode)
        {
            AssetId? seed = layout.Slots.FirstOrDefault(s => s.AssignedAssetId is { IsEmpty: false })?.AssignedAssetId
                ?? layout.PendingAssets.FirstOrDefault(a => !a.IsEmpty);
            return seed is { IsEmpty: false } s ? SetAutoRepeatMode(doc, true, s) : doc;
        }

        if (layout.PendingAssets.IsDefaultOrEmpty)
        {
            return doc;
        }

        var queue = new Queue<AssetId>(layout.PendingAssets);
        var nextSlots = ImmutableArray.CreateBuilder<CollageSlot>(layout.Slots.Length);
        foreach (CollageSlot slot in layout.Slots)
        {
            if (slot.AssignedAssetId is null && queue.Count > 0)
            {
                AssetId nextAsset = queue.Dequeue();
                nextSlots.Add(slot with
                {
                    AssignedAssetId = nextAsset,
                    OriginalAssetId = nextAsset,
                    Crop = CropSpec.Identity,
                });
            }
            else
            {
                nextSlots.Add(slot);
            }
        }

        return ReplaceCollageLayout(doc, layout with
        {
            Slots = nextSlots.ToImmutable(),
            PendingAssets = [.. queue],
        });
    }

    public static ZiwaDocument SetAutoRepeatMode(ZiwaDocument doc, bool enabled, AssetId? seedAsset = null)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        if (!enabled)
        {
            return ReplaceCollageLayout(doc, layout with { AutoRepeatMode = false });
        }

        AssetId? source = seedAsset is { IsEmpty: false } s
            ? s
            : layout.Slots.FirstOrDefault(sl => sl.AssignedAssetId is { IsEmpty: false })?.AssignedAssetId
              ?? layout.PendingAssets.FirstOrDefault(a => !a.IsEmpty);

        if (source is not { IsEmpty: false } repeatAsset)
        {
            return ReplaceCollageLayout(doc, layout with { AutoRepeatMode = true, PendingAssets = [] });
        }

        ImmutableArray<CollageSlot> filled = layout.Slots
            .Select(sl => sl with
            {
                AssignedAssetId = repeatAsset,
                OriginalAssetId = repeatAsset,
                Crop = CropSpec.Identity,
            })
            .ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with
        {
            Slots = filled,
            PendingAssets = [],
            AutoRepeatMode = true,
        });
    }

    public static ZiwaDocument AssignAssetToSlot(ZiwaDocument doc, SlotId slotId, AssetId assetId)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || assetId.IsEmpty)
        {
            return doc;
        }

        if (layout.AutoRepeatMode)
        {
            ZiwaDocument repeated = SetAutoRepeatMode(doc, enabled: true, seedAsset: assetId);
            if (repeated.ActivePage.CollageLayout is { PendingAssets.IsDefault: false } repLayout &&
                repLayout.PendingAssets.Contains(assetId))
            {
                return ReplaceCollageLayout(repeated, repLayout with { PendingAssets = repLayout.PendingAssets.Remove(assetId) });
            }

            return repeated;
        }

        ImmutableArray<CollageSlot> updated = layout.Slots
            .Select(s => s.Id == slotId
                ? s with { AssignedAssetId = assetId, OriginalAssetId = assetId, Crop = CropSpec.Identity }
                : s)
            .ToImmutableArray();

        ImmutableArray<AssetId> pending = layout.PendingAssets.IsDefault
            ? []
            : layout.PendingAssets.Remove(assetId);

        return ReplaceCollageLayout(doc, layout with { Slots = updated, PendingAssets = pending });
    }

    public static ZiwaDocument SwapSlots(ZiwaDocument doc, SlotId firstSlotId, SlotId secondSlotId)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || firstSlotId == secondSlotId)
        {
            return doc;
        }

        int i1 = FindSlotIndex(layout.Slots, firstSlotId);
        int i2 = FindSlotIndex(layout.Slots, secondSlotId);
        if (i1 < 0 || i2 < 0)
        {
            return doc;
        }

        CollageSlot s1 = layout.Slots[i1];
        CollageSlot s2 = layout.Slots[i2];

        static CollageSlot CopyContent(CollageSlot target, CollageSlot src) => target with
        {
            AssignedAssetId = src.AssignedAssetId,
            OriginalAssetId = src.OriginalAssetId,
            Crop = src.Crop,
            QuarterTurns = src.QuarterTurns,
            FlipHorizontal = src.FlipHorizontal,
            FlipVertical = src.FlipVertical,
            Filters = src.Filters,
            FitMode = src.FitMode,
            BackgroundColor = src.BackgroundColor,
            RotationDeg = src.RotationDeg,
            Opacity = src.Opacity,
        };

        ImmutableArray<CollageSlot> nextSlots = layout.Slots
            .SetItem(i1, CopyContent(s1, s2))
            .SetItem(i2, CopyContent(s2, s1));
        return ReplaceCollageLayout(doc, layout with { Slots = nextSlots });
    }

    public static ZiwaDocument TransformSlotContent(
        ZiwaDocument doc,
        SlotId slotId,
        CropSpec? crop = null,
        int? quarterTurnDelta = null,
        bool toggleFlipH = false,
        bool toggleFlipV = false,
        double? rotationDeg = null,
        double? opacity = null)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
        {
            if (s.Id != slotId)
            {
                return s;
            }

            CropSpec nextCrop = crop is null
                ? s.EffectiveCrop
                : new CropSpec(
                    DomainMath.Clamp(crop.Zoom, 1.0, 20.0),
                    DomainMath.Clamp(crop.PanX, -1.0, 1.0),
                    DomainMath.Clamp(crop.PanY, -1.0, 1.0));

            int nextTurns = quarterTurnDelta is int delta
                ? (((s.QuarterTurns + delta) % 4) + 4) % 4
                : s.QuarterTurns;

            double nextRotation = s.RotationDeg;
            if (rotationDeg is { } requestedRotation && double.IsFinite(requestedRotation))
            {
                nextRotation = ((requestedRotation % 360.0) + 540.0) % 360.0 - 180.0;
            }

            double? nextOpacity = s.Opacity;
            if (opacity is { } requestedOpacity && double.IsFinite(requestedOpacity))
            {
                double clampedOpacity = DomainMath.Clamp(requestedOpacity, 0.0, 1.0);
                nextOpacity = clampedOpacity >= 0.999 ? null : clampedOpacity;
            }

            return s with
            {
                Crop = nextCrop,
                QuarterTurns = nextTurns,
                FlipHorizontal = toggleFlipH ? !s.FlipHorizontal : s.FlipHorizontal,
                FlipVertical = toggleFlipV ? !s.FlipVertical : s.FlipVertical,
                RotationDeg = nextRotation,
                Opacity = nextOpacity,
            };
        }).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument ClearSlot(ZiwaDocument doc, SlotId slotId)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
            s.Id == slotId ? ResetSlotContent(s) : s).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument ClearAllSlots(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        return ReplaceCollageLayout(doc, layout with
        {
            Slots = layout.Slots.Select(ResetSlotContent).ToImmutableArray(),
        });
    }

    public static ZiwaDocument ResetSlotTransformAndCrop(ZiwaDocument doc, SlotId slotId)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
            s.Id == slotId
                ? s with
                {
                    Crop = CropSpec.Identity,
                    QuarterTurns = 0,
                    FlipHorizontal = false,
                    FlipVertical = false,
                    RotationDeg = 0.0,
                    Opacity = null,
                }
                : s).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument ResetAllSlotsTransformAndCrop(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s => s with
        {
            Crop = CropSpec.Identity,
            QuarterTurns = 0,
            FlipHorizontal = false,
            FlipVertical = false,
            RotationDeg = 0.0,
            Opacity = null,
        }).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    private static CollageSlot ResetSlotContent(CollageSlot s) => s with
    {
        AssignedAssetId = null,
        OriginalAssetId = null,
        Crop = CropSpec.Identity,
        QuarterTurns = 0,
        FlipHorizontal = false,
        FlipVertical = false,
        Filters = null,
        FitMode = CollageFitMode.Cover,
        RotationDeg = 0.0,
        Opacity = null,
    };
}
