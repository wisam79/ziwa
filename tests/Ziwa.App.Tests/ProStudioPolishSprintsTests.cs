using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Dialogs;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Interaction;
using Ziwa.Application.Persistence;
using Ziwa.Application.Printing;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Scanner;

namespace Ziwa.App.Tests;

public sealed class ProStudioPolishSprintsTests
{
    private sealed class RecordingFileExplorerService : IFileExplorerService
    {
        public string? LastRevealedPath { get; private set; }
        public bool RevealFile(string filePath)
        {
            LastRevealedPath = filePath;
            return true;
        }
    }

    [AvaloniaFact]
    public void StudioNumberField_EvaluatesArithmeticExpressions()
    {
        var field = new StudioNumberField
        {
            Minimum = 0,
            Maximum = 500,
            Value = 10,
        };
        var window = new Window { Content = field, Width = 240, Height = 120 };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            var textBox = field.GetVisualDescendants().OfType<TextBox>().Single();

            textBox.Focus();
            textBox.Text = "210/2";
            textBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal(105.0, field.Value);

            textBox.Text = "40+5";
            textBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal(45.0, field.Value);

            textBox.Text = "٥٠+١٠";
            textBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal(60.0, field.Value);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task PrintDialog_SmartExpanders_FitWarning_AndRevealLastExport()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var explorer = new RecordingFileExplorerService();
        var vm = new MainWindowViewModel(
            services.GetRequiredService<Application.Session.DocumentSession>(),
            services.GetRequiredService<Application.Commands.CommandRegistry>(),
            services.GetRequiredService<Rendering.SceneRenderer>(),
            services.GetRequiredService<IPageExportService>(),
            services.GetRequiredService<IFreeformToCollageService>(),
            services.GetRequiredService<Application.Workspace.StudioBrandKit>(),
            services.GetRequiredService<IPlatformCapabilities>(),
            services.GetRequiredService<ProjectWorkspace>(),
            fileExplorer: explorer);

        var window = new MainWindow { DataContext = vm, Width = 1360, Height = 892 };
        string pdfPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ZiwaStudio",
            "Exports",
            "ziwa-export.pdf");
        try
        {
            window.Show();
            vm.OpenPrintDialogCommand.Execute(null);
            InspectorUi.Layout(window);

            var dialog = InspectorUi.Visible<PrintExportDialogView>(window);
            var offsetExpander = dialog.GetVisualDescendants().OfType<Expander>().Single(e => e.Name == "PrintOffsetExpander");
            var cmykExpander = dialog.GetVisualDescendants().OfType<Expander>().Single(e => e.Name == "CmykProfileExpander");
            Assert.False(offsetExpander.IsExpanded);
            Assert.False(cmykExpander.IsExpanded);

            vm.PrintOffsetXMm = 2.0;
            InspectorUi.Layout(window);
            Assert.True(offsetExpander.IsExpanded);

            vm.SelectedPrintScaleMode = PrintScaleMode.ActualSize1To1;
            vm.FitPrintToPrintableAreaCommand.Execute(null);
            Assert.Equal(PrintScaleMode.FitToPrintableArea, vm.SelectedPrintScaleMode);
            Assert.False(vm.HasHardwareMarginClipWarning);
            Assert.Equal(2.0, vm.PrintOffsetXMm);

            await vm.ExportVectorPdfCommand.ExecuteAsync(null);
            Assert.True(vm.HasLastExportedFile);
            Assert.False(string.IsNullOrWhiteSpace(vm.LastExportedFilePath));

            vm.OpenLastExportFolderCommand.Execute(null);
            Assert.Equal(vm.LastExportedFilePath, explorer.LastRevealedPath);
        }
        finally
        {
            if (File.Exists(pdfPath))
            {
                File.Delete(pdfPath);
            }

            window.Close();
        }
    }

    [AvaloniaFact]
    public void StatusBarNavigation_AndLayerReorderRename_WorkWithUndo()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 1360, Height = 892 };
        try
        {
            window.Show();
            InspectorUi.Layout(window);

            vm.InspectorTabIndex = 0;
            var pageSizeBtn = InspectorUi.Visible<Button>(window, "StatusPageSizeButton");
            InspectorUi.Click(window, pageSizeBtn);
            Assert.Equal(2, vm.InspectorTabIndex);

            var bottom = new ShapeNode(NodeId.New(), "السفلي", new RectMm(10, 10, 20, 20), ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.Black));
            var top = new ShapeNode(NodeId.New(), "العلوي", new RectMm(15, 15, 20, 20), ShapeKind.Ellipse, new SolidShapeFill(ColorRgba.Black));
            vm.Session.ApplyCommand("add two", doc => FreeformSceneOperations.AddNode(FreeformSceneOperations.AddNode(doc, bottom), top));

            // Top row in LayerItems is highest z-index ("العلوي")
            Assert.Equal(top.Id, vm.LayerItems[0].Id);
            Assert.Equal(bottom.Id, vm.LayerItems[1].Id);

            vm.MoveLayerUpCommand.Execute(vm.LayerItems[1]);
            Assert.Equal(bottom.Id, vm.LayerItems[0].Id);

            vm.MoveLayerDownCommand.Execute(vm.LayerItems[0]);
            Assert.Equal(top.Id, vm.LayerItems[0].Id);

            vm.BeginRenameLayerCommand.Execute(vm.LayerItems[0]);
            Assert.True(vm.IsRenamingAnyLayer);
            vm.EditingLayerName = "دائرة رئيسية";
            vm.CommitRenameLayerCommand.Execute(null);
            Assert.False(vm.IsRenamingAnyLayer);
            Assert.Equal("دائرة رئيسية", vm.ActivePage.Nodes.Single(n => n.Id == top.Id).Name);

            Assert.True(vm.Session.Undo());
            Assert.Equal("العلوي", vm.ActivePage.Nodes.Single(n => n.Id == top.Id).Name);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MaskEditorShortcuts_AndScannerStickyPreferences_WorkEndToEnd()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-sprint4-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var storage = new ProjectStorageOptions(tempRoot);
            var prefs = new JsonUserPreferencesService(storage);
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(storageOptions: storage);
            var vm = new MainWindowViewModel(
                services.GetRequiredService<Application.Session.DocumentSession>(),
                services.GetRequiredService<Application.Commands.CommandRegistry>(),
                services.GetRequiredService<Rendering.SceneRenderer>(),
                services.GetRequiredService<IPageExportService>(),
                services.GetRequiredService<IFreeformToCollageService>(),
                services.GetRequiredService<Application.Workspace.StudioBrandKit>(),
                services.GetRequiredService<IPlatformCapabilities>(),
                services.GetRequiredService<ProjectWorkspace>(),
                preferences: prefs);

            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
            try
            {
                window.Show();
                vm.IsMaskEditorOpen = true;
                InspectorUi.Layout(window);

                var maskView = window.GetVisualDescendants().OfType<AiMaskEditorView>().Single();
                var canvas = maskView.FindControl<MaskBrushCanvasControl>("MaskBrushCanvas")!;
                canvas.Focus();
                InspectorUi.Layout(window);

                double startRadius = vm.MaskBrushRadiusPx;
                canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.OemCloseBrackets });
                Assert.Equal(startRadius + 6.0, vm.MaskBrushRadiusPx);

                canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.OemOpenBrackets });
                Assert.Equal(startRadius, vm.MaskBrushRadiusPx);

                canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.B });
                Assert.Equal(MaskBrushMode.Restore, vm.SelectedMaskBrushMode);

                canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.E });
                Assert.Equal(MaskBrushMode.Erase, vm.SelectedMaskBrushMode);

                vm.SelectedMaskPreviewMode = MaskPreviewMode.AfterCheckerboard;
                canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
                Assert.Equal(MaskPreviewMode.BeforeOriginal, vm.SelectedMaskPreviewMode);
                canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Space });
                Assert.Equal(MaskPreviewMode.AfterCheckerboard, vm.SelectedMaskPreviewMode);
            }
            finally
            {
                window.Close();
            }

            // Scanner sticky defaults round-trip
            vm.SelectedScanFilterOption = vm.AvailableScanFilterOptions.Single(o => o.Filter == DocumentScanFilterKind.OtsuBlackAndWhite);
            vm.SelectedScanDetectionModeOption = vm.AvailableScanDetectionModeOptions.Single(o => o.Mode == ScanDetectionMode.MultiCards);
            Assert.Equal(DocumentScanFilterKind.OtsuBlackAndWhite, prefs.Current.LastScanFilter);
            Assert.Equal(ScanDetectionMode.MultiCards, prefs.Current.LastScanDetectionMode);

            var reloadedPrefs = new JsonUserPreferencesService(storage);
            var vm2 = new MainWindowViewModel(
                services.GetRequiredService<Application.Session.DocumentSession>(),
                services.GetRequiredService<Application.Commands.CommandRegistry>(),
                services.GetRequiredService<Rendering.SceneRenderer>(),
                services.GetRequiredService<IPageExportService>(),
                services.GetRequiredService<IFreeformToCollageService>(),
                services.GetRequiredService<Application.Workspace.StudioBrandKit>(),
                services.GetRequiredService<IPlatformCapabilities>(),
                services.GetRequiredService<ProjectWorkspace>(),
                preferences: reloadedPrefs);
            Assert.Equal(DocumentScanFilterKind.OtsuBlackAndWhite, vm2.SelectedScanFilterOption.Filter);
            Assert.Equal(ScanDetectionMode.MultiCards, vm2.SelectedScanDetectionModeOption.Mode);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }
}
