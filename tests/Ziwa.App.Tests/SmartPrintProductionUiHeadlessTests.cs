using Avalonia;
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
using Ziwa.App.Views.Dialogs;
using Ziwa.Application.Printing;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using static Ziwa.App.Tests.InspectorUi;

namespace Ziwa.App.Tests;

public sealed class SmartPrintProductionUiHeadlessTests
{
    [AvaloniaFact]
    public async Task EmptyOrder_OffersImportAndReturnsToPhotosOnReopen()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(services);
        vm.Session.ReplaceDocument(vm.Document with { Pages = [vm.ActivePage with { Nodes = [] }] });
        var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
        try
        {
            window.Show();
            Layout(window);
            var dialog = await OpenAsync(window, vm);
            var card = Visible<Border>(dialog, "PART_DialogCard");
            var import = Visible<Button>(dialog, "ImportSmartPhotosButton");
            Assert.Same(vm.ImportSmartPhotosCommand, import.Command);
            Assert.True(import.IsEffectivelyEnabled);
            AssertInside(import, card);
            AssertInside(Visible<TextBlock>(dialog, "SmartEmptyTextBlock"), card);
            Assert.Equal(0, Visible<ItemsControl>(dialog, "SmartPrintRowsList").ItemCount);
            Assert.False(Visible<Button>(dialog, "ApplySmartPrintButton").IsEffectivelyEnabled);
            Assert.False(Visible<Button>(dialog, "PrepareSmartPrintButton").IsEffectivelyEnabled);
            AssertHidden(dialog, "ApplySmartSavingButton");
            AssertHidden(dialog, "SmartCostTextBlock");
            AssertHidden(dialog, "SmartErrorTextBlock");

            Click(window, Visible<TabItem>(dialog, "SmartOptionsTab"));
            Assert.False(Visible<Button>(dialog, "SmartBulkApplyButton").IsEffectivelyEnabled);
            Click(window, Visible<Button>(dialog, "PART_CloseButton"));
            Assert.False(vm.IsSmartPrintOpen);
            dialog = await OpenAsync(window, vm);
            Assert.True(Visible<TabItem>(dialog, "SmartPhotosTab").IsSelected);
            Assert.True(Visible<Button>(dialog, "ImportSmartPhotosButton").IsEffectivelyEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(960, 640, false)]
    [InlineData(960, 640, true)]
    [InlineData(1360, 860, false)]
    [InlineData(1360, 860, true)]
    public async Task Options_KeepPreviewAndCostsVisibleAndRequireExplicitGapAcceptance(int width, int height, bool dark)
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider(useShowcaseDocument: true);
        using MainWindowViewModel vm = CreateStudio(services);
        // The usable long edge is 287 mm: two squares fit at a 1 mm gap, but not at 2 mm.
        ImageNode source = Assert.Single(vm.ActivePage.Nodes.OfType<ImageNode>());
        ImageNode Photo(int index) => source with
        {
            Id = NodeId.New(),
            Name = $"صورة شخصية ذات اسم طويل لاختبار حدود قائمة الصور رقم {index}",
            Border = null,
            Shadow = null,
            RotationDeg = 0,
            BoundsMm = new RectMm(10, 5 + index * 144, 143, 143),
        };
        var page = new PageModel(PageId.New(), "A4", 210, 297, 0, 0, new SolidBackground(ColorRgba.White), [Photo(0), Photo(1)]);
        vm.Session.ReplaceDocument(vm.Document with { Pages = [page], ActivePageIndex = 0 });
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
            Layout(window);
            var dialog = await OpenAsync(window, vm);
            Assert.True(vm.CanApplySmartPrint, vm.SmartErrorText);
            await WaitUntilAsync(() => vm.SmartPrintRows[0].Thumbnail is not null);
            Layout(window);
            Assert.Equal(FlowDirection.RightToLeft, dialog.FlowDirection);
            var shell = Visible<StudioDialogShell>(dialog);
            var card = Visible<Border>(shell, "PART_DialogCard");
            var tabs = Visible<TabControl>(dialog, "SmartPrintTabs");
            var photos = Visible<TabItem>(tabs, "SmartPhotosTab");
            var options = Visible<TabItem>(tabs, "SmartOptionsTab");
            var preview = Visible<SkiaBitmapPreviewControl>(dialog, "SmartSheetPreviewControl");
            var offer = Visible<Button>(dialog, "ApplySmartSavingButton");
            var list = Visible<ItemsControl>(dialog, "SmartPrintRowsList");
            Assert.True(photos.IsSelected);
            Assert.Equal(vm.SmartPaperText, shell.Subtitle);
            Assert.Same(vm.SelectedSmartLayout, Visible<ComboBox>(dialog, "SmartLayoutComboBox").SelectedItem);
            Assert.Same(vm.ApplySmartSavingCommand, offer.Command);
            Assert.Equal(vm.SmartSavingText, Visible<TextBlock>(dialog, "SmartSavingTextBlock").Text);
            AssertInside(card, window);
            AssertInside(tabs, card);
            AssertInside(photos, tabs);
            AssertInside(options, tabs);
            AssertInside(offer, card);
            AssertInside(Visible<Button>(tabs, "ImportSmartPhotosButton"), tabs);
            AssertHidden(tabs, "SmartBulkApplyButton");
            AssertHidden(tabs, "SmartEmptyTextBlock");
            var first = Assert.IsAssignableFrom<Control>(list.ContainerFromIndex(0));
            var thumb = Visible<SkiaBitmapPreviewControl>(first, "SmartThumbnail");
            Assert.True(thumb.IsThumbnail);
            Assert.Same(vm.SmartPrintRows[0].Thumbnail, thumb.PreviewBitmap);
            AssertInside(thumb, tabs);
            AssertInside(Visible<CheckBox>(first, "SmartPinCheckBox"), tabs);
            AssertInside(Visible<StudioNumberField>(first, "SmartCopiesField"), tabs);

            Click(window, options);
            Assert.True(options.IsSelected);
            AssertHidden(tabs, "SmartPrintRowsList");
            var scroll = Visible<ScrollViewer>(tabs, "SmartOptionsScroll");
            AssertInside(scroll, tabs);
            Assert.False(BoundsIn(scroll, card).Intersects(BoundsIn(preview, card)));
            Assert.Same(vm.SmartBulkApplyCommand, Visible<Button>(scroll, "SmartBulkApplyButton").Command);
            Assert.Same(vm.SaveSmartRecipeCommand, Visible<Button>(scroll, "SaveSmartRecipeButton").Command);
            Assert.Same(vm.LoadSmartRecipeCommand, Visible<Button>(scroll, "LoadSmartRecipeButton").Command);
            Assert.Same(vm.DeleteSmartRecipeCommand, Visible<Button>(scroll, "DeleteSmartRecipeButton").Command);
            string[] names =
            [
                "SmartBulkApplyButton", "SmartBulkPresetComboBox", "SmartBulkWidthField", "SmartBulkHeightField", "SmartBulkCopiesField",
                "SmartRecipesComboBox", "LoadSmartRecipeButton", "DeleteSmartRecipeButton", "SmartRecipeNameBox", "SaveSmartRecipeButton",
                "SmartCostEnabledCheckBox", "SmartPaperCostField", "SmartPrintCostField", "SmartCostUnitBox",
            ];
            foreach (string name in names)
            {
                var control = Visible<Control>(scroll, name);
                control.BringIntoView();
                Layout(window);
                AssertInside(control, scroll);
            }

            Click(window, Visible<CheckBox>(scroll, "SmartCostEnabledCheckBox"));
            Assert.True(vm.SmartCostEnabled);
            Visible<StudioNumberField>(scroll, "SmartPaperCostField").SetCurrentValue(StudioNumberField.ValueProperty, 2.5);
            Visible<StudioNumberField>(scroll, "SmartPrintCostField").SetCurrentValue(StudioNumberField.ValueProperty, 1.0);
            Visible<TextBox>(scroll, "SmartCostUnitBox").SetCurrentValue(TextBox.TextProperty, "ريال");
            Layout(window);
            var cost = Visible<TextBlock>(dialog, "SmartCostTextBlock");
            Assert.Equal(vm.SmartCostText, cost.Text);
            Assert.Contains("ريال", cost.Text);
            AssertInside(cost, card);
            AssertInside(preview, card);
            Assert.True(preview.Bounds.Height > 150);
            AssertInside(offer, card);
            AssertInside(Visible<Button>(dialog, "ApplySmartPrintButton"), card);
            AssertInside(Visible<Button>(dialog, "PrepareSmartPrintButton"), card);

            // Invalid bulk values must reach validation, not be silently replaced with a valid quantity.
            Visible<StudioNumberField>(scroll, "SmartBulkCopiesField").SetCurrentValue(StudioNumberField.ValueProperty, 1.5);
            Click(window, Visible<Button>(scroll, "SmartBulkApplyButton"));
            AssertInside(Visible<TextBlock>(tabs, "SmartOptionsMessageTextBlock"), tabs);
            Assert.All(vm.SmartPrintRows, row => Assert.Equal(1.0, row.Copies));
            Click(window, photos);
            Assert.Equal(2.0, Visible<StudioNumberField>(tabs, "SmartGapField").Value);
            AssertInside(Visible<TextBlock>(dialog, "SmartCostTextBlock"), card);
            Assert.Same(vm.SmartPreviewBitmap, preview.PreviewBitmap);
            Click(window, offer);
            await WaitUntilAsync(() => !vm.IsSmartPlanning);
            Layout(window);
            Assert.Equal(1.0, Visible<StudioNumberField>(tabs, "SmartGapField").Value);
            Assert.Single(Assert.IsType<SmartPrintLayout>(vm.SelectedSmartLayout).Sheets);
            AssertHidden(dialog, "ApplySmartSavingButton");
            Assert.Equal(vm.SmartCostText, Visible<TextBlock>(dialog, "SmartCostTextBlock").Text);
        }
        finally
        {
            window.Close();
        }
    }

    private static MainWindowViewModel CreateStudio(ServiceProvider services) =>
        ActivatorUtilities.CreateInstance<MainWindowViewModel>(services,
            new VirtualPrintSpoolerCore(services.GetRequiredService<IPrintPageRasterizer>()));

    private static async Task<SmartPrintDialogView> OpenAsync(Window window, MainWindowViewModel vm)
    {
        await vm.OpenSmartPrintCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
        Layout(window);
        return Visible<SmartPrintDialogView>(window);
    }

    private static async Task WaitUntilAsync(Func<bool> done)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!done()) { await Task.Delay(15, timeout.Token); }
    }

    private static void AssertHidden(Control root, string name) =>
        Assert.DoesNotContain(root.GetVisualDescendants().OfType<Control>(), c => c.Name == name && c.IsEffectivelyVisible);

    private static void AssertInside(Control control, Control owner)
    {
        Rect bounds = BoundsIn(control, owner);
        Assert.True(bounds.Width > 0 && bounds.Height > 0 && bounds.Left >= -1 && bounds.Top >= -1 &&
            bounds.Right <= owner.Bounds.Width + 1 && bounds.Bottom <= owner.Bounds.Height + 1,
            $"{control.Name}: {bounds} outside {owner.Name}: {owner.Bounds.Size}");
    }
}
