using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.App.Views.Dialogs;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Persistence;
using Ziwa.Application.Printing;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class SmartPrintRangeHeadlessTests
{
    [AvaloniaFact]
    public async Task Prepare_OnlyReviewsInsertedSheets_ThenPrintsCalibratedJobAndRestoresDefaults()
    {
        var printer = new RecordingPrinter();
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(services, printer, new RecordingExports());
        var prefs = services.GetRequiredService<IUserPreferencesService>();
        var dialog = new PrintExportDialogView { DataContext = vm };
        var window = new Window { Content = dialog, Width = 1200, Height = 850 };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            Assert.True(InspectorUi.Visible<Button>(dialog, "OpenSmartPrintButton").IsEnabled);
            int enumerations = printer.Enumerations;
            await PrepareAsync(vm);
            InspectorUi.Layout(window);
            Assert.Equal(enumerations, printer.Enumerations);
            Assert.Empty(printer.Jobs);
            Assert.False(vm.CanOpenSmartPrint);
            Assert.Contains("الدفعة فقط", InspectorUi.Visible<TextBlock>(dialog, "SmartPrintRangeIndicator").Text);
            Assert.DoesNotContain(dialog.GetVisualDescendants().OfType<Control>(), c =>
                c.IsEffectivelyVisible && c.Name is "PrintAllPagesCheckBox" or "OpenSmartPrintButton" or "FitPrintToPrintableAreaButton");
            Assert.False(InspectorUi.Visible<ComboBox>(dialog, "PrintScaleModeComboBox").IsEnabled);
            Assert.Equal("صفحة 1 من 2", vm.PrintPreviewPageIndicatorText);
            Assert.False(vm.CanPreviewPreviousPage);
            InspectorUi.Click(window, InspectorUi.Visible<Button>(dialog, "PrintPreviewNextPageButton"));
            Assert.Equal("صفحة 2 من 2", vm.PrintPreviewPageIndicatorText);
            Assert.False(vm.CanPreviewNextPage);
            vm.PreviewNextPageCommand.Execute(null);
            Assert.Equal(2, vm.Document.ActivePageIndex);
            Assert.Equal(1, vm.PrintCopies);
            Assert.Equal(PrintScaleMode.FitToPrintableArea, prefs.Current.LastPrintScaleMode);

            vm.PrintCopies = 3;
            vm.FitPrintToPrintableAreaCommand.Execute(null);
            vm.PrintIncludeBleed = true;
            await vm.ExecuteDirectPrintCommand.ExecuteAsync(null);
            DirectPrintJobTicket ticket = Assert.Single(printer.Jobs);
            Assert.Equal(ExportPageRangeKind.SpecificPages, ticket.PageRange);
            Assert.Equal(new[] { 1, 2 }, ticket.SpecificPageIndices.ToArray());
            Assert.Equal(3, ticket.Copies);
            Assert.Equal("Studio", ticket.PrinterName);
            Assert.Equal(PrintOrientationKind.Landscape, ticket.Orientation);
            Assert.Equal((1.5, -2.0), (ticket.OffsetXMm, ticket.OffsetYMm));
            Assert.True(ticket.Borderless);
            Assert.True(ticket.PlannedPrintableAreaMm is { X: > 0, Y: > 0 });
            Assert.Contains("هوامش الطابعة", vm.PrintCalibrationSummaryText);
            Assert.Equal(PrintScaleMode.ActualSize1To1, ticket.ScaleMode);
            Assert.False(ticket.IncludeBleed || ticket.IncludeCropMarks || ticket.IncludeRegistrationMarks || ticket.IncludeCutContour);

            vm.ClosePrintDialogCommand.Execute(null);
            Assert.False(vm.IsSmartPrintRangeActive);
            Assert.True(vm.PrintAllPages);
            Assert.Equal(7, vm.PrintCopies);
            Assert.True(vm.PrintIncludeBleed && vm.PrintIncludeCropMarks && vm.PrintIncludeRegistrationMarks && vm.PrintIncludeCutContour);
            Assert.Equal(PrintScaleMode.FitToPrintableArea, vm.SelectedPrintScaleMode);
            vm.OpenPrintDialogCommand.Execute(null);
            await vm.ExecuteDirectPrintCommand.ExecuteAsync(null);
            Assert.Equal(ExportPageRangeKind.AllPages, printer.Jobs[1].PageRange);
            Assert.True(printer.Jobs[1].SpecificPageIndices.IsDefaultOrEmpty);
            Assert.Equal("صفحة 3 من 4", vm.PrintPreviewPageIndicatorText);
        }
        finally
        {
            vm.ClosePrintDialogCommand.Execute(null);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task BetterPortraitLayout_UsesCalibratedOrientationForJobAndRestoresLandscapeOnClose()
    {
        var printer = new RecordingPrinter();
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(services, printer, new RecordingExports());
        var original = vm.ActivePage;
        Assert.Equal(PrintOrientationKind.Landscape, vm.SelectedPrintOrientation);
        await vm.OpenSmartPrintCommand.ExecuteAsync(null);
        vm.SmartAllowRotation = false;
        vm.SmartBulkWidthMm = 190;
        vm.SmartBulkHeightMm = 140;
        vm.SmartBulkCopies = 1;
        vm.SmartBulkApplyCommand.Execute(null);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (vm.IsSmartPlanning) { await Task.Delay(15, timeout.Token); }

        var best = Assert.IsType<SmartPrintLayout>(vm.SelectedSmartLayout);
        Assert.Single(best.Sheets);
        Assert.Equal(PrintOrientationKind.Portrait, best.Paper!.Orientation);
        Assert.Equal(PrintOrientationKind.Landscape, vm.SelectedPrintOrientation);
        Assert.Same(original, vm.ActivePage);
        vm.SmartCostEnabled = true;
        vm.SmartPaperCost = 1;
        vm.SmartPrintCost = 2;
        string oneSheetCost = vm.SmartCostText;
        vm.SelectedSmartLayout = vm.SmartAlternatives.First(a => a.Paper!.Orientation == PrintOrientationKind.Landscape);
        Assert.Equal(2, vm.SelectedSmartLayout.Sheets.Length);
        Assert.NotEqual(oneSheetCost, vm.SmartCostText);
        Assert.True(vm.SmartPreviewBitmap!.Width > vm.SmartPreviewBitmap.Height);
        vm.SelectedSmartLayout = best;
        Assert.True(vm.SmartPreviewBitmap!.Height > vm.SmartPreviewBitmap.Width);
        vm.PrepareSmartPrintCommand.Execute(null);
        Assert.True(vm.IsSmartPrintRangeActive);
        Assert.Equal((210d, 297d), (vm.ActivePage.WidthMm, vm.ActivePage.HeightMm));
        Assert.Equal(PrintOrientationKind.Portrait, vm.SelectedPrintOrientation);
        Assert.False(vm.HasHardwareMarginClipWarning);
        await vm.ExecuteDirectPrintCommand.ExecuteAsync(null);
        DirectPrintJobTicket issued = Assert.Single(printer.Jobs);
        Assert.Equal(PrintOrientationKind.Portrait, issued.Orientation);
        Assert.Equal(best.Paper.PrintableArea, issued.PlannedPrintableAreaMm);
        Assert.Equal(1, Assert.Single(issued.SpecificPageIndices));
        vm.ClosePrintDialogCommand.Execute(null);
        Assert.Equal(PrintOrientationKind.Landscape, vm.SelectedPrintOrientation);
        Assert.Same(original, vm.Document.Pages[0]);
    }

    [AvaloniaFact]
    public async Task Exports_UseSpecificSheetsExceptCurrentSheetTiff_WithoutChangingDocumentDpi()
    {
        var exports = new RecordingExports();
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(dialogs: new ExportDialogs(), useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(services, new RecordingPrinter(), exports);
        await PrepareAsync(vm);
        vm.PreviewNextPageCommand.Execute(null);
        ZiwaDocument before = vm.Document;
        var prefs = services.GetRequiredService<IUserPreferencesService>();
        var previousDpi = prefs.Current.LastExportDpi;
        vm.SelectedExportDpiOption = vm.AvailableExportDpiOptions.Single(o => o.Dpi == 600);
        await vm.ExportVectorPdfCommand.ExecuteAsync(null);
        await vm.ExportPngCommand.ExecuteAsync(null);
        await vm.ExportJpegCommand.ExecuteAsync(null);
        await vm.ExportCmykTiffCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "pdf", "png", "jpg", "tiff" }, exports.Calls.Select(call => call.Format));
        Assert.All(exports.Calls, call =>
        {
            Assert.False(call.HasMarks);
            Assert.Equal(600, call.Dpi);
        });
        Assert.All(exports.Calls.Take(3), call =>
        {
            Assert.Equal(ExportPageRangeKind.SpecificPages, call.Range);
            Assert.Equal(new[] { 1, 2 }, call.Indices.ToArray());
        });
        Assert.Equal(2, vm.Document.ActivePageIndex);
        vm.ClosePrintDialogCommand.Execute(null);
        Assert.Same(before, vm.Document);
        Assert.Equal(previousDpi, prefs.Current.LastExportDpi);
        Assert.Equal(before.PrintSettings.ExportDpi, vm.SelectedExportDpiOption?.Dpi);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangedProjectOrMissingSheetDuringSavePicker_CannotExportReplacementPages(bool replaceProject)
    {
        var dialogs = new ExportDialogs();
        var exports = new RecordingExports();
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(dialogs: dialogs, useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(services, new RecordingPrinter(), exports);
        await PrepareAsync(vm);
        dialogs.OnPick = () =>
        {
            if (replaceProject)
            {
                vm.Session.ReplaceDocument(vm.Document); // Even the same IDs in a new session are stale.
            }
            else
            {
                vm.Session.ApplyCommand("حذف ورقة", doc => doc with { Pages = doc.Pages.RemoveAt(2) });
            }
        };
        await vm.ExportVectorPdfCommand.ExecuteAsync(null);
        Assert.Empty(exports.Calls);
        Assert.False(vm.IsSmartPrintRangeActive);
        Assert.False(vm.IsPrintDialogOpen);
        Assert.Null(vm.PrintSheetPreviewBitmap);
        Assert.Equal(7, vm.PrintCopies);
    }

    private static MainWindowViewModel CreateStudio(ServiceProvider services, RecordingPrinter printer, RecordingExports exports)
    {
        var session = services.GetRequiredService<DocumentSession>();
        ZiwaDocument doc = session.CommittedDocument;
        ImageNode image = Assert.Single(doc.ActivePage.Nodes.OfType<ImageNode>()) with
        {
            BoundsMm = new RectMm(10, 10, 160, 160),
            Border = null,
            Shadow = null,
            RotationDeg = 0,
            IsLocked = false,
        };
        // Two large photos require two sheets. The source and a trailing page must both be excluded.
        var source = new PageModel(PageId.New(), "Source", 297, 210, 3, 0, new SolidBackground(ColorRgba.White),
            [image, image with { Id = NodeId.New() }]);
        var other = source with { Id = PageId.New(), Name = "Other", Nodes = [] };
        session.ReplaceDocument(doc with { Pages = [source, other], ActivePageIndex = 0 });
        var vm = ActivatorUtilities.CreateInstance<MainWindowViewModel>(services, printer, exports);
        vm.OpenPrintDialogCommand.Execute(null);
        vm.SelectedPrinter = vm.AvailablePrinters.Single(p => p.PrinterName == "Studio");
        vm.SelectedPrintOrientation = PrintOrientationKind.Landscape;
        vm.PrintOffsetXMm = 1.5;
        vm.PrintOffsetYMm = -2;
        vm.PrintBorderless = true;
        vm.SelectedPrintScaleMode = PrintScaleMode.FitToPrintableArea;
        vm.PrintCopies = 7;
        vm.PrintIncludeBleed = vm.PrintIncludeCropMarks = vm.PrintIncludeRegistrationMarks = vm.PrintIncludeCutContour = true;
        return vm;
    }

    private static async Task PrepareAsync(MainWindowViewModel vm)
    {
        await vm.OpenSmartPrintCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(vm.CanApplySmartPrint, vm.SmartErrorText);
        vm.PrepareSmartPrintCommand.Execute(null);
        Assert.True(vm.IsPrintDialogOpen && vm.IsSmartPrintRangeActive);
        Assert.Equal(4, vm.Document.Pages.Length);
    }

    private sealed class RecordingPrinter : IPrintSpooler
    {
        public int Enumerations { get; private set; }
        public List<DirectPrintJobTicket> Jobs { get; } = [];
        public IReadOnlyList<PrinterDeviceInfo> EnumeratePrinters()
        {
            Enumerations++;
            return [new("Default", true, true, ""), new("Studio", false, true, "")];
        }

        public HardwarePrintCapabilities QueryCapabilities(string printerName, PrintOrientationKind orientation) =>
            PrintCalibrationPlanner.CreateVirtualA4Capabilities(printerName, orientation);

        public Task<PrintJobSubmissionResult> PrintDocumentAsync(ZiwaDocument document, DirectPrintJobTicket ticket, CancellationToken cancellationToken)
        {
            Jobs.Add(ticket);
            var caps = QueryCapabilities(ticket.PrinterName, ticket.Orientation);
            var plan = PrintCalibrationPlanner.ComputeCalibrationPlan(document.ActivePage, caps, ticket);
            return Task.FromResult(new PrintJobSubmissionResult(1, 2, ticket.PrinterName, plan));
        }

        public bool CancelSpoolJob(string printerName, int spoolJobId) => false;
    }

    private sealed record ExportCall(string Format, double Dpi, bool HasMarks, ExportPageRangeKind Range, ImmutableArray<int> Indices);

    private sealed class RecordingExports : IPageExportService
    {
        public List<ExportCall> Calls { get; } = [];

        public Task<ExportArtifactResult> ExportActivePageAsync(string destinationPath, double dpi, bool asJpeg, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ExportArtifactResult> ExportVectorPdfAsync(string destinationPath, double dpi, ExportPageRangeKind pageRange,
            bool includeBleed, bool includeCropMarks, bool includeRegistrationMarks, bool includeCutContour,
            ImmutableArray<int> specificPageIndices, CancellationToken cancellationToken)
        {
            Calls.Add(new("pdf", dpi, includeBleed || includeCropMarks || includeRegistrationMarks || includeCutContour, pageRange, specificPageIndices));
            return Task.FromResult(new ExportArtifactResult(destinationPath, 1, 1, dpi, 1));
        }

        public Task<ImmutableArray<ExportArtifactResult>> ExportPagesRasterAsync(string destinationPathOrPattern, double dpi, ExportPageRangeKind pageRange,
            bool asJpeg, bool includeBleed, bool includeCropMarks, bool includeRegistrationMarks, bool includeCutContour,
            ImmutableArray<int> specificPageIndices, CancellationToken cancellationToken)
        {
            Calls.Add(new(asJpeg ? "jpg" : "png", dpi, includeBleed || includeCropMarks || includeRegistrationMarks || includeCutContour, pageRange, specificPageIndices));
            return Task.FromResult(ImmutableArray.Create(new ExportArtifactResult(destinationPathOrPattern, 1, 1, dpi, 1)));
        }

        public Task<ExportArtifactResult> ExportActivePageCmykTiffAsync(string destinationPath, double dpi, CmykProfileKind profileKind,
            string? customIccFilePath, bool includeBleed, bool includeCropMarks, bool includeRegistrationMarks, bool includeCutContour,
            CancellationToken cancellationToken)
        {
            Calls.Add(new("tiff", dpi, includeBleed || includeCropMarks || includeRegistrationMarks || includeCutContour, ExportPageRangeKind.ActivePageOnly, []));
            return Task.FromResult(new ExportArtifactResult(destinationPath, 1, 1, dpi, 1));
        }
    }

    private sealed class ExportDialogs : IProjectDialogs
    {
        public Action? OnPick { get; set; }
        public bool CanPickExportSavePath => true;
        public Task<string?> PickSaveExportAsync(string suggestedFileName, string extension, string fileTypeLabel, CancellationToken cancellationToken)
        {
            OnPick?.Invoke();
            return Task.FromResult<string?>(suggestedFileName);
        }

        public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> PickSaveProjectAsync(string title, string? currentPath, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> PickOpenBackupAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> PickSaveBackupAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
