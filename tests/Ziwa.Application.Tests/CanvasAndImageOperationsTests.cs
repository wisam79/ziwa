using Xunit;
using Ziwa.Application.Interaction;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Application.Tests;

public sealed class CanvasAndImageOperationsTests
{
    private static ZiwaDocument CreateImageAndShapeDoc(out NodeId imageId, out NodeId shapeId, out NodeId siblingId)
    {
        imageId = NodeId.New();
        shapeId = NodeId.New();
        siblingId = NodeId.New();

        var asset = new AssetId("asset-main");
        var img = new ImageNode(imageId, "صورة رئيسية", new RectMm(20, 30, 60, 40), asset, asset, CropSpec.Identity);
        var shape = new ShapeNode(shapeId, "دائرة", new RectMm(95, 30, 40, 40), ShapeKind.Ellipse, new SolidShapeFill(ColorRgba.Black));
        var sibling = new ShapeNode(siblingId, "مرجع", new RectMm(140, 30, 30, 40), ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.White));

        var page = new PageModel(
            PageId.New(),
            "صفحة الاختبار",
            210.0,
            297.0,
            BleedMm: 3.0,
            SafeMarginMm: 10.0,
            new SolidBackground(ColorRgba.White),
            [img, shape, sibling]);

        return new ZiwaDocument(
            DocumentId.New(),
            1,
            "مستند كانفاس وصور",
            EditorWorkflow.Freeform,
            [page],
            0,
            new PrintTicketSpec(300.0),
            DateTimeOffset.UtcNow);
    }

    [Fact]
    public void ComputeResizeSnap_SnapsMovingEdgesToPageMarginsAndSiblings_AndRespectsAltBypass()
    {
        ZiwaDocument doc = CreateImageAndShapeDoc(out NodeId imageId, out _, out _);
        PageModel page = doc.ActivePage;

        // Moving bottom-right corner near sibling left edge X=140 and page vertical center 148.5 -> X=138.8 snaps to 140
        var candidate = new RectMm(20.0, 30.0, 118.8, 117.2);
        SnapResult snapped = SnapEngine.ComputeResizeSnap(
            candidate,
            TransformHandleKind.BottomRight,
            page,
            new HashSet<NodeId> { imageId },
            toleranceMm: 2.0,
            bypassSnap: false);

        Assert.Equal(140.0, snapped.SnappedBoundsMm.Right, precision: 6);
        Assert.Equal(148.5, snapped.SnappedBoundsMm.Bottom, precision: 6);
        Assert.Equal(2, snapped.Guides.Length);

        SnapResult bypassed = SnapEngine.ComputeResizeSnap(
            candidate,
            TransformHandleKind.BottomRight,
            page,
            new HashSet<NodeId> { imageId },
            toleranceMm: 2.0,
            bypassSnap: true);

        Assert.Equal(candidate, bypassed.SnappedBoundsMm);
        Assert.Empty(bypassed.Guides);
    }

    [Fact]
    public void ResizeSelection_FromCenter_ScalesSymmetricallyWithAndWithoutAspectLock()
    {
        ZiwaDocument doc = CreateImageAndShapeDoc(out NodeId imageId, out _, out _);
        ImageNode original = Assert.IsType<ImageNode>(doc.ActivePage.Nodes.First(n => n.Id == imageId));

        ZiwaDocument scaledFree = FreeformSceneOperations.ResizeSelection(
            doc,
            [imageId],
            TransformHandleKind.Right,
            pointerXMm: original.BoundsMm.CenterX + 45.0,
            pointerYMm: original.BoundsMm.CenterY,
            lockAspectRatio: false,
            fromCenter: true);

        ImageNode freeNode = Assert.IsType<ImageNode>(scaledFree.ActivePage.Nodes.First(n => n.Id == imageId));
        Assert.Equal(original.BoundsMm.CenterX, freeNode.BoundsMm.CenterX, precision: 6);
        Assert.Equal(90.0, freeNode.BoundsMm.Width, precision: 6);
        Assert.Equal(40.0, freeNode.BoundsMm.Height, precision: 6);

        ZiwaDocument scaledLocked = FreeformSceneOperations.ResizeSelection(
            doc,
            [imageId],
            TransformHandleKind.BottomRight,
            pointerXMm: original.BoundsMm.CenterX + 45.0,
            pointerYMm: original.BoundsMm.CenterY + 25.0,
            lockAspectRatio: true,
            fromCenter: true);

        ImageNode lockedNode = Assert.IsType<ImageNode>(scaledLocked.ActivePage.Nodes.First(n => n.Id == imageId));
        Assert.Equal(original.BoundsMm.CenterX, lockedNode.BoundsMm.CenterX, precision: 6);
        Assert.Equal(original.BoundsMm.CenterY, lockedNode.BoundsMm.CenterY, precision: 6);
        Assert.Equal(1.5, lockedNode.BoundsMm.Width / lockedNode.BoundsMm.Height, precision: 4);
    }

    [Fact]
    public void ImageLifecycleOperations_ReplaceFlipRotateFrameFitFillAndShapeFill_WorkWithUndo()
    {
        var session = new DocumentSession(CreateImageAndShapeDoc(out NodeId imageId, out NodeId shapeId, out _));
        var replacementAsset = new AssetId("asset-replaced");

        // Flip + rotate + filters + frame style on ImageNode
        Assert.True(session.ApplyCommand("قلب أفقي", d => FreeformSceneOperations.TransformImageOrientation(d, imageId, toggleFlipHorizontal: true)));
        Assert.True(session.ApplyCommand("قلب رأسي", d => FreeformSceneOperations.TransformImageOrientation(d, imageId, toggleFlipVertical: true)));
        Assert.True(session.ApplyCommand("تدوير 90", d => FreeformSceneOperations.TransformImageOrientation(d, imageId, rotationDeltaDeg: 90.0)));
        Assert.True(session.ApplyCommand("فلاتر", d => FreeformSceneOperations.ApplyImageFilters(d, imageId, new ImageFilterSpec(Brightness: 0.2, BlurPx: 2.0))));
        Assert.True(session.ApplyCommand("إطار وظل", d => FreeformSceneOperations.UpdateImageFrameStyle(
            d,
            imageId,
            cornerRadiusMm: 4.5,
            border: new StrokeSpec(ColorRgba.Black, 1.2),
            updateBorder: true,
            shadow: new ShadowSpec(new ColorRgba(0, 0, 0, 90), 1.0, 1.5, 2.0),
            updateShadow: true)));

        ImageNode styled = Assert.IsType<ImageNode>(session.CommittedDocument.ActivePage.Nodes.First(n => n.Id == imageId));
        Assert.True(styled.FlipHorizontal);
        Assert.True(styled.FlipVertical);
        Assert.Equal(90.0, styled.RotationDeg, precision: 6);
        Assert.Equal(4.5, styled.CornerRadiusMm, precision: 6);
        Assert.NotNull(styled.Border);
        Assert.NotNull(styled.Shadow);

        // Fit natural aspect (4000x2000 => 2:1)
        Assert.True(session.ApplyCommand("تناسب أصلي", d => FreeformSceneOperations.FitImageToNaturalAspect(d, imageId, 4000, 2000)));
        ImageNode fitted = Assert.IsType<ImageNode>(session.CommittedDocument.ActivePage.Nodes.First(n => n.Id == imageId));
        Assert.Equal(2.0, fitted.BoundsMm.Width / fitted.BoundsMm.Height, precision: 4);

        // Replace preserves frame, mask, filters, border, shadow, resets flip & crop
        Assert.True(session.ApplyCommand("استبدال", d => FreeformSceneOperations.ReplaceImageAsset(d, imageId, replacementAsset, "صورة جديدة")));
        ImageNode replaced = Assert.IsType<ImageNode>(session.CommittedDocument.ActivePage.Nodes.First(n => n.Id == imageId));
        Assert.Equal("صورة جديدة", replaced.Name);
        Assert.Equal(replacementAsset, replaced.CurrentAssetId);
        Assert.Equal(replacementAsset, replaced.OriginalAssetId);
        Assert.False(replaced.FlipHorizontal);
        Assert.False(replaced.FlipVertical);
        Assert.Equal(4.5, replaced.CornerRadiusMm, precision: 6);
        Assert.Equal(0.2, replaced.EffectiveFilters.Brightness, precision: 6);

        // Fill page including bleed (3mm)
        Assert.True(session.ApplyCommand("ملء الورقة", d => FreeformSceneOperations.FillPageWithImage(d, imageId, includeBleed: true)));
        ImageNode filled = Assert.IsType<ImageNode>(session.CommittedDocument.ActivePage.Nodes.First(n => n.Id == imageId));
        Assert.Equal(new RectMm(-3.0, -3.0, 216.0, 303.0), filled.BoundsMm);
        Assert.Equal(0.0, filled.RotationDeg, precision: 6);

        // Mask ImageNode into ShapeNode preserves filters and flip
        Assert.True(session.ApplyCommand("تفعيل قلب", d => FreeformSceneOperations.TransformImageOrientation(d, imageId, toggleFlipHorizontal: true)));
        NodeId maskedShapeId = NodeId.Empty;
        Assert.True(session.ApplyCommand("تقنيع بالشكل", d => FreeformSceneOperations.MaskSelectedImageWithShape(d, [imageId, shapeId], out maskedShapeId)));
        ShapeNode maskedShape = Assert.IsType<ShapeNode>(session.CommittedDocument.ActivePage.Nodes.First(n => n.Id == maskedShapeId));
        ImageShapeFill shapeFill = Assert.IsType<ImageShapeFill>(maskedShape.Fill);
        Assert.True(shapeFill.FlipHorizontal);
        Assert.Equal(0.2, shapeFill.EffectiveFilters.Brightness, precision: 6);

        // Update crop & filters directly on ImageShapeFill
        Assert.True(session.ApplyCommand("قص الشكل", d => FreeformSceneOperations.UpdateImageCrop(d, maskedShapeId, new CropSpec(1.8, 0.3, -0.2))));
        Assert.True(session.ApplyCommand("فلتر الشكل", d => FreeformSceneOperations.ApplyImageFilters(d, maskedShapeId, new ImageFilterSpec(Saturation: -0.5))));
        ShapeNode editedShape = Assert.IsType<ShapeNode>(session.CommittedDocument.ActivePage.Nodes.First(n => n.Id == maskedShapeId));
        ImageShapeFill editedFill = Assert.IsType<ImageShapeFill>(editedShape.Fill);
        Assert.Equal(1.8, editedFill.Crop.Zoom, precision: 6);
        Assert.Equal(-0.5, editedFill.EffectiveFilters.Saturation, precision: 6);

        Assert.True(SchemaValidator.ValidateDocument(session.CommittedDocument).IsValid);
        Assert.True(session.Undo());
        Assert.True(session.Undo());
    }

    [Fact]
    public void CanvasImagePlacementPlanner_PreservesNaturalAspectAndDistributesBatchesInsidePage()
    {
        var page = new PageModel(
            PageId.New(),
            "A4",
            210.0,
            297.0,
            0.0,
            5.0,
            new SolidBackground(ColorRgba.White),
            []);

        RectMm portrait = CanvasImagePlacementPlanner.ComputeProportionalPlacementBounds(page, 1000, 2000);
        Assert.Equal(0.5, portrait.Width / portrait.Height, precision: 4);
        Assert.True(portrait.X >= 0 && portrait.Right <= page.WidthMm);
        Assert.True(portrait.Y >= 0 && portrait.Bottom <= page.HeightMm);

        RectMm landscape = CanvasImagePlacementPlanner.ComputeProportionalPlacementBounds(page, 3000, 1500);
        Assert.Equal(2.0, landscape.Width / landscape.Height, precision: 4);

        RectMm b0 = CanvasImagePlacementPlanner.ComputeProportionalPlacementBounds(page, 1200, 1200, (100.0, 140.0), batchIndex: 0, batchCount: 3);
        RectMm b1 = CanvasImagePlacementPlanner.ComputeProportionalPlacementBounds(page, 1200, 1200, (100.0, 140.0), batchIndex: 1, batchCount: 3);
        RectMm b2 = CanvasImagePlacementPlanner.ComputeProportionalPlacementBounds(page, 1200, 1200, (100.0, 140.0), batchIndex: 2, batchCount: 3);
        Assert.NotEqual(b0.X, b1.X);
        Assert.NotEqual(b1.X, b2.X);
    }
}
