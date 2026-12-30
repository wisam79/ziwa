using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ziwa.App.ViewModels;

namespace Ziwa.App.Views;

public partial class ProjectLibraryView : UserControl
{
    public ProjectLibraryView()
    {
        InitializeComponent();
    }

    private void OnProjectListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual v &&
            v.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null &&
            DataContext is MainWindowViewModel { HasSelectedProject: true, IsProjectEditable: true } vm &&
            vm.OpenSelectedProjectCommand.CanExecute(null))
        {
            vm.OpenSelectedProjectCommand.Execute(null);
        }
    }
}
