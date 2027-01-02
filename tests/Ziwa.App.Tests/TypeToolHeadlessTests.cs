using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.Tests;

public sealed partial class TypeToolHeadlessTests
{
    [AvaloniaFact]
    public void RailClickAndSmallJitter_OpenFreeDraft_EnterInsertsNewline_OneUndoRemovesNode()
    {
        using var s = new Studio();
        s.ClickButton("TextToolButton");
        Assert.True(s.Host.IsFocused);
        Assert.True(s.Vm.IsTypeToolActive);
        Point start = s.Paper(24, 31);
        s.Drag(start, start + new Vector(2, 0));
        Assert.False(s.Vm.IsTypeToolActive);
        Assert.True(s.Editor.IsFocused);
        Assert.Empty(s.Vm.Session.CommittedDocument.ActivePage.Nodes);
        Assert.Null(s.Vm.Session.InteractionPreview);
        Assert.Equal(0, s.Vm.Session.UndoCount);

        s.Window.KeyTextInput("  ");
        s.Key(PhysicalKey.Enter, RawInputModifiers.Control);
        Assert.True(s.Editor.IsFocused);
        Assert.False(s.Button("InlineTextSaveButton").IsEffectivelyEnabled);
        s.Key(PhysicalKey.A, RawInputModifiers.Control);
        s.Window.KeyTextInput("سطر أول");
        s.Key(PhysicalKey.Enter);
        Assert.True(s.Vm.IsInlineTextEditOpen);
        s.Window.KeyTextInput("سطر ثان");
        s.Key(PhysicalKey.Enter, RawInputModifiers.Control);

        var added = Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes));
        Assert.Equal("سطر أول\nسطر ثان", added.Text.ReplaceLineEndings("\n"));
        Assert.False(added.WrapToFrame);
        Assert.Equal(TextAlignmentKind.Right, added.Alignment);
        Near(24, added.BoundsMm.Right);
        Near(31, added.BoundsMm.Y);
        Assert.Equal(added.Id, Assert.Single(s.Vm.Session.SelectedNodeIds));
        Assert.Equal(1, s.Vm.Session.UndoCount);
        Assert.True(s.Host.IsFocused);
        Assert.True(s.Vm.IsSelectToolActive);
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Empty(s.Vm.ActivePage.Nodes);
        Assert.Equal(0, s.Vm.Session.UndoCount);
    }

    [AvaloniaTheory]
    [InlineData(RawInputModifiers.Control)]
    [InlineData(RawInputModifiers.Control | RawInputModifiers.Shift)]
    public void SaveShortcutWhileTyping_CommitsOnceEvenIfTheFilePickerIsCancelled(RawInputModifiers modifiers)
    {
        using var s = new Studio();
        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(60, 30));
        s.Window.KeyTextInput("  ");
        s.Key(PhysicalKey.S, modifiers);
        Assert.True(s.Editor.IsFocused);
        Assert.Empty(s.Vm.ActivePage.Nodes);
        Assert.Equal(0, s.Vm.Session.UndoCount);

        s.Key(PhysicalKey.A, RawInputModifiers.Control);
        s.Window.KeyTextInput("نص من لوحة المفاتيح");
        s.Key(PhysicalKey.S, RawInputModifiers.Control | RawInputModifiers.Alt);
        Assert.True(s.Editor.IsFocused);
        // The headless picker has no owner and cancels; the text must remain in the document.
        s.Key(PhysicalKey.S, modifiers);
        Assert.False(s.Vm.IsInlineTextEditOpen);
        Assert.True(s.Host.IsFocused);
        Assert.Equal("نص من لوحة المفاتيح", Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes)).Text);
        Assert.Equal(1, s.Vm.Session.UndoCount);
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Empty(s.Vm.ActivePage.Nodes);
    }

    [AvaloniaTheory]
    [InlineData(false, 0.65)]
    [InlineData(true, 1.1)]
    public void DragCreatesWrappedParagraph_NormalizedAndClippedAtPageEdge(bool reverse, double zoom)
    {
        using var s = new Studio();
        s.Vm.Viewport = new ViewportTransform(zoom, 40, 35);
        s.ArmFromKeyboard();
        // Pasteboard is not paper. A click there neither inserts nor consumes the one-shot tool.
        s.ClickAt(s.Paper(-4, 20));
        Assert.False(s.Vm.IsInlineTextEditOpen);
        Assert.True(s.Vm.IsTypeToolActive);
        Point start = s.Paper(70, 55);
        Point end = reverse ? s.Paper(-4, 25) : s.Paper(164, 104);
        s.Drag(start, end);
        Assert.True(s.Editor.IsFocused);
        Assert.Empty(s.Vm.ActivePage.Nodes);
        s.Window.KeyTextInput("نص داخل الإطار");
        s.ClickButton("InlineTextSaveButton");
        var added = Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes));
        Assert.True(added.WrapToFrame);
        Near(reverse ? 0 : 70, added.BoundsMm.X);
        Near(reverse ? 25 : 55, added.BoundsMm.Y);
        Near(reverse ? 70 : 160, added.BoundsMm.Right);
        Near(reverse ? 55 : 100, added.BoundsMm.Bottom);
        Assert.True(s.Host.IsFocused);
        Assert.Equal(1, s.Vm.Session.UndoCount);
    }

    [AvaloniaFact]
    public void ExistingTextClick_UsesSameEditorAndLocalKeys_PreservesFormattingChangedDuringDraft()
    {
        using var s = new Studio();
        var original = new TextNode(NodeId.New(), "فقرة", new RectMm(24, 25, 74, 30), "الأصل",
            "Cairo", 12, 400, ColorRgba.Black, WrapToFrame: true);
        s.Vm.Session.ApplyCommand("إدراج فقرة", doc => FreeformSceneOperations.AddNode(doc, original));
        s.Vm.Session.SetSelection([original.Id]);
        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(108, 70));
        Assert.True(s.Editor.IsFocused);
        s.Key(PhysicalKey.Escape);
        Assert.Equal(original.Id, Assert.Single(s.Vm.Session.SelectedNodeIds));
        Assert.Equal(1, s.Vm.Session.UndoCount);
        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(50, 40));
        Assert.True(s.Editor.IsFocused);
        Assert.Equal(original.Text, s.Editor.Text);
        Assert.Equal(original.Id, s.Vm.Session.ActiveTextEditNodeId);
        s.Key(PhysicalKey.T);
        Assert.False(s.Vm.IsTypeToolActive);
        s.Window.KeyTextInput("تجربة");
        s.Key(PhysicalKey.A, RawInputModifiers.Control);
        s.Window.KeyTextInput("محدّث");
        s.Key(PhysicalKey.D, RawInputModifiers.Control); // Not duplicate-selection while typing.
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(1, s.Vm.Session.UndoCount);
        Assert.Single(s.Vm.ActivePage.Nodes);
        s.Key(PhysicalKey.A, RawInputModifiers.Control);
        s.Window.KeyTextInput("مسودة مستقلة");
        s.Vm.Session.ApplyCommand("تنسيق", doc => FreeformSceneOperations.UpdateTextNodeStyle(doc, original.Id, fontSizePt: 19.5));
        Assert.Equal("مسودة مستقلة", s.Editor.Text);
        s.ClickButton("InlineTextSaveButton");
        Assert.True(s.Host.IsFocused);
        var edited = Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes));
        Assert.Equal(original with { Text = "مسودة مستقلة", FontSizePt = 19.5 }, edited);
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(original with { FontSizePt = 19.5 }, Assert.Single(s.Vm.ActivePage.Nodes));
    }

    [AvaloniaFact]
    public void EscapeOrCaptureLoss_DiscardsGestureAndDraftWithoutHistory()
    {
        using var s = new Studio();
        Point a = s.Paper(20, 24), b = s.Paper(62, 46);
        IPointer? pointer = null;
        s.Host.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, RoutingStrategies.Tunnel);
        foreach (bool stealCapture in new[] { false, true })
        {
            s.ArmFromKeyboard();
            s.Window.MouseDown(a, MouseButton.Left);
            s.Window.MouseMove(b, RawInputModifiers.LeftMouseButton);
            Assert.Same(s.Host, pointer!.Captured);
            if (stealCapture) { pointer.Capture(s.Window); }
            else { s.Key(PhysicalKey.Escape); }
            Assert.NotSame(s.Host, pointer.Captured);
            s.Window.MouseUp(b, MouseButton.Left);
            Assert.True(s.Vm.IsSelectToolActive);
            Assert.False(s.Vm.IsInlineTextEditOpen);
        }
        s.ArmFromKeyboard();
        s.ClickAt(a);
        s.Window.KeyTextInput("مسودة ملغاة");
        s.Key(PhysicalKey.Escape);
        Assert.True(s.Host.IsFocused);
        Assert.Empty(s.Vm.ActivePage.Nodes);
        Assert.Equal(0, s.Vm.Session.UndoCount);
    }

    [AvaloniaFact]
    public void PageChangeAndProjectReload_DiscardPendingContent_EvenWhenIdsAreReused()
    {
        using var s = new Studio();
        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(33, 48));
        s.Window.KeyTextInput("لا تنقل المسودة");
        var oldSave = s.Vm.CommitInlineTextEditCommand;
        s.ClickButton("AddPageButton");
        Assert.False(s.Vm.IsInlineTextEditOpen);
        int pageUndoCount = s.Vm.Session.UndoCount;
        oldSave.Execute(null);
        Assert.All(s.Vm.Document.Pages, p => Assert.Empty(p.Nodes));
        Assert.Equal(pageUndoCount, s.Vm.Session.UndoCount);

        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(25, 36));
        s.Window.KeyTextInput("لا تحفظ بعد استبدال المشروع");
        s.Vm.Session.ReplaceDocument(s.Vm.Session.CommittedDocument);
        Assert.False(s.Vm.IsInlineTextEditOpen);
        oldSave.Execute(null);
        Assert.Empty(s.Vm.ActivePage.Nodes);
        Assert.Equal(0, s.Vm.Session.UndoCount);
    }

    [AvaloniaFact]
    public void TypeShortcutIsViewportOnly_PresetsAreStillSecondary()
    {
        using var s = new Studio();
        s.ClickButton("TextPresetsButton");
        var flyout = s.Button("TextPresetsButton").Flyout!;
        Assert.True(flyout.IsOpen);
        Assert.False(s.Vm.IsTypeToolActive);
        flyout.Hide();
        Assert.True(s.Button("SelectToolButton").Focus());
        s.Key(PhysicalKey.T);
        Assert.False(s.Vm.IsTypeToolActive);
        s.Vm.ToggleCommandPaletteCommand.Execute(null);
        InspectorUi.Layout(s.Window);
        var search = InspectorUi.Visible<TextBox>(s.Window, "CommandSearchTextBox");
        Assert.True(search.Focus());
        s.Key(PhysicalKey.T);
        s.Window.KeyTextInput("t");
        Assert.Equal("t", search.Text);
        Assert.False(s.Vm.IsTypeToolActive);
        Assert.Empty(s.Vm.ActivePage.Nodes);
    }

    [AvaloniaTheory]
    [InlineData(false, 960, 640)]
    [InlineData(true, 1360, 860)]
    public void NewDraft_StylesRepeatedWord_PreservesFocusAndCommitsOnce(bool dark, int width, int height)
    {
        using var s = new Studio();
        var previousTheme = s.Window.RequestedThemeVariant;
        try
        {
            s.Window.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
            s.Window.Width = width;
            s.Window.Height = height;
            InspectorUi.Layout(s.Window);
            VerifyRepeatedWordDraft(s);
        }
        finally { s.Window.RequestedThemeVariant = previousTheme; }
    }

    private static void VerifyRepeatedWordDraft(Studio s)
    {
        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(100, 25));
        s.Window.KeyTextInput("روعة روعة");
        var box = s.Editor;
        box.SelectionStart = 5;
        box.SelectionEnd = 9;
        s.Key(PhysicalKey.B, RawInputModifiers.Control);
        s.Key(PhysicalKey.I, RawInputModifiers.Control);
        s.Key(PhysicalKey.U, RawInputModifiers.Control);
        Assert.True(s.Vm.InlineBold);
        Assert.True(s.Vm.InlineItalic);
        Assert.True(s.Vm.InlineUnderline);
        Assert.True(box.IsFocused);
        Assert.Equal("روعة", box.SelectedText);
        Assert.Empty(s.Vm.ActivePage.Nodes);
        var preview = Assert.IsType<TextNode>(Assert.Single(s.Host.InlinePreviewPage!.Nodes));
        Assert.Equal(5, Assert.Single(preview.StyleRuns).StartIndex);
        var overlay = InspectorUi.Visible<Border>(s.Window, "InlineTextEditOverlay");
        foreach (var button in overlay.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
        {
            Assert.True(new Rect(overlay.Bounds.Size).Inflate(0.5).Contains(InspectorUi.BoundsIn(button, overlay)), button.Name);
        }
        using var frame = s.Window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Assert.True(new Rect(s.Host.Bounds.Size).Inflate(0.5).Contains(InspectorUi.BoundsIn(overlay, s.Host)));
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.False(s.Vm.InlineUnderline);
        s.Key(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.True(s.Vm.InlineUnderline);
        box.SelectionStart = box.SelectionEnd = 0;
        s.Window.KeyTextInput("يا ");
        s.Key(PhysicalKey.Enter, RawInputModifiers.Control);
        var result = Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes));
        Assert.Equal("يا روعة روعة", result.Text);
        var run = Assert.Single(result.StyleRuns);
        Assert.Equal(8, run.StartIndex);
        Assert.Equal(700, run.FontWeight);
        Assert.True(run.IsItalic);
        Assert.True(run.IsUnderline);
        Assert.Null(s.Host.InlinePreviewPage);
        Assert.Equal(1, s.Vm.Session.UndoCount);
        Assert.True(s.Vm.Session.Undo());
        Assert.Empty(s.Vm.ActivePage.Nodes);
    }

    [AvaloniaFact]
    public void SelectionButtons_ClearOnlySelectionAndEscapeDiscardsTextAndAllStyles()
    {
        using var s = new Studio();
        var node = new TextNode(NodeId.New(), "نص", new RectMm(25, 25, 80, 20), "one two", "Cairo", 18, 400, ColorRgba.Black);
        s.Vm.Session.ApplyCommand("add", d => FreeformSceneOperations.AddNode(d, node));
        s.Vm.Session.SetSelection([node.Id]);
        s.Vm.EnterSelectedTextEditCommand.Execute(null);
        InspectorUi.Layout(s.Window);
        var box = s.Editor;
        box.SelectAll();
        s.ClickButton("InlineApplyStrikeButton");
        Assert.True(box.IsFocused);
        Assert.True(s.Vm.InlineStrike);
        box.SelectionStart = 4;
        box.SelectionEnd = 7;
        s.ClickButton("InlineClearRunsButton");
        Assert.False(s.Vm.InlineStrike);
        Assert.Equal(4, Assert.Single(s.Vm.InlinePreviewText!.StyleRuns).Length);
        box.SelectAll();
        Assert.Null(s.Vm.InlineStrike);
        s.Window.KeyTextInput("إلغاء الكل");
        s.Key(PhysicalKey.Escape);
        Assert.Equal(node, Assert.Single(s.Vm.ActivePage.Nodes));
        Assert.Null(s.Host.InlinePreviewPage);
        Assert.Equal(1, s.Vm.Session.UndoCount);
    }

    [AvaloniaFact]
    public void InlineUndo_HandlesTypingAndSelectionWithoutTouchingDocumentHistory()
    {
        using var s = new Studio();
        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(60, 30));
        s.Window.KeyTextInput("Hello");
        s.Editor.SelectAll();
        s.Key(PhysicalKey.B, RawInputModifiers.Control);
        s.Window.KeyTextInput("World");
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal("Hello", s.Editor.SelectedText);
        Assert.True(s.Vm.InlineBold);
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.False(s.Vm.InlineBold);
        s.Key(PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(s.Vm.InlineBold);
        Assert.Equal(0, s.Vm.Session.UndoCount);
    }

    private static void Near(double expected, double actual) => Assert.InRange(actual, expected - 0.5, expected + 0.5);

    private sealed class Studio : IDisposable
    {
        private readonly ServiceProvider _services = Bootstrapper.BuildServiceProvider();
        public MainWindowViewModel Vm { get; }
        public MainWindow Window { get; }
        public SkiaViewportHost Host { get; }
        public TextBox Editor => InspectorUi.Visible<TextBox>(Window, "InlineCanvasTextBox");

        public Studio()
        {
            Vm = _services.GetRequiredService<MainWindowViewModel>();
            var blank = Vm.ActivePage with { WidthMm = 160, HeightMm = 100, CollageLayout = null, Nodes = [] };
            Vm.Session.ReplaceDocument(Vm.Document with { ActivePageIndex = 0, Pages = [blank] });
            Window = new MainWindow { DataContext = Vm, Width = 1360, Height = 860 };
            Window.Show();
            InspectorUi.Layout(Window);
            Host = InspectorUi.Visible<SkiaViewportHost>(Window);
            Vm.Viewport = new ViewportTransform(0.85, 40, 35);
        }

        public Button Button(string name) => InspectorUi.Visible<Button>(Window, name);
        public void ClickButton(string name) => InspectorUi.Click(Window, Button(name));
        public Point Paper(double x, double y)
        {
            (double dx, double dy) = Host.Viewport.PageMmToDip(x, y);
            return Host.TranslatePoint(new Point(dx, dy), Window)!.Value;
        }
        public void ArmFromKeyboard()
        {
            Assert.True(Host.Focus());
            Key(PhysicalKey.T);
            Assert.True(Vm.IsTypeToolActive);
        }
        public void Key(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, modifiers);
            Window.KeyReleaseQwerty(key, modifiers);
            InspectorUi.Layout(Window);
        }
        public void ClickAt(Point p) => Drag(p, p);
        public void Drag(Point from, Point to)
        {
            Window.MouseDown(from, MouseButton.Left);
            if (from != to) { Window.MouseMove(to, RawInputModifiers.LeftMouseButton); }
            Window.MouseUp(to, MouseButton.Left);
            InspectorUi.Layout(Window);
        }
        public void Dispose()
        {
            Window.Close();
            _services.Dispose();
        }
    }
}
