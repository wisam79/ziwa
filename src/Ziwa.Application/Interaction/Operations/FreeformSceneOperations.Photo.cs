using System.Collections.Immutable;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Interaction;

public static partial class FreeformSceneOperations
{
    public static ZiwaDocument UpdateImageCrop(ZiwaDocument doc, NodeId imageNodeId, CropSpec newCrop)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == imageNodeId);
        if (node is null || node.IsLocked)
        {
            return doc;
        }

        var clamped = new CropSpec(
            DomainMath.Clamp(newCrop.Zoom, 1.0, 20.0),
            DomainMath.Clamp(newCrop.PanX, -1.0, 1.0),
            DomainMath.Clamp(newCrop.PanY, -1.0, 1.0));

        if (node is ImageNode img)
        {
            return ReplaceNode(doc, img.Id, img with { Crop = clamped });
        }

        if (node is ShapeNode { Fill: ImageShapeFill imgFill } shape)
        {
            return ReplaceNode(doc, shape.Id, shape with { Fill = imgFill with { Crop = clamped } });
        }

        return doc;
    }

    public static ZiwaDocument UpdateImageCropFrame(
        ZiwaDocument doc,
        NodeId imageNodeId,
        RectMm nextBoundsMm,
        CropSpec nextCrop)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == imageNodeId);
        if (node is null || node.IsLocked)
        {
            return doc;
        }

        if (!double.IsFinite(nextBoundsMm.X) || !double.IsFinite(nextBoundsMm.Y) ||
            !double.IsFinite(nextBoundsMm.Width) || !double.IsFinite(nextBoundsMm.Height) ||
            nextBoundsMm.Width < 2.0 || nextBoundsMm.Height < 2.0)
        {
            return doc;
        }

        var clampedCrop = new CropSpec(
            DomainMath.Clamp(nextCrop.Zoom, CropGeometryMath.MinZoom, CropGeometryMath.MaxZoom),
            DomainMath.Clamp(nextCrop.PanX, -1.0, 1.0),
            DomainMath.Clamp(nextCrop.PanY, -1.0, 1.0));

        if (node is ImageNode img)
        {
            return ReplaceNode(doc, img.Id, img with { BoundsMm = nextBoundsMm, Crop = clampedCrop });
        }

        if (node is ShapeNode { Fill: ImageShapeFill imgFill } shape)
        {
            return ReplaceNode(doc, shape.Id, shape with { BoundsMm = nextBoundsMm, Fill = imgFill with { Crop = clampedCrop } });
        }

        return doc;
    }

    public static ZiwaDocument ApplyImageCropAspectRatio(
        ZiwaDocument doc,
        NodeId imageNodeId,
        int imageWidthPx,
        int imageHeightPx,
        double targetAspectRatio)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == imageNodeId);
        if (node is null || node.IsLocked || imageWidthPx <= 0 || imageHeightPx <= 0)
        {
            return doc;
        }

        CropSpec crop;
        bool flipH;
        bool flipV;
        if (node is ImageNode img)
        {
            crop = img.Crop;
            flipH = img.FlipHorizontal;
            flipV = img.FlipVertical;
        }
        else if (node is ShapeNode { Fill: ImageShapeFill imgFill })
        {
            crop = imgFill.Crop;
            flipH = imgFill.FlipHorizontal;
            flipV = imgFill.FlipVertical;
        }
        else
        {
            return doc;
        }

        (RectMm nextBounds, CropSpec nextCrop) = CropGeometryMath.ComputeAspectRatioCropFrame(
            node.BoundsMm,
            crop,
            imageWidthPx,
            imageHeightPx,
            node.RotationDeg,
            flipH,
            flipV,
            targetAspectRatio);

        return UpdateImageCropFrame(doc, imageNodeId, nextBounds, nextCrop);
    }

    public static ZiwaDocument RestoreOriginalImage(ZiwaDocument doc, NodeId imageNodeId)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == imageNodeId);
        if (node is null || node.IsLocked)
        {
            return doc;
        }

        if (node is ImageNode img)
        {
            return ReplaceNode(doc, img.Id, img with
            {
                CurrentAssetId = img.OriginalAssetId,
                Crop = CropSpec.Identity,
                Mask = MaskShapeKind.None,
                Filters = ImageFilterSpec.None,
                FlipHorizontal = false,
                FlipVertical = false,
            });
        }

        if (node is ShapeNode { Fill: ImageShapeFill imgFill } shape)
        {
            return ReplaceNode(doc, shape.Id, shape with
            {
                Fill = imgFill with
                {
                    CurrentAssetId = imgFill.OriginalAssetId,
                    Crop = CropSpec.Identity,
                    Filters = ImageFilterSpec.None,
                    FlipHorizontal = false,
                    FlipVertical = false,
                },
            });
        }

        return doc;
    }

    public static ZiwaDocument ReplaceImageAsset(
        ZiwaDocument doc,
        NodeId nodeId,
        AssetId newAssetId,
        string? newName = null)
    {
        if (newAssetId.IsEmpty)
        {
            return doc;
        }

        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == nodeId);
        if (node is null || node.IsLocked)
        {
            return doc;
        }

        if (node is ImageNode img)
        {
            string nextName = string.IsNullOrWhiteSpace(newName) ? img.Name : newName.Trim();
            return ReplaceNode(doc, img.Id, img with
            {
                Name = nextName,
                CurrentAssetId = newAssetId,
                OriginalAssetId = newAssetId,
                Crop = CropSpec.Identity,
                FlipHorizontal = false,
                FlipVertical = false,
            });
        }

        if (node is ShapeNode shape && shape.Kind != ShapeKind.Line)
        {
            ImageFilterSpec? preservedFilters = shape.Fill is ImageShapeFill existingFill ? existingFill.Filters : null;
            return ReplaceNode(doc, shape.Id, shape with
            {
                Fill = new ImageShapeFill(
                    newAssetId,
                    newAssetId,
                    CropSpec.Identity,
                    FlipHorizontal: false,
                    FlipVertical: false,
                    Filters: preservedFilters),
            });
        }

        return doc;
    }

    public static ZiwaDocument TransformImageOrientation(
        ZiwaDocument doc,
        NodeId nodeId,
        double rotationDeltaDeg = 0.0,
        bool toggleFlipHorizontal = false,
        bool toggleFlipVertical = false)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == nodeId);
        if (node is null || node.IsLocked)
        {
            return doc;
        }

        double nextRot = double.IsFinite(rotationDeltaDeg) && Math.Abs(rotationDeltaDeg) > 0.0001
            ? (((node.RotationDeg + rotationDeltaDeg) % 360.0) + 360.0) % 360.0
            : node.RotationDeg;

        if (node is ImageNode img)
        {
            return ReplaceNode(doc, img.Id, img with
            {
                RotationDeg = nextRot,
                FlipHorizontal = toggleFlipHorizontal ? !img.FlipHorizontal : img.FlipHorizontal,
                FlipVertical = toggleFlipVertical ? !img.FlipVertical : img.FlipVertical,
            });
        }

        if (node is ShapeNode { Fill: ImageShapeFill imgFill } shape)
        {
            return ReplaceNode(doc, shape.Id, shape with
            {
                RotationDeg = nextRot,
                Fill = imgFill with
                {
                    FlipHorizontal = toggleFlipHorizontal ? !imgFill.FlipHorizontal : imgFill.FlipHorizontal,
                    FlipVertical = toggleFlipVertical ? !imgFill.FlipVertical : imgFill.FlipVertical,
                },
            });
        }

        return doc;
    }

    public static ZiwaDocument UpdateImageFrameStyle(
        ZiwaDocument doc,
        NodeId imageNodeId,
        double? cornerRadiusMm = null,
        StrokeSpec? border = null,
        bool updateBorder = false,
        ShadowSpec? shadow = null,
        bool updateShadow = false)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == imageNodeId);
        if (node is not ImageNode img || img.IsLocked)
        {
            return doc;
        }

        double nextCorner = cornerRadiusMm is { } cr && double.IsFinite(cr)
            ? DomainMath.Clamp(cr, 0.0, 50.0)
            : img.CornerRadiusMm;

        StrokeSpec? nextBorder = img.Border;
        if (updateBorder)
        {
            nextBorder = border is { } b && double.IsFinite(b.WidthMm) && b.WidthMm > 0.001
                ? new StrokeSpec(b.Color, DomainMath.Clamp(b.WidthMm, 0.1, 20.0))
                : null;
        }

        ImageNode updated = img with
        {
            CornerRadiusMm = nextCorner,
            Border = nextBorder,
            Shadow = updateShadow ? shadow : img.Shadow,
        };
        return updated == img ? doc : ReplaceNode(doc, img.Id, updated);
    }

    public static ZiwaDocument FitImageToNaturalAspect(
        ZiwaDocument doc,
        NodeId imageNodeId,
        int naturalWidthPx,
        int naturalHeightPx)
    {
        if (naturalWidthPx <= 0 || naturalHeightPx <= 0)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        SceneNode? node = page.Nodes.FirstOrDefault(n => n.Id == imageNodeId);
        if (node is not ImageNode img || img.IsLocked)
        {
            return doc;
        }

        double aspect = (double)naturalWidthPx / naturalHeightPx;
        double currentArea = Math.Max(4.0, img.BoundsMm.Width * img.BoundsMm.Height);
        double newW = Math.Sqrt(currentArea * aspect);
        double newH = newW / aspect;

        double maxPageW = Math.Max(4.0, page.WidthMm - 4.0);
        double maxPageH = Math.Max(4.0, page.HeightMm - 4.0);
        double downScale = Math.Min(1.0, Math.Min(maxPageW / newW, maxPageH / newH));
        newW = Math.Max(2.0, newW * downScale);
        newH = Math.Max(2.0, newH * downScale);

        var nextBounds = new RectMm(
            img.BoundsMm.CenterX - (newW * 0.5),
            img.BoundsMm.CenterY - (newH * 0.5),
            newW,
            newH);

        return ReplaceNode(doc, img.Id, img with { BoundsMm = nextBounds, Crop = CropSpec.Identity });
    }

    public static ZiwaDocument FillPageWithImage(
        ZiwaDocument doc,
        NodeId imageNodeId,
        bool includeBleed = true)
    {
        PageModel page = doc.ActivePage;
        SceneNode? node = page.Nodes.FirstOrDefault(n => n.Id == imageNodeId);
        if (node is not ImageNode img || img.IsLocked)
        {
            return doc;
        }

        double bleed = includeBleed && page.BleedMm > 0.0 ? page.BleedMm : 0.0;
        var fullBounds = new RectMm(-bleed, -bleed, page.WidthMm + (bleed * 2.0), page.HeightMm + (bleed * 2.0));
        return ReplaceNode(doc, img.Id, img with
        {
            BoundsMm = fullBounds,
            RotationDeg = 0.0,
            Mask = MaskShapeKind.None,
            CornerRadiusMm = 0.0,
            Crop = CropSpec.Identity,
        });
    }

    public static ZiwaDocument SetImageMask(ZiwaDocument doc, NodeId imageNodeId, MaskShapeKind mask)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == imageNodeId);
        return node is not ImageNode img || img.IsLocked ? doc : ReplaceNode(doc, img.Id, img with { Mask = mask });
    }

    public static ZiwaDocument ApplyImageFillToShape(ZiwaDocument doc, NodeId shapeId, AssetId imageAssetId)
    {
        if (imageAssetId.IsEmpty) { return doc; }
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == shapeId);
        if (node is not ShapeNode shape || shape.IsLocked || shape.Kind is ShapeKind.Line) { return doc; }
        return ReplaceNode(doc, shape.Id, shape with { Fill = new ImageShapeFill(imageAssetId, imageAssetId, CropSpec.Identity) });
    }

    public static ZiwaDocument MaskSelectedImageWithShape(
        ZiwaDocument doc,
        ImmutableArray<NodeId> selectedIds,
        out NodeId resultingShapeId)
    {
        resultingShapeId = NodeId.Empty;
        if (selectedIds.IsDefaultOrEmpty || selectedIds.Length != 2) { return doc; }

        PageModel page = doc.ActivePage;
        SceneNode? n1 = page.Nodes.FirstOrDefault(n => n.Id == selectedIds[0]);
        SceneNode? n2 = page.Nodes.FirstOrDefault(n => n.Id == selectedIds[1]);
        ImageNode? image = n1 as ImageNode ?? n2 as ImageNode;
        ShapeNode? shape = n1 as ShapeNode ?? n2 as ShapeNode;

        if (image is null || shape is null || image.IsLocked || shape.IsLocked || shape.Kind is ShapeKind.Line)
        {
            return doc;
        }

        ShapeNode maskedShape = shape with
        {
            Fill = new ImageShapeFill(image.CurrentAssetId, image.OriginalAssetId, image.Crop, image.FlipHorizontal, image.FlipVertical, image.Filters),
        };
        resultingShapeId = maskedShape.Id;

        ImmutableArray<SceneNode> nextNodes = page.Nodes
            .Where(n => n.Id != image.Id)
            .Select(n => n.Id == shape.Id ? (SceneNode)maskedShape : n)
            .ToImmutableArray();

        return ReplaceActivePageNodes(doc, nextNodes);
    }

    public static ZiwaDocument ApplyImageFilters(ZiwaDocument doc, NodeId imageNodeId, ImageFilterSpec filters)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == imageNodeId);
        if (node is null || node.IsLocked) { return doc; }
        if (node is ImageNode img) { return ReplaceNode(doc, img.Id, img with { Filters = filters }); }
        if (node is ShapeNode { Fill: ImageShapeFill imgFill } shape)
        {
            return ReplaceNode(doc, shape.Id, shape with { Fill = imgFill with { Filters = filters } });
        }

        return doc;
    }

    public static ZiwaDocument ResetImageFilters(ZiwaDocument doc, NodeId imageNodeId) =>
        ApplyImageFilters(doc, imageNodeId, ImageFilterSpec.None);

    public static ZiwaDocument ApplyProcessedImageAsset(
        ZiwaDocument doc,
        NodeId imageNodeId,
        AssetId processedAssetId,
        PageId? targetPageId = null)
    {
        if (processedAssetId.IsEmpty) { return doc; }
        int pageIndex = ResolvePageIndex(doc, targetPageId);
        if (pageIndex < 0) { return doc; }
        SceneNode? node = doc.Pages[pageIndex].Nodes.FirstOrDefault(n => n.Id == imageNodeId);
        if (node is not ImageNode img || img.IsLocked) { return doc; }
        return ReplaceNodeOnPage(doc, pageIndex, img.Id, img with { CurrentAssetId = processedAssetId });
    }

    public static ZiwaDocument ApplyAutoFaceFraming(
        ZiwaDocument doc,
        NodeId imageNodeId,
        CropSpec framingCrop,
        PageId? targetPageId = null)
    {
        int pageIndex = ResolvePageIndex(doc, targetPageId);
        if (pageIndex < 0) { return doc; }
        SceneNode? node = doc.Pages[pageIndex].Nodes.FirstOrDefault(n => n.Id == imageNodeId);
        if (node is not ImageNode img || img.IsLocked) { return doc; }
        var clamped = new CropSpec(
            DomainMath.Clamp(framingCrop.Zoom, 1.0, 20.0),
            DomainMath.Clamp(framingCrop.PanX, -1.0, 1.0),
            DomainMath.Clamp(framingCrop.PanY, -1.0, 1.0));
        return ReplaceNodeOnPage(doc, pageIndex, img.Id, img with { Crop = clamped });
    }
}
