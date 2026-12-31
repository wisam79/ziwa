using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using FluentIcons.Avalonia;
using FluentIcons.Common;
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
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class UiRedesignAndIconsHeadlessTests
{
    [AvaloniaFact]
    public void SkiaBitmapPreviewControl_AlwaysUsesLeftToRightInsideRtlWindow()
    {
        var preview = new SkiaBitmapPreviewControl();
        Assert.Equal(FlowDirection.LeftToRight, preview.FlowDirection);
    }

    [AvaloniaFact]
    public void LiquidGlassVisualReview_CapturesSnapshotsWhenRequested()
    {
        string? outputDir = Environment.GetEnvironmentVariable("ZIWA_VISUAL_SNAPSHOT_DIR");
        if (string.IsNullOrWhiteSpace(outputDir))
        {
            return;
        }

        Directory.CreateDirectory(outputDir);
        var app = global::Avalonia.Application.Current!;
        Avalonia.Styling.ThemeVariant? previousTheme = app.RequestedThemeVariant;
        try
        {
            CaptureSnapshot(outputDir, "liquid-glass-dark-freeform.png", 1360, 860, dark: true, mode: SnapshotMode.Freeform);
            CaptureSnapshot(outputDir, "liquid-glass-light-freeform.png", 1360, 860, dark: false, mode: SnapshotMode.Freeform);
            CaptureSnapshot(outputDir, "liquid-glass-dark-collage.png", 1360, 860, dark: true, mode: SnapshotMode.Collage);
            CaptureSnapshot(outputDir, "liquid-glass-dark-modal.png", 1360, 860, dark: true, mode: SnapshotMode.PrintModal);
            CaptureSnapshot(outputDir, "liquid-glass-compact-960.png", 960, 640, dark: true, mode: SnapshotMode.Freeform);
        }
        finally
        {
            app.RequestedThemeVariant = previousTheme;
        }
    }

    private enum SnapshotMode { Freeform, Collage, PrintModal }

    private static void CaptureSnapshot(string outputDir, string fileName, int width, int height, bool dark, SnapshotMode mode)
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var registrar = services.GetRequiredService<IAssetRegistrar>();
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        try
        {
            vm.ApplyThemePreferenceWithoutSaving(dark ? ThemePreference.Dark : ThemePreference.Light);
            window.Show();
            InspectorUi.Layout(window);

            if (mode == SnapshotMode.Collage)
            {
                vm.SwitchToCollageModeCommand.Execute(null);
                CollageLayoutModel layout = vm.ActivePage.CollageLayout!;
                SKColor[] swatches =
                [
                    new SKColor(15, 107, 99),
                    new SKColor(46, 196, 180),
                    new SKColor(29, 111, 165),
                    new SKColor(146, 83, 0),
                ];
                for (int i = 0; i < Math.Min(layout.Slots.Length, swatches.Length); i++)
                {
                    using var bmp = new SKBitmap(240, 300);
                    bmp.Erase(swatches[i]);
                    using SKData png = bmp.Encode(SKEncodedImageFormat.Png, 100);
                    AssetId aid = registrar.RegisterAsset(png.ToArray());
                    SlotId sid = layout.Slots[i].Id;
                    vm.Session.ApplyCommand("صورة معاينة", doc => CollageOperations.AssignAssetToSlot(doc, sid, aid));
                }

                vm.Session.SelectCollageSlot(layout.Slots[0].Id);
                vm.InspectorTabIndex = 0;
            }
            else if (mode == SnapshotMode.PrintModal)
            {
                vm.OpenPrintDialogCommand.Execute(null);
            }

            InspectorUi.Layout(window);
            using Avalonia.Media.Imaging.WriteableBitmap? frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame!.Save(Path.Combine(outputDir, fileName));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void IconSystem_AllIconsValidAndProperlyOrientedInRtl()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            InspectorUi.Layout(window);

            string iconsPath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                "..", "..", "..", "..", "..", "src", "Ziwa.App", "Themes", "Icons.axaml"));
            Assert.True(File.Exists(iconsPath), $"Missing Icons.axaml at {iconsPath}");
            var doc = System.Xml.Linq.XDocument.Load(iconsPath);
            System.Xml.Linq.XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";
            string[] keys = doc.Root!
                .Elements()
                .Select(e => e.Attribute(xNs + "Key")?.Value)
                .Where(k => !string.IsNullOrWhiteSpace(k) && k!.StartsWith("Icon", StringComparison.Ordinal))
                .Cast<string>()
                .ToArray();
            Assert.Equal(["IconZiwaMark"], keys);

            foreach (string key in keys)
            {
                Assert.True(Avalonia.Application.Current!.TryFindResource(key, out object? resource), $"Missing resource {key}");
                var geometry = Assert.IsAssignableFrom<Avalonia.Media.Geometry>(resource);
                Assert.True(geometry.Bounds.Width > 0 && geometry.Bounds.Height > 0, $"Empty bounds for {key}");
            }

            // Brand mark stays PathIcon LeftToRight; UI icons use FluentIcons.Avalonia
            var titleBar = InspectorUi.Visible<WindowTitleBarView>(window);
            var ziwaMark = titleBar.GetVisualDescendants().OfType<PathIcon>().First();
            Assert.Equal(FlowDirection.LeftToRight, ziwaMark.FlowDirection);

            var selectBtn = InspectorUi.Visible<Button>(window, "SelectToolButton");
            var selectIcon = selectBtn.GetVisualDescendants().OfType<FluentIcon>().Single();
            Assert.Equal(FlowDirection.LeftToRight, selectIcon.FlowDirection);
            Assert.Equal(selectBtn.Classes.Contains("active") ? IconVariant.Filled : IconVariant.Regular, selectIcon.IconVariant);

            var textBtn = InspectorUi.Visible<Button>(window, "TextToolButton");
            Assert.Equal(FlowDirection.LeftToRight, textBtn.GetVisualDescendants().OfType<FluentIcon>().Single().FlowDirection);

            // Active mode segment switches automatically to Filled while inactive stays Regular
            var modeButtons = titleBar.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("modeSegment")).ToArray();
            Assert.Contains(modeButtons, b => b.Classes.Contains("active") && b.GetVisualDescendants().OfType<FluentIcon>().Any(i => i.IconVariant == IconVariant.Filled));
            Assert.Contains(modeButtons, b => !b.Classes.Contains("active") && b.GetVisualDescendants().OfType<FluentIcon>().Any(i => i.IconVariant == IconVariant.Regular));

            // Genuinely RTL-directional history and page navigation icons mirror
            foreach (string btnName in new[] { "UndoButton", "RedoButton", "MovePageEarlierButton", "MovePageLaterButton" })
            {
                var btn = InspectorUi.Visible<Button>(window, btnName);
                Assert.Equal(FlowDirection.RightToLeft, btn.GetVisualDescendants().OfType<FluentIcon>().Single().FlowDirection);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Startup_DefaultDocumentIsCleanBlankA4Canvas()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            InspectorUi.Layout(window);
            Assert.Equal("مشروع جديد", vm.DocumentTitle);
            Assert.Equal("صفحة 1", vm.ActivePage.Name);
            Assert.Empty(vm.ActivePage.Nodes);
            Assert.False(vm.HasPreflightWarnings);
            Assert.Equal(210.0, vm.ActivePage.WidthMm, 1);
            Assert.Equal(297.0, vm.ActivePage.HeightMm, 1);
        }
        finally
        {
            window.Close();
        }
    }
}
