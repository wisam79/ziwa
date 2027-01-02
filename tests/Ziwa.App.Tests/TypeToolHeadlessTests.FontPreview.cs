using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views.Inspector;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using static Ziwa.App.Tests.InspectorUi;

namespace Ziwa.App.Tests;

public sealed partial class TypeToolHeadlessTests
{
    [AvaloniaFact]
    public void FontPreview_InspectorHoverAndSearchChangeOnlyViewport_EscapeAndEmptyResultsRestorePage()
    {
        using var s = new Studio();
        var picker = ShowInspectorPicker(s);
        var original = s.Vm.Document;
        long revision = s.Vm.Session.Revision;
        var list = OpenFontMenu(s, picker);
        Assert.Null(s.Vm.FontPreviewPage);
        var row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(1));
        var popup = Assert.IsAssignableFrom<TopLevel>(TopLevel.GetTopLevel(row));
        popup.MouseMove(BoundsIn(row, popup).Center);
        Layout(s.Window);
        Assert.Equal("Tajawal", PreviewText(s).FontFamily);
        Assert.Equal("Cairo", picker.SelectedItem);
        Assert.Equal("Cairo", s.Vm.SelectedTextFontFamily);
        Assert.Null(s.Vm.InlinePreviewPage);
        popup.MouseMove(new Avalonia.Point(8, 8));
        Layout(s.Window);
        Assert.Null(s.Host.InlinePreviewPage);
        s.Window.KeyTextInput("plex sans");
        Layout(s.Window);
        Assert.Equal("IBM Plex Sans Arabic", Assert.IsType<FontPickerItem>(list.SelectedItem).Family);
        Assert.Equal("IBM Plex Sans Arabic", PreviewText(s).FontFamily);
        s.Window.KeyTextInput("not-found");
        Layout(s.Window);
        Assert.Null(s.Host.InlinePreviewPage);
        s.Key(PhysicalKey.Escape);
        Assert.Same(original, s.Vm.Document);
        Assert.Equal(revision, s.Vm.Session.Revision);
        Assert.Equal(0, s.Vm.Session.UndoCount);
        AssertNoRecent(s);

        OpenFontMenu(s, picker);
        s.Key(PhysicalKey.ArrowDown);
        Assert.Equal("Tajawal", PreviewText(s).FontFamily);
        s.Key(PhysicalKey.Escape);
        Assert.Null(s.Vm.FontPreviewPage);
        Assert.Same(original, s.Vm.Document);
        AssertNoRecent(s);
    }

    [AvaloniaFact]
    public void FontPreview_InlineRangeIsTemporary_AndLateEnterCannotStyleAnotherRange()
    {
        using var s = new Studio();
        ShowInspectorPicker(s);
        s.Vm.EnterSelectedTextEditCommand.Execute(null);
        Layout(s.Window);
        s.Editor.SelectionStart = 5;
        s.Editor.SelectionEnd = 9;
        Layout(s.Window);
        var original = s.Vm.Document;
        var draft = s.Vm.InlinePreviewPage;
        var picker = Visible<FontFamilyPicker>(s.Window, "InlineFamilyPicker");
        OpenFontMenu(s, picker);
        s.Key(PhysicalKey.ArrowDown);
        var preview = PreviewText(s);
        var run = Assert.Single(preview.StyleRuns);
        Assert.Equal((5, 4, "Tajawal"), (run.StartIndex, run.Length, run.FontFamily));
        Assert.Equal("Cairo", preview.FontFamily);
        Assert.Equal("Cairo", s.Vm.InlineFamily);
        Assert.Same(draft, s.Vm.InlinePreviewPage);
        Assert.False(s.Vm.UndoInlineDraftCommand.CanExecute(null));
        s.Key(PhysicalKey.Escape);
        Assert.Null(s.Vm.FontPreviewPage);
        Assert.Same(draft, s.Host.InlinePreviewPage);
        var list = OpenFontMenu(s, picker);
        s.Key(PhysicalKey.ArrowDown);
        Assert.NotNull(s.Vm.FontPreviewPage);
        Assert.True(s.Editor.Focus());
        s.Editor.SelectionStart = 0;
        s.Editor.SelectionEnd = 4;
        Layout(s.Window);
        Assert.Null(s.Vm.FontPreviewPage);
        list.SelectedIndex = 2;
        Assert.Null(s.Vm.FontPreviewPage);
        if (picker.IsDropDownOpen)
        {
            var menu = list.FindAncestorOfType<Border>()!;
            Assert.True(Visible<TextBox>(menu, "FontPickerSearch").Focus());
            s.Key(PhysicalKey.Enter);
        }
        Assert.Same(draft, s.Host.InlinePreviewPage);
        Assert.False(s.Vm.UndoInlineDraftCommand.CanExecute(null));
        Assert.Same(original, s.Vm.Document);
        AssertNoRecent(s);
    }

    [AvaloniaFact]
    public void FontPreview_ReplacingDocumentWithSameIdsInvalidatesOldMenu()
    {
        using var s = new Studio();
        var picker = ShowInspectorPicker(s);
        var original = s.Vm.Document;
        var list = OpenFontMenu(s, picker);
        s.Key(PhysicalKey.ArrowDown);
        Assert.NotNull(s.Vm.FontPreviewPage);
        s.Vm.Session.ReplaceDocument(original);
        s.Vm.Session.SetSelection([original.ActivePage.Nodes[0].Id]);
        Layout(s.Window);
        Assert.Null(s.Vm.FontPreviewPage);
        list.SelectedIndex = 2;
        if (picker.IsDropDownOpen) { s.Key(PhysicalKey.Enter); }
        Assert.Null(s.Host.InlinePreviewPage);
        Assert.Same(original, s.Vm.Document);
        Assert.Equal(0, s.Vm.Session.UndoCount);
        AssertNoRecent(s);
    }

    private static FontFamilyPicker ShowInspectorPicker(Studio s)
    {
        var text = new TextNode(NodeId.New(), "نص", new RectMm(25, 25, 80, 20), "روعة روعة", "Cairo", 18, 400, ColorRgba.Black);
        s.Vm.Session.ReplaceDocument(s.Vm.Document with { Pages = [s.Vm.ActivePage with { Nodes = [text] }] });
        s.Vm.Session.SetSelection([text.Id]);
        Layout(s.Window);
        var properties = Visible<InspectorPropertiesView>(s.Window);
        SelectPropertiesTab(properties, "TextFontTab");
        Layout(s.Window);
        return Visible<FontFamilyPicker>(properties, "TextFontFamilyComboBox");
    }

    private static ListBox OpenFontMenu(Studio s, FontFamilyPicker picker)
    {
        Click(s.Window, picker);
        var popup = Assert.Single(picker.GetVisualDescendants().OfType<Popup>(), p => p.Name == "PART_Popup");
        Assert.True(popup.IsOpen);
        return Visible<ListBox>(Assert.IsType<Border>(popup.Child), "FontPickerResults");
    }

    private static TextNode PreviewText(Studio s)
    {
        var page = Assert.IsType<PageModel>(s.Vm.FontPreviewPage);
        Assert.Same(page, s.Host.InlinePreviewPage);
        return Assert.IsType<TextNode>(Assert.Single(page.Nodes));
    }

    private static void AssertNoRecent(Studio s) =>
        Assert.Equal("المضمّنة", new FontPickerViewModel(s.Vm.AvailableFontFamilies, null).Results[0].Heading);

    [AvaloniaFact]
    public void FontPicker_ModifiedArrowsCannotChangeTheCollapsedSelection()
    {
        var picker = new FontFamilyPicker { ItemsSource = new[] { "Cairo", "Tajawal", "IBM Plex Sans Arabic" }, SelectedIndex = 1 };
        var window = new Window { Content = picker };
        try
        {
            window.Show();
            Layout(window);
            Assert.True(picker.Focus());
            foreach (var modifier in new[] { RawInputModifiers.Shift, RawInputModifiers.Control })
            {
                foreach (var key in new[] { PhysicalKey.ArrowDown, PhysicalKey.ArrowUp, PhysicalKey.ArrowLeft, PhysicalKey.ArrowRight })
                {
                    window.KeyPressQwerty(key, modifier);
                    window.KeyReleaseQwerty(key, modifier);
                    Assert.Equal("Tajawal", picker.SelectedItem);
                    Assert.False(picker.IsDropDownOpen);
                }
            }
        }
        finally { window.Close(); }
    }
}
