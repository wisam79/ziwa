using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;

namespace Ziwa.App.Views;

public partial class ProjectLibraryView : UserControl
{
    public ProjectLibraryView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnLibraryKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Don't scroll past the recovery card on startup.
        if ((change.Property == IsVisibleProperty || change.Property == DataContextProperty) &&
            IsVisible && Content is StudioDialogShell shell)
        {
            shell.InitialTextInput = DataContext is MainWindowViewModel { HasRecoveries: true } ? null : ProjectLibrarySearchBox;
        }
    }

    private void OnClearProjectSearch(object? sender, RoutedEventArgs e) => ClearProjectSearch();

    private void ClearProjectSearch()
    {
        ProjectLibrarySearchBox.Clear();
        ProjectLibrarySearchBox.Focus();
    }

    private void OnLibraryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || DataContext is not MainWindowViewModel { IsProjectLibraryOpen: true } vm) { return; }
        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            ProjectLibrarySearchBox.Focus();
            ProjectLibrarySearchBox.SelectAll();
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers != KeyModifiers.None) { return; }
        bool searching = ProjectLibrarySearchBox.IsKeyboardFocusWithin;
        if (!searching && !ProjectLibraryList.IsKeyboardFocusWithin) { return; }

        if (e.Key == Key.Escape && !string.IsNullOrEmpty(vm.ProjectLibrarySearchQuery))
        {
            ClearProjectSearch();
            e.Handled = true;
        }
        else if (searching && e.Key is Key.Up or Key.Down)
        {
            e.Handled = true;
            int count = vm.FilteredProjectEntries.Count;
            if (count == 0) { return; }
            int index = ProjectLibraryList.SelectedIndex;
            int next = index < 0 ? (e.Key == Key.Down ? 0 : count - 1) : Math.Clamp(index + (e.Key == Key.Down ? 1 : -1), 0, count - 1);
            ProjectLibraryList.SelectedIndex = next;
            ProjectLibraryList.ScrollIntoView(next);
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OpenSelectedProject();
        }
    }

    private void OnProjectListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual v && v.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
        {
            OpenSelectedProject();
        }
    }

    private void OpenSelectedProject()
    {
        if (DataContext is MainWindowViewModel { HasSelectedProject: true, IsProjectEditable: true } vm &&
            vm.OpenSelectedProjectCommand.CanExecute(null))
        {
            vm.OpenSelectedProjectCommand.Execute(null);
        }
    }
}
