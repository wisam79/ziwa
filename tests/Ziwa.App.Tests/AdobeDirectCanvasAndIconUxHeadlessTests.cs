using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Application.Interaction;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class AdobeDirectCanvasAndIconUxHeadlessTests
{
    [AvaloniaFact]
    public void DirectCanvasHandles_LiveCornerRadiusDragAndReset_WorkOnImageAndRectangle()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            var host = InspectorUi.Visible<SkiaViewportHost>(window, "ViewportHost");

            // 1. ImageNode live corner radius drag + double-click reset
            ImageNode img = vm.ActivePage.Nodes.OfType<ImageNode>().First();
            vm.Session.SetSelection([img.Id]);
            InspectorUi.Layout(window);
            Assert.True(host.TryGetDirectNodeHandlePointsDip(out Point cornerDip, out _, out _));

            Point start = host.TranslatePoint(cornerDip, window)!.Value;
            Point end = new(start.X + 22, start.Y + 22);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            InspectorUi.Layout(window);

            ImageNode afterImgDrag = vm.ActivePage.Nodes.OfType<ImageNode>().First(n => n.Id == img.Id);
            Assert.True(afterImgDrag.CornerRadiusMm > img.CornerRadiusMm + 2.0,
                $"Expected image corner radius to grow: before={img.CornerRadiusMm:0.##}, after={afterImgDrag.CornerRadiusMm:0.##}");

            Assert.True(host.TryGetDirectNodeHandlePointsDip(out Point draggedCornerDip, out _, out _));
            Point resetPt = host.TranslatePoint(draggedCornerDip, window)!.Value;
            window.MouseDown(resetPt, MouseButton.Left);
            window.MouseUp(resetPt, MouseButton.Left);
            window.MouseDown(resetPt, MouseButton.Left);
            window.MouseUp(resetPt, MouseButton.Left);
            InspectorUi.Layout(window);
            Assert.Equal(0.0, vm.ActivePage.Nodes.OfType<ImageNode>().First(n => n.Id == img.Id).CornerRadiusMm, 2);

            // 2. Rectangle ShapeNode live corner radius drag
            vm.AddRectangleShapeCommand.Execute(null);
            ShapeNode rect = Assert.IsType<ShapeNode>(vm.ActivePage.Nodes.First(n => n.Id == vm.Session.SelectedNodeIds[0]));
            InspectorUi.Layout(window);
            Assert.True(host.TryGetDirectNodeHandlePointsDip(out Point rectCornerDip, out _, out _));

            Point rStart = host.TranslatePoint(rectCornerDip, window)!.Value;
            Point rEnd = new(rStart.X + 20, rStart.Y + 20);
            window.MouseDown(rStart, MouseButton.Left);
            window.MouseMove(rEnd, RawInputModifiers.LeftMouseButton);
            window.MouseUp(rEnd, MouseButton.Left);
            InspectorUi.Layout(window);

            ShapeNode afterRect = vm.ActivePage.Nodes.OfType<ShapeNode>().First(n => n.Id == rect.Id);
            Assert.True(afterRect.Radii.TopLeft > 3.0, $"Expected rectangle radius > 3mm, got {afterRect.Radii.TopLeft:0.##}");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DirectCanvas_CtrlDragDuplicatesFreeformNodeInSingleUndoStep()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            var host = InspectorUi.Visible<SkiaViewportHost>(window, "ViewportHost");

            vm.AddRectangleShapeCommand.Execute(null);
            ShapeNode original = Assert.IsType<ShapeNode>(vm.ActivePage.Nodes.First(n => n.Id == vm.Session.SelectedNodeIds[0]));
            int countBefore = vm.ActivePage.Nodes.Length;
            int undoBefore = vm.Session.UndoCount;
            InspectorUi.Layout(window);

            (double cxDip, double cyDip) = host.Viewport.PageMmToDip(original.BoundsMm.CenterX, original.BoundsMm.CenterY);
            Point start = host.TranslatePoint(new Point(cxDip, cyDip), window)!.Value;
            Point end = new(start.X + 50, start.Y + 35);

            window.MouseDown(start, MouseButton.Left, RawInputModifiers.Control);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton | RawInputModifiers.Control);
            window.MouseUp(end, MouseButton.Left, RawInputModifiers.Control);
            InspectorUi.Layout(window);

            Assert.Equal(countBefore + 1, vm.ActivePage.Nodes.Length);
            Assert.Equal(undoBefore + 1, vm.Session.UndoCount);
            NodeId cloneId = Assert.Single(vm.Session.SelectedNodeIds);
            Assert.NotEqual(original.Id, cloneId);
            SceneNode clone = vm.ActivePage.Nodes.First(n => n.Id == cloneId);
            Assert.True(clone.BoundsMm.X > original.BoundsMm.X + 8.0);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DirectCanvas_OversetBadgeClickFitsTextAndCurveBendHandleBendsArc()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            var host = InspectorUi.Visible<SkiaViewportHost>(window, "ViewportHost");

            // 1. Overset [+] badge click expands overflowing TextNode directly on canvas
            vm.AddHeadingTextCommand.Execute(null);
            NodeId txtId = Assert.Single(vm.Session.SelectedNodeIds);
            vm.Session.ApplyCommand("تضييق إطار نص تجريبي", doc =>
            {
                TextNode t = doc.ActivePage.Nodes.OfType<TextNode>().First(n => n.Id == txtId);
                return FreeformSceneOperations.UpdateTextNodeContent(
                    FreeformSceneOperations.UpdateTextNodeStyle(doc, txtId, wrapToFrame: true),
                    txtId,
                    "نص طويل جداً للاختبار داخل إطار صغير يحتاج إلى توسيع مباشر من شارة الفائض الحمراء");
            });
            vm.Session.ApplyCommand("تصغير الإطار", doc =>
                FreeformSceneOperations.SetNodeTransform(doc, txtId, new RectMm(40, 40, 32, 8)));
            InspectorUi.Layout(window);

            double heightBefore = vm.ActivePage.Nodes.OfType<TextNode>().First(n => n.Id == txtId).BoundsMm.Height;
            Assert.True(host.TryGetDirectNodeHandlePointsDip(out _, out _, out Point oversetDip));
            Point badgePt = host.TranslatePoint(oversetDip, window)!.Value;
            window.MouseDown(badgePt, MouseButton.Left);
            window.MouseUp(badgePt, MouseButton.Left);
            InspectorUi.Layout(window);

            double heightAfter = vm.ActivePage.Nodes.OfType<TextNode>().First(n => n.Id == txtId).BoundsMm.Height;
            Assert.True(heightAfter > heightBefore + 2.0, $"Expected frame height to grow: before={heightBefore:0.##}, after={heightAfter:0.##}");

            // 2. Curved text apex bend diamond drag adjusts BendFactor
            vm.AddCurvedSealCommand.Execute(null);
            NodeId curveId = Assert.Single(vm.Session.SelectedNodeIds);
            vm.Session.ApplyCommand("تفعيل قوس علوي", doc =>
                FreeformSceneOperations.UpdateTextNodeStyle(doc, curveId, curveKind: TextCurveKind.ArcUp, curveBendFactor: 0.55));
            InspectorUi.Layout(window);

            Assert.True(host.TryGetDirectNodeHandlePointsDip(out _, out Point bendDip, out _));
            Point bendStart = host.TranslatePoint(bendDip, window)!.Value;
            Point bendEnd = new(bendStart.X, bendStart.Y - 22);
            window.MouseDown(bendStart, MouseButton.Left);
            window.MouseMove(bendEnd, RawInputModifiers.LeftMouseButton);
            window.MouseUp(bendEnd, MouseButton.Left);
            InspectorUi.Layout(window);

            TextNode curvedAfter = vm.ActivePage.Nodes.OfType<TextNode>().First(n => n.Id == curveId);
            Assert.True(curvedAfter.Curve!.BendFactor > 0.65,
                $"Expected BendFactor > 0.65 after upward drag, got {curvedAfter.Curve.BendFactor:0.##}");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task LiveAutoApplyAndDeclutteredIconInspector_WorkWithoutApplyButtonsAndBottomQuickBarLeavesTopSlotsClear()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-adobe-ux-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(tempRoot), useShowcaseDocument: true);
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
            try
            {
                window.Show();
                InspectorUi.Layout(window);

                // Redundant Apply buttons are gone
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b =>
                    b.Name is "ApplyNumericTransformButton" or "ApplyShapeStyleButton" or "ApplySlotStyleButton");

                // Bottom-center QuickBar leaves top-row collage slot 0 Move handle unobstructed at 1280x820
                await vm.StartCreativeCollageSheetCommand.ExecuteAsync(null);
                SlotId slot0Id = vm.ActivePage.CollageLayout!.Slots[0].Id;
                vm.Session.SelectCollageSlot(slot0Id);
                InspectorUi.Layout(window);

                var bar = InspectorUi.Visible<Border>(window, "ContextualQuickBar");
                var host = InspectorUi.Visible<SkiaViewportHost>(window, "ViewportHost");
                Assert.True(host.TryGetSelectedSlotHandlePointsDip(out Point moveDip, out _, out _));
                Point moveWin = host.TranslatePoint(moveDip, window)!.Value;
                Rect qbBounds = InspectorUi.BoundsIn(bar, window);
                Assert.False(qbBounds.Contains(moveWin), $"Bottom QuickBar {qbBounds} must not cover top-row Slot 0 handle {moveWin}");

                // Live auto-apply for transform & shape properties without clicking any Apply button
                vm.AddRectangleShapeCommand.Execute(null);
                NodeId shapeId = Assert.Single(vm.Session.SelectedNodeIds);
                InspectorUi.Layout(window);

                vm.SelectedNodeXMm = 64.0;
                vm.SelectedShapeStrokeWidthMm = 3.5;
                vm.SelectedShapeCornerRadiusMm = 8.0;

                ShapeNode updatedShape = Assert.IsType<ShapeNode>(vm.ActivePage.Nodes.First(n => n.Id == shapeId));
                Assert.Equal(64.0, updatedShape.BoundsMm.X, 1);
                Assert.Equal(3.5, updatedShape.Stroke!.WidthMm, 1);
                Assert.Equal(8.0, updatedShape.Radii.TopLeft, 1);

                // QuickBar shape popover exists on bottom-center bar
                Assert.NotNull(InspectorUi.Visible<Button>(bar, "QuickShapeStyleButton"));
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
