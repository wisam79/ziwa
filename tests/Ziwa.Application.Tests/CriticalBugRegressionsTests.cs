using System.Collections.Immutable;
using Xunit;
using Ziwa.Application.Interaction;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Tests;

public sealed class CriticalBugRegressionsTests
{
    private static ZiwaDocument CreateDocWithImageAndShape(out NodeId imageId, out NodeId shapeId)
    {
        imageId = NodeId.New();
        shapeId = NodeId.New();
        var page = new PageModel(
            PageId.New(),
            "صفحة",
            210.0,
            297.0,
            3.0,
            5.0,
            new SolidBackground(ColorRgba.White),
            [
                new ImageNode(
                    imageId,
                    "صورة",
                    new RectMm(10, 10, 40, 40),
                    new AssetId("img-1"),
                    new AssetId("img-1"),
                    CropSpec.Identity),
                new ShapeNode(
                    shapeId,
                    "شكل",
                    new RectMm(60, 10, 30, 30),
                    ShapeKind.Rectangle,
                    new SolidShapeFill(ColorRgba.Black)),
            ]);
        return new ZiwaDocument(DocumentId.New(), 1, "اختبار", EditorWorkflow.Freeform, [page], 0, new PrintTicketSpec(), DateTimeOffset.UtcNow);
    }

    [Fact]
    public void DocumentSession_SettlesCropModeOnSelectionClearAndUndoTransitions()
    {
        var session = new DocumentSession(CreateDocWithImageAndShape(out NodeId imgId, out NodeId shapeId));

        session.EnterCropMode(imgId);
        Assert.True(session.IsInteracting);
        Assert.Equal(imgId, session.ActiveCropNodeId);

        session.UpdateTransientPreview(doc =>
        {
            PageModel p = doc.ActivePage;
            var img = (ImageNode)p.Nodes[0];
            return doc with
            {
                Pages = doc.Pages.SetItem(doc.ActivePageIndex, p with { Nodes = p.Nodes.SetItem(0, img with { Crop = new CropSpec(1.8, 0.2, -0.1) }) }),
            };
        });

        // Switching selection must settle crop mode and clear IsInteracting without leaking preview.
        session.SetSelection([shapeId]);
        Assert.False(session.IsInteracting);
        Assert.Null(session.ActiveCropNodeId);
        var committed = Assert.IsType<ImageNode>(session.CommittedDocument.ActivePage.Nodes[0]);
        Assert.Equal(1.8, committed.Crop.Zoom, 6);

        // Undo clears crop mode cleanly too.
        session.EnterCropMode(imgId);
        Assert.Equal(imgId, session.ActiveCropNodeId);
        Assert.True(session.Undo());
        Assert.False(session.IsInteracting);
        Assert.Null(session.ActiveCropNodeId);
    }

    [Fact]
    public void RotateSelectionAndUngroup_TranslateGroupNodeChildrenWithBounds()
    {
        var childA = new ShapeNode(
            NodeId.New(),
            "A",
            new RectMm(10, 10, 20, 20),
            ShapeKind.Rectangle,
            new SolidShapeFill(ColorRgba.Black));
        var childB = new ShapeNode(
            NodeId.New(),
            "B",
            new RectMm(30, 10, 20, 20),
            ShapeKind.Rectangle,
            new SolidShapeFill(ColorRgba.Black));
        var group = new GroupNode(
            NodeId.New(),
            "مجموعة",
            new RectMm(10, 10, 40, 20),
            [childA, childB]);
        var other = new ShapeNode(
            NodeId.New(),
            "آخر",
            new RectMm(80, 10, 20, 20),
            ShapeKind.Rectangle,
            new SolidShapeFill(ColorRgba.Black));

        var page = new PageModel(
            PageId.New(),
            "صفحة",
            210.0,
            297.0,
            0.0,
            5.0,
            new SolidBackground(ColorRgba.White),
            [group, other]);
        var doc = new ZiwaDocument(DocumentId.New(), 1, "دوران", EditorWorkflow.Freeform, [page], 0, new PrintTicketSpec(), DateTimeOffset.UtcNow);

        ZiwaDocument rotated = FreeformSceneOperations.RotateSelection(doc, [group.Id, other.Id], 55.0, 60.0, snap15Degrees: false);
        var rotatedGroup = Assert.IsType<GroupNode>(rotated.ActivePage.Nodes[0]);
        double dx = rotatedGroup.BoundsMm.CenterX - group.BoundsMm.CenterX;
        double dy = rotatedGroup.BoundsMm.CenterY - group.BoundsMm.CenterY;
        Assert.Equal(childA.BoundsMm.X + dx, rotatedGroup.Children[0].BoundsMm.X, 4);
        Assert.Equal(childA.BoundsMm.Y + dy, rotatedGroup.Children[0].BoundsMm.Y, 4);

        // Nested group ungrouped from rotated parent must translate its own grandchildren.
        var nested = new GroupNode(
            NodeId.New(),
            "فرعية",
            new RectMm(20, 20, 20, 10),
            [new ShapeNode(NodeId.New(), "حفيد", new RectMm(20, 20, 10, 10), ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.Black))]);
        var parentRotated = new GroupNode(
            NodeId.New(),
            "أم",
            new RectMm(10, 10, 80, 60),
            [nested],
            RotationDeg: 90.0);
        var nestedDoc = doc with
        {
            Pages = [page with { Nodes = [parentRotated] }],
        };
        ZiwaDocument ungrouped = FreeformSceneOperations.UngroupNodes(nestedDoc, [parentRotated.Id], out _);
        var releasedNested = Assert.IsType<GroupNode>(ungrouped.ActivePage.Nodes[0]);
        double ndx = releasedNested.BoundsMm.CenterX - nested.BoundsMm.CenterX;
        double ndy = releasedNested.BoundsMm.CenterY - nested.BoundsMm.CenterY;
        Assert.Equal(nested.Children[0].BoundsMm.X + ndx, releasedNested.Children[0].BoundsMm.X, 4);
        Assert.Equal(nested.Children[0].BoundsMm.Y + ndy, releasedNested.Children[0].BoundsMm.Y, 4);
    }

    [Fact]
    public void ClipboardPayloadSerializer_RejectsMissingReferencedAssets()
    {
        var image = new ImageNode(
            NodeId.New(),
            "صورة",
            new RectMm(10, 10, 40, 40),
            new AssetId("existing-img"),
            new AssetId("existing-img"),
            CropSpec.Identity);
        string payload = ClipboardPayloadSerializer.SerializeNodes([image]);

        Assert.False(ClipboardPayloadSerializer.TryDeserializeAndClone(
            payload,
            out _,
            assetExists: _ => false));

        Assert.True(ClipboardPayloadSerializer.TryDeserializeAndClone(
            payload,
            out ImmutableArray<SceneNode> clones,
            assetExists: id => id.Value == "existing-img"));
        Assert.Single(clones);
    }
}
