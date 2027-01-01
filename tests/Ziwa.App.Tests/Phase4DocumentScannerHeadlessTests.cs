using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Scanner;
using Ziwa.Infrastructure.Scanner;
using Ziwa.Rendering.Assets;

namespace Ziwa.App.Tests;

public sealed class Phase4DocumentScannerHeadlessTests
{
    [AvaloniaFact]
    public async Task Detection_UsesLastExplicitFilter_NotTheLastRegionVisited()
    {
        string tempRoot = Directory.CreateTempSubdirectory("ziwa-scan-filter-").FullName;
        try
        {
            var storage = new ProjectStorageOptions(tempRoot);
            using (ServiceProvider sp = Bootstrapper.BuildServiceProvider(storage))
            {
                var vm = sp.GetRequiredService<MainWindowViewModel>();
                AssetId asset = sp.GetRequiredService<AssetStore>().RegisterAsset(CreateTwoCardScanPng(520, 360));
                await vm.OpenScannerWithAssetAsync(asset);
                Assert.Equal(2, vm.ScannerRegions.Count);
                vm.SelectedScanFilterOption = vm.AvailableScanFilterOptions.Single(o => o.Filter == DocumentScanFilterKind.OtsuBlackAndWhite);
                vm.SelectedScannerRegionIndex = 1;
                Assert.Equal(vm.ScannerRegions[1].Filter, vm.SelectedScanFilterOption.Filter);
                Assert.NotEqual(vm.ScannerRegions[0].Filter, vm.ScannerRegions[1].Filter);
                Assert.Equal(DocumentScanFilterKind.OtsuBlackAndWhite, sp.GetRequiredService<IUserPreferencesService>().Current.LastScanFilter);
                vm.CloseDocumentScannerCommand.Execute(null);
                await vm.OpenScannerWithAssetAsync(asset);
                Assert.Equal(2, vm.ScannerRegions.Count);
                Assert.All(vm.ScannerRegions, r => Assert.Equal(DocumentScanFilterKind.OtsuBlackAndWhite, r.Filter));
                Assert.Equal(DocumentScanFilterKind.OtsuBlackAndWhite, vm.SelectedScanFilterOption.Filter);
            }

            using ServiceProvider reopened = Bootstrapper.BuildServiceProvider(storage);
            var next = reopened.GetRequiredService<MainWindowViewModel>();
            AssetId other = reopened.GetRequiredService<AssetStore>().RegisterAsset(CreateTwoCardScanPng(540, 380));
            await next.OpenScannerWithAssetAsync(other);
            Assert.NotEmpty(next.ScannerRegions);
            Assert.All(next.ScannerRegions, r => Assert.Equal(DocumentScanFilterKind.OtsuBlackAndWhite, r.Filter));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task DocumentScannerView_MagnifierCornerDragIdSplitAndSingleUndoInsert_WorkEndToEnd()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-p403-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(tempRoot));
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            AssetStore assetStore = sp.GetRequiredService<AssetStore>();
            AssetId scanAssetId = assetStore.RegisterAsset(CreateTwoCardScanPng(520, 360));

            var window = new MainWindow { DataContext = vm };
            window.Show();

            DocumentScannerView scannerView = Assert.Single(window.GetVisualDescendants().OfType<DocumentScannerView>());
            Assert.Equal(FlowDirection.RightToLeft, scannerView.FlowDirection);
            foreach (Button btn in scannerView.GetVisualDescendants().OfType<Button>())
            {
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(btn)));
                Assert.NotNull(ToolTip.GetTip(btn));
            }

            await vm.OpenScannerWithAssetAsync(scanAssetId);
            Assert.True(vm.IsDocumentScannerOpen);
            Assert.Equal(2, vm.ScannerRegions.Count);
            Assert.NotNull(vm.ScannerSourceBitmap);
            Assert.NotNull(vm.ScannerRectifiedPreviewBitmap);

            // Force layout pass so ScannerQuadCanvasControl has non-zero bounds for corner drag + loupe test
            window.UpdateLayout();
            ScannerQuadCanvasControl quadCanvas = Assert.Single(scannerView.GetVisualDescendants().OfType<ScannerQuadCanvasControl>());
            Assert.True(quadCanvas.TryGetCornerDipPosition(0, 0, out Point cornerDip));
            Point rootCornerDip = quadCanvas.TranslatePoint(cornerDip, window) ?? cornerDip;
            PointPx beforeCorner = vm.ScannerRegions[0].Quad.TopLeft;

            var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
            quadCanvas.RaiseEvent(new PointerPressedEventArgs(
                quadCanvas,
                pointer,
                window,
                rootCornerDip,
                0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None));

            Assert.True(quadCanvas.IsMagnifierLoupeVisible);

            Point rootMovedDip = new(rootCornerDip.X + 12.0, rootCornerDip.Y + 8.0);
            quadCanvas.RaiseEvent(new PointerEventArgs(
                InputElement.PointerMovedEvent,
                quadCanvas,
                pointer,
                window,
                rootMovedDip,
                0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other),
                KeyModifiers.None));

            quadCanvas.RaiseEvent(new PointerReleasedEventArgs(
                quadCanvas,
                pointer,
                window,
                rootMovedDip,
                0,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                KeyModifiers.None,
                MouseButton.Left));

            Assert.False(quadCanvas.IsMagnifierLoupeVisible);
            Assert.NotEqual(beforeCorner, vm.ScannerRegions[0].Quad.TopLeft);

            // Split first card horizontally (2 -> 3 regions)
            vm.SplitScanCardHorizontalCommand.Execute(null);
            Assert.Equal(3, vm.ScannerRegions.Count);

            // Verify detection mode selector and 90° rotation controls exist and have a11y metadata
            var modePicker = Assert.IsType<ComboBox>(scannerView.FindControl<ComboBox>("ScanDetectionModeComboBox"));
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(modePicker)));
            Assert.NotNull(ToolTip.GetTip(modePicker));
            var rotateBtn = Assert.IsType<Button>(scannerView.FindControl<Button>("RotateScanRegionButton"));
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(rotateBtn)));
            Assert.NotNull(ToolTip.GetTip(rotateBtn));

            // Changing the dialog's filter updates both the selected region and its visible output specs.
            var filterPicker = Assert.IsType<ComboBox>(scannerView.FindControl<ComboBox>("ScanFilterComboBox"));
            var filter = vm.AvailableScanFilterOptions.First(o => o.Filter == DocumentScanFilterKind.OtsuBlackAndWhite);
            filterPicker.SelectedItem = filter;
            var region = vm.ScannerRegions[0];
            Assert.Equal(filter.Filter, region.Filter);
            var summary = Assert.IsType<TextBlock>(scannerView.FindControl<TextBlock>("ScannerPreviewSummary"));
            (int width, int height) = region.Quad.ComputeOutputDimensionsPx();
            Assert.Contains(region.LabelAr, summary.Text);
            Assert.Contains($"{width}×{height} px", summary.Text);
            Assert.Contains(filter.TitleAr, summary.Text);

            // Rotate 90° swaps summary dimensions, then rotate back (3 more clicks) to keep clean state
            vm.RotateSelectedScanRegionCommand.Execute(null);
            Assert.Equal(1, vm.ScannerRegions[0].RotationQuarterTurns);
            Assert.Contains($"{height}×{width} px", summary.Text);
            vm.RotateSelectedScanRegionCommand.Execute(null);
            vm.RotateSelectedScanRegionCommand.Execute(null);
            vm.RotateSelectedScanRegionCommand.Execute(null);
            Assert.Equal(0, vm.ScannerRegions[0].RotationQuarterTurns);

            // Insert all extracted cards into Freeform in 1 Undo step
            int nodesBefore = vm.ActivePage.Nodes.Length;
            await vm.InsertScannedToFreeformCommand.ExecuteAsync(null);
            Assert.False(vm.IsDocumentScannerOpen);
            Assert.Equal(nodesBefore + 3, vm.ActivePage.Nodes.Length);
            Assert.Equal(1, vm.Session.UndoCount);

            vm.UndoCommand.Execute(null);
            Assert.Equal(nodesBefore, vm.ActivePage.Nodes.Length);

            // Re-open and insert into Collage in 1 Undo step
            await vm.OpenScannerWithAssetAsync(scanAssetId);
            await vm.InsertScannedToCollageCommand.ExecuteAsync(null);
            Assert.False(vm.IsDocumentScannerOpen);
            Assert.NotNull(vm.ActivePage.CollageLayout);
            Assert.Equal(2, vm.ActivePage.CollageLayout!.Slots.Count(s => s.AssignedAssetId is not null));

            window.Close();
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
    public async Task NewSourceClearsPriorDetection_RejectsConcurrentOpen_AndStaysEmptyAfterCancellation()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-p403-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var secondDecoded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int decodedCount = 0;
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(tempRoot),
                scannerOptions: new DocumentScannerOptions(AfterSourceDecodedAsync: token =>
                {
                    if (Interlocked.Increment(ref decodedCount) != 2)
                    {
                        return Task.CompletedTask;
                    }

                    secondDecoded.SetResult();
                    return resume.Task.WaitAsync(token);
                }));
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            AssetStore assetStore = sp.GetRequiredService<AssetStore>();
            AssetId first = assetStore.RegisterAsset(CreateTwoCardScanPng(520, 360));
            AssetId second = assetStore.RegisterAsset(CreateTwoCardScanPng(400, 280));
            var window = new MainWindow { DataContext = vm };
            Task? pending = null;
            try
            {
                window.Show();
                await vm.OpenScannerWithAssetAsync(first);
                InspectorUi.Layout(window);
                var freeform = InspectorUi.Visible<Button>(window, "InsertScannedToFreeformButton");
                var collage = InspectorUi.Visible<Button>(window, "InsertScannedToCollageButton");
                Assert.NotEmpty(vm.ScannerRegions);
                Assert.NotNull(vm.ScannerRectifiedPreviewBitmap);
                Assert.NotEmpty(vm.ScannerPreviewSummaryText);
                Assert.True(freeform.IsEffectivelyEnabled);
                Assert.True(collage.IsEffectivelyEnabled);

                pending = vm.OpenScannerWithAssetAsync(second);
                await secondDecoded.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(vm.IsScannerProcessing);
                Assert.False(vm.IsScannerToolsEnabled);
                SKBitmap secondBitmap = Assert.IsType<SKBitmap>(vm.ScannerSourceBitmap);
                Assert.Equal(400, secondBitmap.Width);
                AssertNoInsertableRegions();

                // A new open while B is busy must not replace B's source or status.
                string busyStatus = vm.ScannerStatusText;
                await vm.OpenScannerWithAssetAsync(first);
                Assert.Same(secondBitmap, vm.ScannerSourceBitmap);
                Assert.Equal(busyStatus, vm.ScannerStatusText);
                Assert.Equal(2, decodedCount);

                vm.CancelScannerOperationCommand.Execute(null);
                await pending.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(vm.IsDocumentScannerOpen);
                Assert.False(vm.IsScannerProcessing);
                Assert.True(vm.IsScannerToolsEnabled);
                Assert.Contains("إلغاء", vm.ScannerStatusText);
                vm.AddManualScanRegionCommand.Execute(null); // A's dimensions must not be reusable.
                AssertNoInsertableRegions();

                // Retry uses B, not the rejected request, and enables both insert buttons again.
                await vm.RedetectScanRegionsCommand.ExecuteAsync(null);
                vm.ResetSelectedScanRegionToFullImageCommand.Execute(null);
                Assert.Equal(new PointPx(399, 279), vm.ScannerRegions[vm.SelectedScannerRegionIndex].Quad.BottomRight);
                InspectorUi.Layout(window);
                Assert.True(freeform.IsEffectivelyEnabled);
                Assert.True(collage.IsEffectivelyEnabled);

                void AssertNoInsertableRegions()
                {
                    InspectorUi.Layout(window);
                    Assert.Empty(vm.ScannerRegions);
                    Assert.Equal(-1, vm.SelectedScannerRegionIndex);
                    Assert.Null(vm.ScannerRectifiedPreviewBitmap);
                    Assert.Equal(string.Empty, vm.ScannerPreviewSummaryText);
                    Assert.False(vm.InsertScannedToFreeformCommand.CanExecute(null));
                    Assert.False(vm.InsertScannedToCollageCommand.CanExecute(null));
                    Assert.False(freeform.IsEffectivelyEnabled);
                    Assert.False(collage.IsEffectivelyEnabled);
                }
            }
            finally
            {
                resume.TrySetResult();
                if (pending is not null)
                {
                    await pending;
                }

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

    [Fact]
    public void ScannerShortcutGesture_ResolvesThroughUnifiedRouter()
    {
        Assert.Equal("Ctrl+Shift+D", KeyboardCommandRouter.GetGesture(Key.D, KeyModifiers.Control | KeyModifiers.Shift));
    }

    private static byte[] CreateTwoCardScanPng(int w, int h)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas c = surface.Canvas;
        c.Clear(new SKColor(22, 26, 34, 255));
        using var card = new SKPaint { Color = new SKColor(242, 244, 248, 255), IsAntialias = true };
        c.DrawRect(36, 55, 190, 240, card);
        c.DrawRect(280, 60, 195, 235, card);
        using SKImage img = surface.Snapshot();
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
