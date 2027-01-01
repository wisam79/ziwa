using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Scanner;
using Ziwa.Rendering.Ai;
using Ziwa.Rendering.Assets;

namespace Ziwa.App.Tests;

public sealed class Joint8AiMaskAndScannerHeadlessTests
{
    [AvaloniaFact]
    public Task MaskEditorInvertAndBrushActiveState_WorkCleanly() =>
        RunWithWindowAsync(async (vm, _, _) =>
        {
            await vm.ImportImageCommand.ExecuteAsync(null);
            await vm.OpenMaskEditorCommand.ExecuteAsync(null);
            Assert.True(vm.IsMaskEditorOpen);
            Assert.True(vm.IsEraseBrushActive);
            Assert.False(vm.IsRestoreBrushActive);

            vm.SetRestoreMaskBrushCommand.Execute(null);
            Assert.False(vm.IsEraseBrushActive);
            Assert.True(vm.IsRestoreBrushActive);

            byte beforeAlpha = vm.ActiveMaskSession!.AlphaSpan[0];
            vm.InvertMaskCommand.Execute(null);
            byte afterInvert = vm.ActiveMaskSession.AlphaSpan[0];
            Assert.Equal((byte)(255 - beforeAlpha), afterInvert);
            Assert.True(vm.CanUndoMaskStroke);

            vm.UndoMaskStrokeCommand.Execute(null);
            Assert.Equal(beforeAlpha, vm.ActiveMaskSession.AlphaSpan[0]);
            vm.CloseMaskEditorCommand.Execute(null);
        });

    [AvaloniaFact]
    public Task MaskEditor_ShortcutsAndButtonsWaitForStrokeCompletion() =>
        RunWithWindowAsync(async (vm, _, window) =>
        {
            await vm.ImportImageCommand.ExecuteAsync(null);
            await vm.OpenMaskEditorCommand.ExecuteAsync(null);
            vm.SelectedMaskPreviewMode = MaskPreviewMode.AfterCheckerboard;
            vm.InvertMaskCommand.Execute(null);
            vm.InvertMaskCommand.Execute(null);
            vm.UndoMaskStrokeCommand.Execute(null);
            InspectorUi.Layout(window);
            var canvas = InspectorUi.Visible<MaskBrushCanvasControl>(window, "MaskBrushCanvas");
            var undo = InspectorUi.Visible<Button>(window, "MaskStrokeUndoButton");
            var redo = InspectorUi.Visible<Button>(window, "MaskStrokeRedoButton");
            Assert.True(undo.IsEnabled && redo.IsEnabled);

            var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
            Point center = canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), window)!.Value;
            byte[] before = vm.ActiveMaskSession!.GetAlphaCopy();
            vm.SetEraseMaskBrushCommand.Execute(null);
            RaisePointerPressed(canvas, window, pointer, center);
            Assert.False(undo.IsEnabled);
            Assert.False(redo.IsEnabled);
            foreach (Key key in new[] { Key.Z, Key.Y })
            {
                canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = KeyModifiers.Control });
                Assert.Equal(before, vm.ActiveMaskSession.GetAlphaCopy());
            }

            // A stroke over already transparent pixels must not clear redo.
            RaisePointerReleased(canvas, window, pointer, center);
            Assert.True(undo.IsEnabled && redo.IsEnabled);
            vm.SetRestoreMaskBrushCommand.Execute(null);
            RaisePointerPressed(canvas, window, pointer, center);
            Assert.False(undo.IsEnabled);
            RaisePointerCaptureLost(canvas, pointer);
            Assert.True(undo.IsEnabled);
            Assert.False(redo.IsEnabled);
            vm.UndoMaskStrokeCommand.Execute(null);
            Assert.Equal(before, vm.ActiveMaskSession.GetAlphaCopy());
            vm.CloseMaskEditorCommand.Execute(null);
        });

    [AvaloniaFact]
    public Task DocumentScannerHeadless_FullQuadReset_WorksCleanly() =>
        RunWithWindowAsync(async (vm, scanAssetId, _) =>
        {
            await vm.OpenScannerWithAssetAsync(scanAssetId);
            Assert.True(vm.IsDocumentScannerOpen);
            vm.AddManualScanRegionCommand.Execute(null);
            int idx = vm.SelectedScannerRegionIndex;
            Assert.True(vm.ScannerRegions[idx].Quad.TopLeft.X > 1.0);

            vm.ResetSelectedScanRegionToFullImageCommand.Execute(null);
            Assert.Equal(idx, vm.SelectedScannerRegionIndex);
            Assert.Equal(0.0, vm.ScannerRegions[idx].Quad.TopLeft.X, 1);
            Assert.Equal(0.0, vm.ScannerRegions[idx].Quad.TopLeft.Y, 1);
            Assert.Equal(159.0, vm.ScannerRegions[idx].Quad.BottomRight.X, 1);
            Assert.Equal(119.0, vm.ScannerRegions[idx].Quad.BottomRight.Y, 1);
        });

    [AvaloniaFact]
    public void MaskBrushCanvas_ClickOutsideImage_IsIgnored()
    {
        const int width = 160;
        const int height = 120;
        var mask = new EditableAlphaMask(width, height, new byte[width * height]);
        using SKBitmap original = CreateOpaqueBitmap(width, height);
        using SKBitmap cutout = CreateOpaqueBitmap(width, height);
        var canvas = new MaskBrushCanvasControl
        {
            MaskSession = mask,
            OriginalBitmap = original,
            CutoutBitmap = cutout,
            BrushMode = MaskBrushMode.Restore,
            BrushRadiusPx = 12.0,
            BrushSoftness = 0.5,
        };
        var window = new Window { Content = canvas, Width = 400, Height = 320 };
        try
        {
            window.Show();
            window.UpdateLayout();
            SKRect dest = ComputeMaskDestRect(canvas);
            Assert.True(dest.Left > 2f && dest.Top > 2f);

            var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
            Point outsideRoot = canvas.TranslatePoint(new Point(2, 2), window) ?? new Point(2, 2);
            RaisePointerPressed(canvas, window, pointer, outsideRoot);
            Assert.Equal(0, mask.AlphaSpan[0]);

            RaisePointerReleased(canvas, window, pointer, outsideRoot);
            Assert.False(mask.CanUndo);
            Assert.Equal(0, mask.AlphaSpan[0]);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MaskBrushCanvas_DragLeavingImage_DoesNotSnapStrokeToBorder()
    {
        const int width = 160;
        const int height = 120;
        var mask = new EditableAlphaMask(width, height, new byte[width * height]);
        using SKBitmap original = CreateOpaqueBitmap(width, height);
        using SKBitmap cutout = CreateOpaqueBitmap(width, height);
        var canvas = new MaskBrushCanvasControl
        {
            MaskSession = mask,
            OriginalBitmap = original,
            CutoutBitmap = cutout,
            BrushMode = MaskBrushMode.Restore,
            BrushRadiusPx = 12.0,
            BrushSoftness = 0.5,
        };
        var window = new Window { Content = canvas, Width = 400, Height = 320 };
        try
        {
            window.Show();
            window.UpdateLayout();
            SKRect dest = ComputeMaskDestRect(canvas);
            var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);

            Point insideLocal = new(dest.Left + (dest.Width * 0.3), dest.Top + (dest.Height * 0.3));
            Point insideRoot = canvas.TranslatePoint(insideLocal, window) ?? insideLocal;
            RaisePointerPressed(canvas, window, pointer, insideRoot);
            Assert.Contains(mask.AlphaSpan.ToArray(), alpha => alpha > 0);

            Point outsideLocal = new(2, 2);
            Assert.False(dest.Contains((float)outsideLocal.X, (float)outsideLocal.Y));
            Point outsideRoot = canvas.TranslatePoint(outsideLocal, window) ?? outsideLocal;
            RaisePointerMoved(canvas, window, pointer, outsideRoot);
            Assert.Equal(0, mask.AlphaSpan[0]);
            Assert.Equal(0, mask.AlphaSpan[(8 * width) + 8]);

            RaisePointerCaptureLost(canvas, pointer);
            Assert.True(mask.CanUndo);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MaskBrushCanvas_PointerCaptureLost_CommitsStrokeAndStopsPainting()
    {
        const int width = 160;
        const int height = 120;
        var mask = new EditableAlphaMask(width, height, new byte[width * height]);
        using SKBitmap original = CreateOpaqueBitmap(width, height);
        using SKBitmap cutout = CreateOpaqueBitmap(width, height);
        var canvas = new MaskBrushCanvasControl
        {
            MaskSession = mask,
            OriginalBitmap = original,
            CutoutBitmap = cutout,
            BrushMode = MaskBrushMode.Restore,
            BrushRadiusPx = 12.0,
            BrushSoftness = 0.5,
        };
        var window = new Window { Content = canvas, Width = 400, Height = 320 };
        try
        {
            window.Show();
            window.UpdateLayout();
            SKRect dest = ComputeMaskDestRect(canvas);
            var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
            int modifiedCount = 0;
            canvas.MaskModified += () => modifiedCount++;

            Point centerLocal = new(dest.MidX, dest.MidY);
            Point centerRoot = canvas.TranslatePoint(centerLocal, window) ?? centerLocal;
            RaisePointerPressed(canvas, window, pointer, centerRoot);
            Assert.Contains(mask.AlphaSpan.ToArray(), alpha => alpha > 0);
            Assert.True(modifiedCount > 0);
            Assert.False(mask.CanUndo);

            RaisePointerCaptureLost(canvas, pointer);
            Assert.True(mask.CanUndo);
            int afterCaptureLost = modifiedCount;

            Point farLocal = new(dest.Left + (dest.Width * 0.75), dest.Top + (dest.Height * 0.75));
            Point farRoot = canvas.TranslatePoint(farLocal, window) ?? farLocal;
            RaisePointerMoved(canvas, window, pointer, farRoot);
            Assert.Equal(afterCaptureLost, modifiedCount);

            Assert.NotNull(mask.Undo());
            Assert.All(mask.AlphaSpan.ToArray(), alpha => Assert.Equal((byte)0, alpha));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScannerQuadCanvas_PointerCaptureLost_EndsCornerDragAndHidesLoupe()
    {
        const int width = 160;
        const int height = 120;
        using SKBitmap source = CreateOpaqueBitmap(width, height);
        DocumentQuadPx quad = DocumentQuadPx.CreateInsetDefault(width, height, marginRatio: 0.14);
        var canvas = new ScannerQuadCanvasControl
        {
            SourceBitmap = source,
            Regions = [new DetectedDocumentRegion(Guid.NewGuid(), "مستند", quad)],
            SelectedRegionIndex = 0,
        };
        var window = new Window { Content = canvas, Width = 400, Height = 320 };
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.True(canvas.TryGetCornerDipPosition(0, 0, out Point cornerDip));
            Point cornerRoot = canvas.TranslatePoint(cornerDip, window) ?? cornerDip;
            var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
            int completedCount = 0;
            PointPx? lastMoved = null;
            canvas.CornerDragCompleted += () => completedCount++;
            canvas.CornerMoved += (_, _, point) => lastMoved = point;

            RaisePointerPressed(canvas, window, pointer, cornerRoot);
            Assert.Equal(0, canvas.DraggedCornerIndex);
            Assert.True(canvas.IsMagnifierLoupeVisible);

            Point movedRoot = new(cornerRoot.X + 14.0, cornerRoot.Y + 9.0);
            RaisePointerMoved(canvas, window, pointer, movedRoot);
            Assert.NotNull(lastMoved);
            Assert.NotEqual(quad.TopLeft, lastMoved!.Value);

            RaisePointerCaptureLost(canvas, pointer);
            Assert.Equal(-1, canvas.DraggedCornerIndex);
            Assert.False(canvas.IsMagnifierLoupeVisible);
            Assert.Equal(1, completedCount);

            PointPx movedBeforeExtraMove = lastMoved.Value;
            RaisePointerMoved(canvas, window, pointer, new Point(movedRoot.X + 10.0, movedRoot.Y + 10.0));
            Assert.Equal(movedBeforeExtraMove, lastMoved.Value);
            Assert.Equal(1, completedCount);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task RunWithWindowAsync(Func<MainWindowViewModel, AssetId, MainWindow, Task> action)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-joint8-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            byte[] pngBytes = CreateSyntheticPng(160, 120);
            string file = Path.Combine(tempRoot, "scan.png");
            await File.WriteAllBytesAsync(file, pngBytes);
            var dialogs = new TestDialogs(file);

            using ServiceProvider sp = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(tempRoot), dialogs);
            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            AssetStore assetStore = sp.GetRequiredService<AssetStore>();
            AssetId scanAssetId = assetStore.RegisterAsset(pngBytes);

            var window = new MainWindow { DataContext = vm };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                await action(vm, scanAssetId, window);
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

    private static SKBitmap CreateOpaqueBitmap(int width, int height)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        return bitmap;
    }

    private static SKRect ComputeMaskDestRect(Control control)
    {
        const float pad = 16f;
        float availW = Math.Max(1f, (float)control.Bounds.Width - (pad * 2f));
        float availH = Math.Max(1f, (float)control.Bounds.Height - (pad * 2f));
        float scale = Math.Min(availW / 160f, availH / 120f);
        float drawW = 160f * scale;
        float drawH = 120f * scale;
        return SKRect.Create(
            ((float)control.Bounds.Width - drawW) * 0.5f,
            ((float)control.Bounds.Height - drawH) * 0.5f,
            drawW,
            drawH);
    }

    private static void RaisePointerPressed(Control target, Window root, IPointer pointer, Point rootPoint) =>
        target.RaiseEvent(new PointerPressedEventArgs(
            target,
            pointer,
            root,
            rootPoint,
            0,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
            KeyModifiers.None));

    private static void RaisePointerMoved(Control target, Window root, IPointer pointer, Point rootPoint) =>
        target.RaiseEvent(new PointerEventArgs(
            InputElement.PointerMovedEvent,
            target,
            pointer,
            root,
            rootPoint,
            0,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other),
            KeyModifiers.None));

    private static void RaisePointerReleased(Control target, Window root, IPointer pointer, Point rootPoint) =>
        target.RaiseEvent(new PointerReleasedEventArgs(
            target,
            pointer,
            root,
            rootPoint,
            0,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
            KeyModifiers.None,
            MouseButton.Left));

    private static void RaisePointerCaptureLost(Control target, IPointer pointer) =>
        target.RaiseEvent(new PointerCaptureLostEventArgs(target, pointer)
        {
            RoutedEvent = InputElement.PointerCaptureLostEvent,
        });

    private static byte[] CreateSyntheticPng(int w, int h)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Navy, Style = SKPaintStyle.Fill };
        surface.Canvas.DrawRect(24, 24, w - 48, h - 48, paint);
        using SKImage img = surface.Snapshot();
        using SKData encoded = img.Encode(SKEncodedImageFormat.Png, 90);
        return encoded.ToArray();
    }

    private sealed class TestDialogs(string imagePath) : IProjectDialogs
    {
        public Task<string?> PickOpenImageAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(imagePath);
        public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveProjectAsync(string title, string? currentPath, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickOpenBackupAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveBackupAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(UnsavedChangesChoice.Discard);
    }
}
