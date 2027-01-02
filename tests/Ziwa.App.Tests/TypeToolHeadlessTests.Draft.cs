using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.Tests;

public sealed partial class TypeToolHeadlessTests
{
    [AvaloniaFact]
    public void DraftGuard_EscapeDismissesSizeMenuBeforeDraft()
    {
        using var s = new Studio();
        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(90, 30));
        s.Window.KeyTextInput("مسودة مهمة");
        s.Editor.SelectAll();
        var sizes = InspectorUi.Visible<ComboBox>(s.Window, "InlineSizePicker");
        InspectorUi.Click(s.Window, sizes);
        Assert.True(sizes.IsDropDownOpen);
        s.Key(PhysicalKey.Escape);
        Assert.False(sizes.IsDropDownOpen);
        Assert.True(s.Vm.IsInlineTextEditOpen);
        Assert.Equal("مسودة مهمة", s.Editor.Text);
        s.Key(PhysicalKey.Escape);
        Assert.False(s.Vm.IsInlineTextEditOpen);
        Assert.Empty(s.Vm.ActivePage.Nodes);
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Backspace, 1)]
    [InlineData(PhysicalKey.Delete, 0)]
    public void DraftGuard_DeletionBeforeRepeatedLettersKeepsFormattingAndUndoCaret(PhysicalKey key, int caret)
    {
        using var s = new Studio();
        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(90, 30));
        s.Window.KeyTextInput("سسسس");
        var editor = s.Editor;
        editor.SelectionStart = 1;
        editor.SelectionEnd = 3;
        s.Key(PhysicalKey.B, RawInputModifiers.Control);
        editor.CaretIndex = caret;
        editor.SelectionStart = editor.SelectionEnd = caret;
        s.Key(key);
        Assert.Equal("سسس", editor.Text);
        var run = Assert.Single(s.Vm.InlinePreviewText!.StyleRuns);
        Assert.Equal((0, 2, 700), (run.StartIndex, run.Length, run.FontWeight));
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal("سسسس", editor.Text);
        Assert.Equal(caret, editor.CaretIndex);
        Assert.Equal(1, Assert.Single(s.Vm.InlinePreviewText!.StyleRuns).StartIndex);
        s.Key(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal(run, Assert.Single(s.Vm.InlinePreviewText!.StyleRuns));
    }

    [AvaloniaTheory]
    [InlineData(0, 0.8, false)]
    [InlineData(17, 1.1, true)]
    public void PaperCaret_DragBackwardsTypeAndUndo(double rotation, double zoom, bool rich)
    {
        using var s = new Studio();
        var node = new TextNode(NodeId.New(), "Text", new RectMm(28, 22, 76, 44), "Studio\nسَنَة", "Cairo", 18,
            400, ColorRgba.Black, Alignment: TextAlignmentKind.Left, RotationDeg: rotation, WrapToFrame: true,
            StyleRuns: rich ? [new TextStyleRun(0, 4, IsItalic: true)] : default);
        s.Vm.Session.ApplyCommand("add", d => FreeformSceneOperations.AddNode(d, node));
        s.Vm.Session.SetSelection([node.Id]);
        s.Vm.EnterSelectedTextEditCommand.Execute(null);
        s.Vm.Viewport = new ViewportTransform(zoom, 40, 35);
        InspectorUi.Layout(s.Window);
        var layout = s.Vm.SceneRenderer.GetTextEditLayout(node);
        Point At(int index)
        {
            var caret = layout.Caret(index);
            var (x, y) = HitTestEngine.RotatePoint(caret.X, caret.CenterY, node.BoundsMm.CenterX, node.BoundsMm.CenterY, rotation);
            return s.Paper(x, y);
        }
        Assert.False(s.Vm.InlineDraftOverflow);
        Assert.Equal(0, s.Editor.Opacity);
        s.Drag(At(5), At(1));
        Assert.Equal("tudi", s.Editor.SelectedText);
        Assert.True(s.Editor.IsFocused);
        s.Window.KeyTextInput("!");
        Assert.Equal("S!o\nسَنَة", s.Vm.InlineTextEditDraft);
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal("tudi", s.Editor.SelectedText);
        Assert.Equal((5, 1), (s.Editor.SelectionStart, s.Editor.SelectionEnd));
        Assert.Equal(1, s.Editor.CaretIndex);
        s.ClickAt(At(2));
        Assert.Equal(2, s.Editor.CaretIndex);
        s.Key(PhysicalKey.ArrowDown);
        Assert.True(s.Editor.CaretIndex >= 7);
        Assert.Equal(node, Assert.Single(s.Vm.ActivePage.Nodes));
    }

    [AvaloniaFact]
    public void PaperCaret_CustomSizeIsUndoableAndMixedSizeDoesNotOverwriteSelection()
    {
        using var s = new Studio();
        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(100, 25));
        s.Window.KeyTextInput("خط مميز");
        s.Editor.SelectionStart = 0;
        s.Editor.SelectionEnd = 2;
        InspectorUi.Layout(s.Window);
        var field = InspectorUi.Visible<StudioNumberField>(s.Window, "InlineCustomSize");
        var input = InspectorUi.Visible<TextBox>(field);
        Assert.True(input.Focus());
        input.SelectAll();
        s.Window.KeyTextInput("19.5");
        s.Key(PhysicalKey.Enter);
        Assert.Equal(19.5, s.Vm.InlineSizePt);
        Assert.True(s.Editor.IsFocused);
        s.Editor.SelectAll();
        InspectorUi.Layout(s.Window);
        Assert.Null(s.Vm.InlineSizePt);
        Assert.Equal("—", input.Text);
        Assert.True(input.Focus());
        input.SelectAll();
        s.Window.KeyTextInput("42");
        s.Key(PhysicalKey.Escape);
        Assert.True(s.Vm.IsInlineTextEditOpen);
        Assert.Equal("—", input.Text);
        Assert.True(s.Editor.Focus());
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.True(s.Vm.InlinePreviewText!.StyleRuns.IsDefaultOrEmpty);
        Assert.Equal(0, s.Vm.Session.UndoCount);
    }

    [AvaloniaFact]
    public async Task DraftGuard_OutputRequiresExplicitCommitOrCancel()
    {
        using var s = new Studio();
        s.ArmFromKeyboard();
        s.ClickAt(s.Paper(90, 30));
        s.Window.KeyTextInput("ورقة للطباعة");
        InspectorUi.Layout(s.Window);
        Assert.False(s.Button("Export300DpiButton").IsEffectivelyEnabled);
        Assert.False(s.Button("PrintDialogButton").IsEffectivelyEnabled);
        foreach (string id in new[] { "print.openDialog", "print.direct", "file.export300Dpi", "file.exportPdf",
            "file.exportPng", "file.exportJpeg", "file.exportCmykTiff" })
        {
            Assert.True(s.Vm.CommandRegistry.TryGet(new CommandId(id), out var command));
            Assert.False(command!.CanExecute(), id);
            Assert.False(await s.Vm.CommandRegistry.TryExecuteAsync(command.Id));
        }
        s.Vm.OpenPrintDialogCommand.Execute(null);
        Assert.False(s.Vm.IsPrintDialogOpen);
        Assert.Empty(s.Vm.Document.ActivePage.Nodes);
        s.Key(PhysicalKey.Enter, RawInputModifiers.Control);
        Assert.True(s.Button("PrintDialogButton").IsEffectivelyEnabled);
        Assert.True(s.Button("Export300DpiButton").IsEffectivelyEnabled);
        Assert.Equal("ورقة للطباعة", Assert.IsType<TextNode>(Assert.Single(s.Vm.ActivePage.Nodes)).Text);
        Assert.Equal(1, s.Vm.Session.UndoCount);
        s.Vm.EnterSelectedTextEditCommand.Execute(null);
        InspectorUi.Layout(s.Window);
        s.Key(PhysicalKey.Escape);
        Assert.True(s.Vm.CanExecutePrintOrExport);
        Assert.True(await s.Vm.CommandRegistry.TryExecuteShortcutAsync("Ctrl+P"));
        Assert.True(s.Vm.IsPrintDialogOpen);
    }
}
