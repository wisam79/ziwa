using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;

namespace Ziwa.App.Tests;

public sealed class StudioEndToEndTests(ITestOutputHelper output)
{
    private static readonly SKColor Coral = new(231, 47, 93);
    private static readonly SKColor Teal = new(13, 177, 151);

    [AvaloniaFact]
    public async Task SavedFreeform_ReopensAndExportsItsDesignInACollageSlot()
    {
        var root = Directory.CreateTempSubdirectory("ziwa-studio-journey-");
        var pickers = new Pickers(root.FullName);
        try
        {
            byte[] source = MakeTwoColorPng();
            await File.WriteAllBytesAsync(pickers.ImagePath, source);
            var (fingerprint, imageId) = await DesignAndSaveAsync(root.FullName, pickers);
            File.Delete(pickers.ImagePath); // Only the .ziwa package can supply the imported image now.

            using var services = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(Path.Combine(root.FullName, "second")), pickers);
            var vm = services.GetRequiredService<MainWindowViewModel>();
            var assets = services.GetRequiredService<AssetStore>();
            var window = new MainWindow { DataContext = vm, Width = 1360, Height = 860 };
            try
            {
                window.Show();
                await vm.InitializeProjectsAsync();
                InspectorUi.Layout(window);
                Assert.False(assets.TryGetEncodedBytes(imageId, out _));
                await RunPaletteAsync(window, vm, "Ctrl+O");
                Assert.Equal(pickers.ProjectPath, vm.Projects.CurrentPath);
                Assert.False(vm.HasUnsavedChanges);
                Assert.Equal(fingerprint, ProjectDocumentSerializer.CanonicalFingerprint(vm.Document));
                Assert.True(assets.TryGetEncodedBytes(imageId, out byte[]? restored));
                Assert.Equal(source, restored);
                output.WriteLine($"Reopened canonical document {fingerprint}; restored {source.Length} exact image bytes.");

                await RunPaletteAsync(window, vm, "نقل التصميم الحر إلى الكولاج");
                Assert.Equal(EditorWorkflow.Collage, vm.Document.Mode);
                var layout = Assert.IsType<CollageLayoutModel>(vm.ActivePage.CollageLayout);
                var slot = Assert.Single(layout.Slots, s => s.AssignedAssetId is { IsEmpty: false });
                Assert.NotEqual(imageId, slot.AssignedAssetId); // A capture of the composed page, not the raw import.

                Click(window, "PrintDialogButton");
                await ClickCommandAsync(window, InspectorUi.Visible<Button>(window, "ExportRasterPngButton"));
                Assert.Equal("png", pickers.ExportExtension);
                VerifyExport(await File.ReadAllBytesAsync(pickers.ExportPath), slot);
            }
            finally { window.Close(); }
        }
        finally { root.Delete(recursive: true); }
    }

    private static async Task<(string Fingerprint, AssetId ImageId)> DesignAndSaveAsync(string root, Pickers pickers)
    {
        using var services = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(Path.Combine(root, "first")), pickers);
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 1360, Height = 860 };
        try
        {
            window.Show();
            await vm.InitializeProjectsAsync();
            InspectorUi.Layout(window);
            await RunPaletteAsync(window, vm, "Alt+4");
            Assert.Equal(EditorWorkflow.Freeform, vm.Document.Mode);
            Assert.Empty(vm.ActivePage.Nodes);
            await ClickCommandAsync(window, InspectorUi.Visible<Button>(window, "ImportImageToolButton"));
            var image = Assert.IsType<ImageNode>(Assert.Single(vm.ActivePage.Nodes));

            Click(window, "TextToolButton");
            var host = InspectorUi.Visible<SkiaViewportHost>(window);
            var (x, y) = host.Viewport.PageMmToDip(100, 60); // Caption above the centered image.
            var anchor = host.TranslatePoint(new Point(x, y), window)!.Value;
            window.MouseDown(anchor, MouseButton.Left);
            window.MouseUp(anchor, MouseButton.Left);
            InspectorUi.Layout(window);
            Assert.True(InspectorUi.Visible<TextBox>(window, "InlineCanvasTextBox").IsFocused);
            window.KeyTextInput("بروفة");
            Click(window, "InlineTextSaveButton");
            Assert.Equal("بروفة", Assert.Single(vm.ActivePage.Nodes.OfType<TextNode>()).Text);

            string fingerprint = ProjectDocumentSerializer.CanonicalFingerprint(vm.Document);
            Assert.True(vm.HasUnsavedChanges);
            await ClickCommandAsync(window, InspectorUi.Visible<Button>(window, "QuickSaveButton"));
            Assert.False(vm.HasUnsavedChanges);
            Assert.True(File.Exists(pickers.ProjectPath));
            Assert.True(await vm.RequestCloseAsync());
            return (fingerprint, image.OriginalAssetId);
        }
        finally { window.Close(); }
    }

    private static async Task RunPaletteAsync(Window window, MainWindowViewModel vm, string query)
    {
        Click(window, "CommandPaletteButton");
        var input = InspectorUi.Visible<TextBox>(window, "CommandSearchTextBox");
        Assert.True(input.IsFocused);
        input.SelectAll();
        window.KeyTextInput(query);
        InspectorUi.Layout(window);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        var task = vm.ExecutePaletteCommandCommand.ExecutionTask;
        Assert.NotNull(task);
        await task.WaitAsync(TimeSpan.FromSeconds(20));
        InspectorUi.Layout(window);
    }

    [AvaloniaTheory]
    [InlineData("صفحة حرة A4")]
    [InlineData("نقل إلى الكولاج")]
    public async Task TemplatesFlyout_DispatchesTheChosenCommand(string label)
    {
        var root = Directory.CreateTempSubdirectory("ziwa-template-journey-");
        try
        {
            using var services = Bootstrapper.BuildServiceProvider(new ProjectStorageOptions(root.FullName), new Pickers(root.FullName));
            var vm = services.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = vm, Width = 1360, Height = 860 };
            try
            {
                window.Show();
                await vm.InitializeProjectsAsync();
                InspectorUi.Layout(window);
                await ClickCommandAsync(window, MenuItem(window, "TemplatesMenuButton", label));
                if (label == "نقل إلى الكولاج") { Assert.Equal(EditorWorkflow.Collage, vm.Document.Mode); }
                else { Assert.Empty(vm.ActivePage.Nodes); }
            }
            finally { window.Close(); }
        }
        finally { root.Delete(recursive: true); }
    }

    private static Button MenuItem(Window window, string menuName, string itemLabel)
    {
        var button = InspectorUi.Visible<Button>(window, menuName);
        InspectorUi.Click(window, button);
        var menu = Assert.IsType<Flyout>(button.Flyout);
        Assert.True(menu.IsOpen);
        var content = Assert.IsAssignableFrom<Control>(menu.Content);
        return Assert.Single(content.GetVisualDescendants().OfType<Button>(), b =>
            b.IsEffectivelyVisible && AutomationProperties.GetName(b) == itemLabel);
    }

    private static void Click(Window window, string name) => InspectorUi.Click(window, InspectorUi.Visible<Button>(window, name));

    private static async Task ClickCommandAsync(Window window, Button button)
    {
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(button.Command);
        Assert.True(button.IsEffectivelyEnabled);
        // Navigate popup actions by keyboard: the flyout has a separate input root from the window.
        var owner = TopLevel.GetTopLevel(button)!;
        bool clicked = false;
        button.Click += (_, _) => clicked = true;
        if (button.Classes.Contains("studioMenuItem"))
        {
            Assert.True(button.Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        }
        else { InspectorUi.Click(window, button); }
        InspectorUi.Layout(window);
        Assert.True(command.ExecutionTask is not null, $"{button.Name}/{AutomationProperties.GetName(button)}: {owner.GetType().Name}, clicked={clicked}, command still bound={button.Command == command}, focused={button.IsFocused}");
        await command.ExecutionTask.WaitAsync(TimeSpan.FromSeconds(20));
        InspectorUi.Layout(window);
    }

    private static byte[] MakeTwoColorPng()
    {
        using var bitmap = new SKBitmap(64, 64);
        bitmap.Erase(Coral);
        bitmap.Erase(Teal, new SKRectI(32, 0, 64, 64));
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private void VerifyExport(byte[] bytes, CollageSlot slot)
    {
        Assert.True(RasterDpiMetadataInjector.TryReadPngDpi(bytes, out double dpiX, out double dpiY));
        Assert.Equal(300, dpiX, precision: 1);
        Assert.Equal(300, dpiY, precision: 1);
        using var bitmap = SKBitmap.Decode(bytes);
        Assert.NotNull(bitmap);
        Assert.Equal((1200, 1800), (bitmap.Width, bitmap.Height)); // 4 × 6 inches at 300 DPI

        // Probe well inside each color band, plus the white paper below the image inside the same slot.
        SKColor At(double u, double v) => bitmap.GetPixel(
            (int)((slot.BoundsMm.X + u * slot.BoundsMm.Width) * 300 / 25.4),
            (int)((slot.BoundsMm.Y + v * slot.BoundsMm.Height) * 300 / 25.4));
        var samples = (At(.40, .50), At(.60, .50), At(.50, .85));
        output.WriteLine($"PNG {bitmap.Width}×{bitmap.Height}, {dpiX:F3}×{dpiY:F3} DPI; slot {slot.Index} left/right/paper = {samples}.");
        Assert.Equal((Coral, Teal, SKColors.White), samples);
    }

    private sealed class Pickers(string root) : IProjectDialogs
    {
        public string ImagePath { get; } = Path.Combine(root, "coral-teal.png");
        public string ProjectPath { get; } = Path.Combine(root, "design.ziwa");
        public string ExportPath { get; } = Path.Combine(root, "sheet.png");
        public string? ExportExtension { get; private set; }
        public bool CanPickExportSavePath => true;
        public Task<string?> PickOpenImageAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(ImagePath);
        public Task<string?> PickSaveProjectAsync(string title, string? currentPath, CancellationToken cancellationToken = default) => Task.FromResult<string?>(ProjectPath);
        public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(ProjectPath);
        public Task<string?> PickSaveExportAsync(string suggestedFileName, string extension, string fileTypeLabel, CancellationToken cancellationToken = default)
        {
            ExportExtension = extension;
            return Task.FromResult<string?>(ExportPath);
        }
        public Task<string?> PickOpenBackupAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> PickSaveBackupAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(CancellationToken cancellationToken = default) => throw new InvalidOperationException("Unexpected unsaved changes prompt.");
    }
}
