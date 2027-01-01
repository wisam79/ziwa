using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Ziwa.App.ViewModels;
using Ziwa.Domain.Ai;

namespace Ziwa.App.Views;

public partial class AiMaskEditorView : UserControl
{
    private MaskPreviewMode? _spacePeekPreviousMode;

    public AiMaskEditorView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        DetachShortcutHandlers();
        AttachShortcutHandlers();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        RestoreSpacePeek();
        DetachShortcutHandlers();
        base.OnDetachedFromVisualTree(e);
    }

    private void AttachShortcutHandlers()
    {
        AddHandler(KeyDownEvent, OnMaskEditorKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnMaskEditorKeyUp, RoutingStrategies.Tunnel);
        LostFocus += OnMaskEditorLostFocus;
    }

    private void DetachShortcutHandlers()
    {
        RemoveHandler(KeyDownEvent, OnMaskEditorKeyDown);
        RemoveHandler(KeyUpEvent, OnMaskEditorKeyUp);
        LostFocus -= OnMaskEditorLostFocus;
    }

    private void OnMaskEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled ||
            DataContext is not MainWindowViewModel { IsMaskEditorOpen: true } vm ||
            e.Source is TextBox)
        {
            return;
        }

        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (ctrl && e.Key == Key.Z && !shift)
        {
            vm.UndoMaskStrokeCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (ctrl && (e.Key == Key.Y || (e.Key == Key.Z && shift)))
        {
            vm.RedoMaskStrokeCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (ctrl)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.OemOpenBrackets:
                vm.MaskBrushRadiusPx = Math.Clamp(vm.MaskBrushRadiusPx - 6.0, 4.0, 160.0);
                e.Handled = true;
                break;

            case Key.OemCloseBrackets:
                vm.MaskBrushRadiusPx = Math.Clamp(vm.MaskBrushRadiusPx + 6.0, 4.0, 160.0);
                e.Handled = true;
                break;

            case Key.E:
                vm.SetEraseMaskBrushCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.B:
                vm.SetRestoreMaskBrushCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.R:
                MaskBrushCanvas.ResetView();
                e.Handled = true;
                break;

            case Key.Space:
                if (_spacePeekPreviousMode is null)
                {
                    _spacePeekPreviousMode = vm.SelectedMaskPreviewMode;
                    vm.SelectedMaskPreviewMode = MaskPreviewMode.BeforeOriginal;
                }

                e.Handled = true;
                break;
        }
    }

    private void OnMaskEditorKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && _spacePeekPreviousMode is not null)
        {
            RestoreSpacePeek();
            e.Handled = true;
        }
    }

    private void OnMaskEditorLostFocus(object? sender, RoutedEventArgs e) => RestoreSpacePeek();

    private void RestoreSpacePeek()
    {
        if (_spacePeekPreviousMode is { } previous && DataContext is MainWindowViewModel vm)
        {
            vm.SelectedMaskPreviewMode = previous;
        }

        _spacePeekPreviousMode = null;
    }

    private void OnMaskCanvasModified()
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.NotifyMaskEditorModified();
        }
    }

    private void OnResetMaskViewClick(object? sender, RoutedEventArgs e) =>
        MaskBrushCanvas.ResetView();
}
