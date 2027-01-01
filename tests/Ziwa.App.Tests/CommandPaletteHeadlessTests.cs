using System.Collections.Immutable;
using Avalonia.Automation;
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
using Ziwa.Application.Commands;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Models;

namespace Ziwa.App.Tests;

public sealed class CommandPaletteHeadlessTests
{
    [AvaloniaFact]
    public async Task ExactSaveShortcut_OutranksExecutableUngroup_AndSavesTheGroup()
    {
        var root = Directory.CreateTempSubdirectory("ziwa-palette-save-");
        try
        {
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(root.FullName), useShowcaseDocument: true);
            var vm = services.GetRequiredService<MainWindowViewModel>();
            var store = services.GetRequiredService<IProjectStore>();
            string path = Path.Combine(root.FullName, "palette.ziwa");
            await store.SaveAsync(path, services.GetRequiredService<IProjectAssetStore>().Capture(vm.Document));
            Assert.True(await services.GetRequiredService<ProjectWorkspace>().OpenAsync(path));
            vm.Session.SetSelection(vm.ActivePage.Nodes.Where(n => !n.IsLocked && n.IsVisible).Take(2).Select(n => n.Id).ToImmutableArray());
            await vm.GroupCommand.ExecuteAsync(null);
            var group = Assert.Single(vm.Session.SelectedNodeIds);
            Assert.True(vm.CanUngroup);
            Assert.True(vm.HasUnsavedChanges);

            var window = new MainWindow { DataContext = vm };
            try
            {
                var (search, results) = OpenPalette(window);
                foreach (string query in new[] { "Ctrl+S", "ctrl + s" })
                {
                    Press(window, PhysicalKey.A, RawInputModifiers.Control);
                    window.KeyTextInput(query);
                    InspectorUi.Layout(window);
                    Assert.True(search.IsFocused);
                    Assert.Equal("file.saveProject", Assert.IsType<CommandDefinition>(results.SelectedItem).Id.Value);
                    Assert.True(Assert.IsType<ListBoxItem>(results.ContainerFromIndex(0)).IsSelected);
                    Assert.Contains(vm.FilteredCommands.Skip(1), c => c.Id.Value == "arrange.ungroup" && c.CanExecute());
                }

                Press(window, PhysicalKey.Enter);
                await vm.ExecutePaletteCommandCommand.ExecutionTask!;
                Assert.False(vm.IsCommandPaletteOpen);
                Assert.False(vm.HasUnsavedChanges);
                Assert.Equal(group, Assert.Single(vm.Session.SelectedNodeIds));
                Assert.Contains((await store.LoadAsync(path)).Document.ActivePage.Nodes, n => n is GroupNode && n.Id == group);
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

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SecondResult_RunsOnlyThatCommand_ByArrowAndEnterOrSingleClick(bool click)
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 1360, Height = 860 };
        try
        {
            var (search, results) = OpenPalette(window);
            window.KeyTextInput("أصولي");
            InspectorUi.Layout(window);
            Assert.Equal(new[] { "brand.insertLogo", "brand.insertPhrase" }, vm.FilteredCommands.Select(c => c.Id.Value));
            var first = Assert.IsType<ListBoxItem>(results.ContainerFromIndex(0));
            var second = Assert.IsType<ListBoxItem>(results.ContainerFromIndex(1));
            Assert.True(first.IsSelected);
            var before = vm.ActivePage.Nodes;
            if (click)
            {
                InspectorUi.Click(window, second);
            }
            else
            {
                Press(window, PhysicalKey.ArrowDown);
                Assert.True(second.IsSelected);
                Assert.True(search.IsFocused);
                Press(window, PhysicalKey.ArrowUp);
                Assert.True(first.IsSelected);
                Press(window, PhysicalKey.ArrowDown);
                Press(window, PhysicalKey.ArrowDown);
                Assert.True(second.IsSelected);
                Assert.True(search.IsFocused);
                Press(window, PhysicalKey.Enter);
            }

            Assert.False(vm.IsCommandPaletteOpen);
            var added = Assert.Single(vm.ActivePage.Nodes.Except(before));
            Assert.Equal("عبارة الهوية", Assert.IsType<TextNode>(added).Name);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PageKeys_KeepSelectionVisibleAndFocusInOriginalArabicQuery()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
        try
        {
            var (search, results) = OpenPalette(window);
            var scroller = InspectorUi.Visible<ScrollViewer>(results);
            void Navigate(PhysicalKey key)
            {
                Press(window, key);
                InspectorUi.Layout(window);
                Assert.True(search.IsFocused);
                var row = Assert.IsType<ListBoxItem>(results.ContainerFromIndex(results.SelectedIndex));
                var bounds = InspectorUi.BoundsIn(row, scroller);
                Assert.InRange(bounds.Top, -1, scroller.Bounds.Height);
                Assert.InRange(bounds.Bottom, 0, scroller.Bounds.Height + 1);
            }

            Navigate(PhysicalKey.PageDown);
            int firstPage = results.SelectedIndex;
            Assert.True(firstPage > 1);
            Navigate(PhysicalKey.PageDown);
            Assert.True(results.SelectedIndex > firstPage);
            Assert.True(scroller.Offset.Y > 0);
            Navigate(PhysicalKey.PageUp);
            Assert.InRange(results.SelectedIndex, 0, firstPage + 1);

            const string category = "ٱُصُـولِي";
            window.KeyTextInput(category);
            InspectorUi.Layout(window);
            Assert.Equal(new[] { "brand.insertLogo", "brand.insertPhrase" }, vm.FilteredCommands.Select(c => c.Id.Value));
            Navigate(PhysicalKey.PageDown);
            Assert.Equal(1, results.SelectedIndex);
            Navigate(PhysicalKey.PageUp);
            Assert.Equal(0, results.SelectedIndex);
            Assert.Equal(category, search.Text);

            search.SelectAll();
            const string title = "ادْرَاج عـبارة الاستوديو";
            window.KeyTextInput(title);
            InspectorUi.Layout(window);
            Assert.Equal(title, vm.CommandSearchQuery);
            var result = Assert.Single(vm.FilteredCommands);
            Assert.Equal("إدراج عبارة الاستوديو (هويتي)", result.TitleAr);
            string description = Assert.IsType<string>(AutomationProperties.GetHelpText(search));
            Assert.Contains(result.TitleAr, description);
            Assert.Contains("أصولي", description);
            Assert.EndsWith("، متاح", description);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void NavigationScrollsIntoView_ThenEmptyAndUnavailableResultsKeepSearchFocus()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
        try
        {
            vm.Session.ClearSelection();
            var (search, results) = OpenPalette(window);
            var document = vm.Document;
            for (int i = 0; i < 15; i++)
            {
                Press(window, PhysicalKey.ArrowDown);
            }
            InspectorUi.Layout(window);
            Assert.Equal(15, results.SelectedIndex);
            Assert.True(search.IsFocused);
            var scroller = InspectorUi.Visible<ScrollViewer>(results);
            Assert.True(scroller.Offset.Y > 0);
            var row = Assert.IsType<ListBoxItem>(results.ContainerFromIndex(15));
            var bounds = InspectorUi.BoundsIn(row, scroller);
            Assert.InRange(bounds.Top, -1, scroller.Bounds.Height);
            Assert.InRange(bounds.Bottom, 0, scroller.Bounds.Height + 1);

            window.KeyTextInput("no-such-command");
            Press(window, PhysicalKey.ArrowUp);
            Press(window, PhysicalKey.ArrowDown);
            Press(window, PhysicalKey.PageUp);
            Press(window, PhysicalKey.PageDown);
            Press(window, PhysicalKey.Enter);
            Assert.Null(results.SelectedItem);
            Assert.True(vm.IsCommandPaletteOpen);
            Assert.True(search.IsFocused);
            Assert.Equal("no-such-command", search.Text);

            Press(window, PhysicalKey.A, RawInputModifiers.Control);
            window.KeyTextInput("Delete");
            InspectorUi.Layout(window);
            var unavailable = Assert.IsType<ListBoxItem>(results.ContainerFromIndex(0));
            Assert.True(unavailable.IsSelected);
            string description = Assert.IsType<string>(AutomationProperties.GetHelpText(unavailable));
            Assert.Contains("تحرير", description);
            Assert.Contains("Delete", description);
            Assert.Contains("غير متاح", description);
            Assert.Equal(description, AutomationProperties.GetHelpText(search));
            Assert.Equal(description, ToolTip.GetTip(unavailable));
            var label = Assert.Single(unavailable.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "غير متاح");
            Press(window, PhysicalKey.Enter);
            InspectorUi.Layout(window);
            Assert.Equal("غير متاح الآن", label.Text);
            Assert.True(search.IsFocused);
            Assert.True(vm.IsCommandPaletteOpen);
            Assert.Equal("Delete", search.Text);

            search.SelectAll();
            window.KeyTextInput("حذف التحديد");
            InspectorUi.Layout(window);
            unavailable = Assert.IsType<ListBoxItem>(results.ContainerFromIndex(0));
            Assert.Contains(unavailable.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "غير متاح");
            InspectorUi.Click(window, unavailable);
            Assert.Contains(unavailable.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "غير متاح الآن");
            Assert.True(vm.IsCommandPaletteOpen);
            Assert.Equal("حذف التحديد", search.Text);
            Assert.True(search.IsFocused);
            Assert.Same(document, vm.Document);
        }
        finally
        {
            window.Close();
        }
    }

    private static (TextBox Search, ListBox Results) OpenPalette(Window window)
    {
        window.Show();
        InspectorUi.Layout(window);
        Assert.True(InspectorUi.Visible<SkiaViewportHost>(window).Focus());
        Press(window, PhysicalKey.K, RawInputModifiers.Control);
        InspectorUi.Layout(window);
        var search = InspectorUi.Visible<TextBox>(window, "CommandSearchTextBox");
        Assert.True(search.IsFocused);
        return (search, InspectorUi.Visible<ListBox>(window, "CommandResults"));
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
    }
}
