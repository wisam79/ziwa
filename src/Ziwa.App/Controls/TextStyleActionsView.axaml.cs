using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Ziwa.App.Controls;

public partial class TextStyleActionsView : UserControl
{
    public TextStyleActionsView() => InitializeComponent();

    private void CloseActions(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => TextStyleActionsButton.Flyout?.Hide(), DispatcherPriority.Background);
}
