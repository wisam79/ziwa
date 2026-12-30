using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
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
        if (e.Source is Visual v &&
            v.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null &&
            DataContext is MainWindowViewModel { HasSelectedRecentProject: true, IsProjectEditable: true } viewModel &&
            viewModel.OpenSelectedRecentFromWelcomeCommand.CanExecute(null))
        {
            viewModel.OpenSelectedRecentFromWelcomeCommand.Execute(null);
        }
    }
}
