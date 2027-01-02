using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.Converters;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.App.Views.Inspector;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using static Ziwa.App.Tests.InspectorUi;

namespace Ziwa.App.Tests;

public sealed class TypographyPickerPolishHeadlessTests
{
    [AvaloniaFact]
    public void FontSpecimen_RendersTheBundledFaceAndFollowsTheSelection()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        MainWindowViewModel vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
        try
        {
            var picker = ShowInspector(window, vm);
            var specimen = Visible<TextBlock>(window, "TextFontPreview");
            Assert.Equal("Cairo", specimen.FontFamily.Name);
            Assert.NotNull(picker.ItemTemplate);
            Assert.Equal("Cairo", picker.SelectedItem);
            Assert.Same(vm.AvailableFontFamilies, picker.ItemsSource);
            Assert.InRange(picker.Bounds.Height, 28, 36);
            var weights = Visible<ComboBox>(window, "TextFontWeightComboBox");
            Assert.False(BoundsIn(picker, window).Intersects(BoundsIn(weights, window)));
            Assert.Equal(new[] { 200, 300, 400, 500, 600, 700, 800, 900 }, weights.Items.OfType<FontWeightOption>().Select(w => w.Weight));

            vm.SelectedTextFontFamily = "Tajawal";
            Layout(window);
            Assert.Equal(new[] { 400, 700 }, weights.Items.OfType<FontWeightOption>().Select(w => w.Weight));
            Assert.NotNull(weights.SelectedItem);

            Assert.Equal("Tajawal", Visible<TextBlock>(window, "TextFontPreview").FontFamily.Name);
            Assert.Equal("Tajawal", picker.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Inspector_ArrowsAndSearchStayLocal_EscapeDiscards_EnterCreatesOneUndoableEdit()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        MainWindowViewModel vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
        try
        {
            var picker = ShowInspector(window, vm);
            long revision = vm.Session.Revision;
            var before = vm.Document;
            var (search, results) = OpenMenu(window, picker);
            Press(window, PhysicalKey.ArrowDown);
            Assert.Equal("Tajawal", Highlight(results));
            Press(window, PhysicalKey.ArrowUp);
            Assert.Equal("Cairo", Highlight(results));
            Assert.True(search.IsFocused);
            window.KeyTextInput("not-a-real-font-929381");
            Layout(window);
            Assert.Equal(0, results.ItemCount);
            Press(window, PhysicalKey.Enter);
            Assert.True(picker.IsDropDownOpen);
            Press(window, PhysicalKey.Escape);
            Assert.False(picker.IsDropDownOpen);
            Assert.Equal("Cairo", vm.SelectedTextFontFamily);
            Assert.Same(before, vm.Document);
            Assert.Equal(revision, vm.Session.Revision);
            Assert.Equal(0, vm.Session.UndoCount);

            Assert.True(picker.Focus());
            Press(window, PhysicalKey.ArrowDown);
            (search, results) = GetMenu(picker);
            Assert.True(string.IsNullOrEmpty(search.Text));
            Assert.Equal("المضمّنة", Assert.IsType<FontPickerItem>(results.Items[0]).Heading);
            window.KeyTextInput(" تـَجْوال ");
            Layout(window);
            Assert.Equal("Tajawal", Highlight(results));
            Assert.Equal("Cairo", picker.SelectedItem);
            Assert.Same(before, vm.Document);
            Press(window, PhysicalKey.Enter);
            Assert.False(picker.IsDropDownOpen);
            Assert.Equal("Tajawal", Assert.IsType<TextNode>(Assert.Single(vm.ActivePage.Nodes)).FontFamily);
            Assert.Equal("Tajawal", Visible<TextBlock>(window, "TextFontPreview").FontFamily.Name);
            Assert.Equal(revision + 1, vm.Session.Revision);
            Assert.Equal(1, vm.Session.UndoCount);
            Assert.True(vm.Session.Undo());
            Layout(window);
            Assert.Equal("Cairo", picker.SelectedItem);
            Assert.Equal("Cairo", Assert.IsType<TextNode>(Assert.Single(vm.ActivePage.Nodes)).FontFamily);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task StickerMenu_SharesOnlyRecents_ClickChangesDraftAndEscapeDoesNotCloseStudio()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        MainWindowViewModel vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
        try
        {
            var textPicker = ShowInspector(window, vm);
            OpenMenu(window, textPicker);
            Press(window, PhysicalKey.ArrowDown);
            Press(window, PhysicalKey.Enter);
            Assert.Equal("Tajawal", vm.SelectedTextFontFamily);
            await vm.OpenStickerStudioCommand.ExecuteAsync(null);
            Layout(window);
            var stickerPicker = Visible<ComboBox>(window, "StickerFontComboBox");
            Assert.Same(vm.AvailableFontFamilies, stickerPicker.ItemsSource);
            Assert.Equal("Cairo", stickerPicker.SelectedItem);
            var document = vm.Document;
            long revision = vm.Session.Revision;
            var (search, results) = OpenMenu(window, stickerPicker);
            Assert.True(string.IsNullOrEmpty(search.Text));
            Assert.Equal("Cairo", Highlight(results));
            var recent = Assert.IsType<FontPickerItem>(results.Items[0]);
            Assert.Equal("الأخيرة", recent.Heading);
            Assert.Equal("Tajawal", recent.Family);
            Assert.Single(results.Items.OfType<FontPickerItem>(), row => row.Family == recent.Family);
            Press(window, PhysicalKey.ArrowDown);
            Press(window, PhysicalKey.Escape);
            Assert.True(vm.IsStickerStudioOpen);
            Assert.False(stickerPicker.IsDropDownOpen);
            Assert.Equal("Cairo", vm.SelectedStickerFontFamily);

            (_, results) = OpenMenu(window, stickerPicker);
            window.KeyTextInput("pLeX sAnS");
            Layout(window);
            Assert.Equal("IBM Plex Sans Arabic", Highlight(results));
            var row = Assert.IsType<ListBoxItem>(results.ContainerFromIndex(0));
            var host = Assert.IsAssignableFrom<TopLevel>(TopLevel.GetTopLevel(row));
            Point point = BoundsIn(row, host).Center;
            host.MouseDown(point, MouseButton.Left);
            host.MouseUp(point, MouseButton.Left);
            Layout(window);
            Assert.False(stickerPicker.IsDropDownOpen);
            Assert.True(vm.IsStickerStudioOpen);
            Assert.Equal("IBM Plex Sans Arabic", vm.SelectedStickerFontFamily);
            Assert.Equal("Tajawal", vm.SelectedTextFontFamily);
            Assert.Same(document, vm.Document);
            Assert.Equal(revision, vm.Session.Revision);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false, 960, 640)]
    [InlineData(true, 1360, 860)]
    public void Menu_IsRtlBoundedAndVirtualized_WithReadableLabelsAndRealSpecimens(bool dark, int width, int height)
    {
        string[] families = ["Cairo", "Tajawal", "IBM Plex Sans Arabic", .. Enumerable.Range(0, 500).Select(i => $"Face {i:000}")];
        var picker = new FontFamilyPicker { ItemsSource = families, SelectedItem = "Cairo", Width = 120 };
        var window = new Window
        {
            Width = width,
            Height = height,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            Content = picker,
        };
        try
        {
            window.Show();
            Layout(window);
            var (search, results) = OpenMenu(window, picker);
            Assert.Equal(FlowDirection.RightToLeft, search.FlowDirection);
            Assert.Equal(FlowDirection.RightToLeft, results.FlowDirection);
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(search)));
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(results)));
            Assert.InRange(results.Bounds.Height, 120, 300);
            Assert.InRange(results.Bounds.Width, 250, 360);
            Assert.IsType<VirtualizingStackPanel>(results.ItemsPanelRoot);
            Assert.Equal(families.Length, results.ItemCount);
            Assert.InRange(results.GetRealizedContainers().Count(), 3, 30);
            var row = Assert.IsType<ListBoxItem>(results.ContainerFromIndex(0));
            var label = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(), block => block.Classes.Contains("fontFamilyLabel"));
            var sample = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(), block => block.Classes.Contains("fontSpecimen"));
            Assert.Equal("Cairo", label.Text);
            Assert.NotEqual("Cairo", label.FontFamily.Name);
            Assert.Equal(FontFamilyNameConverter.Resolve("Cairo"), sample.FontFamily);
            Assert.False(BoundsIn(label, row).Intersects(BoundsIn(sample, row)));
            window.KeyTextInput("face 499");
            Layout(window);
            Assert.Equal("Face 499", Highlight(results));
            Assert.Equal("Cairo", picker.SelectedItem);
            Press(window, PhysicalKey.Escape);
            Assert.Equal("Cairo", picker.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void Grouping_UsesOnlySuppliedFamiliesAndKeepsHeadersWithFilteredRows()
    {
        string[] families = ["Zeta", "Cairo", "CAIRO", "Tajawal", "Alpha", "   "];
        var draft = new FontPickerViewModel(families, "Tajawal");
        Assert.Equal(new[] { "Cairo", "Tajawal", "Alpha", "Zeta" }, draft.Results.Select(item => item.Family));
        Assert.Equal("Tajawal", Assert.Single(draft.Results, item => item.IsCurrent).Family);
        draft.Query = "TAJ";
        Assert.Equal("المضمّنة", Assert.Single(draft.Results).Heading);
        draft.Query = " zeta ";
        Assert.Equal("النظام", Assert.Single(draft.Results).Heading);
        draft.Query = "IBM";
        Assert.True(draft.IsEmpty);
    }

    [AvaloniaFact]
    public void WeightOptions_PreviewTheirOwnStroke()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        MainWindowViewModel vm = services.GetRequiredService<MainWindowViewModel>();

        Assert.NotEmpty(vm.AvailableFontWeights);
        Assert.All(vm.AvailableFontWeights, option =>
            Assert.Equal((FontWeight)option.Weight, option.PreviewFontWeight));
    }

    [Fact]
    public void Converter_ResolvesBundledArabicFaces()
    {
        Assert.Equal("Cairo", FontFamilyNameConverter.Resolve("Cairo").Name);
        Assert.Equal("Tajawal", FontFamilyNameConverter.Resolve("Tajawal").Name);
        Assert.Equal("IBM Plex Sans Arabic", FontFamilyNameConverter.Resolve("IBM Plex Sans Arabic").Name);
        Assert.NotEqual("Cairo", FontFamilyNameConverter.Resolve("Not A Bundled Face").Name);
        Assert.Same(FontFamily.Default, FontFamilyNameConverter.Resolve(null));
    }

    [AvaloniaFact]
    public void InlinePicker_EscapeClosesMenuOnly_AndFontAndSizeApplyToSelectionOnce()
    {
        using ServiceProvider services = Bootstrapper.BuildServiceProvider();
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
        try
        {
            ShowInspector(window, vm);
            vm.EnterSelectedTextEditCommand.Execute(null);
            Layout(window);
            var box = Visible<TextBox>(window, "InlineCanvasTextBox");
            box.SelectionStart = 0;
            box.SelectionEnd = 5;
            Layout(window);
            var family = Visible<ComboBox>(window, "InlineFamilyPicker");
            var size = Visible<ComboBox>(window, "InlineSizePicker");
            OpenMenu(window, family);
            Press(window, PhysicalKey.Escape);
            Assert.True(vm.IsInlineTextEditOpen);
            Assert.False(family.IsDropDownOpen);
            Assert.Equal(0, vm.Session.UndoCount);
            OpenMenu(window, family);
            window.KeyTextInput("تجوال");
            Layout(window);
            Press(window, PhysicalKey.Enter);
            Assert.Equal("Tajawal", vm.InlineFamily);
            Assert.True(box.IsFocused);
            Assert.Equal("عنوان", box.SelectedText);
            size.SelectedItem = 24d;
            Layout(window);
            Assert.Equal(24d, vm.InlineSizePt);
            Assert.Equal(0, vm.Session.UndoCount);
            box.SelectAll();
            Assert.Null(vm.InlineFamily);
            Assert.Null(vm.InlineSizePt);
            vm.CommitInlineTextEditCommand.Execute(null);
            var node = Assert.IsType<TextNode>(Assert.Single(vm.ActivePage.Nodes));
            var run = Assert.Single(node.StyleRuns);
            Assert.Equal((0, 5), (run.StartIndex, run.Length));
            Assert.Equal("Tajawal", run.FontFamily);
            Assert.Equal(24d, run.FontSizePt);
            Assert.Equal("Cairo", node.FontFamily);
            Assert.Equal(1, vm.Session.UndoCount);
        }
        finally { window.Close(); }
    }

    private static ComboBox ShowInspector(MainWindow window, MainWindowViewModel vm)
    {
        window.Show();
        Layout(window);
        var text = new TextNode(NodeId.New(), "عنوان", new RectMm(30, 30, 50, 14), "عنوان تجريبي",
            "Cairo", 14, 400, ColorRgba.Black);
        vm.Session.ReplaceDocument(vm.Document with
        {
            Pages = [vm.ActivePage with { Nodes = [text] }],
            ActivePageIndex = 0,
        });
        vm.Session.SetSelection([text.Id]);
        Layout(window);
        var properties = Visible<InspectorPropertiesView>(window);
        SelectPropertiesTab(properties, "TextFontTab");
        Layout(window);
        return Visible<ComboBox>(properties, "TextFontFamilyComboBox");
    }

    private static (TextBox Search, ListBox Results) OpenMenu(Window window, ComboBox picker)
    {
        Click(window, picker);
        return GetMenu(picker);
    }

    private static (TextBox Search, ListBox Results) GetMenu(ComboBox picker)
    {
        Assert.True(picker.IsDropDownOpen);
        var popup = Assert.Single(picker.GetVisualDescendants().OfType<Popup>(), popup => popup.Name == "PART_Popup");
        Assert.True(popup.IsOpen);
        Assert.True(popup.IsLightDismissEnabled);
        var menu = Assert.IsType<Border>(popup.Child);
        var search = Visible<TextBox>(menu, "FontPickerSearch");
        Assert.True(search.IsFocused);
        return (search, Visible<ListBox>(menu, "FontPickerResults"));
    }

    private static string Highlight(ListBox results) => Assert.IsType<FontPickerItem>(results.SelectedItem).Family;

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Layout(window);
    }
}
