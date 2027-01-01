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
    public static readonly FuncValueConverter<CommandDefinition, string> Description = new(command =>
    {
        if (command is null)
        {
            return string.Empty;
        }

        string gesture = string.IsNullOrWhiteSpace(command.ShortcutGesture) ? string.Empty : $"، \u2066{command.ShortcutGesture}\u2069";
        string availability = command.CanExecute() ? "متاح" : "غير متاح";
        return $"{command.TitleAr}، {command.Category}{gesture}، {availability}";
    });

    public CommandPaletteView()
    {
        InitializeComponent();
        ((StudioDialogShell)Content!).InitialTextInput = CommandSearchTextBox;
        CommandSearchTextBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        CommandResults.SelectionChanged += (_, _) => CommandResults.Classes.Remove("unavailableAttempt");
    }

    private int PageSize()
    {
        double viewport = CommandResults.Scroll?.Viewport.Height ?? CommandResults.Bounds.Height;
        double rowHeight = CommandResults.GetRealizedContainers().FirstOrDefault()?.Bounds.Height ?? 0;
        return rowHeight > 0 ? Math.Max(1, (int)(viewport / rowHeight)) : 1;
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown when e.KeyModifiers == KeyModifiers.None:
                if (CommandResults.ItemCount > 0)
                {
                    int step = e.Key is Key.PageUp or Key.PageDown ? PageSize() : 1;
                    int delta = e.Key is Key.Up or Key.PageUp ? -step : step;
                    CommandResults.SelectedIndex = Math.Clamp(CommandResults.SelectedIndex + delta, 0, CommandResults.ItemCount - 1);
                    CommandResults.ScrollIntoView(CommandResults.SelectedIndex);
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
            if (!active.CanExecute())
            {
                CommandResults.Classes.Add("unavailableAttempt");
                CommandResults.ScrollIntoView(CommandResults.SelectedIndex);
                return;
            }

            vm.ExecutePaletteCommandCommand.Execute(active);
        }
    }
}
