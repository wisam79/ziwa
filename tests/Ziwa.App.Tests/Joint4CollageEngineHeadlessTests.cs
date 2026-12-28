using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Inspector;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;
using Ziwa.Rendering.Assets;

namespace Ziwa.App.Tests;

public sealed class Joint4CollageEngineHeadlessTests
{
    [AvaloniaFact]
    public async Task CollagePresetSizingAlignmentAndMixedReflowFix_WorkCleanlyWithUndo()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-joint4-presets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(
                storageOptions: new ProjectStorageOptions(tempRoot));
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = vm };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();

                await vm.StartIdPhotoSheetCommand.ExecuteAsync(null);
                Assert.True(vm.IsCollageMode);
                Assert.Equal(4, vm.ActivePage.CollageLayout!.Slots.Length);

                // Switch to 35x45 passport preset (3x2 = 6 slots)
                CollagePresetOption passportPreset = vm.AvailableCollagePresetOptions.First(p => p.PresetId == "id-35x45");
                vm.SelectedCollagePresetOption = passportPreset;
                Assert.Equal(6, vm.ActivePage.CollageLayout!.Slots.Length);
                Assert.Equal(35.0, vm.ActivePage.CollageLayout.Slots[0].BoundsMm.Width, 1);
                Assert.Equal(45.0, vm.ActivePage.CollageLayout.Slots[0].BoundsMm.Height, 1);

                // Switch to mixed identity sheet (1*3 + 2*4 = 11 slots)
                CollagePresetOption mixedPreset = vm.AvailableCollagePresetOptions.First(p => p.PresetId == "mixed-identity");
                vm.SelectedCollagePresetOption = mixedPreset;
                Assert.Equal(11, vm.ActivePage.CollageLayout!.Slots.Length);

                // Applying uniform 2x3 grid after MixedIdentitySheet must clear MixedBands (bug fix)
                vm.CollageRowsInput = 2;
                vm.CollageColumnsInput = 3;
                vm.SelectedCollageSizingOption = vm.AvailableCollageSizingOptions
                    .First(s => s.Mode == CollageSizingMode.FixedPhysicalCellMm);
                vm.CollageCellWidthInputMm = 30.0;
                vm.CollageCellHeightInputMm = 40.0;
                vm.ApplyCollageGridAdjustmentsCommand.Execute(null);

                Assert.True(vm.ActivePage.CollageLayout!.Spec.MixedBands.IsDefaultOrEmpty);
                Assert.Equal(6, vm.ActivePage.CollageLayout.Slots.Length);
                Assert.True(SchemaValidator.ValidateDocument(vm.Document).IsValid);

                // Undo returns to mixed-identity (11 slots)
                await vm.UndoCommand.ExecuteAsync(null);
                Assert.Equal(11, vm.ActivePage.CollageLayout!.Slots.Length);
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

    [AvaloniaFact]
    public async Task CollageSlotStyleMaskFillAllResetAndClear_WorkEndToEnd()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-joint4-slots-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(
                storageOptions: new ProjectStorageOptions(tempRoot));
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = vm };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();

                await vm.StartIdPhotoSheetCommand.ExecuteAsync(null);
                CollageLayoutModel layout = vm.ActivePage.CollageLayout!;
                SlotId slot0Id = layout.Slots[0].Id;
                var photo = new AssetId("joint4-id-photo");

                vm.Session.SelectCollageSlot(slot0Id);
                vm.Session.ApplyCommand("تعيين صورة", d => CollageOperations.AssignAssetToSlot(d, slot0Id, photo));
                Assert.True(vm.CanFillSheetWithSelectedSlot);

                // Fill all slots with selected slot's image + verify AutoRepeat propagation on future AssignAssetToSlot
                vm.FillAllSlotsWithSelectedSlotCommand.Execute(null);
                Assert.True(vm.IsCollageAutoRepeatEnabled);
                Assert.All(vm.ActivePage.CollageLayout!.Slots, s => Assert.Equal(photo, s.AssignedAssetId));

                var photoReplacement = new AssetId("joint4-id-photo-v2");
                vm.Session.ApplyCommand("استبدال مع التكرار", d => CollageOperations.AssignAssetToSlot(d, slot0Id, photoReplacement));
                Assert.All(vm.ActivePage.CollageLayout!.Slots, s => Assert.Equal(photoReplacement, s.AssignedAssetId));

                // Apply mask + corner radius + border to all slots
                vm.SelectedMaskOption = vm.AvailableMaskOptions.First(m => m.Kind == MaskShapeKind.Circle);
                Assert.Equal(MaskShapeKind.Circle, vm.ActivePage.CollageLayout!.Slots[0].Mask);

                vm.CollageSlotCornerRadiusMm = 3.5;
                vm.CollageSlotBorderWidthMm = 1.5;
                vm.CollageSlotBorderColor = Colors.Navy;
                vm.ApplySlotStyleToAllCommand.Execute(null);

                Assert.All(vm.ActivePage.CollageLayout!.Slots, s =>
                {
                    Assert.Equal(MaskShapeKind.Circle, s.Mask);
                    Assert.Equal(3.5, s.CornerRadiusMm, 1);
                    Assert.NotNull(s.Border);
                    Assert.Equal(1.5, s.Border!.WidthMm, 1);
                });

                // Rotate, flip, and reset slot transform
                vm.RotateSelectedSlotCommand.Execute(null);
                vm.FlipSelectedSlotCommand.Execute(null);
                Assert.Equal(1, vm.ActivePage.CollageLayout!.Slots[0].QuarterTurns);
                Assert.True(vm.ActivePage.CollageLayout!.Slots[0].FlipHorizontal);

                vm.ResetSelectedSlotTransformCommand.Execute(null);
                Assert.Equal(0, vm.ActivePage.CollageLayout!.Slots[0].QuarterTurns);
                Assert.False(vm.ActivePage.CollageLayout!.Slots[0].FlipHorizontal);

                // Clear all slots
                vm.ClearAllCollageSlotsCommand.Execute(null);
                Assert.All(vm.ActivePage.CollageLayout!.Slots, s => Assert.Null(s.AssignedAssetId));
                Assert.True(SchemaValidator.ValidateDocument(vm.Document).IsValid);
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

    [AvaloniaTheory]
    [InlineData(960, 640, false)]
    [InlineData(1360, 860, true)]
    public async Task CollageProStudio_EnableAutoPackSlotCropBackgroundContainOverflowPagesAndConvert_RenderCleanly(
        int width,
        int height,
        bool dark)
    {
        var app = global::Avalonia.Application.Current!;
        ThemeVariant? previousTheme = app.RequestedThemeVariant;
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-collage-pro-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(
                storageOptions: new ProjectStorageOptions(tempRoot));
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            var assets = sp.GetRequiredService<AssetStore>();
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

                // Enable collage directly on the active Freeform page
                Assert.False(vm.IsCollageMode);
                vm.SelectedCollagePresetOption = vm.AvailableCollagePresetOptions.First(p => p.PresetId == "id-35x45");
                vm.EnableCollageOnPageCommand.Execute(null);
                Assert.True(vm.IsCollageMode);

                // Auto-pack maximizes physical slots on the active sheet (148x210mm A5: 6 -> 12 of 35x45mm)
                vm.AutoPackCollageSheetCommand.Execute(null);
                Assert.Equal(12, vm.ActivePage.CollageLayout!.Slots.Length);

                // Register 2 raster assets & enqueue enough to trigger overflow multi-page distribution later
                AssetId photoA = RegisterSolidAsset(assets, 240, 320, SKColors.SteelBlue);
                AssetId photoB = RegisterSolidAsset(assets, 320, 180, SKColors.SeaGreen);
                SlotId slot0Id = vm.ActivePage.CollageLayout!.Slots[0].Id;
                SlotId slot1Id = vm.ActivePage.CollageLayout!.Slots[1].Id;

                vm.Session.SelectCollageSlot(slot0Id);
                vm.Session.ApplyCommand("تعيين صورة", d => CollageOperations.AssignAssetToSlot(d, slot0Id, photoA));
                vm.CollageShowPrintCutGuides = true;

                // Apply Contain fit, preset official blue background, shadow, and test Inspector controls visibility
                vm.SetSelectedSlotContainModeCommand.Execute(null);
                vm.SetSlotPresetBlueBgCommand.Execute(null);
                vm.CollageSlotHasShadow = true;
                InspectorUi.Layout(window);

                var props = InspectorUi.Visible<InspectorPropertiesView>(window);
                InspectorUi.SelectPropertiesTab(props, "SlotFillTab");
                InspectorUi.Layout(window);
                var slotCard = InspectorUi.Visible<StudioCard>(props, "CollageSlotQuickActionsCard");
                slotCard.BringIntoView();
                InspectorUi.Layout(window);

                StudioSliderRow rotationSlider = InspectorUi.Visible<StudioSliderRow>(props, "CollageSlotRotationSlider");
                StudioSliderRow opacitySlider = InspectorUi.Visible<StudioSliderRow>(props, "CollageSlotOpacitySlider");
                Assert.NotNull(rotationSlider);
                Assert.NotNull(opacitySlider);

                InspectorUi.SelectPropertiesTab(props, "FrameTab");
                InspectorUi.Layout(window);
                var frameCard = InspectorUi.Visible<StudioCard>(props, "CollageSlotFrameCard");
                frameCard.BringIntoView();
                InspectorUi.Layout(window);

                CollageSlot styledSlot0 = vm.ActivePage.CollageLayout!.Slots[0];
                Assert.Equal(CollageFitMode.Contain, styledSlot0.FitMode);
                Assert.NotNull(styledSlot0.BackgroundColor);
                Assert.NotNull(styledSlot0.Shadow);

                // Copy slot 0 & paste into slot 1 via unified Ctrl+C / Ctrl+V commands
                Assert.True(await vm.CommandRegistry.TryExecuteAsync(new CommandId("edit.copy")));
                vm.Session.SelectCollageSlot(slot1Id);
                Assert.True(await vm.CommandRegistry.TryExecuteAsync(new CommandId("edit.paste")));
                Assert.Equal(photoA, vm.ActivePage.CollageLayout!.Slots[1].AssignedAssetId);

                // Switch to Cover and enter interactive Slot Crop mode with Zoom + Arrow key pan + ghost overlay frame
                vm.SetSelectedSlotCoverModeCommand.Execute(null);
                vm.Session.SelectCollageSlot(slot0Id);
                vm.EnterSelectedCropModeCommand.Execute(null);
                Assert.True(vm.IsCropModeActive);
                Assert.Equal(slot0Id, vm.Session.ActiveCropSlotId);
                vm.ZoomInCropCommand.Execute(null);
                SkiaViewportHost host = InspectorUi.Visible<SkiaViewportHost>(window);
                Assert.True(host.Focus());
                window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
                InspectorUi.Layout(window);

                using WriteableBitmap? cropFrame = window.CaptureRenderedFrame();
                Assert.NotNull(cropFrame);

                vm.ApplyCropModeCommand.Execute(null);
                Assert.False(vm.IsCropModeActive);
                CollageSlot croppedSlot = vm.ActivePage.CollageLayout!.Slots[0];
                Assert.True(croppedSlot.EffectiveCrop.Zoom > 1.0);
                Assert.True(Math.Abs(croppedSlot.EffectiveCrop.PanX) > 0.001);

                // Overflow distribution across pages on a 2x2 grid
                CollageGridSpec compact2x2 = CollagePresets.Custom2x2Fit;
                vm.Session.ApplyCommand("شبكة 2x2", d =>
                {
                    ZiwaDocument resized = CollageOperations.EnableOrUpdateCollageSpec(d, compact2x2);
                    return CollageOperations.EnqueuePendingAssets(resized, [photoB, photoA, photoB, photoA]);
                });
                vm.DistributePendingAcrossPagesCommand.Execute(null);
                Assert.Equal(2, vm.Document.Pages.Length);

                // Convert collage back to Freeform nodes cleanly
                vm.ConvertCollageToFreeformCommand.Execute(null);
                Assert.False(vm.IsCollageMode);
                Assert.True(vm.ActivePage.Nodes.OfType<ImageNode>().Count() >= 2);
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

    [AvaloniaFact]
    public async Task CollageSlotFineRotationOpacityHeroSideAndSpecAllPages_WorkWithUndo()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-joint4-fine-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(
                storageOptions: new ProjectStorageOptions(tempRoot));
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();

            await vm.StartIdPhotoSheetCommand.ExecuteAsync(null);
            SlotId slot0Id = vm.ActivePage.CollageLayout!.Slots[0].Id;
            var photo = new AssetId("joint4-fine-photo");
            vm.Session.ApplyCommand("تعيين صورة", d => CollageOperations.AssignAssetToSlot(d, slot0Id, photo));
            vm.Session.SelectCollageSlot(slot0Id);

            vm.CollageSlotRotationDeg = 12.5;
            Assert.Equal(12.5, vm.ActivePage.CollageLayout.Slots[0].RotationDeg, precision: 4);

            vm.CollageSlotOpacityPercent = 55.0;
            Assert.Equal(0.55, vm.ActivePage.CollageLayout.Slots[0].EffectiveOpacity, precision: 4);

            await vm.UndoCommand.ExecuteAsync(null);
            Assert.Equal(1.0, vm.ActivePage.CollageLayout.Slots[0].EffectiveOpacity, precision: 4);
            Assert.Equal(12.5, vm.ActivePage.CollageLayout.Slots[0].RotationDeg, precision: 4);

            CollagePresetOption heroSide = vm.AvailableCollagePresetOptions.First(p => p.PresetId == "hero-side-1-2");
            vm.SelectedCollagePresetOption = heroSide;
            Assert.Equal(3, vm.ActivePage.CollageLayout!.Slots.Length);
            Assert.Equal(MixedBandsOrientation.VerticalColumns, vm.ActivePage.CollageLayout.Spec.MixedOrientation);

            vm.ApplyCollageSpecToAllPagesCommand.Execute(null);
            Assert.All(vm.Document.Pages, p => Assert.NotNull(p.CollageLayout));
            Assert.True(SchemaValidator.ValidateDocument(vm.Document).IsValid);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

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

    private static AssetId RegisterSolidAsset(AssetStore assets, int w, int h, SKColor color)
    {
        using var bmp = new SKBitmap(w, h);
        bmp.Erase(color);
        using SKData data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        return assets.RegisterAsset(data.ToArray());
    }
}
