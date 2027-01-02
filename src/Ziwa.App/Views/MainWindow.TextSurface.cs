using Avalonia.Input;
using Avalonia.Media;
using Ziwa.App.Controls;
using Ziwa.Domain.Models;

namespace Ziwa.App.Views;

public partial class MainWindow
{
    private IPointer? _textPointer;
    private int _textAnchor;
    private static readonly Cursor TextCursor = new(StandardCursorType.Ibeam);

    private void InitializeTextSurface()
    {
        ViewportHost.PropertyChanged += (_, e) =>
        {
            if (e.Property == SkiaViewportHost.ViewportProperty) { PositionInlineEditor(); }
            if (e.Property == SkiaViewportHost.InlinePreviewPageProperty || e.Property == SkiaViewportHost.ViewportProperty ||
                e.Property == SkiaViewportHost.SelectionAccentBrushProperty) { RefreshTextSurface(); }
        };
        InlineCanvasTextBox.GotFocus += (_, _) => RefreshTextSurface();
        InlineCanvasTextBox.LostFocus += (_, _) => RefreshTextSurface();
        InlineTextCanvasBackdrop.PointerMoved += OnTextPointerMoved;
        InlineTextCanvasBackdrop.PointerReleased += OnTextPointerReleased;
        InlineTextCanvasBackdrop.PointerCaptureLost += (_, _) => _textPointer = null;
    }

    private void RefreshTextSurface()
    {
        var vm = _subscribedViewModel;
        TextNode? text = vm is { IsInlineStraightText: true } ? vm.InlinePreviewText : null;
        if (text is not null && vm!.FontPreviewPage is { } page)
        {
            text = page.Nodes.FirstOrDefault(n => n.Id == text.Id) as TextNode;
        }
        if (text is null) { EndTextDrag(); }
        var editor = InlineCanvasTextBox;
        // Keep native editing, accessibility, IME and clipboard services. Curves and clipped
        // paragraphs still need a visible input for characters that cannot be hit on the page.
        bool onPaper = text is not null && !vm!.InlineDraftOverflow;
        editor.IsHitTestVisible = !onPaper;
        editor.Opacity = onPaper ? 0 : 1;
        editor.MinHeight = onPaper ? 0 : 62;
        editor.Height = onPaper ? 1 : double.NaN;
        editor.TextWrapping = onPaper ? TextWrapping.NoWrap : TextWrapping.Wrap;
        int start = vm?.InlineTextSelectionStart ?? 0;
        int length = vm?.InlineTextSelectionLength ?? 0;
        var layout = text is null ? null : vm!.SceneRenderer.GetTextEditLayout(text);
        TextAdorner.Update(text, layout, ViewportHost.Viewport, ViewportHost.SelectionAccentBrush,
            start, length, editor.IsFocused && onPaper);
    }

    private bool TryBeginTextDrag(PointerPressedEventArgs e)
    {
        if (_activeDialog is not null || _subscribedViewModel is not { IsProjectEditable: true } ||
            TextAdorner.Hit(e.GetPosition(TextAdorner), nearest: false) is not { } index) { return false; }
        var editor = InlineCanvasTextBox;
        if (!editor.Focus()) { return false; }
        _textAnchor = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? editor.SelectionStart : index;
        _textPointer = e.Pointer;
        e.Pointer.Capture(InlineTextCanvasBackdrop);
        SelectOnPaper(_textAnchor, index);
        e.Handled = true;
        return true;
    }

    private void OnTextPointerMoved(object? sender, PointerEventArgs e)
    {
        bool dragging = e.Pointer == _textPointer;
        int? hit = TextAdorner.Hit(e.GetPosition(TextAdorner), nearest: dragging);
        InlineTextCanvasBackdrop.Cursor = hit is null ? Cursor.Default : TextCursor;
        if (dragging && hit is { } index)
        {
            SelectOnPaper(_textAnchor, index);
            e.Handled = true;
        }
    }

    private void OnTextPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_textPointer != e.Pointer) { return; }
        OnTextPointerMoved(sender, e);
        EndTextDrag();
        e.Handled = true;
    }

    private void EndTextDrag()
    {
        var pointer = _textPointer;
        _textPointer = null;
        if (pointer?.Captured == InlineTextCanvasBackdrop) { pointer.Capture(null); }
    }

    private void SelectOnPaper(int anchor, int index)
    {
        var editor = InlineCanvasTextBox;
        editor.CaretIndex = index;
        editor.SelectionStart = anchor;
        editor.SelectionEnd = index;
        RefreshTextSurface();
    }

    private bool TryMoveTextCaret(KeyEventArgs e)
    {
        var editor = InlineCanvasTextBox;
        if (!editor.IsFocused || editor.IsHitTestVisible || e.Key is not (Key.Up or Key.Down) ||
            e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift) ||
            TextAdorner.MoveVertical(editor.CaretIndex, e.Key == Key.Up ? -1 : 1) is not { } next) { return false; }
        SelectOnPaper(e.KeyModifiers == KeyModifiers.Shift ? editor.SelectionStart : next, next);
        e.Handled = true;
        return true;
    }
}
