using System.Collections.Immutable;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Collage;

public static class CollageOperations
{
    public static ZiwaDocument EnableOrUpdateCollageSpec(ZiwaDocument doc, CollageGridSpec spec)
    {
        PageModel page = doc.ActivePage;
        CollageLayoutModel nextLayout = PhysicalGridBuilder.BuildOrReflowLayout(
            page.WidthMm,
            page.HeightMm,
            spec,
            page.CollageLayout);

        PageModel nextPage = page with { CollageLayout = nextLayout };
        return UpdateActivePage(doc with { Mode = EditorWorkflow.Collage }, nextPage);
    }

    public static ZiwaDocument ApplyCollageSpecToAllPages(ZiwaDocument doc, CollageGridSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (doc.Pages.IsDefaultOrEmpty)
        {
            return doc;
        }

        var nextPages = ImmutableArray.CreateBuilder<PageModel>(doc.Pages.Length);
        foreach (PageModel page in doc.Pages)
        {
            CollageLayoutModel nextLayout = PhysicalGridBuilder.BuildOrReflowLayout(
                page.WidthMm,
                page.HeightMm,
                spec,
                page.CollageLayout);
            nextPages.Add(page with { CollageLayout = nextLayout });
        }

        return doc with
        {
            Mode = EditorWorkflow.Collage,
            Pages = nextPages.ToImmutable(),
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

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

        int i1 = -1;
        int i2 = -1;
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            if (layout.Slots[i].Id == firstSlotId)
            {
                i1 = i;
            }
            else if (layout.Slots[i].Id == secondSlotId)
            {
                i2 = i;
            }
        }

        if (i1 < 0 || i2 < 0)
        {
            return doc;
        }

        CollageSlot s1 = layout.Slots[i1];
        CollageSlot s2 = layout.Slots[i2];

        CollageSlot swapped1 = s1 with
        {
            AssignedAssetId = s2.AssignedAssetId,
            OriginalAssetId = s2.OriginalAssetId,
            Crop = s2.Crop,
            QuarterTurns = s2.QuarterTurns,
            FlipHorizontal = s2.FlipHorizontal,
            FlipVertical = s2.FlipVertical,
            Filters = s2.Filters,
            FitMode = s2.FitMode,
            BackgroundColor = s2.BackgroundColor,
            RotationDeg = s2.RotationDeg,
            Opacity = s2.Opacity,
        };

        CollageSlot swapped2 = s2 with
        {
            AssignedAssetId = s1.AssignedAssetId,
            OriginalAssetId = s1.OriginalAssetId,
            Crop = s1.Crop,
            QuarterTurns = s1.QuarterTurns,
            FlipHorizontal = s1.FlipHorizontal,
            FlipVertical = s1.FlipVertical,
            Filters = s1.Filters,
            FitMode = s1.FitMode,
            BackgroundColor = s1.BackgroundColor,
            RotationDeg = s1.RotationDeg,
            Opacity = s1.Opacity,
        };

        ImmutableArray<CollageSlot> nextSlots = layout.Slots.SetItem(i1, swapped1).SetItem(i2, swapped2);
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
            s.Id == slotId
                ? s with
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
                }
                : s).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument ClearAllSlots(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s => s with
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
        }).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument ApplyFiltersToSlot(ZiwaDocument doc, SlotId slotId, ImageFilterSpec filters)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots
            .Select(s => s.Id == slotId ? s with { Filters = filters } : s)
            .ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument ApplyFiltersToAllSlots(ZiwaDocument doc, ImageFilterSpec filters)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots
            .Select(s => s with { Filters = filters })
            .ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument ResetSlotFilters(ZiwaDocument doc, SlotId slotId) =>
        ApplyFiltersToSlot(doc, slotId, ImageFilterSpec.None);

    public static ZiwaDocument SetSlotMask(
        ZiwaDocument doc,
        SlotId slotId,
        MaskShapeKind mask,
        double? cornerRadiusMm = null,
        bool applyToAllSlots = false)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || !Enum.IsDefined(mask))
        {
            return doc;
        }

        double? sanitizedRadius = cornerRadiusMm is { } radius && double.IsFinite(radius)
            ? DomainMath.Clamp(radius, 0.0, 50.0)
            : null;

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
            applyToAllSlots || s.Id == slotId
                ? s with
                {
                    Mask = mask,
                    CornerRadiusMm = sanitizedRadius ?? s.CornerRadiusMm,
                }
                : s).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument SetSlotBorder(
        ZiwaDocument doc,
        SlotId slotId,
        StrokeSpec? border,
        bool applyToAllSlots = false)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        StrokeSpec? normalized = border is { } b && double.IsFinite(b.WidthMm) && b.WidthMm > 0.0
            ? new StrokeSpec(b.Color, DomainMath.Clamp(b.WidthMm, 0.1, 10.0))
            : null;

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
            applyToAllSlots || s.Id == slotId
                ? s with { Border = normalized }
                : s).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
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

    public static ZiwaDocument SetSlotStyle(
        ZiwaDocument doc,
        SlotId slotId,
        MaskShapeKind? mask = null,
        double? cornerRadiusMm = null,
        StrokeSpec? border = null,
        bool updateBorder = false,
        ColorRgba? backgroundColor = null,
        bool updateBackground = false,
        ShadowSpec? shadow = null,
        bool updateShadow = false,
        CollageFitMode? fitMode = null,
        bool applyToAllSlots = false)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        if (mask is { } m && !Enum.IsDefined(m))
        {
            return doc;
        }

        if (fitMode is { } fm && !Enum.IsDefined(fm))
        {
            return doc;
        }

        double? sanitizedRadius = cornerRadiusMm is { } radius && double.IsFinite(radius)
            ? DomainMath.Clamp(radius, 0.0, 50.0)
            : null;

        StrokeSpec? normalizedBorder = border is { } b && double.IsFinite(b.WidthMm) && b.WidthMm > 0.0
            ? new StrokeSpec(b.Color, DomainMath.Clamp(b.WidthMm, 0.1, 10.0))
            : null;

        ColorRgba? normalizedBg = backgroundColor is { A: > 0 } bg ? bg : null;

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
            applyToAllSlots || s.Id == slotId
                ? s with
                {
                    Mask = mask ?? s.Mask,
                    CornerRadiusMm = sanitizedRadius ?? s.CornerRadiusMm,
                    Border = updateBorder ? normalizedBorder : s.Border,
                    BackgroundColor = updateBackground ? normalizedBg : s.BackgroundColor,
                    Shadow = updateShadow ? shadow : s.Shadow,
                    FitMode = fitMode ?? s.FitMode,
                }
                : s).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument SyncSlotSettingsToAll(ZiwaDocument doc, SlotId sourceSlotId)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageSlot? source = layout.Slots.FirstOrDefault(s => s.Id == sourceSlotId);
        if (source is null)
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
            s.Id == sourceSlotId
                ? s
                : s with
                {
                    Crop = source.Crop,
                    QuarterTurns = source.QuarterTurns,
                    FlipHorizontal = source.FlipHorizontal,
                    FlipVertical = source.FlipVertical,
                    RotationDeg = source.RotationDeg,
                    Opacity = source.Opacity,
                    Mask = source.Mask,
                    CornerRadiusMm = source.CornerRadiusMm,
                    Filters = source.Filters,
                    Border = source.Border,
                    FitMode = source.FitMode,
                    BackgroundColor = source.BackgroundColor,
                    Shadow = source.Shadow,
                }).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument CopySlotToSlot(ZiwaDocument doc, CollageSlot sourceSnapshot, SlotId targetSlotId)
    {
        ArgumentNullException.ThrowIfNull(sourceSnapshot);
        if (doc.ActivePage.CollageLayout is not { } layout || sourceSnapshot.AssignedAssetId is not { IsEmpty: false } srcAsset)
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
            s.Id == targetSlotId
                ? s with
                {
                    AssignedAssetId = srcAsset,
                    OriginalAssetId = sourceSnapshot.OriginalAssetId ?? srcAsset,
                    Crop = sourceSnapshot.Crop ?? CropSpec.Identity,
                    QuarterTurns = ((sourceSnapshot.QuarterTurns % 4) + 4) % 4,
                    FlipHorizontal = sourceSnapshot.FlipHorizontal,
                    FlipVertical = sourceSnapshot.FlipVertical,
                    RotationDeg = sourceSnapshot.RotationDeg,
                    Opacity = sourceSnapshot.Opacity,
                    Filters = sourceSnapshot.Filters,
                    FitMode = sourceSnapshot.FitMode,
                    BackgroundColor = sourceSnapshot.BackgroundColor,
                }
                : s).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument AutoPackMaxCellsOnSheet(ZiwaDocument doc, bool allowCellTranspose = true)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageGridSpec packedSpec = PhysicalGridBuilder.ComputeMaxFittingSpec(
            doc.ActivePage.WidthMm,
            doc.ActivePage.HeightMm,
            layout.Spec,
            allowCellTranspose);

        ZiwaDocument updated = EnableOrUpdateCollageSpec(doc, packedSpec);
        return AutoDistributePendingToSlots(updated);
    }

    public static ZiwaDocument TransposeGrid(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageGridSpec s = layout.Spec;
        ImmutableArray<MixedRowBandSpec> transposedBands = default;
        if (!s.MixedBands.IsDefaultOrEmpty)
        {
            var bands = ImmutableArray.CreateBuilder<MixedRowBandSpec>(s.MixedBands.Length);
            foreach (MixedRowBandSpec band in s.MixedBands)
            {
                bands.Add(new MixedRowBandSpec(
                    Columns: band.Rows,
                    CellWidthMm: band.CellHeightMm,
                    CellHeightMm: band.CellWidthMm,
                    Rows: band.Columns));
            }

            transposedBands = bands.ToImmutable();
        }

        ImmutableArray<NormalizedCellSpec> transposedCustom = !s.CustomCells.IsDefaultOrEmpty
            ? CollageCellLayoutEngine.TransposeCells(s.CustomCells)
            : default;

        CollageGridSpec transposed = s with
        {
            PresetId = "custom",
            Rows = s.Columns,
            Columns = s.Rows,
            CellWidthMm = s.CellHeightMm,
            CellHeightMm = s.CellWidthMm,
            GapXMm = s.GapYMm,
            GapYMm = s.GapXMm,
            MixedBands = transposedBands,
            MixedOrientation = s.MixedOrientation == MixedBandsOrientation.VerticalColumns
                ? MixedBandsOrientation.HorizontalRows
                : MixedBandsOrientation.VerticalColumns,
            CustomCells = transposedCustom,
        };

        return EnableOrUpdateCollageSpec(doc, transposed);
    }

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
            Shadow: source.Shadow);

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

    public static ZiwaDocument UpdateCollageLayoutStyle(
        ZiwaDocument doc,
        double? gapXMm = null,
        double? gapYMm = null,
        double? marginMm = null,
        GridAlignment9? alignment = null,
        CollageSizingMode? sizingMode = null,
        double? cellWidthMm = null,
        double? cellHeightMm = null,
        bool? showPrintCutGuides = null)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageGridSpec s = layout.Spec;
        CollageGridSpec nextSpec = s with
        {
            GapXMm = gapXMm is { } gx && double.IsFinite(gx) ? DomainMath.Clamp(gx, 0.0, 25.0) : s.GapXMm,
            GapYMm = gapYMm is { } gy && double.IsFinite(gy) ? DomainMath.Clamp(gy, 0.0, 25.0) : s.GapYMm,
            MarginMm = marginMm is { } m && double.IsFinite(m) ? DomainMath.Clamp(m, 0.0, 30.0) : s.MarginMm,
            Alignment = alignment is { } al && Enum.IsDefined(al) ? al : s.Alignment,
            SizingMode = sizingMode is { } sm && Enum.IsDefined(sm) ? sm : s.SizingMode,
            CellWidthMm = cellWidthMm is { } cw && double.IsFinite(cw) ? DomainMath.Clamp(cw, 10.0, 250.0) : s.CellWidthMm,
            CellHeightMm = cellHeightMm is { } ch && double.IsFinite(ch) ? DomainMath.Clamp(ch, 10.0, 250.0) : s.CellHeightMm,
            ShowPrintCutGuides = showPrintCutGuides ?? s.ShowPrintCutGuides,
        };

        if (Equals(nextSpec, s))
        {
            return doc;
        }

        return EnableOrUpdateCollageSpec(doc, nextSpec);
    }

    public static ZiwaDocument EqualizeCollageCells(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || layout.Slots.Length < 2)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        ImmutableArray<NormalizedCellSpec> equalized = CollageCellLayoutEngine.EqualizeCells(materialized.CustomCells);
        return ApplyCustomCellsPreservingSlots(doc, layout, materialized with { PresetId = "custom", CustomCells = equalized });
    }

    public static ZiwaDocument MirrorCollageLayout(ZiwaDocument doc, bool horizontal)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || layout.Slots.Length < 2)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        ImmutableArray<NormalizedCellSpec> mirrored = horizontal
            ? CollageCellLayoutEngine.MirrorHorizontal(materialized.CustomCells)
            : CollageCellLayoutEngine.MirrorVertical(materialized.CustomCells);

        return ApplyCustomCellsPreservingSlots(doc, layout, materialized with { PresetId = "custom", CustomCells = mirrored });
    }

    public static ZiwaDocument CompactFilledSlots(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || layout.Slots.Length < 2)
        {
            return doc;
        }

        List<CollageSlot> filled = layout.Slots.Where(s => s.AssignedAssetId is { IsEmpty: false }).ToList();
        if (filled.Count == 0 || filled.Count == layout.Slots.Length)
        {
            return doc;
        }

        bool alreadyCompact = true;
        for (int i = 0; i < filled.Count; i++)
        {
            if (layout.Slots[i].AssignedAssetId is null)
            {
                alreadyCompact = false;
                break;
            }
        }

        if (alreadyCompact)
        {
            return doc;
        }

        var nextSlots = ImmutableArray.CreateBuilder<CollageSlot>(layout.Slots.Length);
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            CollageSlot frame = layout.Slots[i];
            if (i < filled.Count)
            {
                CollageSlot src = filled[i];
                nextSlots.Add(frame with
                {
                    AssignedAssetId = src.AssignedAssetId,
                    OriginalAssetId = src.OriginalAssetId,
                    Crop = src.Crop,
                    QuarterTurns = src.QuarterTurns,
                    FlipHorizontal = src.FlipHorizontal,
                    FlipVertical = src.FlipVertical,
                    RotationDeg = src.RotationDeg,
                    Opacity = src.Opacity,
                    Filters = src.Filters,
                    FitMode = src.FitMode,
                    BackgroundColor = src.BackgroundColor,
                });
            }
            else
            {
                nextSlots.Add(frame with
                {
                    AssignedAssetId = null,
                    OriginalAssetId = null,
                    Crop = CropSpec.Identity,
                    QuarterTurns = 0,
                    FlipHorizontal = false,
                    FlipVertical = false,
                    RotationDeg = 0.0,
                    Opacity = null,
                    Filters = null,
                    FitMode = CollageFitMode.Cover,
                });
            }
        }

        return ReplaceCollageLayout(doc, layout with { Slots = nextSlots.ToImmutable() });
    }

    public static ZiwaDocument ShiftFilledSlots(ZiwaDocument doc, int step)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || step == 0)
        {
            return doc;
        }

        List<int> filledIndices = [];
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            if (layout.Slots[i].AssignedAssetId is { IsEmpty: false })
            {
                filledIndices.Add(i);
            }
        }

        if (filledIndices.Count < 2)
        {
            return doc;
        }

        int n = filledIndices.Count;
        int normalizedStep = ((step % n) + n) % n;
        if (normalizedStep == 0)
        {
            return doc;
        }

        ImmutableArray<CollageSlot>.Builder nextSlots = layout.Slots.ToBuilder();
        for (int k = 0; k < n; k++)
        {
            int dstSlotIdx = filledIndices[(k + normalizedStep) % n];
            CollageSlot dstFrame = layout.Slots[dstSlotIdx];
            CollageSlot srcContent = layout.Slots[filledIndices[k]];
            nextSlots[dstSlotIdx] = dstFrame with
            {
                AssignedAssetId = srcContent.AssignedAssetId,
                OriginalAssetId = srcContent.OriginalAssetId,
                Crop = srcContent.Crop,
                QuarterTurns = srcContent.QuarterTurns,
                FlipHorizontal = srcContent.FlipHorizontal,
                FlipVertical = srcContent.FlipVertical,
                RotationDeg = srcContent.RotationDeg,
                Opacity = srcContent.Opacity,
                Filters = srcContent.Filters,
                FitMode = srcContent.FitMode,
                BackgroundColor = srcContent.BackgroundColor,
            };
        }

        return ReplaceCollageLayout(doc, layout with { Slots = nextSlots.ToImmutable() });
    }

    public static ZiwaDocument SmartFitLayoutForPhotoCount(ZiwaDocument doc)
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

        ZiwaDocument compacted = CompactFilledSlots(doc);
        CollageGridSpec smartSpec = CollageCellLayoutEngine.BuildSmartSpecForPhotoCount(
            totalPhotos,
            doc.ActivePage.WidthMm,
            doc.ActivePage.HeightMm,
            layout.Spec);

        ZiwaDocument updated = EnableOrUpdateCollageSpec(compacted, smartSpec);
        return AutoDistributePendingToSlots(updated);
    }

    private static ZiwaDocument ApplyCustomCellsPreservingSlots(
        ZiwaDocument doc,
        CollageLayoutModel layout,
        CollageGridSpec nextSpec)
    {
        PageModel page = doc.ActivePage;
        ImmutableArray<RectMm> nextRects = PhysicalGridBuilder.BuildSlotRects(page.WidthMm, page.HeightMm, nextSpec);
        if (nextRects.Length != layout.Slots.Length)
        {
            return EnableOrUpdateCollageSpec(doc, nextSpec);
        }

        var nextSlots = ImmutableArray.CreateBuilder<CollageSlot>(layout.Slots.Length);
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            nextSlots.Add(layout.Slots[i] with { Index = i, BoundsMm = nextRects[i] });
        }

        return ReplaceCollageLayout(doc, layout with { Spec = nextSpec, Slots = nextSlots.ToImmutable() });
    }

    private static int FindSlotIndex(ImmutableArray<CollageSlot> slots, SlotId slotId)
    {
        if (slots.IsDefaultOrEmpty)
        {
            return -1;
        }

        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].Id == slotId)
            {
                return i;
            }
        }

        return -1;
    }

    public static ZiwaDocument SetPrintCutGuides(ZiwaDocument doc, bool enabled)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || layout.Spec.ShowPrintCutGuides == enabled)
        {
            return doc;
        }

        return ReplaceCollageLayout(doc, layout with { Spec = layout.Spec with { ShowPrintCutGuides = enabled } });
    }

    public static ZiwaDocument ShuffleFilledSlots(ZiwaDocument doc, int seed)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        List<int> filledIndices = [];
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            if (layout.Slots[i].AssignedAssetId is { IsEmpty: false })
            {
                filledIndices.Add(i);
            }
        }

        if (filledIndices.Count < 2)
        {
            return doc;
        }

        List<CollageSlot> originalFilled = filledIndices.Select(idx => layout.Slots[idx]).ToList();
        var shuffled = new List<CollageSlot>(originalFilled);
        var rng = new Random(seed);
        for (int i = shuffled.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
        }

        // Ensure visible permutation even if RNG hits the identity order on small slot counts.
        bool identical = true;
        for (int i = 0; i < shuffled.Count; i++)
        {
            if (shuffled[i].Id != originalFilled[i].Id)
            {
                identical = false;
                break;
            }
        }

        if (identical)
        {
            CollageSlot first = shuffled[0];
            shuffled.RemoveAt(0);
            shuffled.Add(first);
        }

        ImmutableArray<CollageSlot>.Builder nextSlots = layout.Slots.ToBuilder();
        for (int k = 0; k < filledIndices.Count; k++)
        {
            int slotIdx = filledIndices[k];
            CollageSlot targetFrame = nextSlots[slotIdx];
            CollageSlot sourceContent = shuffled[k];
            nextSlots[slotIdx] = targetFrame with
            {
                AssignedAssetId = sourceContent.AssignedAssetId,
                OriginalAssetId = sourceContent.OriginalAssetId,
                Crop = sourceContent.Crop,
                QuarterTurns = sourceContent.QuarterTurns,
                FlipHorizontal = sourceContent.FlipHorizontal,
                FlipVertical = sourceContent.FlipVertical,
                RotationDeg = sourceContent.RotationDeg,
                Opacity = sourceContent.Opacity,
                Filters = sourceContent.Filters,
                FitMode = sourceContent.FitMode,
                BackgroundColor = sourceContent.BackgroundColor,
            };
        }

        return ReplaceCollageLayout(doc, layout with { Slots = nextSlots.ToImmutable() });
    }

    public static ZiwaDocument ClearPendingAssets(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || layout.PendingAssets.IsDefaultOrEmpty)
        {
            return doc;
        }

        return ReplaceCollageLayout(doc, layout with { PendingAssets = [] });
    }

    public static ZiwaDocument DistributePendingAcrossPages(ZiwaDocument doc)
    {
        ZiwaDocument current = AutoDistributePendingToSlots(doc);
        PageModel activePage = current.ActivePage;
        if (activePage.CollageLayout is not { PendingAssets.IsDefaultOrEmpty: false } currentLayout)
        {
            return current;
        }

        CollageSlot? templateSlot = currentLayout.Slots.IsDefaultOrEmpty ? null : currentLayout.Slots[0];
        Queue<AssetId> queue = new(currentLayout.PendingAssets.Where(a => !a.IsEmpty));
        if (queue.Count == 0)
        {
            return ReplaceCollageLayout(current, currentLayout with { PendingAssets = [] });
        }

        current = ReplaceCollageLayout(current, currentLayout with { PendingAssets = [] });
        string baseTitle = activePage.Name;

        // Fill empty slots on existing collage pages before creating new pages:
        // active page first (already handled above), then the rest in document order.
        var existingPagesBuilder = current.Pages.ToBuilder();
        for (int pageIdx = 0; pageIdx < current.Pages.Length && queue.Count > 0; pageIdx++)
        {
            if (pageIdx == current.ActivePageIndex)
            {
                continue;
            }

            PageModel existingPage = existingPagesBuilder[pageIdx];
            if (existingPage.CollageLayout is not { } existingLayout ||
                existingLayout.AutoRepeatMode ||
                existingLayout.Slots.IsDefaultOrEmpty)
            {
                continue;
            }

            var filledExisting = ImmutableArray.CreateBuilder<CollageSlot>(existingLayout.Slots.Length);
            bool changedExisting = false;
            foreach (CollageSlot existingSlot in existingLayout.Slots)
            {
                if (existingSlot.AssignedAssetId is null && queue.Count > 0)
                {
                    AssetId nextAsset = queue.Dequeue();
                    filledExisting.Add(existingSlot with
                    {
                        AssignedAssetId = nextAsset,
                        OriginalAssetId = nextAsset,
                        Crop = CropSpec.Identity,
                    });
                    changedExisting = true;
                }
                else
                {
                    filledExisting.Add(existingSlot);
                }
            }

            if (changedExisting)
            {
                existingPagesBuilder[pageIdx] = existingPage with
                {
                    CollageLayout = existingLayout with { Slots = filledExisting.ToImmutable() },
                };
            }
        }

        current = current with { Pages = existingPagesBuilder.ToImmutable(), UpdatedAtUtc = DateTimeOffset.UtcNow };
        if (queue.Count == 0)
        {
            return current;
        }

        var extraPages = new List<PageModel>();

        while (queue.Count > 0 && (current.Pages.Length + extraPages.Count) < Ziwa.Domain.Validation.SchemaValidator.MaxPages)
        {
            CollageLayoutModel blankLayout = PhysicalGridBuilder.BuildOrReflowLayout(
                activePage.WidthMm,
                activePage.HeightMm,
                currentLayout.Spec);

            var filledSlots = ImmutableArray.CreateBuilder<CollageSlot>(blankLayout.Slots.Length);
            foreach (CollageSlot slot in blankLayout.Slots)
            {
                if (queue.Count > 0)
                {
                    AssetId nextAsset = queue.Dequeue();
                    filledSlots.Add(slot with
                    {
                        AssignedAssetId = nextAsset,
                        OriginalAssetId = nextAsset,
                        Crop = CropSpec.Identity,
                        Mask = templateSlot?.Mask ?? slot.Mask,
                        CornerRadiusMm = templateSlot?.CornerRadiusMm ?? slot.CornerRadiusMm,
                        Border = templateSlot?.Border ?? slot.Border,
                        FitMode = templateSlot?.FitMode ?? slot.FitMode,
                        BackgroundColor = templateSlot?.BackgroundColor ?? slot.BackgroundColor,
                        Shadow = templateSlot?.Shadow ?? slot.Shadow,
                    });
                }
                else
                {
                    filledSlots.Add(slot with
                    {
                        Mask = templateSlot?.Mask ?? slot.Mask,
                        CornerRadiusMm = templateSlot?.CornerRadiusMm ?? slot.CornerRadiusMm,
                        Border = templateSlot?.Border ?? slot.Border,
                        FitMode = templateSlot?.FitMode ?? slot.FitMode,
                        BackgroundColor = templateSlot?.BackgroundColor ?? slot.BackgroundColor,
                        Shadow = templateSlot?.Shadow ?? slot.Shadow,
                    });
                }
            }

            CollageLayoutModel pageLayout = blankLayout with
            {
                Slots = filledSlots.ToImmutable(),
                PendingAssets = (current.Pages.Length + extraPages.Count + 1) >= Ziwa.Domain.Validation.SchemaValidator.MaxPages && queue.Count > 0
                    ? [.. queue]
                    : [],
                AutoRepeatMode = false,
            };

            int pageNumber = current.Pages.Length + extraPages.Count + 1;
            extraPages.Add(new PageModel(
                Id: PageId.New(),
                Name: $"{baseTitle} ({pageNumber})",
                WidthMm: activePage.WidthMm,
                HeightMm: activePage.HeightMm,
                BleedMm: activePage.BleedMm,
                SafeMarginMm: activePage.SafeMarginMm,
                Background: activePage.Background,
                Nodes: [],
                CollageLayout: pageLayout));
        }

        if (extraPages.Count == 0)
        {
            return current;
        }

        int insertAt = current.ActivePageIndex + 1;
        ImmutableArray<PageModel>.Builder pagesBuilder = current.Pages.ToBuilder();
        for (int i = 0; i < extraPages.Count; i++)
        {
            pagesBuilder.Insert(insertAt + i, extraPages[i]);
        }

        return current with
        {
            Pages = pagesBuilder.ToImmutable(),
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    public static ZiwaDocument DisableCollageGrid(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is null)
        {
            return doc;
        }

        PageModel nextPage = doc.ActivePage with { CollageLayout = null };
        ImmutableArray<PageModel> nextPages = doc.Pages.SetItem(doc.ActivePageIndex, nextPage);
        EditorWorkflow nextMode = nextPages.Any(p => p.CollageLayout is not null)
            ? EditorWorkflow.Collage
            : EditorWorkflow.Freeform;

        return doc with
        {
            Mode = nextMode,
            Pages = nextPages,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    public static ZiwaDocument ConvertCollageToFreeformNodes(
        ZiwaDocument doc,
        out ImmutableArray<NodeId> createdNodeIds)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            createdNodeIds = [];
            return doc;
        }

        PageModel page = doc.ActivePage;
        var added = ImmutableArray.CreateBuilder<SceneNode>();
        var selectedIds = ImmutableArray.CreateBuilder<NodeId>();

        foreach (CollageSlot slot in layout.Slots)
        {
            if (slot.BoundsMm.Width <= 0.0 || slot.BoundsMm.Height <= 0.0)
            {
                continue;
            }

            if (slot.AssignedAssetId is not { IsEmpty: false } assetId)
            {
                if (HasVisibleSlotFrame(slot))
                {
                    added.Add(BuildSlotFrameShape(slot, includeStrokeAndShadow: true));
                }

                continue;
            }

            if (slot.BackgroundColor is { A: > 0 })
            {
                added.Add(BuildSlotFrameShape(slot, includeStrokeAndShadow: false));
            }

            bool swapsAxes = slot.QuarterTurns is 1 or 3;
            RectMm nodeBounds = swapsAxes
                ? new RectMm(
                    slot.BoundsMm.CenterX - (slot.BoundsMm.Height * 0.5),
                    slot.BoundsMm.CenterY - (slot.BoundsMm.Width * 0.5),
                    slot.BoundsMm.Height,
                    slot.BoundsMm.Width)
                : slot.BoundsMm;

            var imgNode = new ImageNode(
                Id: NodeId.New(),
                Name: $"صورة كولاج #{slot.Index + 1}",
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

            added.Add(imgNode);
            selectedIds.Add(imgNode.Id);
        }

        createdNodeIds = selectedIds.ToImmutable();
        ImmutableArray<SceneNode> mergedNodes = page.Nodes.IsDefault
            ? added.ToImmutable()
            : page.Nodes.AddRange(added);
        PageModel nextPage = page with { Nodes = mergedNodes, CollageLayout = null };
        ImmutableArray<PageModel> nextPages = doc.Pages.SetItem(doc.ActivePageIndex, nextPage);
        EditorWorkflow nextMode = nextPages.Any(p => p.CollageLayout is not null)
            ? EditorWorkflow.Collage
            : EditorWorkflow.Freeform;

        return doc with
        {
            Mode = nextMode,
            Pages = nextPages,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    private static bool HasVisibleSlotFrame(CollageSlot slot) =>
        slot.BackgroundColor is { A: > 0 } ||
        slot.Border is { WidthMm: > 0.0 } border && border.Color.A > 0 ||
        slot.Shadow is { Color.A: > 0 };

    private static ShapeNode BuildSlotFrameShape(CollageSlot slot, bool includeStrokeAndShadow)
    {
        (ShapeKind kind, int polygonSides, double innerRatio) = slot.Mask switch
        {
            MaskShapeKind.Circle => (ShapeKind.Ellipse, 6, 0.45),
            MaskShapeKind.Arch => (ShapeKind.Arch, 6, 0.45),
            MaskShapeKind.Hexagon => (ShapeKind.Polygon, 6, 0.45),
            MaskShapeKind.Diamond => (ShapeKind.Polygon, 4, 0.45),
            MaskShapeKind.Heart => (ShapeKind.Heart, 6, 0.45),
            MaskShapeKind.Star => (ShapeKind.Star, 5, 0.42),
            MaskShapeKind.Seal => (ShapeKind.Star, 24, 0.88),
            _ => (ShapeKind.Rectangle, 6, 0.45),
        };

        CornerRadiiMm radii = slot.Mask == MaskShapeKind.None
            ? new CornerRadiiMm(slot.CornerRadiusMm, slot.CornerRadiusMm, slot.CornerRadiusMm, slot.CornerRadiusMm)
            : CornerRadiiMm.None;

        return new ShapeNode(
            Id: NodeId.New(),
            Name: $"خلفية خانة #{slot.Index + 1}",
            BoundsMm: slot.BoundsMm,
            Kind: kind,
            Fill: slot.BackgroundColor is { A: > 0 } bg
                ? new SolidShapeFill(bg)
                : new SolidShapeFill(ColorRgba.Transparent),
            Radii: radii,
            Stroke: includeStrokeAndShadow ? slot.Border : null,
            Shadow: includeStrokeAndShadow ? slot.Shadow : null,
            PolygonSides: polygonSides,
            InnerRadiusRatio: innerRatio);
    }

    public static ZiwaDocument ApplyProcessedSlotAsset(
        ZiwaDocument doc,
        SlotId slotId,
        AssetId processedAssetId,
        bool syncAutoRepeat = true,
        PageId? targetPageId = null)
    {
        if (processedAssetId.IsEmpty)
        {
            return doc;
        }

        int pageIndex = ResolvePageIndex(doc, targetPageId);
        if (pageIndex < 0 || doc.Pages[pageIndex].CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageSlot? target = layout.Slots.FirstOrDefault(s => s.Id == slotId);
        if (target is null || target.AssignedAssetId is not { IsEmpty: false } currentAsset)
        {
            return doc;
        }

        AssetId sourceOriginal = target.OriginalAssetId ?? currentAsset;
        bool syncAll = syncAutoRepeat && layout.AutoRepeatMode;

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
        {
            if (s.Id == slotId)
            {
                return s with { AssignedAssetId = processedAssetId, OriginalAssetId = sourceOriginal };
            }

            if (syncAll && (s.OriginalAssetId ?? s.AssignedAssetId) == sourceOriginal && s.AssignedAssetId is { IsEmpty: false })
            {
                return s with { AssignedAssetId = processedAssetId, OriginalAssetId = sourceOriginal };
            }

            return s;
        }).ToImmutableArray();

        return ReplaceCollageLayoutOnPage(doc, pageIndex, layout with { Slots = next });
    }

    public static ZiwaDocument ApplyUpscaledSlotAsset(
        ZiwaDocument doc,
        SlotId slotId,
        AssetId upscaledAssetId,
        int sourceWidthPx,
        int sourceHeightPx,
        int outputWidthPx,
        int outputHeightPx,
        bool syncAutoRepeat = true,
        PageId? targetPageId = null)
    {
        if (upscaledAssetId.IsEmpty)
        {
            return doc;
        }

        int pageIndex = ResolvePageIndex(doc, targetPageId);
        if (pageIndex < 0 || doc.Pages[pageIndex].CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageSlot? target = layout.Slots.FirstOrDefault(s => s.Id == slotId);
        if (target is null || target.AssignedAssetId is not { IsEmpty: false } currentAsset)
        {
            return doc;
        }

        AssetId sourceOriginal = target.OriginalAssetId ?? currentAsset;
        bool syncAll = syncAutoRepeat && layout.AutoRepeatMode;

        static CropSpec RecalibrateSlotCrop(CollageSlot slot, int srcW, int srcH, int outW, int outH)
        {
            bool swapsAxes = slot.QuarterTurns is 1 or 3;
            double logicalW = swapsAxes ? slot.BoundsMm.Height : slot.BoundsMm.Width;
            double logicalH = swapsAxes ? slot.BoundsMm.Width : slot.BoundsMm.Height;
            return CropCalibrationMath.RecalibrateForResizedAsset(
                slot.EffectiveCrop,
                srcW,
                srcH,
                outW,
                outH,
                logicalW,
                logicalH);
        }

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
        {
            if (s.Id == slotId)
            {
                CropSpec nextCrop = RecalibrateSlotCrop(s, sourceWidthPx, sourceHeightPx, outputWidthPx, outputHeightPx);
                return s with
                {
                    AssignedAssetId = upscaledAssetId,
                    OriginalAssetId = sourceOriginal,
                    Crop = nextCrop,
                };
            }

            if (syncAll && (s.OriginalAssetId ?? s.AssignedAssetId) == sourceOriginal && s.AssignedAssetId is { IsEmpty: false })
            {
                CropSpec siblingCrop = RecalibrateSlotCrop(s, sourceWidthPx, sourceHeightPx, outputWidthPx, outputHeightPx);
                return s with
                {
                    AssignedAssetId = upscaledAssetId,
                    OriginalAssetId = sourceOriginal,
                    Crop = siblingCrop,
                };
            }

            return s;
        }).ToImmutableArray();

        return ReplaceCollageLayoutOnPage(doc, pageIndex, layout with { Slots = next });
    }

    public static ZiwaDocument ApplyFaceCropToSlot(
        ZiwaDocument doc,
        SlotId slotId,
        CropSpec framingCrop,
        bool syncAutoRepeat = true,
        PageId? targetPageId = null)
    {
        int pageIndex = ResolvePageIndex(doc, targetPageId);
        if (pageIndex < 0 || doc.Pages[pageIndex].CollageLayout is not { } layout)
        {
            return doc;
        }

        CollageSlot? target = layout.Slots.FirstOrDefault(s => s.Id == slotId);
        if (target is null || target.AssignedAssetId is not { IsEmpty: false })
        {
            return doc;
        }

        var clamped = new CropSpec(
            DomainMath.Clamp(framingCrop.Zoom, 1.0, 20.0),
            DomainMath.Clamp(framingCrop.PanX, -1.0, 1.0),
            DomainMath.Clamp(framingCrop.PanY, -1.0, 1.0));

        AssetId sourceOriginal = target.OriginalAssetId ?? target.AssignedAssetId.Value;
        double targetAspect = target.BoundsMm.Width / target.BoundsMm.Height;
        bool syncAll = syncAutoRepeat && layout.AutoRepeatMode;

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
        {
            if (s.Id == slotId)
            {
                return s with { Crop = clamped };
            }

            if (syncAll &&
                s.AssignedAssetId is { IsEmpty: false } &&
                (s.OriginalAssetId ?? s.AssignedAssetId) == sourceOriginal &&
                s.QuarterTurns == target.QuarterTurns &&
                s.FlipHorizontal == target.FlipHorizontal &&
                s.FlipVertical == target.FlipVertical &&
                Math.Abs((s.BoundsMm.Width / s.BoundsMm.Height) - targetAspect) <= 0.02)
            {
                return s with { Crop = clamped };
            }

            return s;
        }).ToImmutableArray();

        return ReplaceCollageLayoutOnPage(doc, pageIndex, layout with { Slots = next });
    }

    public static ZiwaDocument RestoreOriginalSlotImage(ZiwaDocument doc, SlotId slotId)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
        {
            if (s.Id != slotId || s.AssignedAssetId is null)
            {
                return s;
            }

            AssetId restored = s.OriginalAssetId ?? s.AssignedAssetId.Value;
            return s with
            {
                AssignedAssetId = restored,
                OriginalAssetId = restored,
                Crop = CropSpec.Identity,
                Mask = MaskShapeKind.None,
            };
        }).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    private static int ResolvePageIndex(ZiwaDocument doc, PageId? targetPageId)
    {
        if (targetPageId is not { IsEmpty: false } pid)
        {
            return doc.ActivePageIndex;
        }

        for (int i = 0; i < doc.Pages.Length; i++)
        {
            if (doc.Pages[i].Id == pid)
            {
                return i;
            }
        }

        return -1;
    }

    private static ZiwaDocument ReplaceCollageLayoutOnPage(ZiwaDocument doc, int pageIndex, CollageLayoutModel nextLayout)
    {
        PageModel nextPage = doc.Pages[pageIndex] with { CollageLayout = nextLayout };
        ImmutableArray<PageModel> nextPages = doc.Pages.SetItem(pageIndex, nextPage);
        return doc with { Pages = nextPages, UpdatedAtUtc = DateTimeOffset.UtcNow };
    }

    private static ZiwaDocument ReplaceCollageLayout(ZiwaDocument doc, CollageLayoutModel nextLayout)
    {
        PageModel nextPage = doc.ActivePage with { CollageLayout = nextLayout };
        return UpdateActivePage(doc, nextPage);
    }

    private static ZiwaDocument UpdateActivePage(ZiwaDocument doc, PageModel nextPage)
    {
        ImmutableArray<PageModel> nextPages = doc.Pages.SetItem(doc.ActivePageIndex, nextPage);
        return doc with { Pages = nextPages, UpdatedAtUtc = DateTimeOffset.UtcNow };
    }
}
