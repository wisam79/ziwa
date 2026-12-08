using Avalonia.Controls;
using Avalonia.Input;
using Ziwa.App.ViewModels;

namespace Ziwa.App.Views;

public partial class WelcomeView : UserControl
{
    public WelcomeView()
    {
        InitializeComponent();
    }

    private void OnRecentProjectsDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { HasSelectedRecentProject: true } viewModel)
        {
            viewModel.OpenSelectedRecentFromWelcomeCommand.Execute(null);
        }
    }
}
