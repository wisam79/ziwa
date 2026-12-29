using System.Collections.Immutable;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Collage;

public static partial class CollageOperations
{
    public static ZiwaDocument SetSlotShape(
        ZiwaDocument doc,
        SlotId slotId,
        CollageSlotShapeKind shape,
        MaskShapeKind? fallbackMask = null,
        bool applyToAllSlots = false)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || !Enum.IsDefined(shape))
        {
            return doc;
        }

        if (fallbackMask is { } fm && !Enum.IsDefined(fm))
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
        {
            bool target = applyToAllSlots ? !s.IsLocked : (s.Id == slotId && !s.IsLocked);
            if (!target)
            {
                return s;
            }

            return s with
            {
                Shape = shape,
                Mask = fallbackMask ?? s.Mask,
                CustomCornerRadii = shape == CollageSlotShapeKind.InheritMask ? s.CustomCornerRadii : null,
            };
        }).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument SetSlotCustomCornerRadii(
        ZiwaDocument doc,
        SlotId slotId,
        CornerRadiiMm? radii,
        bool applyToAllSlots = false)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        CornerRadiiMm? clamped = radii is { } r
            ? new CornerRadiiMm(
                DomainMath.Clamp(double.IsFinite(r.TopLeft) ? r.TopLeft : 0.0, 0.0, 40.0),
                DomainMath.Clamp(double.IsFinite(r.TopRight) ? r.TopRight : 0.0, 0.0, 40.0),
                DomainMath.Clamp(double.IsFinite(r.BottomRight) ? r.BottomRight : 0.0, 0.0, 40.0),
                DomainMath.Clamp(double.IsFinite(r.BottomLeft) ? r.BottomLeft : 0.0, 0.0, 40.0))
            : null;
        if (clamped is { IsZero: true })
        {
            clamped = null;
        }

        ImmutableArray<CollageSlot> next = layout.Slots.Select(s =>
        {
            bool target = applyToAllSlots ? !s.IsLocked : (s.Id == slotId && !s.IsLocked);
            if (!target)
            {
                return s;
            }

            return s with
            {
                Shape = clamped is not null ? CollageSlotShapeKind.InheritMask : s.Shape,
                Mask = clamped is not null ? MaskShapeKind.None : s.Mask,
                CustomCornerRadii = clamped,
            };
        }).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument SetSlotFrameGeometry(
        ZiwaDocument doc,
        SlotId slotId,
        double? offsetXMm = null,
        double? offsetYMm = null,
        double? frameScale = null,
        double? frameRotationDeg = null)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int idx = FindSlotIndex(layout.Slots, slotId);
        if (idx < 0 || layout.Slots[idx].IsLocked)
        {
            return doc;
        }

        CollageSlot s = layout.Slots[idx];
        double nextDx = offsetXMm is { } dx && double.IsFinite(dx) ? DomainMath.Clamp(dx, -200.0, 200.0) : s.OffsetXMm;
        double nextDy = offsetYMm is { } dy && double.IsFinite(dy) ? DomainMath.Clamp(dy, -200.0, 200.0) : s.OffsetYMm;
        double nextScale = s.FrameScale;
        if (frameScale is { } sc && double.IsFinite(sc))
        {
            double clamped = DomainMath.Clamp(sc, 0.35, 1.8);
            nextScale = Math.Abs(clamped - 1.0) <= 0.005 ? 0.0 : clamped;
        }

        double nextRot = frameRotationDeg is { } fr && double.IsFinite(fr)
            ? DomainMath.Clamp(fr, -180.0, 180.0)
            : s.FrameRotationDeg;

        CollageSlot updated = s with
        {
            OffsetXMm = nextDx,
            OffsetYMm = nextDy,
            FrameScale = nextScale,
            FrameRotationDeg = nextRot,
        };

        return Equals(updated, s)
            ? doc
            : ReplaceCollageLayout(doc, layout with { Slots = layout.Slots.SetItem(idx, updated) });
    }

    public static ZiwaDocument NudgeSlotOffset(ZiwaDocument doc, SlotId slotId, double dxMm, double dyMm)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int idx = FindSlotIndex(layout.Slots, slotId);
        if (idx < 0 || layout.Slots[idx].IsLocked)
        {
            return doc;
        }

        CollageSlot s = layout.Slots[idx];
        return SetSlotFrameGeometry(doc, slotId, offsetXMm: s.OffsetXMm + dxMm, offsetYMm: s.OffsetYMm + dyMm);
    }

    public static ZiwaDocument ResetSlotFrameGeometry(ZiwaDocument doc, SlotId slotId)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        int idx = FindSlotIndex(layout.Slots, slotId);
        if (idx < 0 || layout.Slots[idx].IsLocked)
        {
            return doc;
        }

        CollageSlot s = layout.Slots[idx];
        if (!s.HasCustomFramePlacement)
        {
            return doc;
        }

        CollageSlot reset = s with
        {
            OffsetXMm = 0.0,
            OffsetYMm = 0.0,
            FrameScale = 0.0,
            FrameRotationDeg = 0.0,
            ZOrder = 0,
        };
        return ReplaceCollageLayout(doc, layout with { Slots = layout.Slots.SetItem(idx, reset) });
    }

    public static ZiwaDocument ResetAllSlotFrameGeometries(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { } layout)
        {
            return doc;
        }

        ImmutableArray<CollageSlot> next = layout.Slots
            .Select(s => s.IsLocked ? s : s with
            {
                OffsetXMm = 0.0,
                OffsetYMm = 0.0,
                FrameScale = 0.0,
                FrameRotationDeg = 0.0,
                ZOrder = 0,
            })
            .ToImmutableArray();
        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }

    public static ZiwaDocument SetSlotZOrder(ZiwaDocument doc, SlotId slotId, bool toFront)
    {
        if (doc.ActivePage.CollageLayout is not { Slots.Length: >= 2 } layout)
        {
            return doc;
        }

        int idx = FindSlotIndex(layout.Slots, slotId);
        if (idx < 0)
        {
            return doc;
        }

        int extreme = toFront ? layout.Slots.Max(s => s.ZOrder) + 1 : layout.Slots.Min(s => s.ZOrder) - 1;
        return ReplaceCollageLayout(doc, layout with { Slots = layout.Slots.SetItem(idx, layout.Slots[idx] with { ZOrder = extreme }) });
    }

    public static ZiwaDocument StepSlotZOrder(ZiwaDocument doc, SlotId slotId, int delta)
    {
        if (doc.ActivePage.CollageLayout is not { } layout || delta == 0)
        {
            return doc;
        }

        int idx = FindSlotIndex(layout.Slots, slotId);
        if (idx < 0)
        {
            return doc;
        }

        int nextZ = Math.Clamp(layout.Slots[idx].ZOrder + delta, -500, 500);
        return ReplaceCollageLayout(doc, layout with { Slots = layout.Slots.SetItem(idx, layout.Slots[idx] with { ZOrder = nextZ }) });
    }

    public static ZiwaDocument AddFloatingSlot(
        ZiwaDocument doc,
        out SlotId? createdSlotId,
        CollageSlotShapeKind shape = CollageSlotShapeKind.InheritMask)
    {
        createdSlotId = null;
        if (doc.ActivePage.CollageLayout is not { } layout || layout.Slots.Length >= CollageCellLayoutEngine.MaxCustomCells)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        if (materialized.CustomCells.Length != layout.Slots.Length)
        {
            return doc;
        }

        var floatingCell = new NormalizedCellSpec(0.30, 0.30, 0.70, 0.70);
        ImmutableArray<NormalizedCellSpec> nextCells = materialized.CustomCells.Add(floatingCell);
        CollageGridSpec nextSpec = materialized with { PresetId = "custom", CustomCells = nextCells };
        ImmutableArray<RectMm> nextRects = PhysicalGridBuilder.BuildSlotRects(page.WidthMm, page.HeightMm, nextSpec);
        if (nextRects.Length != nextCells.Length)
        {
            return doc;
        }

        int nextZ = layout.Slots.IsDefaultOrEmpty ? 1 : layout.Slots.Max(s => s.ZOrder) + 1;
        SlotId newId = SlotId.New();
        var newSlot = new CollageSlot(
            Id: newId,
            Index: nextRects.Length - 1,
            BoundsMm: nextRects[^1],
            Shape: shape,
            Border: new StrokeSpec(ColorRgba.White, 1.0),
            Shadow: CollageSlotMath.ElevatedShadow,
            ZOrder: nextZ);

        var nextSlots = ImmutableArray.CreateBuilder<CollageSlot>(nextRects.Length);
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            nextSlots.Add(layout.Slots[i] with { Index = i, BoundsMm = nextRects[i] });
        }

        nextSlots.Add(newSlot);
        createdSlotId = newId;
        return ReplaceCollageLayout(doc, layout with { Spec = nextSpec, Slots = nextSlots.ToImmutable() });
    }

    public static ZiwaDocument DuplicateSlotAsFloating(
        ZiwaDocument doc,
        SlotId sourceSlotId,
        out SlotId? createdSlotId)
    {
        createdSlotId = null;
        if (doc.ActivePage.CollageLayout is not { } layout || layout.Slots.Length >= CollageCellLayoutEngine.MaxCustomCells)
        {
            return doc;
        }

        int srcIdx = FindSlotIndex(layout.Slots, sourceSlotId);
        if (srcIdx < 0)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, layout.Spec);
        if (materialized.CustomCells.Length != layout.Slots.Length)
        {
            return doc;
        }

        NormalizedCellSpec srcCell = materialized.CustomCells[srcIdx];
        CollageSlot source = layout.Slots[srcIdx];
        ImmutableArray<NormalizedCellSpec> nextCells = materialized.CustomCells.Add(srcCell);
        CollageGridSpec nextSpec = materialized with { PresetId = "custom", CustomCells = nextCells };
        ImmutableArray<RectMm> nextRects = PhysicalGridBuilder.BuildSlotRects(page.WidthMm, page.HeightMm, nextSpec);
        if (nextRects.Length != nextCells.Length)
        {
            return doc;
        }

        int nextZ = layout.Slots.Max(s => s.ZOrder) + 1;
        SlotId newId = SlotId.New();
        CollageSlot copy = source with
        {
            Id = newId,
            Index = nextRects.Length - 1,
            BoundsMm = nextRects[^1],
            IsLocked = false,
            OffsetXMm = DomainMath.Clamp(source.OffsetXMm + 5.0, -200.0, 200.0),
            OffsetYMm = DomainMath.Clamp(source.OffsetYMm + 5.0, -200.0, 200.0),
            Shadow = source.Shadow ?? CollageSlotMath.ElevatedShadow,
            ZOrder = nextZ,
        };

        var nextSlots = ImmutableArray.CreateBuilder<CollageSlot>(nextRects.Length);
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            nextSlots.Add(layout.Slots[i] with { Index = i, BoundsMm = nextRects[i] });
        }

        nextSlots.Add(copy);
        createdSlotId = newId;
        return ReplaceCollageLayout(doc, layout with { Spec = nextSpec, Slots = nextSlots.ToImmutable() });
    }

    public static ZiwaDocument ApplySpatialArrangement(ZiwaDocument doc, CollageSpatialArrangementKind kind)
    {
        if (doc.ActivePage.CollageLayout is not { Slots.IsDefaultOrEmpty: false } layout)
        {
            return doc;
        }

        if (kind == CollageSpatialArrangementKind.GridReset)
        {
            return ResetAllSlotFrameGeometries(doc);
        }

        PageModel page = doc.ActivePage;
        double cx = page.WidthMm * 0.5;
        double cy = page.HeightMm * 0.5;

        double[] scatterAngles = [-4.2, 3.1, -2.4, 4.5, -3.6, 2.2, -5.0, 3.8];
        int spotlightIdx = 0;
        double bestDist = double.PositiveInfinity;
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            RectMm b = layout.Slots[i].BoundsMm;
            double d = Math.Sqrt(Math.Pow(b.CenterX - cx, 2) + Math.Pow(b.CenterY - cy, 2));
            if (d < bestDist)
            {
                bestDist = d;
                spotlightIdx = i;
            }
        }

        var next = ImmutableArray.CreateBuilder<CollageSlot>(layout.Slots.Length);
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            CollageSlot s = layout.Slots[i];
            if (s.IsLocked)
            {
                next.Add(s);
                continue;
            }

            CollageSlot arranged = kind switch
            {
                CollageSpatialArrangementKind.ScatterPolaroid => s with
                {
                    FrameRotationDeg = scatterAngles[i % scatterAngles.Length],
                    FrameScale = 0.94,
                    OffsetXMm = ((i % 3) - 1) * 1.6,
                    OffsetYMm = ((i % 2 == 0) ? -1.4 : 1.4),
                    Shadow = s.Shadow ?? CollageSlotMath.SoftShadow,
                    ZOrder = i,
                },
                CollageSpatialArrangementKind.StaggeredCascade => s with
                {
                    FrameRotationDeg = 0.0,
                    FrameScale = 0.95,
                    OffsetXMm = 0.0,
                    OffsetYMm = (i % 2 == 0) ? -3.2 : 3.2,
                    ZOrder = i,
                },
                CollageSpatialArrangementKind.SpotlightCenter => i == spotlightIdx
                    ? s with
                    {
                        FrameScale = 1.18,
                        FrameRotationDeg = 0.0,
                        OffsetXMm = 0.0,
                        OffsetYMm = 0.0,
                        Shadow = CollageSlotMath.ElevatedShadow,
                        ZOrder = layout.Slots.Length + 5,
                    }
                    : s with
                    {
                        FrameScale = 0.92,
                        FrameRotationDeg = 0.0,
                        OffsetXMm = 0.0,
                        OffsetYMm = 0.0,
                        ZOrder = 0,
                    },
                _ => s,
            };
            next.Add(arranged);
        }

        return ReplaceCollageLayout(doc, layout with { Slots = next.ToImmutable() });
    }

    public static ZiwaDocument ApplyAlternatingShapes(ZiwaDocument doc)
    {
        if (doc.ActivePage.CollageLayout is not { Slots.IsDefaultOrEmpty: false } layout)
        {
            return doc;
        }

        CollageSlotShapeKind[] palette =
        [
            CollageSlotShapeKind.Squircle,
            CollageSlotShapeKind.InheritMask,
            CollageSlotShapeKind.Pill,
            CollageSlotShapeKind.Leaf,
            CollageSlotShapeKind.Octagon,
            CollageSlotShapeKind.Teardrop,
        ];

        ImmutableArray<CollageSlot> next = layout.Slots.Select((s, i) =>
        {
            if (s.IsLocked)
            {
                return s;
            }

            CollageSlotShapeKind pick = palette[i % palette.Length];
            return s with
            {
                Shape = pick,
                Mask = pick == CollageSlotShapeKind.InheritMask ? MaskShapeKind.Arch : MaskShapeKind.None,
                CustomCornerRadii = null,
            };
        }).ToImmutableArray();

        return ReplaceCollageLayout(doc, layout with { Slots = next });
    }
}
