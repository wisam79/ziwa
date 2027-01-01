using Avalonia.Controls;

namespace Ziwa.App.Views.Dialogs;

public partial class SmartPrintDialogView : UserControl
{
    public SmartPrintDialogView()
    {
        InitializeComponent();
        // MainWindow reuses the dialog; every new order starts on the photo list.
        PropertyChanged += (_, change) =>
        {
            if (change.Property == IsVisibleProperty && IsVisible)
            {
                SmartPrintTabs.SelectedIndex = 0;
                SmartOptionsScroll.Offset = default;
            }
        };
    }
}
