using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Inspector;
using Ziwa.Application.Interaction;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class CanvasAndImageWorkflowsHeadlessTests
{
    [AvaloniaFact]
    public void PointerCaptureLost_CancelsActiveDragWithoutCorruptingSession()
    {
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 1200, Height = 800 };
        try
        {
            window.Show();
            InspectorUi.Layout(window);

            SkiaViewportHost host = InspectorUi.Visible<SkiaViewportHost>(window);
            var asset = new AssetId("drag-capture-test");
            var target = new ImageNode(NodeId.New(), "هدف السحب", new RectMm(45, 45, 50, 40), asset, asset, CropSpec.Identity);
            vm.Session.ApplyCommand("إضافة هدف السحب", doc => FreeformSceneOperations.AddNode(doc, target));
            InspectorUi.Layout(window);
            RectMm originalBounds = target.BoundsMm;

            (double startX, double startY) = host.Viewport.PageMmToDip(target.BoundsMm.CenterX, target.BoundsMm.CenterY);
            Point startDip = host.TranslatePoint(new Point(startX, startY), window)!.Value;
            Point movedDip = new(startDip.X + 45.0, startDip.Y + 30.0);

            window.MouseDown(startDip, MouseButton.Left);
            window.MouseMove(movedDip, RawInputModifiers.None);
            InspectorUi.Layout(window);

            Assert.True(vm.Session.IsInteracting);
            Assert.NotEqual(originalBounds, vm.ActivePage.Nodes.First(n => n.Id == target.Id).BoundsMm);

            host.RaiseEvent(new PointerCaptureLostEventArgs(host, new Pointer(1, PointerType.Mouse, isPrimary: true))
            {
                RoutedEvent = InputElement.PointerCaptureLostEvent,
            });
            InspectorUi.Layout(window);

            Assert.False(vm.Session.IsInteracting);
            Assert.Equal(originalBounds, vm.ActivePage.Nodes.First(n => n.Id == target.Id).BoundsMm);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task BatchDrop_ShapeImageFillDrop_And_ClipboardImagePaste_WorkWithSingleUndo()
    {
        DirectoryInfo tempRoot = Directory.CreateTempSubdirectory("ziwa-canvas-drop-");
        try
        {
            var clipboardDialogs = new ClipboardAndDropTestDialogs(MakePngBytes(120, 80, SKColors.Crimson));
            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(
                new ProjectStorageOptions(tempRoot.FullName),
                dialogs: clipboardDialogs, useShowcaseDocument: true);
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
            try
            {
                window.Show();
                InspectorUi.Layout(window);

                string img1 = Path.Combine(tempRoot.FullName, "one.png");
                string img2 = Path.Combine(tempRoot.FullName, "two.png");
                await File.WriteAllBytesAsync(img1, MakePngBytes(80, 160, SKColors.SteelBlue));
                await File.WriteAllBytesAsync(img2, MakePngBytes(160, 80, SKColors.SeaGreen));

                int countBeforeBatch = vm.ActivePage.Nodes.Length;
                await vm.HandleDroppedPathsAsync(
                    [img1, img2],
                    new CanvasDropTarget(CanvasDropTargetKind.FreeformPoint, 80.0, 100.0));

                Assert.Equal(countBeforeBatch + 2, vm.ActivePage.Nodes.Length);
                Assert.Equal(2, vm.Session.SelectedNodeIds.Length);

                // Single Undo removes the whole dropped batch
                Assert.True(vm.Session.Undo());
                Assert.Equal(countBeforeBatch, vm.ActivePage.Nodes.Length);

                // Drop onto a ShapeNode converts it to ImageShapeFill
                vm.AddRectangleShapeCommand.Execute(null);
                ShapeNode rect = Assert.IsType<ShapeNode>(vm.ActivePage.Nodes[^1]);
                await vm.HandleDroppedPathsAsync(
                    [img1],
                    new CanvasDropTarget(CanvasDropTargetKind.ShapeImageFill, rect.BoundsMm.CenterX, rect.BoundsMm.CenterY, NodeId: rect.Id));

                ShapeNode filledShape = Assert.IsType<ShapeNode>(vm.ActivePage.Nodes.First(n => n.Id == rect.Id));
                Assert.IsType<ImageShapeFill>(filledShape.Fill);

                // External clipboard bitmap paste inserts a new ImageNode
                int countBeforePaste = vm.ActivePage.Nodes.Length;
                Assert.True(await vm.CommandRegistry.TryExecuteAsync(new Application.Commands.CommandId("edit.paste")));
                Assert.Equal(countBeforePaste + 1, vm.ActivePage.Nodes.Length);
                ImageNode pasted = Assert.IsType<ImageNode>(vm.ActivePage.Nodes[^1]);
                Assert.Equal("صورة من الحافظة", pasted.Name);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData(960, 640, false)]
    [InlineData(1360, 860, true)]
    public void InspectorImageTools_FlipFrameBlurCropGhost_And_ZoomSelection_RenderCleanly(int width, int height, bool dark)
    {
        var app = global::Avalonia.Application.Current!;
        ThemeVariant? previousTheme = app.RequestedThemeVariant;
        using ServiceProvider sp = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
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

            ImageNode img = vm.ActivePage.Nodes.OfType<ImageNode>().First();
            vm.Session.SetSelection([img.Id]);
            InspectorUi.Layout(window);

            var props = InspectorUi.Visible<InspectorPropertiesView>(window);
            var dpiText = InspectorUi.Visible<TextBlock>(props, "PhotoDpiStatusTextBlock");
            Assert.False(string.IsNullOrWhiteSpace(dpiText.Text));
            // Element actions live in the canvas menu now; the inspector only reopens that same menu.
            var moreActions = InspectorUi.Visible<Button>(props, "InspectorMoreActionsButton");
            Assert.Same(vm.OpenSelectionMenuCommand, moreActions.Command);
            Assert.True(InspectorUi.BoundsIn(props, window).Contains(InspectorUi.BoundsIn(moreActions, window)));
            InspectorUi.SelectPropertiesTab(props, "FrameTab");
            InspectorUi.Layout(window);
            var frameCard = InspectorUi.Visible<StudioCard>(props, "ImageFrameAndShadowCard");
            frameCard.BringIntoView();
            InspectorUi.Layout(window);
            Assert.True(InspectorUi.BoundsIn(props, window).Contains(InspectorUi.BoundsIn(frameCard, window)));

            vm.FlipSelectedPhotoHorizontalCommand.Execute(null);
            vm.FlipSelectedPhotoVerticalCommand.Execute(null);
            vm.SelectedImageCornerRadiusMm = 3.5;
            vm.SelectedImageBorderWidthMm = 1.2;
            vm.SelectedImageHasShadow = true;
            vm.FilterBlurPx = 1.5;
            InspectorUi.Layout(window);

            ImageNode updated = vm.ActivePage.Nodes.OfType<ImageNode>().Single(n => n.Id == img.Id);
            Assert.True(updated.FlipHorizontal);
            Assert.True(updated.FlipVertical);
            Assert.Equal(3.5, updated.CornerRadiusMm, precision: 2);
            Assert.NotNull(updated.Border);
            Assert.NotNull(updated.Shadow);
            Assert.Equal(1.5, updated.EffectiveFilters.BlurPx, precision: 2);

            // Enter crop mode, zoom in for ghost crop overlay, nudge with arrow key, fit selection, and render frame
            vm.EnterSelectedCropModeCommand.Execute(null);
            vm.ZoomInCropCommand.Execute(null);
            SkiaViewportHost host = InspectorUi.Visible<SkiaViewportHost>(window);
            Assert.True(host.Focus());
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            InspectorUi.Layout(window);

            ImageNode previewing = vm.ActivePage.Nodes.OfType<ImageNode>().Single(n => n.Id == img.Id);
            Assert.True(previewing.Crop.Zoom > 1.0);
            // The image is horizontally flipped above, so panning the crop viewport right in screen space
            // moves toward the negative side of unflipped image X coordinates.
            Assert.True(previewing.Crop.PanX < 0.0);

            using WriteableBitmap? renderedFrame = window.CaptureRenderedFrame();
            Assert.NotNull(renderedFrame);

            vm.ApplyCropModeCommand.Execute(null);
            vm.FitSelectionInViewCommand.Execute(null);
            InspectorUi.Layout(window);
            Assert.False(vm.IsCropModeActive);
            Assert.True(host.Viewport.Zoom > 0.1);

            // Aspect-ratio crop preset ("1:1") produces exact square frame without shifting ghost; Esc rolls back both bounds & crop
            ImageNode beforePreset = vm.ActivePage.Nodes.OfType<ImageNode>().Single(n => n.Id == img.Id);
            vm.EnterSelectedCropModeCommand.Execute(null);
            vm.SetCropAspectRatioCommand.Execute("1:1");
            InspectorUi.Layout(window);
            ImageNode squarePreview = vm.ActivePage.Nodes.OfType<ImageNode>().Single(n => n.Id == img.Id);
            Assert.Equal(squarePreview.BoundsMm.Width, squarePreview.BoundsMm.Height, precision: 2);
            vm.CancelCropModeCommand.Execute(null);
            ImageNode rolledBack = vm.ActivePage.Nodes.OfType<ImageNode>().Single(n => n.Id == img.Id);
            Assert.Equal(beforePreset.BoundsMm, rolledBack.BoundsMm);
            Assert.Equal(beforePreset.Crop, rolledBack.Crop);

            // Temperature, sharpen, auto-enhance, and restore original clearing filters
            vm.FilterTemperature = 0.35;
            vm.FilterSharpen = 0.4;
            InspectorUi.Layout(window);
            ImageNode adjusted = vm.ActivePage.Nodes.OfType<ImageNode>().Single(n => n.Id == img.Id);
            Assert.Equal(0.35, adjusted.EffectiveFilters.Temperature, precision: 2);
            Assert.Equal(0.4, adjusted.EffectiveFilters.Sharpen, precision: 2);

            vm.AutoEnhancePhotoCommand.Execute(null);
            vm.RestoreOriginalImageCommand.Execute(null);
            ImageNode restored = vm.ActivePage.Nodes.OfType<ImageNode>().Single(n => n.Id == img.Id);
            Assert.False(restored.EffectiveFilters.HasActiveAdjustments);
            Assert.Equal(CropSpec.Identity, restored.Crop);
        }
        finally
        {
            app.RequestedThemeVariant = previousTheme;
            window.Close();
        }
    }

    private static byte[] MakePngBytes(int width, int height, SKColor color)
    {
        using var bmp = new SKBitmap(width, height);
        bmp.Erase(color);
        using SKData data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class ClipboardAndDropTestDialogs(byte[] clipboardPngBytes) : IProjectDialogs
    {
        public bool HasClipboardAccess => true;
        public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveProjectAsync(string title, string? currentPath, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickOpenBackupAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveBackupAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(UnsavedChangesChoice.Cancel);
        public Task<ClipboardPasteData?> TryReadClipboardPasteDataAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<ClipboardPasteData?>(new ClipboardPasteData(null, clipboardPngBytes, null));
    }
}
