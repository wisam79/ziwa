using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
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
using Ziwa.App.Views.Workspace;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Collage;
using Ziwa.Application.Interaction;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class UiBugAuditRegressionsHeadlessTests
{
    [AvaloniaFact]
    public void LargeDialogs_FitWithinMinimum960x640WindowBounds()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            var winRect = new Rect(0, 0, window.Bounds.Width, window.Bounds.Height);

            vm.IsDocumentScannerOpen = true;
            InspectorUi.Layout(window);
            var scannerShell = InspectorUi.Visible<StudioDialogShell>(window);
            var scannerCard = scannerShell.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_DialogCard");
            Rect scannerCardRect = InspectorUi.BoundsIn(scannerCard, window);
            Assert.True(scannerCardRect.Left >= winRect.Left - 0.5, $"Scanner left clipped: {scannerCardRect}");
            Assert.True(scannerCardRect.Right <= winRect.Right + 0.5, $"Scanner right clipped: {scannerCardRect}");
            Assert.True(scannerCardRect.Top >= winRect.Top - 0.5, $"Scanner top clipped: {scannerCardRect}");
            Assert.True(scannerCardRect.Bottom <= winRect.Bottom + 0.5, $"Scanner bottom clipped: {scannerCardRect}");
            var scannerApply = InspectorUi.Visible<Button>(scannerShell, "InsertScannedToFreeformButton");
            Assert.True(InspectorUi.BoundsIn(scannerApply, window).Bottom <= winRect.Bottom + 0.5);
            vm.IsDocumentScannerOpen = false;

            vm.IsMaskEditorOpen = true;
            InspectorUi.Layout(window);
            var maskShell = InspectorUi.Visible<StudioDialogShell>(window);
            var maskCard = maskShell.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_DialogCard");
            Rect maskCardRect = InspectorUi.BoundsIn(maskCard, window);
            Assert.True(maskCardRect.Left >= winRect.Left - 0.5, $"Mask left clipped: {maskCardRect}");
            Assert.True(maskCardRect.Right <= winRect.Right + 0.5, $"Mask right clipped: {maskCardRect}");
            Assert.True(maskCardRect.Top >= winRect.Top - 0.5, $"Mask top clipped: {maskCardRect}");
            Assert.True(maskCardRect.Bottom <= winRect.Bottom + 0.5, $"Mask bottom clipped: {maskCardRect}");
            var maskApply = InspectorUi.Visible<Button>(maskShell, "ApplyMaskEditorButton");
            Assert.True(InspectorUi.BoundsIn(maskApply, window).Bottom <= winRect.Bottom + 0.5);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TitleBarModeSwitcher_IsDisabledWhileModalDialogIsOpen()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            var switcher = window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "WorkspaceModeSwitcher");
            Assert.True(switcher.IsEnabled);

            vm.IsSettingsDialogOpen = true;
            InspectorUi.Layout(window);
            Assert.False(switcher.IsEnabled);

            vm.IsSettingsDialogOpen = false;
            InspectorUi.Layout(window);
            Assert.True(switcher.IsEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SkiaViewportHost_ClearsSpacePanModeOnLostFocus()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            var viewport = InspectorUi.Visible<SkiaViewportHost>(window);
            Assert.True(viewport.Focus());

            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            InspectorUi.Layout(window);
            Assert.Equal(new Cursor(StandardCursorType.Hand).ToString(), viewport.Cursor?.ToString());

            var otherButton = InspectorUi.Visible<Button>(window, "CommandPaletteButton");
            Assert.True(otherButton.Focus());
            InspectorUi.Layout(window);
            Assert.NotEqual(new Cursor(StandardCursorType.Hand).ToString(), viewport.Cursor?.ToString());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void StudioNumberField_RtlScrubRightIncreasesValue()
    {
        var field = new StudioNumberField
        {
            Label = "X",
            Value = 10,
            Minimum = 0,
            Maximum = 100,
            Increment = 1,
            Width = 140,
            FlowDirection = FlowDirection.RightToLeft,
        };
        var window = new Window
        {
            Width = 300,
            Height = 200,
            FlowDirection = FlowDirection.RightToLeft,
            Content = field,
        };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            var scrubHandle = field.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "PART_ScrubHandle");
            Rect handleRect = InspectorUi.BoundsIn(scrubHandle, window);
            // Click directly on the right-aligned RTL label text ("X") so TextBlock hit-testing catches it.
            var start = new Point(handleRect.Right - 4, handleRect.Center.Y);
            var endRight = new Point(start.X + 20, start.Y);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(endRight);
            window.MouseUp(endRight, MouseButton.Left);
            InspectorUi.Layout(window);

            Assert.True(field.Value > 10.0, $"Expected scrubbing right in RTL to increase value, got {field.Value}.");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CollageSlotFillTab_HiddenWhenEmpty_VisibleWhenImageAssigned()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var registrar = services.GetRequiredService<IAssetRegistrar>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            InspectorUi.Layout(window);

            vm.SwitchToCollageModeCommand.Execute(null);
            SlotId slotId = vm.ActivePage.CollageLayout!.Slots[0].Id;
            vm.Session.SelectCollageSlot(slotId);
            vm.InspectorTabIndex = 0;
            InspectorUi.Layout(window);

            var tabs = InspectorUi.Visible<TabControl>(window, "PropertiesTabs");
            TabItem fillTab = Assert.Single(tabs.Items.OfType<TabItem>(), t => t.Name == "SlotFillTab");
            Assert.False(fillTab.IsVisible);

            using var bmp = new SKBitmap(64, 64);
            bmp.Erase(SKColors.Teal);
            using SKData png = bmp.Encode(SKEncodedImageFormat.Png, 100);
            AssetId assetId = registrar.RegisterAsset(png.ToArray());
            vm.Session.ApplyCommand("تعيين صورة", doc => CollageOperations.AssignAssetToSlot(doc, slotId, assetId));
            InspectorUi.Layout(window);

            Assert.True(fillTab.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void LowDpiPhotoReadout_UsesWarningForegroundBrush()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var registrar = services.GetRequiredService<IAssetRegistrar>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            InspectorUi.Layout(window);

            using var tinyBmp = new SKBitmap(20, 20);
            tinyBmp.Erase(SKColors.Coral);
            using SKData png = tinyBmp.Encode(SKEncodedImageFormat.Png, 100);
            AssetId assetId = registrar.RegisterAsset(png.ToArray());
            var lowDpiNode = new ImageNode(NodeId.New(), "منخفضة", new RectMm(10, 10, 100, 100), assetId, assetId, CropSpec.Identity);
            vm.Session.ApplyCommand("إضافة صورة منخفضة", doc => FreeformSceneOperations.AddNode(doc, lowDpiNode));
            vm.Session.SetSelection([lowDpiNode.Id]);
            InspectorUi.Layout(window);

            Assert.True(vm.IsSelectedPhotoLowDpi);
            var dpiText = InspectorUi.Visible<TextBlock>(window, "PhotoDpiStatusTextBlock");
            Assert.True(window.TryFindResource("ZiwaWarningBrush", window.ActualThemeVariant, out object? warnObj));
            var warnBrush = Assert.IsType<SolidColorBrush>(warnObj);
            var actualBrush = Assert.IsAssignableFrom<ISolidColorBrush>(dpiText.Foreground);
            Assert.Equal(warnBrush.Color, actualBrush.Color);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ProjectLibrary_DoubleTapOutsideListItem_DoesNotOpenProject()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-ui-dbltap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using ServiceProvider services = Bootstrapper.BuildServiceProvider(
                storageOptions: new ProjectStorageOptions(tempRoot));
            var vm = services.GetRequiredService<MainWindowViewModel>();
            var entry = new ProjectLibraryEntry(
                Path.Combine(tempRoot, "missing.ziwa"),
                DocumentId.New(),
                "مشروع اختبار",
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow);
            vm.ProjectEntries.Add(entry);
            vm.FilteredProjectEntries.Add(entry);
            vm.SelectedProject = entry;
            vm.IsProjectLibraryOpen = true;

            var window = new MainWindow { DataContext = vm };
            try
            {
                window.Show();
                InspectorUi.Layout(window);
                var list = InspectorUi.Visible<ListBox>(window, "ProjectLibraryList");
                Rect listRect = InspectorUi.BoundsIn(list, window);
                // Double-tap empty space near the bottom-left corner of the ListBox
                var emptyPt = new Point(listRect.Left + 8, listRect.Bottom - 8);
                window.MouseDown(emptyPt, MouseButton.Left);
                window.MouseUp(emptyPt, MouseButton.Left);
                window.MouseDown(emptyPt, MouseButton.Left);
                window.MouseUp(emptyPt, MouseButton.Left);
                InspectorUi.Layout(window);

                Assert.True(vm.IsProjectLibraryOpen);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [AvaloniaFact]
    public void ResolveExternalDropTarget_PrefersShapeOverlayAboveCollageSlot()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            vm.SwitchToCollageModeCommand.Execute(null);
            CollageSlot slot = vm.ActivePage.CollageLayout!.Slots[0];
            var overlayShape = new ShapeNode(
                NodeId.New(),
                "شكل فوقي",
                slot.BoundsMm,
                ShapeKind.Rectangle,
                new SolidShapeFill(ColorRgba.Black),
                Stroke: null);
            vm.Session.ApplyCommand("إضافة شكل فوقي", doc => FreeformSceneOperations.AddNode(doc, overlayShape));
            InspectorUi.Layout(window);

            var viewport = InspectorUi.Visible<SkiaViewportHost>(window);
            (double dipX, double dipY) = viewport.Viewport.PageMmToDip(slot.BoundsMm.CenterX, slot.BoundsMm.CenterY);
            CanvasDropTarget target = viewport.ResolveExternalDropTarget(new Point(dipX, dipY), altReplaceModifier: false);

            Assert.Equal(CanvasDropTargetKind.ShapeImageFill, target.Kind);
            Assert.Equal(overlayShape.Id, target.NodeId);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CropQuickBar_AspectFlyoutOpensUpward()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            ImageNode img = vm.ActivePage.Nodes.OfType<ImageNode>().First();
            vm.Session.SetSelection([img.Id]);
            vm.EnterSelectedCropModeCommand.Execute(null);
            InspectorUi.Layout(window);
            var cropBar = InspectorUi.Visible<CropQuickBarView>(window);
            var aspectBtn = InspectorUi.Visible<Button>(cropBar, "QuickCropAspectButton");
            var flyout = Assert.IsType<MenuFlyout>(aspectBtn.Flyout);
            Assert.Equal(PlacementMode.Top, flyout.Placement);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void WindowPlacementPersistence_SavesResizedClientSize()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-ui-placement-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var prefs = new JsonUserPreferencesService(new ProjectStorageOptions(tempRoot));
            var window = new Window { Width = 1360, Height = 892 };
            WindowPlacementPersistence.Track(window, prefs);
            window.Show();
            InspectorUi.Layout(window);

            window.Width = 1100;
            window.Height = 720;
            InspectorUi.Layout(window);
            window.Close();

            Assert.NotNull(prefs.Current.Window);
            Assert.Equal(1100, prefs.Current.Window!.Width, precision: 0);
            Assert.Equal(720, prefs.Current.Window.Height, precision: 0);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }
}
