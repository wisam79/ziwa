using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Inspector;
using Ziwa.App.Views.Workspace;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class ContextualJustInTimeUxHeadlessTests
{
    [AvaloniaFact]
    public void EmptyCanvasQuickStart_AppearsOnlyOnBlankFreeformPage_AndDisappearsAfterInsert()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var quickStart = Assert.Single(window.GetVisualDescendants().OfType<EmptyCanvasQuickStartView>());
            Assert.True(vm.IsEmptyFreeformPageActionBarVisible);
            Assert.True(quickStart.IsEffectivelyVisible);

            var shape = new ShapeNode(
                NodeId.New(),
                "مربع",
                new RectMm(20, 20, 40, 40),
                ShapeKind.Rectangle,
                new SolidShapeFill(ColorRgba.Black));
            vm.Session.ApplyCommand("Add", doc => FreeformSceneOperations.AddNode(doc, shape));
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.IsEmptyFreeformPageActionBarVisible);
            Assert.False(quickStart.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SelectingTwoShapes_SurfacesPathfinderInQuickBar_AutoSelectsTab_AndRanksPaletteTop()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        try
        {
            window.Show();
            var a = new ShapeNode(NodeId.New(), "A", new RectMm(10, 10, 30, 30), ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.Black));
            var b = new ShapeNode(NodeId.New(), "B", new RectMm(25, 10, 30, 30), ShapeKind.Ellipse, new SolidShapeFill(ColorRgba.Black));
            vm.Session.ApplyCommand("Add two", doc => FreeformSceneOperations.AddNode(FreeformSceneOperations.AddNode(doc, a), b));
            vm.Session.SetSelection([a.Id, b.Id]);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.CanPerformShapeBoolean);
            var pathfinderBtn = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "QuickPathfinderButton");
            Assert.True(pathfinderBtn.IsEffectivelyVisible);

            var inspectorProps = window.GetVisualDescendants().OfType<InspectorPropertiesView>().Single();
            var tabs = inspectorProps.FindControl<TabControl>("PropertiesTabs")!;
            Assert.Equal("SelectionActionsTab", (tabs.SelectedItem as TabItem)?.Name);

            vm.ToggleCommandPaletteCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.StartsWith("shape.boolean.", vm.FilteredCommands[0].Id.Value, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void F2OnText_OpensInlineEditor_AndHighlightShowsInlineRichStyleBar()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        try
        {
            window.Show();
            var text = new TextNode(NodeId.New(), "عنوان", new RectMm(20, 20, 100, 20), "تصميم رائع جداً", "Cairo", 18, 400, ColorRgba.Black);
            vm.Session.ApplyCommand("Add text", doc => FreeformSceneOperations.AddNode(doc, text));
            vm.Session.SetSelection([text.Id]);
            Dispatcher.UIThread.RunJobs();

            // Status bar shows live single-element dimensions
            var metrics = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "StatusSelectionMetricsLabel");
            Assert.True(metrics.IsEffectivelyVisible);
            Assert.Contains("100×20 mm", metrics.Text);

            var viewport = window.FindControl<SkiaViewportHost>("ViewportHost")!;
            Assert.True(viewport.Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.F2, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.IsInlineTextEditOpen);
            var textBox = window.FindControl<TextBox>("InlineCanvasTextBox")!;
            var styleBar = Assert.Single(window.GetVisualDescendants().OfType<InlineTextStyleBarView>());

            textBox.Focus();
            textBox.SelectionStart = 6;
            textBox.SelectionEnd = 10; // "رائع"
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.CanStyleInlineSelection);
            Assert.True(styleBar.IsEffectivelyVisible);

            vm.RichRunColor = Colors.Red;
            vm.ApplyInlineSelectionStyleCommand.Execute("color");
            vm.ApplyInlineSelectionStyleCommand.Execute("bold");
            Dispatcher.UIThread.RunJobs();

            Assert.False(Assert.IsType<TextNode>(vm.ActivePage.Nodes.Single(n => n.Id == text.Id)).HasRichStyleRuns);
            Assert.True(vm.InlinePreviewText!.HasRichStyleRuns);
            vm.CommitInlineTextEditCommand.Execute(null);
            TextNode updated = Assert.IsType<TextNode>(vm.ActivePage.Nodes.Single(n => n.Id == text.Id));
            Assert.True(updated.HasRichStyleRuns);
            Assert.Equal(6, updated.StyleRuns[0].StartIndex);
            Assert.Equal(4, updated.StyleRuns[0].Length);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SelectingImage_ExpandsLocalAiToolsByDefault()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        try
        {
            window.Show();
            ImageNode img = vm.ActivePage.Nodes.OfType<ImageNode>().First();
            vm.Session.SetSelection([img.Id]);
            Dispatcher.UIThread.RunJobs();

            var inspectorProps = window.GetVisualDescendants().OfType<InspectorPropertiesView>().Single();
            InspectorUi.SelectPropertiesTab(inspectorProps, "AiToolsTab");
            Dispatcher.UIThread.RunJobs();

            var offlineCard = window.GetVisualDescendants().OfType<Expander>().First(e => e.Name == "OfflineAiCard");
            Assert.True(offlineCard.IsExpanded);
        }
        finally
        {
            window.Close();
        }
    }
}
