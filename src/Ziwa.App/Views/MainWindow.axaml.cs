using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ziwa.App.Controls;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.Domain.Models;

namespace Ziwa.App.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _subscribedViewModel;
    private readonly UserControl[] _dialogViews;
    private readonly Dictionary<StudioDialogShell, Control> _dialogFocus = new();
    private StudioDialogShell? _activeDialog;
    private Control? _workspaceFocus;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDropRequested);
        ViewportHost.TextPlacementRequested += (bounds, wrap, id) =>
        {
            if (_activeDialog is null) { _subscribedViewModel?.OpenPlacedText(bounds, wrap, id); }
        };
        ViewportHost.TypeToolCancelRequested += () => _subscribedViewModel?.DisarmTypeTool();
        ViewportHost.PropertyChanged += (_, e) =>
        {
            if (e.Property == SkiaViewportHost.ViewportProperty) { PositionInlineEditor(); }
        };
        InlineTextEditOverlay.AddHandler(KeyDownEvent, OnInlineCanvasTextKeyDown, RoutingStrategies.Tunnel);
        InlineCanvasTextBox.PropertyChanged += OnInlineCanvasTextBoxPropertyChanged;
        _dialogViews = ((Panel)Content!).Children.OfType<UserControl>()
            .Where(view => view.Content is StudioDialogShell).ToArray();
        Opened += (_, _) =>
        {
            Padding = WindowState == WindowState.Maximized ? OffScreenMargin : default;
            foreach (var view in _dialogViews) { view.PropertyChanged += OnDialogViewChanged; }
            UpdateActiveDialog();
        };
        Closed += (_, _) =>
        {
            foreach (var view in _dialogViews) { view.PropertyChanged -= OnDialogViewChanged; }
            _activeDialog = null;
            _dialogFocus.Clear();
            _workspaceFocus = null;
            UnsubscribeToast();
        };
        AddHandler(KeyDownEvent, OnModalKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnModalTextInput, RoutingStrategies.Tunnel);
        AddHandler(GotFocusEvent, OnModalFocusChanged);
        DataContextChanged += OnMainWindowDataContextChanged;
    }

    private void OnMainWindowDataContextChanged(object? sender, EventArgs e)
    {
        UnsubscribeToast();
        if (DataContext is MainWindowViewModel vm)
        {
            _subscribedViewModel = vm;
            _subscribedViewModel.ToastRequested += OnToastRequested;
            _subscribedViewModel.ViewportFitRequested += OnViewportFitRequested;
            _subscribedViewModel.ViewportFitSelectionRequested += OnViewportFitSelectionRequested;
            _subscribedViewModel.ViewportActualSizeRequested += OnViewportActualSizeRequested;
            _subscribedViewModel.ViewportZoomStepRequested += OnViewportZoomStepRequested;
            _subscribedViewModel.ViewportFocusRequested += OnViewportFocusRequested;
            _subscribedViewModel.InlineTextEditOpened += OnInlineTextEditOpened;
            _subscribedViewModel.SelectionMenuRequested += OnSelectionMenuRequested;
            _subscribedViewModel.InspectorPreflightReviewRequested += InspectorPanelView.ScrollToPreflight;
        }
    }

    private void UnsubscribeToast()
    {
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.ToastRequested -= OnToastRequested;
            _subscribedViewModel.ViewportFitRequested -= OnViewportFitRequested;
            _subscribedViewModel.ViewportFitSelectionRequested -= OnViewportFitSelectionRequested;
            _subscribedViewModel.ViewportActualSizeRequested -= OnViewportActualSizeRequested;
            _subscribedViewModel.ViewportZoomStepRequested -= OnViewportZoomStepRequested;
            _subscribedViewModel.ViewportFocusRequested -= OnViewportFocusRequested;
            _subscribedViewModel.InlineTextEditOpened -= OnInlineTextEditOpened;
            _subscribedViewModel.SelectionMenuRequested -= OnSelectionMenuRequested;
            _subscribedViewModel.InspectorPreflightReviewRequested -= InspectorPanelView.ScrollToPreflight;
            _subscribedViewModel = null;
        }
    }

    private void OnSelectionMenuRequested()
    {
        if (_activeDialog is null) { ViewportHost.OpenActionsMenu(); }
    }

    private void OnViewportFitRequested() => ViewportHost.FitToPage();

    private void OnViewportFitSelectionRequested() => ViewportHost.FitSelectionOrPage();

    private void OnViewportActualSizeRequested() => ViewportHost.ResetZoomActualSize();

    private void OnViewportZoomStepRequested(double factor) => ViewportHost.ZoomByFactorAroundCenter(factor);

    private void OnViewportFocusRequested()
    {
        if (_activeDialog is null) { ViewportHost.Focus(); }
    }

    private Point _inlineAnchorMm;
    private bool _anchorAtRight;

    private void OnInlineTextEditOpened(TextNode txt)
    {
        _anchorAtRight = !txt.WrapToFrame && txt.Alignment == Ziwa.Domain.Primitives.TextAlignmentKind.Right;
        _inlineAnchorMm = new Point(_anchorAtRight ? txt.BoundsMm.Right : txt.BoundsMm.X, txt.BoundsMm.Y);
        PositionInlineEditor();
        Dispatcher.UIThread.Post(() =>
        {
            if (_activeDialog is null && _subscribedViewModel?.IsInlineTextEditOpen == true &&
                InlineCanvasTextBox.IsEffectivelyVisible && InlineCanvasTextBox.Focus())
            {
                InlineCanvasTextBox.SelectAll();
            }
        });
    }

    private void OnInlineCanvasTextBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if ((e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty) &&
            InlineCanvasTextBox.IsFocused)
        {
            int start = Math.Min(InlineCanvasTextBox.SelectionStart, InlineCanvasTextBox.SelectionEnd);
            int length = Math.Abs(InlineCanvasTextBox.SelectionEnd - InlineCanvasTextBox.SelectionStart);
            _subscribedViewModel?.UpdateInlineTextSelection(start, length);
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

        (double x, double y) = ViewportHost.Viewport.PageMmToDip(_inlineAnchorMm.X, _inlineAnchorMm.Y);
        const double margin = 16;
        if (_anchorAtRight) { x -= InlineTextEditOverlay.Bounds.Width; }
        Canvas.SetLeft(InlineTextEditOverlay, Math.Clamp(x, margin, Math.Max(margin, layer.Bounds.Width - InlineTextEditOverlay.Bounds.Width - margin)));
        Canvas.SetTop(InlineTextEditOverlay, Math.Clamp(y, margin, Math.Max(margin, layer.Bounds.Height - InlineTextEditOverlay.Bounds.Height - margin)));
    }

    private void OnCropBarKeyDown(object? sender, KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.Escape && DataContext is MainWindowViewModel { IsCropModeActive: true } vm)
        {
            vm.CancelCropModeCommand.Execute(null);
            ViewportHost.Focus();
            e.Handled = true;
        }
    }

    private async void OnInlineCanvasTextKeyDown(object? sender, KeyEventArgs e)
    {
        if (_activeDialog is not null || DataContext is not MainWindowViewModel { IsProjectEditable: true } vm)
        {
            return;
        }

        if (e.Key == Key.S && KeyboardCommandRouter.GetGesture(e.Key, e.KeyModifiers) is { } gesture)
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

    private void OnToastRequested(string title, string message, NotificationType type)
    {
        ToastNotificationManager?.Show(new Notification(title, message, type, TimeSpan.FromSeconds(4)));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty || change.Property == OffScreenMarginProperty)
        {
            Padding = WindowState == WindowState.Maximized ? OffScreenMargin : default;
        }
    }

    private void OnDialogViewChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty || e.Property == ZIndexProperty) { UpdateActiveDialog(); }
    }

    private void UpdateActiveDialog()
    {
        // Panel draws ascending ZIndex, then declaration order. Don't maintain a second Escape ladder.
        var top = (StudioDialogShell?)_dialogViews.Where(v => v.IsVisible)
            .OrderBy(v => v.ZIndex).LastOrDefault()?.Content;
        var focused = FocusManager?.GetFocusedElement() as Control;
        if (top != _activeDialog)
        {
            if (_activeDialog is null) { _workspaceFocus = focused ?? ViewportHost; }
            else if (focused is not null && IsInDialog(_activeDialog, focused)) { _dialogFocus[_activeDialog] = focused; }
            _activeDialog = top;
            if (top is not null) { _subscribedViewModel?.DisarmTypeTool(); }
        }

        foreach (var view in _dialogViews)
        {
            var shell = (StudioDialogShell)view.Content!;
            shell.SetCovered(view.IsVisible && shell != top);
            if (!view.IsVisible) { _dialogFocus.Remove(shell); }
        }

        if (top is not null)
        {
            // A previously hidden view may not have applied its template yet.
            Dispatcher.UIThread.Post(() => EnsureDialogFocus(top), DispatcherPriority.Loaded);
        }
        else if (_workspaceFocus is { } opener)
        {
            _workspaceFocus = null;
            if (!opener.Focus()) { ViewportHost.Focus(); }
        }

        WindowTitleBarRegion.SetModalOverlayActive(top is not null);
    }

    private static bool IsInDialog(StudioDialogShell dialog, object? target) => target is Visual visual &&
        (dialog == visual || dialog.IsVisualAncestorOf(visual) || dialog.IsLogicalAncestorOf(visual));

    private void EnsureDialogFocus(StudioDialogShell dialog)
    {
        if (dialog != _activeDialog || IsInDialog(dialog, FocusManager?.GetFocusedElement())) { return; }
        if (_dialogFocus.TryGetValue(dialog, out var previous) && previous.Focus()) { return; }
        dialog.FocusEntry();
    }

    private void OnModalFocusChanged(object? sender, GotFocusEventArgs e)
    {
        if (_activeDialog is { } dialog && !IsInDialog(dialog, e.Source))
        {
            Dispatcher.UIThread.Post(() => EnsureDialogFocus(dialog), DispatcherPriority.Input);
        }
    }

    private void OnModalTextInput(object? sender, TextInputEventArgs e)
    {
        if (_activeDialog is { } dialog && !IsInDialog(dialog, e.Source)) { e.Handled = true; }
    }

    private void OnModalKeyDown(object? sender, KeyEventArgs e)
    {
        // Stop stale viewport/inline/editor targets before their own key handlers can mutate the page.
        if (_activeDialog is { } dialog && !IsInDialog(dialog, e.Source))
        {
            e.Handled = true;
            if (e.Key == Key.Escape) { dialog.TryClose(); }
            else { EnsureDialogFocus(dialog); }
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || DataContext is not MainWindowViewModel vm) { return; }
        if (_activeDialog is { } dialog)
        {
            // Dialog controls get first refusal (text editing, dropdowns, Enter); never route to the workspace.
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                dialog.TryClose();
            }
            return;
        }

        if (e.Source == ViewportHost && ViewportHost.IsFocused && e.Key == Key.T && e.KeyModifiers == KeyModifiers.None)
        {
            vm.ActivateTypeToolCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Source == ViewportHost && ViewportHost.IsFocused && e.KeyModifiers == KeyModifiers.None &&
            (e.Key == Key.F2 || (e.Key == Key.Enter && (vm.IsTextSelected || vm.IsStickerSelected))) &&
            vm.TryActivateContextPrimaryEdit())
        {
            e.Handled = true;
            return;
        }

        string? gesture = KeyboardCommandRouter.GetGesture(e.Key, e.KeyModifiers);
        bool textInput = e.Source is TextBox || (e.Source is Avalonia.Visual visual && visual.FindAncestorOfType<TextBox>() is not null);
        // The draft is native TextBox input, not a canvas command surface (including local undo/redo).
        if (textInput && (vm.IsInlineTextEditOpen || gesture is "Ctrl+A" or "Ctrl+C" or "Ctrl+V" or "Ctrl+Z" or "Ctrl+Shift+Z" or "Ctrl+Y" or "Delete")) { return; }
        if (e.Key == Key.Escape && (vm.IsTypeToolActive || vm.IsInlineTextEditOpen))
        {
            vm.DisarmTypeTool();
            vm.CancelInlineTextEditCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (gesture is not null && vm.CommandRegistry.TryGetByShortcut(gesture, out _))
        {
            _ = vm.CommandRegistry.TryExecuteShortcutAsync(gesture);
            e.Handled = true;
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (_activeDialog is not null || DataContext is not MainWindowViewModel { IsProjectEditable: true })
        {
            e.DragEffects = DragDropEffects.None;
            ViewportHost.ClearExternalDragPreview();
            e.Handled = true;
            return;
        }

        IEnumerable<IStorageItem>? items = e.DataTransfer.TryGetFiles();
        bool hasFiles = items is not null && items.Any();
        e.DragEffects = hasFiles
            ? DragDropEffects.Copy
            : DragDropEffects.None;

        if (hasFiles && _activeDialog is null)
        {
            Point viewportPos = e.GetPosition(ViewportHost);
            if (viewportPos.X >= 0 && viewportPos.Y >= 0 &&
                viewportPos.X <= ViewportHost.Bounds.Width && viewportPos.Y <= ViewportHost.Bounds.Height)
            {
                ViewportHost.SetExternalDragPreview(viewportPos, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
            }
            else
            {
                ViewportHost.ClearExternalDragPreview();
            }
        }
        else
        {
            ViewportHost.ClearExternalDragPreview();
        }

        e.Handled = true;
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        ViewportHost.ClearExternalDragPreview();
    }

    private void OnDropRequested(object? sender, DragEventArgs e) => _ = HandleDropAsync(e);

    private async Task HandleDropAsync(DragEventArgs e)
    {
        try
        {
            await OnDropAsync(e);
        }
        catch (Exception exception)
        {
            // لا يوجد async void هنا: فشل الإفلات يُسجَّل ويُعرض بدل إسقاط العملية.
            AppCrashBoundary.Current?.Report(exception, "CanvasDrop");
            if (DataContext is MainWindowViewModel viewModel)
            {
                viewModel.StatusMessage = "تعذّر إفلات الملف. راجع سجل التشخيص للتفاصيل.";
            }
        }
    }

    private async Task OnDropAsync(DragEventArgs e)
    {
        e.Handled = true;
        ViewportHost.ClearExternalDragPreview();
        if (_activeDialog is not null || DataContext is not MainWindowViewModel { IsProjectEditable: true } vm)
        {
            return;
        }

        IStorageItem[]? items = e.DataTransfer.TryGetFiles();
        if (items is null || items.Length == 0)
        {
            return;
        }

        string[] paths = items
            .Select(static item => item.TryGetLocalPath())
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Select(static path => path!)
            .ToArray();

        if (paths.Length > 0)
        {
            CanvasDropTarget? dropTarget = null;
            Point viewportPos = e.GetPosition(ViewportHost);
            if (_activeDialog is null &&
                viewportPos.X >= 0 && viewportPos.Y >= 0 &&
                viewportPos.X <= ViewportHost.Bounds.Width && viewportPos.Y <= ViewportHost.Bounds.Height)
            {
                dropTarget = ViewportHost.ResolveExternalDropTarget(viewportPos, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
            }

            await vm.HandleDroppedPathsAsync(paths, dropTarget);
        }
    }
}
