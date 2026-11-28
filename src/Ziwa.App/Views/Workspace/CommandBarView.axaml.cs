using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Ziwa.App.Views.Workspace;

public partial class CommandBarView : UserControl
{
    public CommandBarView()
    {
        InitializeComponent();
    }

    private void OnProjectMenuItemClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => ProjectFileMenuButton.Flyout?.Hide(), DispatcherPriority.Background);

    private void OnTemplateMenuItemClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => TemplatesMenuButton.Flyout?.Hide(), DispatcherPriority.Background);
}
