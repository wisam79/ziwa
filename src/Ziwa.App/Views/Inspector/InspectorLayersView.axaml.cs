using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Ziwa.App.ViewModels;

namespace Ziwa.App.Views.Inspector;

public partial class InspectorLayersView : UserControl
{
    public InspectorLayersView()
    {
        InitializeComponent();
    }

    private void OnLayerRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: SceneLayerItemViewModel layer } &&
            DataContext is MainWindowViewModel vm)
        {
            vm.BeginRenameLayerCommand.Execute(layer);
            e.Handled = true;
        }
    }

    private void OnRenameTextBoxAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is TextBox textBox && textBox.IsVisible)
        {
            Dispatcher.UIThread.Post(() =>
            {
                textBox.Focus();
                textBox.SelectAll();
            }, DispatcherPriority.Input);
        }
    }

    private void OnRenameTextBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            vm.CommitRenameLayerCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.CancelRenameLayerCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnRenameTextBoxLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { IsRenamingAnyLayer: true } vm &&
            sender is TextBox { IsVisible: true })
        {
            vm.CommitRenameLayerCommand.Execute(null);
        }
    }
}
