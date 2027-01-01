using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Dialogs;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Commands;
using Ziwa.Application.Persistence;
using Ziwa.Application.Printing;
using Ziwa.Application.Session;
using Ziwa.Application.Workspace;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering;

namespace Ziwa.App.Tests;

public sealed class PrintExportStudioHeadlessTests
{
    [AvaloniaFact]
    public void CutContourOffsetMm_LoadUndoAndRedoSyncFieldAndLivePreviewWithoutExtraCommands()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider();
        MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
        var shape = new ShapeNode(NodeId.New(), "Square", new RectMm(10, 5, 10, 10),
            ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.White));
        var page = new PageModel(PageId.New(), "Sheet", 30, 20, 0, 0, new SolidBackground(ColorRgba.White), [shape]);
        vm.Session.ReplaceDocument(vm.Document with
        {
            Pages = [page],
            ActivePageIndex = 0,
            PrintSettings = vm.Document.PrintSettings with { CutContourOffsetMm = 2.5 },
        });
        Assert.Equal(2.5, vm.PrintCutContourOffsetMm);
        Assert.Equal(0, vm.Session.UndoCount);

        vm.PrintIncludeCutContour = true;
        vm.IsPrintDialogOpen = true;
        try
        {
            byte[] expanded = Assert.IsType<SKBitmap>(vm.PrintSheetPreviewBitmap).Bytes;
            vm.PrintCutContourOffsetMm = 0.0;
            Assert.Equal(0.0, vm.Document.PrintSettings.CutContourOffsetMm);
            Assert.Equal(1, vm.Session.UndoCount);
            byte[] original = Assert.IsType<SKBitmap>(vm.PrintSheetPreviewBitmap).Bytes;
            Assert.NotEqual(expanded, original);

            Assert.True(vm.Session.Undo());
            Assert.Equal(2.5, vm.PrintCutContourOffsetMm);
            Assert.Equal(0, vm.Session.UndoCount);
            Assert.Equal(expanded, Assert.IsType<SKBitmap>(vm.PrintSheetPreviewBitmap).Bytes);

            Assert.True(vm.Session.Redo());
            Assert.Equal(0.0, vm.PrintCutContourOffsetMm);
            Assert.Equal(1, vm.Session.UndoCount);
            Assert.Equal(original, Assert.IsType<SKBitmap>(vm.PrintSheetPreviewBitmap).Bytes);
        }
        finally
        {
            vm.ClosePrintDialogCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void PrintDialog_LivePreviewUpdatesOnOptionsOffsetScaleAndMultiPageNavigation()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider();
        MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            InspectorUi.Layout(window);

            // Create 2-page document (Front & Back)
            vm.EnsureOrToggleFrontBackCommand.Execute(null);
            Assert.Equal(2, vm.Document.Pages.Length);
            Assert.Equal(1, vm.Document.ActivePageIndex);

            vm.OpenPrintDialogCommand.Execute(null);
            InspectorUi.Layout(window);
            Assert.True(vm.IsPrintDialogOpen);

            var dialog = InspectorUi.Visible<PrintExportDialogView>(window);
            var previewControl = InspectorUi.Visible<SkiaBitmapPreviewControl>(dialog, "PrintSheetPreviewControl");
            var dimsBadge = InspectorUi.Visible<TextBlock>(dialog, "ExportOutputDimensionsBadge");
            var pageIndicator = InspectorUi.Visible<TextBlock>(dialog, "PrintPreviewPageIndicator");

            Assert.NotNull(vm.PrintSheetPreviewBitmap);
            Assert.Same(vm.PrintSheetPreviewBitmap, previewControl.PreviewBitmap);
            Assert.Equal("صفحة 2 من 2", pageIndicator.Text);
            Assert.Contains("px", dimsBadge.Text);

            // Navigate to previous page while Print Studio is open
            SKBitmap? page2Bmp = vm.PrintSheetPreviewBitmap;
            var prevBtn = InspectorUi.Visible<Button>(dialog, "PrintPreviewPreviousPageButton");
            Assert.True(prevBtn.IsEnabled);
            InspectorUi.Click(window, prevBtn);
            Assert.Equal(0, vm.Document.ActivePageIndex);
            Assert.Equal("صفحة 1 من 2", pageIndicator.Text);
            Assert.NotNull(vm.PrintSheetPreviewBitmap);
            Assert.NotSame(page2Bmp, vm.PrintSheetPreviewBitmap);

            // Flip Portrait -> Landscape updates preview aspect
            Assert.True(vm.PrintSheetPreviewBitmap!.Height > vm.PrintSheetPreviewBitmap.Width);
            vm.SelectedPrintOrientation = PrintOrientationKind.Landscape;
            InspectorUi.Layout(window);
            Assert.True(vm.PrintSheetPreviewBitmap!.Width > vm.PrintSheetPreviewBitmap.Height);

            // Toggle Bleed + Registration Marks + CutContour updates badge & preview
            string badgeBeforeMarks = vm.ExportOutputDimensionsBadgeText;
            SKBitmap? bmpBeforeMarks = vm.PrintSheetPreviewBitmap;
            vm.PrintIncludeBleed = true;
            vm.PrintIncludeRegistrationMarks = true;
            vm.PrintIncludeCutContour = true;
            InspectorUi.Layout(window);
            Assert.NotEqual(badgeBeforeMarks, vm.ExportOutputDimensionsBadgeText);
            Assert.NotSame(bmpBeforeMarks, vm.PrintSheetPreviewBitmap);

            // Physical offset updates summary, preview, and Reset button restores 0
            SKBitmap? bmpBeforeOffset = vm.PrintSheetPreviewBitmap;
            vm.PrintOffsetXMm = 4.5;
            vm.PrintOffsetYMm = -2.0;
            InspectorUi.Layout(window);
            Assert.True(vm.HasNonZeroPrintOffset);
            Assert.NotSame(bmpBeforeOffset, vm.PrintSheetPreviewBitmap);
            Assert.Contains("إزاحة", vm.PrintCalibrationSummaryText);

            var resetBtn = InspectorUi.Visible<Button>(dialog, "ResetPrintOffsetsButton");
            Assert.True(resetBtn.IsEnabled);
            InspectorUi.Click(window, resetBtn);
            Assert.Equal(0.0, vm.PrintOffsetXMm);
            Assert.Equal(0.0, vm.PrintOffsetYMm);
            Assert.False(vm.HasNonZeroPrintOffset);

            // Switch PrintScaleMode to FitToPrintableArea
            vm.SelectedPrintScaleModeOption = vm.AvailablePrintScaleModeOptions.First(o => o.Mode == PrintScaleMode.FitToPrintableArea);
            InspectorUi.Layout(window);
            Assert.Equal(PrintScaleMode.FitToPrintableArea, vm.SelectedPrintScaleMode);
            Assert.Contains("ملاءمة", vm.PrintCalibrationSummaryText);

            // Selecting CustomIcc reveals the ICC file picker panel
            vm.SelectedCmykProfileOption = vm.AvailableCmykProfileOptions.First(o => o.Kind == CmykProfileKind.CustomIcc);
            InspectorUi.Layout(window);
            Assert.True(vm.IsCustomCmykProfileSelected);
            var iccPanel = InspectorUi.Visible<Grid>(dialog, "CustomIccPickerPanel");
            Assert.True(iccPanel.IsVisible);

            // Closing dialog releases preview bitmap cleanly
            vm.ClosePrintDialogCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(vm.PrintSheetPreviewBitmap);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task PrintDialog_HeavyExportWaitBarAndCancellation_CancelOperationCleanly()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider();
        var blockingExport = new CancellableBlockingExportService();
        using var vm = new MainWindowViewModel(
            sp.GetRequiredService<DocumentSession>(),
            sp.GetRequiredService<CommandRegistry>(),
            sp.GetRequiredService<SceneRenderer>(),
            blockingExport,
            sp.GetRequiredService<IFreeformToCollageService>(),
            sp.GetRequiredService<StudioBrandKit>(),
            sp.GetRequiredService<IPlatformCapabilities>(),
            sp.GetRequiredService<ProjectWorkspace>(),
            sp.GetService<IAssetRegistrar>(),
            sp.GetService<IPrintSpooler>());

        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            vm.OpenPrintDialogCommand.Execute(null);
            InspectorUi.Layout(window);

            var dialog = InspectorUi.Visible<PrintExportDialogView>(window);

            // Start long-running Vector PDF export
            Task exportTask = vm.ExportVectorPdfCommand.ExecuteAsync(null);
            await blockingExport.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            InspectorUi.Layout(window);

            Assert.True(vm.IsPrintExportBusy);
            Assert.False(vm.CanExecutePrintOrExport);
            var waitPanel = InspectorUi.Visible<StudioCard>(dialog, "PrintExportWaitPanel");
            var cancelBtn = InspectorUi.Visible<Button>(waitPanel, "CancelActivePrintExportButton");
            Assert.True(cancelBtn.IsEffectivelyVisible);
            Assert.True(cancelBtn.IsEnabled);

            // Click cancel button in UI
            InspectorUi.Click(window, cancelBtn);
            await exportTask.WaitAsync(TimeSpan.FromSeconds(5));
            InspectorUi.Layout(window);

            Assert.True(blockingExport.WasCancelled);
            Assert.False(vm.IsPrintExportBusy);
            Assert.True(vm.CanExecutePrintOrExport);
            Assert.Equal("تم إلغاء تصدير PDF", vm.StatusMessage);
        }
        finally
        {
            window.Close();
        }
    }

    private sealed class CancellableBlockingExportService : IPageExportService
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool WasCancelled { get; private set; }

        public Task<ExportArtifactResult> ExportActivePageAsync(
            string destinationPath,
            double dpi,
            bool asJpeg = false,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ImmutableArray<ExportArtifactResult>> ExportPagesRasterAsync(
            string destinationPathOrPattern,
            double dpi,
            ExportPageRangeKind pageRange = ExportPageRangeKind.AllPages,
            bool asJpeg = false,
            bool includeBleed = false,
            bool includeCropMarks = false,
            bool includeRegistrationMarks = false,
            bool includeCutContour = false,
            ImmutableArray<int> specificPageIndices = default,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async Task<ExportArtifactResult> ExportVectorPdfAsync(
            string destinationPath,
            double dpi,
            ExportPageRangeKind pageRange = ExportPageRangeKind.AllPages,
            bool includeBleed = false,
            bool includeCropMarks = false,
            bool includeRegistrationMarks = false,
            bool includeCutContour = false,
            ImmutableArray<int> specificPageIndices = default,
            CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return new ExportArtifactResult(destinationPath, 100, 100, dpi, 100);
            }
            catch (OperationCanceledException)
            {
                WasCancelled = true;
                throw;
            }
        }

        public Task<ExportArtifactResult> ExportActivePageCmykTiffAsync(
            string destinationPath,
            double dpi,
            CmykProfileKind profileKind = CmykProfileKind.CoatedFogra39,
            string? customIccFilePath = null,
            bool includeBleed = false,
            bool includeCropMarks = false,
            bool includeRegistrationMarks = false,
            bool includeCutContour = false,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
