using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Inspector;
using Ziwa.App.Views.Inspector.Sections;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class CollageCanvasDirectUxHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(960, 640, false)]
    [InlineData(960, 640, true)]
    [InlineData(1280, 820, false)]
    [InlineData(1280, 820, true)]
    public async Task SlotQuickBar_ShowsIconFirstPopoversAndFitsOnSingleRow(int width, int height, bool dark)
    {
        var app = global::Avalonia.Application.Current!;
        ThemeVariant? previousTheme = app.RequestedThemeVariant;
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-collage-direct-ux-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(tempRoot));
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow
            {
                DataContext = vm,
                Width = width,
                Height = height,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            try
            {
                window.Show();
                InspectorUi.Layout(window);

                await vm.StartIdPhotoSheetCommand.ExecuteAsync(null);
                CollageSlot slot0 = vm.ActivePage.CollageLayout!.Slots[0];
                vm.Session.SelectCollageSlot(slot0.Id);
                InspectorUi.Layout(window);

                var canvas = InspectorUi.Visible<SkiaViewportHost>(window, "ViewportHost");
                var bar = InspectorUi.Visible<Border>(window, "ContextualQuickBar");
                Assert.NotNull(InspectorUi.Visible<Button>(bar, "QuickSlotShapeButton"));
                Assert.NotNull(InspectorUi.Visible<Button>(bar, "QuickSlotStructureButton"));
                Assert.NotNull(InspectorUi.Visible<Button>(bar, "QuickRotateSlotButton"));
                Assert.NotNull(InspectorUi.Visible<Button>(bar, "QuickSlotLockButton"));

                Button[] directButtons = bar.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
                Assert.Single(directButtons.Select(b => b.PointToScreen(default).Y).Distinct());
                Rect canvasBounds = InspectorUi.BoundsIn(canvas, window);
                Rect barBounds = InspectorUi.BoundsIn(bar, window);
                Assert.True(canvasBounds.Contains(barBounds), $"QuickBar {barBounds} escaped canvas {canvasBounds}");

                // Inspector Collage Grid section stays decluttered (no massive button wall)
                InspectorPanelView inspector = InspectorUi.Visible<InspectorPanelView>(window);
                TabControl tabs = InspectorUi.Visible<TabControl>(inspector, "InspectorTabs");
                InspectorUi.Click(window, InspectorUi.Visible<TabItem>(tabs, "PageTab"));
                InspectorUi.Layout(window);
                var gridSection = InspectorUi.Visible<InspectorCollageGridSectionView>(window);
                var quickToolsBar = InspectorUi.Visible<Border>(gridSection, "CollageQuickToolsBar");
                int quickBarButtons = quickToolsBar.GetVisualDescendants().OfType<Button>().Count(b => b.IsEffectivelyVisible);
                Assert.InRange(quickBarButtons, 4, 8);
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

    [AvaloniaFact]
    public async Task DirectSlotHandles_MoveRotateAndScaleOnCanvasWithoutModifierKeys()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-collage-handles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(tempRoot));
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
            try
            {
                window.Show();
                InspectorUi.Layout(window);

                await vm.StartCreativeCollageSheetCommand.ExecuteAsync(null);
                // Bottom-center Adobe ContextualQuickBar leaves top-row Slot 0 handles unobstructed at fit-zoom.
                SlotId slot0Id = vm.ActivePage.CollageLayout!.Slots[0].Id;
                vm.Session.SelectCollageSlot(slot0Id);
                InspectorUi.Layout(window);

                var host = InspectorUi.Visible<SkiaViewportHost>(window, "ViewportHost");
                Assert.True(host.TryGetSelectedSlotHandlePointsDip(out Point moveDip, out _, out _));

                // 1. Move handle drag (NO Shift key required!)
                Point moveStart = host.TranslatePoint(moveDip, window)!.Value;
                Point moveEnd = new(moveStart.X + 24, moveStart.Y + 18);
                window.MouseDown(moveStart, MouseButton.Left);
                window.MouseMove(moveEnd, RawInputModifiers.LeftMouseButton);
                window.MouseUp(moveEnd, MouseButton.Left);
                InspectorUi.Layout(window);

                CollageSlot afterMove = vm.ActivePage.CollageLayout!.Slots.First(s => s.Id == slot0Id);
                var quickBar = InspectorUi.Visible<Border>(window, "ContextualQuickBar");
                Rect qbBounds = InspectorUi.BoundsIn(quickBar, window);
                Assert.True(
                    afterMove.OffsetXMm > 2.0 && afterMove.OffsetYMm > 2.0,
                    $"Move failed: offset=({afterMove.OffsetXMm:0.##},{afterMove.OffsetYMm:0.##}), moveStart={moveStart}, moveEnd={moveEnd}, quickBar={qbBounds}, dipPerMm={host.Viewport.DipPerMm:0.###}, undo={vm.Session.NextUndoDescription}");

                // 2. Rotate stem knob drag
                Assert.True(host.TryGetSelectedSlotHandlePointsDip(out _, out Point rotateDip, out _));
                Point rotStart = host.TranslatePoint(rotateDip, window)!.Value;
                Point rotEnd = new(rotStart.X + 36, rotStart.Y + 14);
                window.MouseDown(rotStart, MouseButton.Left);
                window.MouseMove(rotEnd, RawInputModifiers.LeftMouseButton);
                window.MouseUp(rotEnd, MouseButton.Left);
                InspectorUi.Layout(window);

                CollageSlot afterRotate = vm.ActivePage.CollageLayout!.Slots.First(s => s.Id == slot0Id);
                Assert.True(
                    Math.Abs(afterRotate.FrameRotationDeg) > 4.0,
                    $"Rotate failed: rot={afterRotate.FrameRotationDeg:0.##}, rotStart={rotStart}, rotEnd={rotEnd}");

                // 3. Scale inset bottom-right corner handle drag
                Assert.True(host.TryGetSelectedSlotHandlePointsDip(out _, out _, out Point scaleDip));
                Point scaleStart = host.TranslatePoint(scaleDip, window)!.Value;
                Point scaleEnd = new(scaleStart.X + 26, scaleStart.Y + 26);
                window.MouseDown(scaleStart, MouseButton.Left);
                window.MouseMove(scaleEnd, RawInputModifiers.LeftMouseButton);
                window.MouseUp(scaleEnd, MouseButton.Left);
                InspectorUi.Layout(window);

                CollageSlot afterScale = vm.ActivePage.CollageLayout!.Slots.First(s => s.Id == slot0Id);
                Assert.True(
                    afterScale.FrameScale > 1.08,
                    $"Scale failed: scale={afterScale.FrameScale:0.###}, scaleStart={scaleStart}, scaleEnd={scaleEnd}");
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
