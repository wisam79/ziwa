using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Inspector;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using static Ziwa.App.Tests.InspectorUi;

namespace Ziwa.App.Tests;

public sealed class LayerSearchHeadlessTests
{
    [AvaloniaFact]
    public void ContentOnlyHit_ShowsOriginalExcerptAndRevealsTheHiddenLayerById()
    {
        WithLayers((window, vm, layers) =>
        {
            const string word = "مُسْـتَنَد آخَر";
            const string contentQuery = "مستند اخر";
            string context = string.Concat(Enumerable.Repeat("مُقَدِّمَة طويلة ", 24));
            var target = vm.ActivePage.Nodes.OfType<TextNode>().First() with
            {
                Name = "عُـنْوَان أَوَّل",
                Text = context + word + context,
                IsVisible = false,
                IsLocked = true,
            };
            var twin = target with { Id = NodeId.New(), Text = "ملاحظة أخرى", IsVisible = true, IsLocked = false };
            var shape = vm.ActivePage.Nodes.OfType<ShapeNode>().First();
            var page = vm.ActivePage with { Nodes = [target, shape, twin] };
            var before = vm.Document with { Pages = [page] };
            vm.Session.ReplaceDocument(before);
            vm.Session.SetSelection([shape.Id]);
            vm.Session.ApplyCommand("تعديل عنوان", doc => doc with { Title = "عنوان مؤقت" });
            Assert.True(vm.Session.Undo()); // A pending redo must survive filtering, not just an empty history.
            Layout(window);

            var box = Visible<TextBox>(layers, "LayerSearchBox");
            var list = Visible<ItemsControl>(layers, "LayersListControl");
            var badge = Visible<TextBlock>(layers, "LayerCountBadge");
            NodeId[] RowIds() => list.Items.Cast<SceneLayerItemViewModel>().Select(r => r.Id).ToArray();
            Button Action(ICommand command) => Assert.Single(list.GetVisualDescendants().OfType<Button>(), b => b.Command == command);

            TypeQuery(window, box, "عنوان اول");
            Assert.Equal(new[] { twin.Id, target.Id }, RowIds());
            Assert.All(list.Items.Cast<SceneLayerItemViewModel>(), row => Assert.Equal(target.Name, row.Name));
            Assert.Equal("2 / 3", badge.Text);
            Assert.DoesNotContain(list.GetVisualDescendants().OfType<TextBlock>(), t => t.Name == "LayerMatchSnippet" && t.IsEffectivelyVisible);
            TypeQuery(window, box, "شَـكْل");
            Assert.Equal(shape.Id, Assert.Single(RowIds()));
            Click(window, Visible<Button>(layers, "ClearLayerSearchButton"));
            Assert.True(string.IsNullOrEmpty(box.Text));
            Assert.Equal(new[] { twin.Id, shape.Id, target.Id }, RowIds());

            TypeQuery(window, box, contentQuery);
            Assert.Equal(target.Id, Assert.Single(RowIds()));
            Assert.Equal("1 / 3", badge.Text);
            string excerpt = Assert.IsType<string>(Visible<TextBlock>(list, "LayerMatchSnippet").Text);
            Assert.Contains(word, excerpt);
            Assert.StartsWith("…", excerpt);
            Assert.EndsWith("…", excerpt);
            Assert.True(excerpt.Length < 80);
            Assert.Same(before, vm.Document);
            Assert.Equal(shape.Id, Assert.Single(vm.Session.SelectedNodeIds));
            Assert.Equal((0, 1), (vm.Session.UndoCount, vm.Session.RedoCount));

            Assert.False(Action(vm.SelectLayerCommand).IsEffectivelyEnabled);
            Click(window, Action(vm.ToggleLayerVisibilityCommand));
            Assert.Equal(target with { IsVisible = true }, vm.ActivePage.Nodes[0]);
            Assert.False(Action(vm.SelectLayerCommand).IsEffectivelyEnabled);
            Click(window, Action(vm.ToggleLayerLockCommand));
            Assert.Equal(target with { IsVisible = true, IsLocked = false }, vm.ActivePage.Nodes[0]);
            Assert.Same(twin, vm.ActivePage.Nodes[2]);
            Assert.Equal(contentQuery, box.Text);
            Assert.Equal(shape.Id, Assert.Single(vm.Session.SelectedNodeIds));
            Assert.Equal(2, vm.Session.UndoCount);
            Click(window, Action(vm.SelectLayerCommand));
            Assert.Equal(target.Id, Assert.Single(vm.Session.SelectedNodeIds));
            Assert.Equal(2, vm.Session.UndoCount);
        });
    }

    [AvaloniaFact]
    public void EmptyStatesAndCounts_TrackQueryPageAndProjectReplacement()
    {
        WithLayers((window, vm, layers) =>
        {
            var page = vm.ActivePage;
            var blank = page with { Id = PageId.New(), Nodes = [] };
            vm.Session.ReplaceDocument(vm.Document with { Pages = [page, blank] });
            Layout(window);
            var box = Visible<TextBox>(layers, "LayerSearchBox");
            var badge = Visible<TextBlock>(layers, "LayerCountBadge");
            var list = Visible<ItemsControl>(layers, "LayersListControl");
            var empty = layers.FindControl<TextBlock>("EmptyLayersMessage")!;
            var noMatch = layers.FindControl<TextBlock>("NoLayerMatchesMessage")!;

            TypeQuery(window, box, "   ");
            Assert.Equal(page.Nodes.Length, list.Items.Count);
            Assert.False(empty.IsEffectivelyVisible || noMatch.IsEffectivelyVisible);
            TypeQuery(window, box, "absent-9876");
            Assert.Equal($"0 / {page.Nodes.Length}", badge.Text);
            Assert.Empty(list.Items);
            Assert.True(noMatch.IsEffectivelyVisible);
            Assert.False(empty.IsEffectivelyVisible);
            Assert.Equal(0, vm.Session.UndoCount);

            var pageTab = Assert.Single(window.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible &&
                b.Classes.Contains("pageTab") && b.DataContext is PageTabItemViewModel tab && tab.Id == blank.Id);
            Click(window, pageTab);
            Assert.Equal(blank.Id, vm.ActivePage.Id);
            Assert.True(string.IsNullOrEmpty(box.Text));
            Assert.Equal("0 / 0", badge.Text);
            TypeQuery(window, box, "absent-9876");
            Assert.True(empty.IsEffectivelyVisible);
            Assert.False(noMatch.IsEffectivelyVisible);

            // A replacement can reuse the active page ID (e.g. reopening a saved copy).
            var replacement = blank with { Nodes = [page.Nodes[0]] };
            vm.Session.ReplaceDocument(vm.Document with { Id = DocumentId.New(), Pages = [replacement], ActivePageIndex = 0 });
            Layout(window);
            Assert.True(string.IsNullOrEmpty(box.Text));
            Assert.Equal("1 / 1", badge.Text);
            Assert.False(empty.IsEffectivelyVisible || noMatch.IsEffectivelyVisible);
            Assert.Equal(page.Nodes[0].Id, Assert.Single(list.Items.Cast<SceneLayerItemViewModel>()).Id);
        });
    }

    [AvaloniaFact]
    public void ScrollingRows_LeavesSearchAndCountInPlace()
    {
        WithLayers((window, vm, layers) =>
        {
            var shape = vm.ActivePage.Nodes.OfType<ShapeNode>().First();
            var page = vm.ActivePage with { Nodes = [.. Enumerable.Range(1, 30).Select(i => shape with { Id = NodeId.New(), Name = $"طبقة {i}" })] };
            vm.Session.ReplaceDocument(vm.Document with { Pages = [page] });
            Layout(window);
            var box = Visible<TextBox>(layers, "LayerSearchBox");
            TypeQuery(window, box, "شكل");
            var badge = Visible<TextBlock>(layers, "LayerCountBadge");
            var scroll = Visible<ScrollViewer>(layers, "LayerRowsScroller");
            Rect searchBounds = BoundsIn(box, window), badgeBounds = BoundsIn(badge, window);
            Assert.True(searchBounds.Bottom <= BoundsIn(scroll, window).Top);
            scroll.ScrollToEnd();
            Layout(window);
            Assert.True(scroll.Offset.Y > 0);
            Assert.Equal(searchBounds, BoundsIn(box, window));
            Assert.Equal(badgeBounds, BoundsIn(badge, window));
            var lockButton = Assert.Single(layers.GetVisualDescendants().OfType<Button>(), b =>
                b.Command == vm.ToggleLayerLockCommand && b.CommandParameter is SceneLayerItemViewModel row && row.Id == page.Nodes[0].Id);
            // Commit the scrolled viewport to the headless compositor before pointer hit testing.
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Click(window, lockButton);
            Assert.True(vm.ActivePage.Nodes[0].IsLocked);
            TypeQuery(window, box, "طبقة 30");
            Assert.Equal("1 / 30", badge.Text);
        });
    }

    private static void TypeQuery(Window window, TextBox box, string query)
    {
        Click(window, box);
        box.SelectAll();
        window.KeyTextInput(query);
        Layout(window);
        Assert.Equal(query, box.Text);
    }

    private static void WithLayers(Action<MainWindow, MainWindowViewModel, InspectorLayersView> verify)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("ziwa-layer-search-");
        try
        {
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(root.FullName), useShowcaseDocument: true);
            var vm = services.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
            try
            {
                window.Show();
                Layout(window);
                Click(window, Visible<TabItem>(window, "LayersTab"));
                verify(window, vm, Visible<InspectorLayersView>(window));
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
