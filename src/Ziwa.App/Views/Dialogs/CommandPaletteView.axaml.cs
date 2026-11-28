using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Ziwa.App.Controls;
using Ziwa.App.ViewModels;
using Ziwa.Application.Commands;

namespace Ziwa.App.Views.Dialogs;

public partial class CommandPaletteView : UserControl
{
    public static readonly FuncValueConverter<CommandDefinition, bool> IsUnavailable = new(command => command is not null && !command.CanExecute());

    public CommandPaletteView()
    {
        InitializeComponent();
        ((StudioDialogShell)Content!).InitialTextInput = CommandSearchTextBox;
        CommandSearchTextBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Up or Key.Down when e.KeyModifiers == KeyModifiers.None:
                if (CommandResults.ItemCount > 0)
                {
                    int delta = e.Key == Key.Up ? -1 : 1;
                    CommandResults.SelectedIndex = Math.Clamp(CommandResults.SelectedIndex + delta, 0, CommandResults.ItemCount - 1);
                }
                break;
            case Key.Enter:
                ExecuteActiveResult();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnResultTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { Content: CommandDefinition result })
        {
            CommandResults.SelectedItem = result;
            CommandSearchTextBox.Focus();
            ExecuteActiveResult();
            e.Handled = true;
        }
    }

    private void ExecuteActiveResult()
    {
        if (CommandResults.SelectedItem is CommandDefinition active && DataContext is MainWindowViewModel vm &&
            vm.ExecutePaletteCommandCommand.CanExecute(active))
        {
            vm.ExecutePaletteCommandCommand.Execute(active);
        }
    }
}
