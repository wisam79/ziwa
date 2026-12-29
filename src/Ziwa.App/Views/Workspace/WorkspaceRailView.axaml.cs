using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Ziwa.App.Views.Workspace;

public partial class WorkspaceRailView : UserControl
{
    public WorkspaceRailView()
    {
        InitializeComponent();
    }

    private void OnShapeMenuItemClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => ShapeToolButton.Flyout?.Hide(), DispatcherPriority.Background);

    private void OnTextMenuItemClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => TextPresetsButton.Flyout?.Hide(), DispatcherPriority.Background);

    private void OnOverlayMenuItemClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => CollageOverlayInsertButton.Flyout?.Hide(), DispatcherPriority.Background);
}
