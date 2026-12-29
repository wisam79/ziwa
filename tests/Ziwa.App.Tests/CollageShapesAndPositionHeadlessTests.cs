using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.App.Tests;

public sealed class CollageShapesAndPositionHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SlotShapeGallery_IndependentCorners_Arrangements_AndShiftDragOffset_Work(bool dark)
    {
        var app = global::Avalonia.Application.Current!;
        ThemeVariant? previousTheme = app.RequestedThemeVariant;
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-slot-shapes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(tempRoot));
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow
            {
                DataContext = vm,
                Width = 1280,
                Height = 820,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            try
            {
                window.Show();
                InspectorUi.Layout(window);

                await vm.StartCreativeCollageSheetCommand.ExecuteAsync(null);
                Assert.True(vm.IsCollageMode);
                Assert.Equal(22, vm.AvailableCollageSlotShapes.Count);

                SlotId slot0 = vm.ActivePage.CollageLayout!.Slots[0].Id;
                vm.Session.SelectCollageSlot(slot0);
                InspectorUi.Layout(window);

                // Apply Leaf shape and verify Inspector renders the Skia shape gallery cleanly
                var leaf = vm.AvailableCollageSlotShapes.First(s => s.Shape == CollageSlotShapeKind.Leaf);
                vm.ApplyCollageSlotShapeCommand.Execute(leaf);
                Assert.Equal(CollageSlotShapeKind.Leaf, vm.ActivePage.CollageLayout!.Slots[0].Shape);

                using WriteableBitmap? frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);

                // Custom corner preset, scale, rotation, Z-Order
                vm.ApplyCornerRadiiPresetCommand.Execute("archTop");
                Assert.NotNull(vm.ActivePage.CollageLayout!.Slots[0].CustomCornerRadii);

                vm.CollageSlotFrameScalePercent = 120.0;
                vm.CollageSlotFrameRotationDeg = 8.0;
                vm.BringSelectedSlotToFrontCommand.Execute(null);
                Assert.True(vm.ActivePage.CollageLayout!.Slots[0].ZOrder > 0);

                // Add floating slot & duplicate
                int countBefore = vm.ActivePage.CollageLayout!.Slots.Length;
                vm.AddFloatingCollageSlotCommand.Execute(null);
                Assert.Equal(countBefore + 1, vm.ActivePage.CollageLayout!.Slots.Length);

                // Reset & test Shift+Drag offset directly on canvas (press in slot 0's uncovered top-left area)
                vm.ResetAllSlotGeometriesCommand.Execute(null);
                SkiaViewportHost host = InspectorUi.Visible<SkiaViewportHost>(window);
                InspectorUi.Layout(window);
                RectMm s0Bounds = vm.ActivePage.CollageLayout!.Slots[0].BoundsMm;
                (double sx, double sy) = host.Viewport.PageMmToDip(s0Bounds.X + 12.0, s0Bounds.Y + 12.0);
                double dragDip = 12.0 * host.Viewport.DipPerMm;
                Point pressPt = host.TranslatePoint(new Point(sx, sy), window)!.Value;
                Point dragPt = host.TranslatePoint(new Point(sx + dragDip, sy + dragDip), window)!.Value;

                window.MouseDown(pressPt, MouseButton.Left, RawInputModifiers.Shift);
                window.MouseMove(dragPt, RawInputModifiers.LeftMouseButton | RawInputModifiers.Shift);
                window.MouseUp(dragPt, MouseButton.Left, RawInputModifiers.Shift);
                InspectorUi.Layout(window);

                Assert.True(vm.ActivePage.CollageLayout!.Slots[0].OffsetXMm > 4.0);
                Assert.True(vm.ActivePage.CollageLayout!.Slots[0].OffsetYMm > 4.0);

                // Scatter polaroid arrangement & validation
                var scatter = vm.AvailableCollageSpatialArrangements.First(a => a.Kind == CollageSpatialArrangementKind.ScatterPolaroid);
                vm.ApplyCollageSpatialArrangementCommand.Execute(scatter);
                Assert.True(SchemaValidator.ValidateDocument(vm.Document).IsValid);
            }
            finally
            {
                app.RequestedThemeVariant = previousTheme;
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
