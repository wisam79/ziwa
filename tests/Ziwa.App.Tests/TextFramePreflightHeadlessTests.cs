using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class TextFramePreflightHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverflowWarning_SelectsItsFrameAndClearsWhenTextFits(bool grouped)
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
        try
        {
            var frame = vm.ActivePage.Nodes.OfType<TextNode>().First() with
            {
                Name = "أسعار الطباعة",
                Text = "السعر ٣٥ ديناراً\nطباعة 300 DPI",
                BoundsMm = new RectMm(12, 12, 24, 2),
                FontSizePt = 12,
                WrapToFrame = true,
            };
            var free = frame with { Id = NodeId.New(), WrapToFrame = false };
            var hidden = frame with { Id = NodeId.New(), IsVisible = false };
            var groupId = NodeId.New();
            SceneNode Layer(TextNode text) => grouped ? new GroupNode(groupId, "مجموعة", text.BoundsMm, [text]) : text;
            var page = vm.ActivePage with { Nodes = [Layer(frame), free, hidden] };
            vm.Session.ReplaceDocument(vm.Document with { Pages = [page], ActivePageIndex = 0 });
            window.Show();
            InspectorUi.Layout(window);
            var issue = Assert.Single(vm.PreflightIssues, i => i.Kind == PreflightIssueKind.TextFrameOverflow);
            Assert.Equal(frame.Id, issue.NodeId);
            Assert.Contains(frame.Name, issue.MessageAr);
            InspectorUi.Click(window, InspectorUi.Visible<Button>(window, "InspectorWarningsButton"));
            var link = Assert.Single(window.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && Equals(b.CommandParameter, issue));
            InspectorUi.Click(window, link);
            Assert.Equal(grouped ? groupId : frame.Id, Assert.Single(vm.Session.SelectedNodeIds));

            var resized = frame with { BoundsMm = new RectMm(12, 12, 150, 50) };
            vm.Session.ApplyCommand("توسيع الفقرة", doc => doc with { Pages = [page with { Nodes = [Layer(resized), free, hidden] }] });
            Assert.DoesNotContain(vm.PreflightIssues, i => i.Kind == PreflightIssueKind.TextFrameOverflow);
            var layer = vm.ActivePage.Nodes[0];
            var content = layer is GroupNode group ? Assert.Single(group.Children) : layer;
            Assert.Equal(frame.Text, Assert.IsType<TextNode>(content).Text);
        }
        finally
        {
            window.Close();
        }
    }
}
