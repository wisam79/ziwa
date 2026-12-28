using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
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
using Ziwa.App.Views.Inspector;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.App.Tests;

public sealed partial class Joint4CollageEngineHeadlessTests
{
    [AvaloniaFact]
    public void CollageModeToggle_FlipsModeBothWays()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-collage-toggle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(
                storageOptions: new ProjectStorageOptions(tempRoot));
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();

            Assert.False(vm.IsCollageMode);
            Assert.Equal("كولاج", vm.CollageModeToggleText);

            vm.ToggleCollageModeCommand.Execute(null);
            Assert.True(vm.IsCollageMode);
            Assert.Equal("إلغاء الكولاج", vm.CollageModeToggleText);

            vm.ToggleCollageModeCommand.Execute(null);
            Assert.False(vm.IsCollageMode);
            Assert.Equal("كولاج", vm.CollageModeToggleText);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CollageAdvancedCellControls_GallerySplitMergeDeleteDividerDragLiveSlidersAndMatrix_WorkEndToEnd(bool dark)
    {
        var app = global::Avalonia.Application.Current!;
        ThemeVariant? previousTheme = app.RequestedThemeVariant;
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-collage-advanced-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(
                storageOptions: new ProjectStorageOptions(tempRoot));
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow
            {
                DataContext = vm,
                Width = 1360,
                Height = 860,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            };
            try
            {
                window.Show();
                InspectorUi.Layout(window);

                await vm.StartIdPhotoSheetCommand.ExecuteAsync(null);
                Assert.True(vm.IsCollageMode);

                // Visual preset gallery: switch category & apply Mosaic 5 preset
                vm.SelectCreativePresetsCategoryCommand.Execute(null);
                Assert.True(vm.IsCreativePresetCategorySelected);
                CollagePresetOption mosaic = vm.FilteredCollagePresetOptions.First(p => p.PresetId == "mosaic-center-5");
                vm.ApplyCollagePresetCommand.Execute(mosaic);
                Assert.Equal(5, vm.ActivePage.CollageLayout!.Slots.Length);

                // Render Page tab gallery + thumbnails + live sliders cleanly
                var inspector = InspectorUi.Visible<InspectorPanelView>(window);
                var tabs = InspectorUi.Visible<TabControl>(inspector, "InspectorTabs");
                InspectorUi.Click(window, InspectorUi.Visible<TabItem>(tabs, "PageTab"));
                InspectorUi.Layout(window);
                var pageView = InspectorUi.Visible<InspectorPageView>(tabs);
                Assert.NotNull(InspectorUi.Visible<ItemsControl>(pageView, "CollagePresetGallery"));
                Assert.NotNull(InspectorUi.Visible<StudioSliderRow>(pageView, "CollageGapSlider"));
                Assert.NotNull(InspectorUi.Visible<StudioSliderRow>(pageView, "CollageMarginSlider"));

                // Live gap/margin adjustment preserves CustomCells without flattening
                vm.CollageGapInputMm = 5.0;
                vm.CollageMarginInputMm = 8.0;
                Assert.Equal(5, vm.ActivePage.CollageLayout!.Slots.Length);
                Assert.Equal(5.0, vm.ActivePage.CollageLayout.Spec.GapXMm, 1);
                Assert.Equal(8.0, vm.ActivePage.CollageLayout.Spec.MarginMm, 1);

                // Alignment 3x3 matrix command updates alignment live while preserving CustomCells
                vm.SetCollageAlignmentCommand.Execute("TopLeft");
                Assert.Equal(GridAlignment9.TopLeft, vm.ActivePage.CollageLayout!.Spec.Alignment);
                Assert.True(vm.IsCollageAlignTopLeft);

                // Switch to 2x2 fit and test interactive cell structure card (split -> resize -> merge -> delete)
                CollagePresetOption grid2x2 = vm.AvailableCollagePresetOptions.First(p => p.PresetId == "custom-2x2-fit");
                vm.ApplyCollagePresetCommand.Execute(grid2x2);
                SlotId slot0 = vm.ActivePage.CollageLayout!.Slots[0].Id;
                vm.Session.SelectCollageSlot(slot0);
                InspectorUi.Click(window, InspectorUi.Visible<TabItem>(tabs, "PropertiesTab"));
                InspectorUi.Layout(window);

                var propsView = InspectorUi.Visible<InspectorPropertiesView>(tabs);
                InspectorUi.SelectPropertiesTab(propsView, "SlotCellTab");
                InspectorUi.Layout(window);
                Assert.NotNull(InspectorUi.Visible<StudioCard>(propsView, "CollageSlotStructureCard"));

                vm.SplitSelectedSlotVerticalCommand.Execute(null);
                Assert.Equal(5, vm.ActivePage.CollageLayout!.Slots.Length);
                Assert.True(vm.CanMergeSlotRight);
                Assert.True(vm.CanResizeSelectedSlotWidth);

                // Resize width proportion from inspector slider
                double widthBeforeSlider = vm.ActivePage.CollageLayout!.Slots[0].BoundsMm.Width;
                vm.SelectedSlotWidthPercent = 34.0;
                Assert.True(vm.ActivePage.CollageLayout!.Slots[0].BoundsMm.Width > widthBeforeSlider);

                // Merge back with right neighbor -> 4 slots
                vm.MergeSelectedSlotRightCommand.Execute(null);
                Assert.Equal(4, vm.ActivePage.CollageLayout!.Slots.Length);

                // Direct canvas divider drag on SkiaViewportHost -> single Undo step
                SkiaViewportHost host = InspectorUi.Visible<SkiaViewportHost>(window);
                InspectorUi.Layout(window);
                ImmutableArray<CollageDividerSegment> dividers = CollageCellLayoutEngine.FindDividers(
                    vm.ActivePage.WidthMm,
                    vm.ActivePage.HeightMm,
                    vm.ActivePage.CollageLayout!.Spec);
                CollageDividerSegment vDiv = Assert.Single(dividers, d => d.Axis == CollageSplitAxis.Vertical);
                (double startDipX, double startDipY) = host.Viewport.PageMmToDip(vDiv.X1Mm, vDiv.Y1Mm + ((vDiv.Y2Mm - vDiv.Y1Mm) * 0.25));
                double dragDeltaDip = 18.0 * host.Viewport.DipPerMm;
                var pressPt = host.TranslatePoint(new Point(startDipX, startDipY), window)!.Value;
                var dragPt = host.TranslatePoint(new Point(startDipX + dragDeltaDip, startDipY), window)!.Value;

                double leftWidthBeforeDrag = vm.ActivePage.CollageLayout!.Slots[0].BoundsMm.Width;
                int undoBeforeDrag = vm.Session.UndoCount;
                window.MouseDown(pressPt, MouseButton.Left);
                window.MouseMove(dragPt, RawInputModifiers.LeftMouseButton);
                InspectorUi.Layout(window);
                using WriteableBitmap? dragFrame = window.CaptureRenderedFrame();
                Assert.NotNull(dragFrame);
                window.MouseUp(dragPt, MouseButton.Left);
                InspectorUi.Layout(window);

                double leftWidthAfterDrag = vm.ActivePage.CollageLayout!.Slots[0].BoundsMm.Width;
                Assert.Equal(undoBeforeDrag + 1, vm.Session.UndoCount);
                Assert.True(
                    leftWidthAfterDrag > leftWidthBeforeDrag + 5.0,
                    $"Expected slot 0 width to grow by >5mm: before={leftWidthBeforeDrag:0.##}, after={leftWidthAfterDrag:0.##}, press={pressPt}, drag={dragPt}, vDiv=({vDiv.X1Mm:0.##},{vDiv.Y1Mm:0.##}-{vDiv.Y2Mm:0.##}), undoDesc={vm.Session.NextUndoDescription}");

                // Equalize + Mirror + Delete cell
                vm.EqualizeCollageCellsCommand.Execute(null);
                Assert.Equal(
                    vm.ActivePage.CollageLayout!.Slots[0].BoundsMm.Width,
                    vm.ActivePage.CollageLayout.Slots[1].BoundsMm.Width,
                    precision: 1);

                vm.Session.SelectCollageSlot(vm.ActivePage.CollageLayout.Slots[0].Id);
                vm.DeleteSelectedSlotCommand.Execute(null);
                Assert.Equal(3, vm.ActivePage.CollageLayout!.Slots.Length);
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
