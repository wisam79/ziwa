using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Inspector;
using Ziwa.App.Views.Workspace;
using Ziwa.Application.Persistence;

namespace Ziwa.App.Tests;

public sealed class WorkspaceModeSeparationHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(960, 640, false)]
    [InlineData(960, 640, true)]
    [InlineData(1360, 860, false)]
    [InlineData(1360, 860, true)]
    public void ModeSwitcherAndRailAndInspector_SeparateFreeformAndCollageCleanly(int width, int height, bool dark)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-mode-sep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var app = global::Avalonia.Application.Current!;
        ThemeVariant? previousTheme = app.RequestedThemeVariant;
        try
        {
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(
                storageOptions: new ProjectStorageOptions(tempRoot));
            MainWindowViewModel vm = services.GetRequiredService<MainWindowViewModel>();
            vm.IsDarkTheme = dark;
            var window = new MainWindow { DataContext = vm, Width = width, Height = height };
            try
            {
                window.Show();
                InspectorUi.Layout(window);

                WindowTitleBarView titleBar = InspectorUi.Visible<WindowTitleBarView>(window, "WindowTitleBarRegion");
                Button freeformBtn = InspectorUi.Visible<Button>(titleBar, "FreeformModeSwitchButton");
                Button collageBtn = InspectorUi.Visible<Button>(titleBar, "CollageModeSwitchButton");
                Rect freeBounds = InspectorUi.BoundsIn(freeformBtn, titleBar);
                Rect collageBounds = InspectorUi.BoundsIn(collageBtn, titleBar);
                Assert.False(freeBounds.Intersects(collageBounds));
                Assert.True(new Rect(0, 0, titleBar.Bounds.Width + 1, titleBar.Bounds.Height + 1).Contains(freeBounds));
                Assert.True(new Rect(0, 0, titleBar.Bounds.Width + 1, titleBar.Bounds.Height + 1).Contains(collageBounds));

                Assert.True(vm.IsFreeformMode);
                Assert.Contains("active", freeformBtn.Classes);
                Assert.DoesNotContain("active", collageBtn.Classes);
                Assert.Equal("طبقات", vm.LayersTabHeaderText);
                Assert.Equal("صفحة", vm.PageTabHeaderText);

                WorkspaceRailView rail = InspectorUi.Visible<WorkspaceRailView>(window, "WorkspaceRailRegion");
                Assert.True(InspectorUi.Visible<StackPanel>(rail, "FreeformRailTools").IsVisible);
                Assert.False(rail.FindControl<StackPanel>("CollageRailTools")!.IsVisible);

                // Switch to Collage mode via the title bar segmented switcher
                InspectorUi.Click(window, collageBtn);
                Assert.True(vm.IsCollageMode);
                Assert.Contains("active", collageBtn.Classes);
                Assert.DoesNotContain("active", freeformBtn.Classes);
                Assert.Equal("خانات", vm.LayersTabHeaderText);
                Assert.Equal("الكولاج", vm.PageTabHeaderText);
                Assert.False(rail.FindControl<StackPanel>("FreeformRailTools")!.IsVisible);
                Assert.True(InspectorUi.Visible<StackPanel>(rail, "CollageRailTools").IsVisible);

                // Customize grid to 3x4, switch back to Freeform, then return to Collage -> grid remembered!
                vm.CollageRowsInput = 3;
                vm.CollageColumnsInput = 4;
                vm.ApplyCollageGridAdjustmentsCommand.Execute(null);
                InspectorUi.Layout(window);
                Assert.Equal(12, vm.ActivePage.CollageLayout!.Slots.Length);

                InspectorUi.Click(window, freeformBtn);
                Assert.True(vm.IsFreeformMode);
                Assert.Null(vm.ActivePage.CollageLayout);

                InspectorUi.Click(window, collageBtn);
                Assert.True(vm.IsCollageMode);
                Assert.Equal(3, vm.ActivePage.CollageLayout!.Spec.Rows);
                Assert.Equal(4, vm.ActivePage.CollageLayout!.Spec.Columns);

                // Layers tab shows Collage slots instead of "لا طبقات"
                InspectorPanelView inspector = InspectorUi.Visible<InspectorPanelView>(window);
                TabControl tabs = InspectorUi.Visible<TabControl>(inspector, "InspectorTabs");
                InspectorUi.Click(window, InspectorUi.Visible<TabItem>(tabs, "LayersTab"));
                InspectorLayersView layersView = InspectorUi.Visible<InspectorLayersView>(tabs);
                Assert.True(InspectorUi.Visible<StackPanel>(layersView, "CollageSlotsSection").IsVisible);
                Assert.False(layersView.FindControl<TextBlock>("EmptyLayersMessage")!.IsVisible);
                Assert.Equal(12, vm.CollageSlotItems.Count);

                CollageSlotListItemViewModel firstSlot = vm.CollageSlotItems[0];
                vm.SelectCollageSlotItemCommand.Execute(firstSlot);
                InspectorUi.Layout(window);
                Assert.Equal(firstSlot.Id, vm.Session.SelectedCollageSlotId);
                Assert.Equal("الخانة", vm.PropertiesTabHeaderText);

                vm.ToggleCollageSlotItemLockCommand.Execute(vm.CollageSlotItems[0]);
                InspectorUi.Layout(window);
                Assert.True(vm.ActivePage.CollageLayout!.Slots[0].IsLocked);

                // Add a separate Freeform page vs Collage page and switch between them
                PageStripView strip = InspectorUi.Visible<PageStripView>(window, "PageStripRegion");
                InspectorUi.Click(window, InspectorUi.Visible<Button>(strip, "AddPageButton"));
                Assert.Equal(2, vm.Document.Pages.Length);
                Assert.True(vm.IsFreeformMode);
                Assert.True(vm.PageTabs[0].IsCollagePage);
                Assert.False(vm.PageTabs[1].IsCollagePage);

                InspectorUi.Click(window, InspectorUi.Visible<Button>(strip, "AddCollagePageButton"));
                Assert.Equal(3, vm.Document.Pages.Length);
                Assert.True(vm.IsCollageMode);
                Assert.True(vm.PageTabs[2].IsCollagePage);

                vm.SelectPageByIndexCommand.Execute(1);
                InspectorUi.Layout(window);
                Assert.True(vm.IsFreeformMode);
                vm.SelectPageByIndexCommand.Execute(0);
                InspectorUi.Layout(window);
                Assert.True(vm.IsCollageMode);

                // Status bar mode pill stays inside status bar bounds
                WorkspaceStatusBarView status = InspectorUi.Visible<WorkspaceStatusBarView>(window, "StatusBarRegion");
                Border modePill = InspectorUi.Visible<Border>(status, "StatusBarModePill");
                Rect modePillBounds = InspectorUi.BoundsIn(modePill, status);
                Assert.True(modePillBounds.Right <= status.Bounds.Width + 1 && modePillBounds.X >= -1);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            app.RequestedThemeVariant = previousTheme;
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
