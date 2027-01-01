using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Ziwa.App.ViewModels;

namespace Ziwa.App.Views.Inspector;

public partial class InspectorPageView : UserControl
{
    public InspectorPageView()
    {
        InitializeComponent();
    }

    public void ScrollToPreflight() => PageScrollViewer.ScrollToHome();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        DetachAutoCommitHandlers();
        AttachAutoCommitHandlers();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachAutoCommitHandlers();
        base.OnDetachedFromVisualTree(e);
    }

    private void AttachAutoCommitHandlers()
    {
        DocumentTitleInputBox.AddHandler(KeyDownEvent, OnTitleInputKeyDown, RoutingStrategies.Tunnel);
        DocumentTitleInputBox.LostFocus += OnTitleInputLostFocus;

        PageWidthInputField.AddHandler(KeyDownEvent, OnGeometryInputKeyDown, RoutingStrategies.Tunnel);
        PageHeightInputField.AddHandler(KeyDownEvent, OnGeometryInputKeyDown, RoutingStrategies.Tunnel);
        PageBleedInputField.AddHandler(KeyDownEvent, OnGeometryInputKeyDown, RoutingStrategies.Tunnel);

        PageWidthInputField.LostFocus += OnGeometryInputLostFocus;
        PageHeightInputField.LostFocus += OnGeometryInputLostFocus;
        PageBleedInputField.LostFocus += OnGeometryInputLostFocus;
    }

    private void DetachAutoCommitHandlers()
    {
        DocumentTitleInputBox.RemoveHandler(KeyDownEvent, OnTitleInputKeyDown);
        DocumentTitleInputBox.LostFocus -= OnTitleInputLostFocus;

        PageWidthInputField.RemoveHandler(KeyDownEvent, OnGeometryInputKeyDown);
        PageHeightInputField.RemoveHandler(KeyDownEvent, OnGeometryInputKeyDown);
        PageBleedInputField.RemoveHandler(KeyDownEvent, OnGeometryInputKeyDown);

        PageWidthInputField.LostFocus -= OnGeometryInputLostFocus;
        PageHeightInputField.LostFocus -= OnGeometryInputLostFocus;
        PageBleedInputField.LostFocus -= OnGeometryInputLostFocus;
    }

    private void OnTitleInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitTitleIfChanged();
            e.Handled = true;
        }
    }

    private void OnTitleInputLostFocus(object? sender, RoutedEventArgs e) => CommitTitleIfChanged();

    private void OnGeometryInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitGeometryIfChanged();
            e.Handled = true;
        }
    }

    private void OnGeometryInputLostFocus(object? sender, RoutedEventArgs e) => CommitGeometryIfChanged();

    private void CommitTitleIfChanged()
    {
        if (DataContext is not MainWindowViewModel vm || !vm.IsProjectEditable)
        {
            return;
        }

        string? draft = vm.EditableDocumentTitle?.Trim();
        if (!string.IsNullOrEmpty(draft) && !string.Equals(draft, vm.DocumentTitle, StringComparison.Ordinal))
        {
            vm.RenameDocumentCommand.Execute(null);
        }
    }

    private void CommitGeometryIfChanged()
    {
        if (DataContext is not MainWindowViewModel vm || !vm.IsProjectEditable)
        {
            return;
        }

        bool changed =
            Math.Abs(vm.PageWidthInputMm - vm.ActivePage.WidthMm) > 0.05 ||
            Math.Abs(vm.PageHeightInputMm - vm.ActivePage.HeightMm) > 0.05 ||
            Math.Abs(vm.PageBleedInputMm - vm.ActivePage.BleedMm) > 0.05;

        if (changed)
        {
            vm.ApplyPageGeometryCommand.Execute(null);
        }
    }
}
