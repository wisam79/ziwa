using System.Collections.Immutable;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Application.Collage;

public static partial class CollageOperations
{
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
                nextSlots.Add(ResetSlotContent(frame));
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
        while (queue.Count > 0 && (current.Pages.Length + extraPages.Count) < SchemaValidator.MaxPages)
        {
            CollageLayoutModel blankLayout = PhysicalGridBuilder.BuildOrReflowLayout(
                activePage.WidthMm,
                activePage.HeightMm,
                currentLayout.Spec);

            var filledSlots = ImmutableArray.CreateBuilder<CollageSlot>(blankLayout.Slots.Length);
            foreach (CollageSlot slot in blankLayout.Slots)
            {
                AssetId? nextAsset = queue.Count > 0 ? queue.Dequeue() : null;
                filledSlots.Add(slot with
                {
                    AssignedAssetId = nextAsset,
                    OriginalAssetId = nextAsset,
                    Crop = nextAsset is not null ? CropSpec.Identity : slot.Crop,
                    Mask = templateSlot?.Mask ?? slot.Mask,
                    CornerRadiusMm = templateSlot?.CornerRadiusMm ?? slot.CornerRadiusMm,
                    Border = templateSlot?.Border ?? slot.Border,
                    FitMode = templateSlot?.FitMode ?? slot.FitMode,
                    BackgroundColor = templateSlot?.BackgroundColor ?? slot.BackgroundColor,
                    Shadow = templateSlot?.Shadow ?? slot.Shadow,
                });
            }

            CollageLayoutModel pageLayout = blankLayout with
            {
                Slots = filledSlots.ToImmutable(),
                PendingAssets = (current.Pages.Length + extraPages.Count + 1) >= SchemaValidator.MaxPages && queue.Count > 0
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

        return current with { Pages = pagesBuilder.ToImmutable(), UpdatedAtUtc = DateTimeOffset.UtcNow };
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
        ImmutableArray<SceneNode> mergedNodes = page.Nodes.IsDefault ? added.ToImmutable() : page.Nodes.AddRange(added);
        PageModel nextPage = page with { Nodes = mergedNodes, CollageLayout = null };
        ImmutableArray<PageModel> nextPages = doc.Pages.SetItem(doc.ActivePageIndex, nextPage);
        EditorWorkflow nextMode = nextPages.Any(p => p.CollageLayout is not null)
            ? EditorWorkflow.Collage
            : EditorWorkflow.Freeform;

        return doc with { Mode = nextMode, Pages = nextPages, UpdatedAtUtc = DateTimeOffset.UtcNow };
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
            Fill: slot.BackgroundColor is { A: > 0 } bg ? new SolidShapeFill(bg) : new SolidShapeFill(ColorRgba.Transparent),
            Radii: radii,
            Stroke: includeStrokeAndShadow ? slot.Border : null,
            Shadow: includeStrokeAndShadow ? slot.Shadow : null,
            PolygonSides: polygonSides,
            InnerRadiusRatio: innerRatio);
    }
}
