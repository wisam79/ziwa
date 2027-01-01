using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;

namespace Ziwa.App.Tests;

public sealed class ToolSurfacePolishHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(960, 640, true)]
    [InlineData(960, 640, false)]
    [InlineData(1360, 860, true)]
    [InlineData(1360, 860, false)]
    public void ToolSurfaces_KeepPreviewsAndActionsInsideTheirOwnRegions(int width, int height, bool dark)
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var app = global::Avalonia.Application.Current!;
        ThemeVariant? previousTheme = app.RequestedThemeVariant;
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        string longStatus = string.Concat(Enumerable.Repeat("جارٍ تجهيز المستند ومراجعة الهوامش والإطارات المحددة للطباعة. ", 12));
        try
        {
            vm.IsDarkTheme = dark;
            window.Show();
            InspectorUi.Layout(window);
            Assert.Equal(dark ? ThemeVariant.Dark : ThemeVariant.Light, window.ActualThemeVariant);

            vm.IsPrintDialogOpen = true;
            vm.HasHardwareMarginClipWarning = true;
            vm.LastSpoolPrinterName = "Preview";
            vm.LastSpoolJobId = 1;
            vm.LastExportedFilePath = "preview.pdf";
            vm.PrintExportBusyStatusText = longStatus;
            vm.IsPrintExportBusy = true;
            Grid print = CheckDialog(window, "PrintBusyStatus", "ExecuteDirectPrintButton", "CancelLastPrintJobButton",
                "OpenLastExportFolderButton", "ExportVectorPdfButton", "ExportCmykTiffButton", "ExportRasterPngButton",
                "ExportRasterJpegButton", "CancelActivePrintExportButton");
            CheckPreview(print, "PrintSettingsScroll", "PrintSheetPreviewControl", "PrinterDeviceComboBox", 190);
            CheckRow(print, "PrintPreviewPreviousPageButton", "PrintPreviewNextPageButton", "FitPrintToPrintableAreaButton");
            vm.IsPrintExportBusy = false;
            vm.IsPrintDialogOpen = false;

            vm.IsStickerStudioOpen = true;
            Grid stickers = CheckDialog(window, null, "StudioRandomPaletteButton", "StudioFillSheetButton", "StudioApplyStickerButton");
            CheckPreview(stickers, "StickerSettingsScroll", "StickerStudioPreviewControl", "StickerTemplateComboBox", 280);
            var presets = InspectorUi.Visible<ItemsControl>(stickers, "StickerPalettePresets");
            var settings = InspectorUi.Visible<ScrollViewer>(stickers, "StickerSettingsScroll");
            presets.BringIntoView();
            InspectorUi.Layout(window);
            var buttons = presets.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
            Assert.Equal(vm.CuratedStickerPalettePresets.Count, buttons.Length);
            foreach (Button button in buttons)
            {
                var label = InspectorUi.Visible<TextBlock>(button);
                Assert.False(string.IsNullOrWhiteSpace(label.Text));
                Assert.Equal(AutomationProperties.GetName(button), label.Text);
                Inside(button, label, 30, 10);
                Inside(settings, button, 100, 28);
            }
            vm.IsStickerStudioOpen = false;

            vm.IsDocumentScannerOpen = true;
            vm.ScannerStatusText = longStatus;
            vm.ScannerPreviewSummaryText = longStatus;
            Grid scanner = CheckDialog(window, "ScannerStatus", "InsertAllRegionsCheckBox", "InsertScannedToCollageButton",
                "InsertScannedToFreeformButton");
            Rect source = Canvas<ScannerQuadCanvasControl>(scanner, "ScannerQuadCanvas", 410, 270);
            Rect result = Canvas<SkiaBitmapPreviewControl>(scanner, "ScannerRectifiedPreview", 315, 270);
            Assert.False(source.Intersects(result));
            Assert.Equal(source.Height, result.Height, 1);
            CheckRow(scanner, "ScanDetectionModeComboBox", "RedetectScanRegionsButton", "RotateScanRegionButton",
                "SplitCardHorizontalButton", "SplitCardVerticalButton", "AddScanRegionButton", "ResetFullQuadButton",
                "RemoveScanRegionButton", "ScanFilterComboBox", "ApplyScanFilterAllButton");
            vm.IsDocumentScannerOpen = false;

            vm.IsMaskEditorOpen = true;
            vm.MaskEditorTargetTitle = "صورة المستند قبل عزل الخلفية";
            vm.SelectedMaskPreviewModeOption = vm.AvailableMaskPreviewModes[1];
            Grid mask = CheckDialog(window, "MaskBrushInstruction", "CancelMaskEditorButton", "ApplyMaskEditorButton");
            Rect canvas = Canvas<MaskBrushCanvasControl>(mask, "MaskBrushCanvas", 760, height == 640 ? 270 : 440);
            CheckRow(mask, "EraseBrushModeButton", "RestoreBrushModeButton", "MaskStrokeUndoButton", "MaskStrokeRedoButton",
                "InvertMaskButton", "ResetAutoMaskButton", "ResetMaskViewButton", "MaskPreviewModeComboBox");
            var sliders = mask.GetVisualDescendants().OfType<Slider>().Where(s => s.IsEffectivelyVisible).ToArray();
            Assert.Equal(3, sliders.Length);
            foreach (Slider slider in sliders)
            {
                Assert.True(Inside(mask, slider, 90, 10).Top >= canvas.Bottom);
            }
        }
        finally
        {
            window.Close();
            app.RequestedThemeVariant = previousTheme;
        }
    }

    private static Grid CheckDialog(Window window, string? status, params string[] actions)
    {
        InspectorUi.Layout(window);
        var shell = InspectorUi.Visible<StudioDialogShell>(window);
        Assert.Equal(FlowDirection.RightToLeft, shell.FlowDirection);
        Assert.False(shell.ScrollableBody);
        var card = InspectorUi.Visible<Border>(shell, "PART_DialogCard");
        var footer = InspectorUi.Visible<Border>(shell, "PART_Footer");
        var body = Assert.IsType<Grid>(shell.Content);
        Inside(window, card, 800, 400);
        Assert.True(Inside(card, body, 760, 300).Bottom <= Inside(card, footer, 760, 28).Top);
        CheckRow(footer, actions);
        if (status is not null)
        {
            var text = InspectorUi.Visible<TextBlock>(footer, status);
            Rect bounds = Inside(footer, text, 80, 10);
            Assert.InRange(bounds.Height, 10, 58);
            foreach (string name in actions)
            {
                Assert.False(bounds.Intersects(InspectorUi.BoundsIn(InspectorUi.Visible<Control>(footer, name), footer)), name);
            }
        }
        return body;
    }

    private static void CheckPreview(Grid body, string column, string preview, string selector, double minHeight)
    {
        var settings = InspectorUi.Visible<ScrollViewer>(body, column);
        Rect panel = Inside(body, settings, 310, 300);
        Inside(settings, InspectorUi.Visible<ComboBox>(settings, selector), 150, 28);
        Rect image = Canvas<SkiaBitmapPreviewControl>(body, preview, 440, minHeight);
        Assert.True(image.Width > panel.Width);
        Assert.False(image.Intersects(panel));
    }

    private static Rect Canvas<T>(Grid body, string name, double width, double height) where T : Control
    {
        var canvas = InspectorUi.Visible<T>(body, name);
        Assert.Equal(FlowDirection.LeftToRight, canvas.FlowDirection);
        Assert.Empty(canvas.GetVisualAncestors().TakeWhile(a => a != body).OfType<ScrollViewer>());
        return Inside(body, canvas, width, height);
    }

    private static void CheckRow(Control parent, params string[] names)
    {
        var occupied = new List<Rect>();
        foreach (string name in names)
        {
            Rect bounds = Inside(parent, InspectorUi.Visible<Control>(parent, name), 28, 28);
            Assert.False(occupied.Any(other => other.Intersects(bounds)), $"{name} overlaps another action: {bounds}");
            occupied.Add(bounds);
        }
    }

    private static Rect Inside(Control owner, Control child, double width, double height)
    {
        Rect rect = InspectorUi.BoundsIn(child, owner);
        Assert.True(rect.Width >= width && rect.Height >= height && rect.Left >= -1 && rect.Top >= -1 &&
                    rect.Right <= owner.Bounds.Width + 1 && rect.Bottom <= owner.Bounds.Height + 1,
            $"{child.Name ?? child.GetType().Name}: {rect}, expected at least {width} × {height} within {owner.Name} {owner.Bounds.Size}");
        return rect;
    }
}
