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
using Ziwa.Application.Collage;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.App.Tests;

public sealed class CollageProPolishHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CollageProFeatures_CategoriesStylePresetsLockMatCaptionAndCropQuickBar_WorkCleanly(bool dark)
    {
        var app = global::Avalonia.Application.Current!;
        ThemeVariant? previousTheme = app.RequestedThemeVariant;
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-collage-pro-ui-" + Guid.NewGuid().ToString("N"));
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

                await vm.StartIdPhotoSheetCommand.ExecuteAsync(null);
                Assert.True(vm.IsCollageMode);

                // Category tabs including new Album category
                vm.SelectAlbumPresetsCategoryCommand.Execute(null);
                Assert.True(vm.IsAlbumPresetCategorySelected);
                Assert.Contains(vm.FilteredCollagePresetOptions, p => p.PresetId == "gallery-7");
                Assert.Contains(vm.FilteredCollagePresetOptions, p => p.PresetId == "contact-4x4-fit");

                // Apply Polaroid style preset
                var polaroidOpt = vm.AvailableCollageStylePresets.First(s => s.Kind == CollageStylePresetKind.Polaroid);
                vm.ApplyCollageStylePresetCommand.Execute(polaroidOpt);
                Assert.True(vm.ActivePage.CollageLayout!.Slots[0].HasMatFrame);

                // Cut guide style + asymmetric margins + sheet border
                vm.CollageShowPrintCutGuides = true;
                vm.SelectedCollageCutGuideOption = vm.AvailableCollageCutGuideOptions.First(o => o.Style == CollageCutGuideStyle.DashedGrid);
                Assert.Equal(CollageCutGuideStyle.DashedGrid, vm.ActivePage.CollageLayout!.Spec.CutGuideStyle);

                vm.IsCollageMarginLinked = false;
                vm.CollageMarginTopMm = 10.0;
                Assert.NotNull(vm.ActivePage.CollageLayout!.Spec.CustomMargins);

                vm.CollageSheetHasBorder = true;
                Assert.NotNull(vm.ActivePage.CollageLayout!.Spec.SheetBorder);

                // Select slot, assign asset, edit mat/caption, lock/unlock, style copy/paste
                SlotId slot0 = vm.ActivePage.CollageLayout!.Slots[0].Id;
                SlotId slot1 = vm.ActivePage.CollageLayout!.Slots[1].Id;
                var photo = new AssetId("ui-pro-photo");
                vm.Session.SelectCollageSlot(slot0);
                vm.Session.ApplyCommand("تعيين صورة", d => CollageOperations.AssignAssetToSlot(d, slot0, photo));

                vm.CollageSlotCaptionText = "بغداد 2026";
                Assert.Equal("بغداد 2026", vm.ActivePage.CollageLayout!.Slots[0].Caption);

                vm.CopySelectedSlotStyleCommand.Execute(null);
                vm.Session.SelectCollageSlot(slot1);
                Assert.True(vm.CanPasteSlotStyle);
                vm.PasteSelectedSlotStyleCommand.Execute(null);

                vm.ToggleSelectedSlotLockCommand.Execute(null);
                Assert.True(vm.ActivePage.CollageLayout!.Slots[1].IsLocked);
                Assert.True(vm.HasLockedCollageSlots);
                vm.UnlockAllCollageSlotsCommand.Execute(null);
                Assert.False(vm.HasLockedCollageSlots);

                // Verify Inspector renders cleanly & CropQuickBar toggles mode controls properly
                vm.Session.SelectCollageSlot(slot0);
                vm.EnterSelectedCropModeCommand.Execute(null);
                Assert.True(vm.IsSlotCropModeActive);
                Assert.False(vm.IsFreeformCropModeActive);
                InspectorUi.Layout(window);

                using WriteableBitmap? cropFrame = window.CaptureRenderedFrame();
                Assert.NotNull(cropFrame);

                vm.CancelCropModeCommand.Execute(null);
                Assert.False(vm.IsSlotCropModeActive);

                // Spatial arrow navigation moves selection between adjacent slots
                var host = InspectorUi.Visible<SkiaViewportHost>(window);
                host.Focus();
                InspectorUi.Layout(window);
                window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
                InspectorUi.Layout(window);
                Assert.NotEqual(slot0, vm.Session.SelectedCollageSlotId);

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
