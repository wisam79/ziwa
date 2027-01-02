using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.Domain.Models;

namespace Ziwa.App.Views;

public partial class MainWindow
{
    private Point _inlineAnchorMm;
    private double _inlineBottomMm;
    private bool _anchorAtRight;

    private void OnDraftSelectionRequested(int anchor, int caret)
    {
        if (_activeDialog is not null || !InlineCanvasTextBox.IsEffectivelyVisible) { return; }
        var editor = InlineCanvasTextBox;
        editor.Focus();
        int limit = editor.Text?.Length ?? 0;
        SelectOnPaper(Math.Clamp(anchor, 0, limit), Math.Clamp(caret, 0, limit));
    }

    private void OnInlineTextEditOpened(TextNode txt)
    {
        var press = ViewportHost.TextEditPressMm;
        _inlineBottomMm = txt.BoundsMm.Bottom;
        _anchorAtRight = !txt.WrapToFrame && txt.Alignment == Ziwa.Domain.Primitives.TextAlignmentKind.Right;
        _inlineAnchorMm = new Point(_anchorAtRight ? txt.BoundsMm.Right : txt.BoundsMm.X, txt.BoundsMm.Y);
        PositionInlineEditor();
        Dispatcher.UIThread.Post(() =>
        {
            if (_activeDialog is null && _subscribedViewModel?.InlinePreviewText?.Id == txt.Id &&
                InlineCanvasTextBox.IsEffectivelyVisible && InlineCanvasTextBox.Focus())
            {
                RefreshTextSurface();
                if (press is { } point)
                {
                    var (x, y) = ViewportHost.Viewport.PageMmToDip(point.X, point.Y);
                    if (TextAdorner.Hit(new Point(x, y), nearest: true) is { } index)
                    {
                        SelectOnPaper(index, index);
                        return;
                    }
                }
                InlineCanvasTextBox.SelectAll();
            }
        });
    }

    private void OnInlineCanvasTextBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if ((e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty) &&
            InlineCanvasTextBox.IsFocused)
        {
            _subscribedViewModel?.UpdateInlineTextSelection(InlineCanvasTextBox.SelectionStart, InlineCanvasTextBox.SelectionEnd);
            RefreshTextSurface();
        }
    }

    private void OnInlineEditorSizeChanged(object? sender, SizeChangedEventArgs e) => PositionInlineEditor();

    private void OnInlineTextBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (TryBeginTextDrag(e)) { return; }
        if (vm.CommitInlineTextEditCommand.CanExecute(null))
        {
            vm.CommitInlineTextEditCommand.Execute(null);
        }
        else
        {
            vm.CancelInlineTextEditCommand.Execute(null);
        }

        e.Handled = true;
    }

    private void PositionInlineEditor()
    {
        if (DataContext is not MainWindowViewModel { IsInlineTextEditOpen: true } ||
            InlineTextEditOverlay.Parent is not Canvas layer)
        {
            return;
        }

        (double x, double top) = ViewportHost.Viewport.PageMmToDip(_inlineAnchorMm.X, _inlineAnchorMm.Y);
        var (_, bottom) = ViewportHost.Viewport.PageMmToDip(_inlineAnchorMm.X, _inlineBottomMm);
        const double margin = 16;
        double height = InlineTextEditOverlay.Bounds.Height;
        double y = bottom + 10;
        if (y + height > layer.Bounds.Height - margin && top > layer.Bounds.Height - bottom)
        {
            y = top - height - 10;
        }
        if (_anchorAtRight) { x -= InlineTextEditOverlay.Bounds.Width; }
        Canvas.SetLeft(InlineTextEditOverlay, Math.Clamp(x, margin, Math.Max(margin, layer.Bounds.Width - InlineTextEditOverlay.Bounds.Width - margin)));
        Canvas.SetTop(InlineTextEditOverlay, Math.Clamp(y, margin, Math.Max(margin, layer.Bounds.Height - InlineTextEditOverlay.Bounds.Height - margin)));
    }

    private async void OnInlineCanvasTextKeyDown(object? sender, KeyEventArgs e)
    {
        if (_activeDialog is not null || DataContext is not MainWindowViewModel { IsProjectEditable: true } vm ||
            e.Source is TextBox input && input != InlineCanvasTextBox)
        {
            return;
        }

        if (e.Key == Key.Escape && InlineTextEditOverlay.GetVisualDescendants().OfType<ComboBox>()
            .FirstOrDefault(picker => picker.IsDropDownOpen) is { } open)
        {
            open.IsDropDownOpen = false;
            vm.RestoreInlineSelection();
            e.Handled = true;
            return;
        }

        if (TryMoveTextCaret(e)) { return; }
        if (InlineCanvasTextBox.IsFocused && (e.Key is Key.Back or Key.Delete or Key.Enter ||
            (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.V or Key.X)))
        {
            vm.CaptureDraftInputSelection(backwardDelete: e.Key == Key.Back);
        }

        if (KeyboardCommandRouter.GetInlineTextAction(e.Key, e.KeyModifiers) is { } action)
        {
            if (action == "undo") { vm.UndoInlineDraftCommand.Execute(null); }
            else if (action == "redo") { vm.RedoInlineDraftCommand.Execute(null); }
            else { vm.ApplyInlineSelectionStyleCommand.Execute(action); }
            e.Handled = true;
        }
        else if (e.Key == Key.S && KeyboardCommandRouter.GetGesture(e.Key, e.KeyModifiers) is { } gesture)
        {
            e.Handled = true;
            await vm.CommandRegistry.TryExecuteShortcutAsync(gesture);
            // The viewport is disabled while saving. Don't steal focus from a new editor or dialog.
            if (_subscribedViewModel == vm && !vm.IsInlineTextEditOpen && FocusManager?.GetFocusedElement() is null)
            {
                OnViewportFocusRequested();
            }
        }
        else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control)
        {
            if (vm.CommitInlineTextEditCommand.CanExecute(null)) { vm.CommitInlineTextEditCommand.Execute(null); }
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.CancelInlineTextEditCommand.Execute(null);
            e.Handled = true;
        }
    }
}
