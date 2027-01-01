using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Inspector;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Collage;
using Ziwa.Application.Interaction;
using Ziwa.Application.Persistence;
using Ziwa.Application.Printing;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class InspectorAndDailyWorkflowPolishTests
{
    private sealed class TwoPrinterSpooler : IPrintSpooler
    {
        public IReadOnlyList<PrinterDeviceInfo> EnumeratePrinters() =>
        [
            new("Printer Alpha", IsDefault: true, IsVirtualPreview: false, StatusTextAr: "جاهزة"),
            new("Printer Beta", IsDefault: false, IsVirtualPreview: false, StatusTextAr: "جاهزة"),
        ];

        public HardwarePrintCapabilities QueryCapabilities(string printerName, PrintOrientationKind orientation = PrintOrientationKind.Portrait) =>
            orientation == PrintOrientationKind.Landscape
                ? new(printerName, 300, 300, 3508, 2480, 50, 50, 3408, 2380)
                : new(printerName, 300, 300, 2480, 3508, 50, 50, 2380, 3408);

        public Task<PrintJobSubmissionResult> PrintDocumentAsync(ZiwaDocument document, DirectPrintJobTicket ticket, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrintJobSubmissionResult(1, 1, ticket.PrinterName, new PhysicalPrintCalibrationPlan(210, 297, 0, 0, 210, 297, 0, 0, 210, 297, 0, 0, 2480, 3508, false)));

        public bool CancelSpoolJob(string printerName, int spoolJobId) => false;
    }

    [AvaloniaFact]
    public void StickyStudioDefaults_RoundTripAndSwitchOffsetsPerPrinter()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-sticky-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var storage = new ProjectStorageOptions(tempRoot);
            var prefs = new JsonUserPreferencesService(storage);
            var spooler = new TwoPrinterSpooler();

            using (ServiceProvider services1 = Bootstrapper.BuildServiceProvider(storageOptions: storage))
            {
                var vm1 = new MainWindowViewModel(
                    services1.GetRequiredService<Application.Session.DocumentSession>(),
                    services1.GetRequiredService<Application.Commands.CommandRegistry>(),
                    services1.GetRequiredService<Rendering.SceneRenderer>(),
                    services1.GetRequiredService<IPageExportService>(),
                    services1.GetRequiredService<IFreeformToCollageService>(),
                    services1.GetRequiredService<Application.Workspace.StudioBrandKit>(),
                    services1.GetRequiredService<IPlatformCapabilities>(),
                    services1.GetRequiredService<ProjectWorkspace>(),
                    printSpooler: spooler,
                    preferences: prefs);

                Assert.Equal("Printer Alpha", vm1.SelectedPrinter?.PrinterName);
                vm1.PrintOffsetXMm = 1.5;
                vm1.PrintOffsetYMm = -2.0;

                // Switch to Printer Beta and save distinct offsets
                vm1.SelectedPrinter = vm1.AvailablePrinters.Single(p => p.PrinterName == "Printer Beta");
                Assert.Equal(0.0, vm1.PrintOffsetXMm);
                Assert.Equal(0.0, vm1.PrintOffsetYMm);
                vm1.PrintOffsetXMm = -0.5;
                vm1.PrintOffsetYMm = 3.0;

                vm1.SelectedPrintScaleMode = PrintScaleMode.FitToPrintableArea;
                vm1.PrintBorderless = true;
                vm1.SelectedCmykProfile = CmykProfileKind.USWebCoatedSwop;
                vm1.SelectedCollagePresetCategory = CollagePresetCategory.Identity;
                vm1.SelectedFramingPresetOption = vm1.AvailableFramingPresets.Single(o => o.Preset == IdPhotoFramingPreset.PassportIcao35x45);

                // Explicitly close inspector -> persists false
                vm1.CloseInspectorCommand.Execute(null);
                Assert.False(prefs.Current.InspectorOpen);

                // Selecting a node auto-opens inspector transiently -> must NOT overwrite InspectorOpen = false
                var shape = new ShapeNode(NodeId.New(), "S", new RectMm(10, 10, 20, 20), ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.Black));
                vm1.Session.ApplyCommand("add", doc => FreeformSceneOperations.AddNode(doc, shape));
                vm1.Session.SetSelection([shape.Id]);
                Assert.True(vm1.IsInspectorOpen);
                Assert.False(prefs.Current.InspectorOpen);
            }

            // Reload from disk in a fresh service/VM instance
            var reloadedPrefs = new JsonUserPreferencesService(storage);
            using ServiceProvider services2 = Bootstrapper.BuildServiceProvider(storageOptions: storage);
            var vm2 = new MainWindowViewModel(
                services2.GetRequiredService<Application.Session.DocumentSession>(),
                services2.GetRequiredService<Application.Commands.CommandRegistry>(),
                services2.GetRequiredService<Rendering.SceneRenderer>(),
                services2.GetRequiredService<IPageExportService>(),
                services2.GetRequiredService<IFreeformToCollageService>(),
                services2.GetRequiredService<Application.Workspace.StudioBrandKit>(),
                services2.GetRequiredService<IPlatformCapabilities>(),
                services2.GetRequiredService<ProjectWorkspace>(),
                printSpooler: spooler,
                preferences: reloadedPrefs);

            Assert.False(vm2.IsInspectorOpen);
            Assert.Equal("Printer Beta", vm2.SelectedPrinter?.PrinterName);
            Assert.Equal(-0.5, vm2.PrintOffsetXMm);
            Assert.Equal(3.0, vm2.PrintOffsetYMm);
            Assert.Equal(PrintScaleMode.FitToPrintableArea, vm2.SelectedPrintScaleMode);
            Assert.True(vm2.PrintBorderless);
            Assert.Equal(CmykProfileKind.USWebCoatedSwop, vm2.SelectedCmykProfile);
            Assert.Equal(CollagePresetCategory.Identity, vm2.SelectedCollagePresetCategory);
            Assert.Equal(IdPhotoFramingPreset.PassportIcao35x45, vm2.SelectedFramingPresetOption.Preset);

            // Switch back to Printer Alpha -> loads Alpha's saved offsets
            vm2.SelectedPrinter = vm2.AvailablePrinters.Single(p => p.PrinterName == "Printer Alpha");
            Assert.Equal(1.5, vm2.PrintOffsetXMm);
            Assert.Equal(-2.0, vm2.PrintOffsetYMm);

            // ResetPreferences restores defaults in memory too
            vm2.ResetPreferencesCommand.Execute(null);
            Assert.True(vm2.IsInspectorOpen);
            Assert.Equal(CollagePresetCategory.Creative, vm2.SelectedCollagePresetCategory);
            Assert.Equal(PrintScaleMode.ActualSize1To1, vm2.SelectedPrintScaleMode);
            Assert.False(vm2.PrintBorderless);
            Assert.Equal(0.0, vm2.PrintOffsetXMm);
            Assert.Equal(0.0, vm2.PrintOffsetYMm);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [AvaloniaFact]
    public void UnifiedTextTab_CollageSlotSmartTab_AndNoDuplicateShapeOpacity()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var registrar = services.GetRequiredService<IAssetRegistrar>();
        var window = new MainWindow { DataContext = vm, Width = 1360, Height = 892 };
        try
        {
            window.Show();
            InspectorUi.Layout(window);

            // 1. Text shows exactly 3 visible tabs (النص | التأثيرات | الموقع) and lands on TextFontTab
            var text = vm.ActivePage.Nodes.OfType<TextNode>().First();
            vm.Session.SetSelection([text.Id]);
            InspectorUi.Layout(window);

            var props = InspectorUi.Visible<InspectorPropertiesView>(window);
            var tabs = InspectorUi.Visible<TabControl>(props, "PropertiesTabs");
            string[] visibleTextTabNames = tabs.Items.OfType<TabItem>().Where(t => t.IsVisible).Select(t => t.Name!).ToArray();
            Assert.Equal(["TextFontTab", "TextEffectsTab", "TransformTab"], visibleTextTabNames);
            Assert.Equal("TextFontTab", Assert.IsType<TabItem>(tabs.SelectedItem).Name);

            // Font, color, alignment, line height, and edit button are all visible at once
            Assert.NotNull(InspectorUi.Visible<Button>(props, "InspectorEditTextButton"));
            Assert.NotNull(InspectorUi.Visible<ComboBox>(props, "TextFontFamilyComboBox"));
            Assert.NotNull(InspectorUi.Visible<ColorPicker>(props, "TextColorPicker"));
            Assert.NotNull(InspectorUi.Visible<Button>(props, "AlignTextRightButton"));
            Assert.NotNull(InspectorUi.Visible<StudioNumberField>(props, "TextLineHeightField"));

            // 2. Shape has no duplicate ShapeOpacitySlider
            var shape = new ShapeNode(NodeId.New(), "مربع", new RectMm(10, 10, 30, 30), ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.Black));
            vm.Session.ApplyCommand("add shape", doc => FreeformSceneOperations.AddNode(doc, shape));
            vm.Session.SetSelection([shape.Id]);
            InspectorUi.Layout(window);
            Assert.DoesNotContain(
                props.GetVisualDescendants().OfType<StudioSliderRow>(),
                s => s.Name == "ShapeOpacitySlider");

            // 3. Collage slot: empty lands on SlotCellTab; filled auto-switches to SlotFillTab with ID quick actions
            vm.SwitchToCollageModeCommand.Execute(null);
            SlotId slotId = vm.ActivePage.CollageLayout!.Slots[0].Id;
            vm.Session.SelectCollageSlot(slotId);
            InspectorUi.Layout(window);
            Assert.Equal("SlotCellTab", Assert.IsType<TabItem>(tabs.SelectedItem).Name);

            using var bmp = new SKBitmap(64, 64);
            bmp.Erase(SKColors.SteelBlue);
            using SKData png = bmp.Encode(SKEncodedImageFormat.Png, 100);
            AssetId assetId = registrar.RegisterAsset(png.ToArray());
            vm.Session.ApplyCommand("assign image", doc => CollageOperations.AssignAssetToSlot(doc, slotId, assetId));
            InspectorUi.Layout(window);

            Assert.Equal("SlotFillTab", Assert.IsType<TabItem>(tabs.SelectedItem).Name);
            Assert.NotNull(InspectorUi.Visible<Button>(props, "SlotQuickAutoFrameFaceButton"));
            Assert.NotNull(InspectorUi.Visible<Button>(props, "SlotQuickRemoveBgButton"));
            Assert.NotNull(InspectorUi.Visible<Button>(props, "SlotQuickFillSheetButton"));
            Assert.NotNull(InspectorUi.Visible<Button>(props, "SlotBgWhitePresetButton"));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PageTab_SupportsOneClickOrientationSwap_DirectDpi_AndEnterRename()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 1360, Height = 892 };
        try
        {
            window.Show();
            vm.InspectorTabIndex = 2;
            InspectorUi.Layout(window);

            var page = InspectorUi.Visible<InspectorPageView>(window);
            double w0 = vm.ActivePage.WidthMm;
            double h0 = vm.ActivePage.HeightMm;

            // Swap orientation in 1 click + undo in 1 step
            InspectorUi.Click(window, InspectorUi.Visible<Button>(page, "SwapPageOrientationButton"));
            Assert.Equal(h0, vm.ActivePage.WidthMm);
            Assert.Equal(w0, vm.ActivePage.HeightMm);
            Assert.True(vm.Session.Undo());
            Assert.Equal(w0, vm.ActivePage.WidthMm);
            Assert.Equal(h0, vm.ActivePage.HeightMm);

            // Change export DPI directly from Page tab
            var dpiCombo = InspectorUi.Visible<ComboBox>(page, "PageExportDpiComboBox");
            dpiCombo.SetCurrentValue(ComboBox.SelectedItemProperty, vm.AvailableExportDpiOptions.Single(o => Math.Abs(o.Dpi - 600.0) < 0.1));
            InspectorUi.Layout(window);
            Assert.Equal(600.0, vm.Document.PrintSettings.ExportDpi);

            // Rename project by pressing Enter without clicking RenameDocumentButton
            var titleBox = InspectorUi.Visible<TextBox>(page, "DocumentTitleInputBox");
            titleBox.Focus();
            vm.EditableDocumentTitle = "مشروع الهوية السريع";
            titleBox.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Enter,
            });
            InspectorUi.Layout(window);
            Assert.Equal("مشروع الهوية السريع", vm.DocumentTitle);
        }
        finally
        {
            window.Close();
        }
    }
}
