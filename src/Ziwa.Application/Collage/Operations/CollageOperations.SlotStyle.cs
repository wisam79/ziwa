using System.Collections.Immutable;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Collage;

public static partial class CollageOperations
{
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
}
