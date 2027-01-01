using System.Collections.Immutable;
using Xunit;
using Ziwa.Application.Interaction;
using Ziwa.Application.Session;
using Ziwa.Application.Workspace;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Tests;

public sealed class DistanceGuideCalculatorAndLayerRenameTests
{
    [Fact]
    public void DistanceGuideCalculator_PageEdges_ReturnsAllFourDistances()
    {
        var selected = new RectMm(20, 30, 50, 40);
        ImmutableArray<DistanceGuideSegment> guides = DistanceGuideCalculator.Compute(selected, 210, 297, targetBoundsMm: null);

        Assert.Equal(4, guides.Length);
        Assert.Contains(guides, g => !g.IsVertical && Math.Abs(g.DistanceMm - 20.0) < 0.01);
        Assert.Contains(guides, g => !g.IsVertical && Math.Abs(g.DistanceMm - 140.0) < 0.01);
        Assert.Contains(guides, g => g.IsVertical && Math.Abs(g.DistanceMm - 30.0) < 0.01);
        Assert.Contains(guides, g => g.IsVertical && Math.Abs(g.DistanceMm - 227.0) < 0.01);
    }

    [Fact]
    public void DistanceGuideCalculator_SeparatedNeighbor_ReturnsGap()
    {
        var selected = new RectMm(10, 10, 30, 30);
        var neighbor = new RectMm(55, 10, 20, 30);
        ImmutableArray<DistanceGuideSegment> guides = DistanceGuideCalculator.Compute(selected, 210, 297, neighbor);

        DistanceGuideSegment gap = Assert.Single(guides);
        Assert.False(gap.IsVertical);
        Assert.Equal(15.0, gap.DistanceMm, precision: 3);
    }

    [Fact]
    public void DistanceGuideCalculator_OverlappingNodes_MeasuresEdgeOffsets()
    {
        var outer = new RectMm(10, 10, 100, 80);
        var inner = new RectMm(20, 25, 40, 30);
        ImmutableArray<DistanceGuideSegment> guides = DistanceGuideCalculator.Compute(inner, 210, 297, outer);

        Assert.Equal(4, guides.Length);
        Assert.Contains(guides, g => !g.IsVertical && Math.Abs(g.DistanceMm - 10.0) < 0.01);
        Assert.Contains(guides, g => !g.IsVertical && Math.Abs(g.DistanceMm - 50.0) < 0.01);
        Assert.Contains(guides, g => g.IsVertical && Math.Abs(g.DistanceMm - 15.0) < 0.01);
        Assert.Contains(guides, g => g.IsVertical && Math.Abs(g.DistanceMm - 35.0) < 0.01);
    }

    [Fact]
    public void ReorderNodes_UnchangedOrderPreservesDocumentRevisionAndRedo()
    {
        var doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.BlankFreeformA4);
        var bottom = new ShapeNode(NodeId.New(), "سفلي", new RectMm(10, 10, 20, 20), ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.Black));
        var middle = bottom with { Id = NodeId.New(), Name = "أوسط" };
        var top = bottom with { Id = NodeId.New(), Name = "علوي" };
        doc = FreeformSceneOperations.AddNode(doc, bottom);
        doc = FreeformSceneOperations.AddNode(doc, middle);
        doc = FreeformSceneOperations.AddNode(doc, top);
        var session = new DocumentSession(doc);
        Assert.True(session.ApplyCommand("تقديم", d => FreeformSceneOperations.BringForward(d, [middle.Id])));
        Assert.True(session.Undo());
        long revision = session.Revision;

        Assert.Same(doc, FreeformSceneOperations.BringForward(doc, [top.Id]));
        Assert.Same(doc, FreeformSceneOperations.SendBackward(doc, [bottom.Id]));
        Assert.Same(doc, FreeformSceneOperations.BringToFront(doc, [top.Id, middle.Id]));
        Assert.Same(doc, FreeformSceneOperations.SendToBack(doc, [bottom.Id, middle.Id]));
        Assert.False(session.ApplyCommand("تقديم", d => FreeformSceneOperations.BringForward(d, [middle.Id, top.Id])));
        Assert.False(session.ApplyCommand("تأخير", d => FreeformSceneOperations.SendBackward(d, [bottom.Id, middle.Id])));
        Assert.Same(doc, session.CommittedDocument);
        Assert.Equal(revision, session.Revision);
        Assert.Equal(0, session.UndoCount);
        Assert.True(session.Redo());
        Assert.Equal(middle.Id, session.CommittedDocument.ActivePage.Nodes[^1].Id);
    }

    [Fact]
    public void RenameNode_TrimsCapsRejectsEmptyAndSupportsUndoRedo()
    {
        var doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.BlankFreeformA4);
        var shape = new ShapeNode(NodeId.New(), "أصلي", new RectMm(10, 10, 20, 20), ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.Black));
        var session = new DocumentSession(FreeformSceneOperations.AddNode(doc, shape));

        // Empty rejected
        Assert.False(session.ApplyCommand("فارغ", d => FreeformSceneOperations.RenameNode(d, shape.Id, "   ")));

        // Trimmed rename
        Assert.True(session.ApplyCommand("تسمية", d => FreeformSceneOperations.RenameNode(d, shape.Id, "  شعار الشركة  ")));
        Assert.Equal("شعار الشركة", session.CommittedDocument.ActivePage.Nodes.Single(n => n.Id == shape.Id).Name);

        // Undo & Redo
        Assert.True(session.Undo());
        Assert.Equal("أصلي", session.CommittedDocument.ActivePage.Nodes.Single(n => n.Id == shape.Id).Name);
        Assert.True(session.Redo());
        Assert.Equal("شعار الشركة", session.CommittedDocument.ActivePage.Nodes.Single(n => n.Id == shape.Id).Name);

        // 120-char clamp
        string longName = new string('أ', 150);
        Assert.True(session.ApplyCommand("طويل", d => FreeformSceneOperations.RenameNode(d, shape.Id, longName)));
        Assert.Equal(120, session.CommittedDocument.ActivePage.Nodes.Single(n => n.Id == shape.Id).Name.Length);
    }
}
