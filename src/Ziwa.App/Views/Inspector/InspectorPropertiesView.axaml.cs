using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Ziwa.App.ViewModels;

namespace Ziwa.App.Views.Inspector;

public partial class InspectorPropertiesView : UserControl
{
    // Selection facts that can change which inner tabs are visible.
    private static readonly HashSet<string> TabAffectingProperties = new(StringComparer.Ordinal)
    {
        nameof(MainWindowViewModel.HasSelection),
        nameof(MainWindowViewModel.HasAnySelection),
        nameof(MainWindowViewModel.IsTextSelected),
        nameof(MainWindowViewModel.IsImageSelected),
        nameof(MainWindowViewModel.IsImageFillShapeSelected),
        nameof(MainWindowViewModel.IsSvgSelected),
        nameof(MainWindowViewModel.IsStickerSelected),
        nameof(MainWindowViewModel.IsCollageSlotSelected),
        nameof(MainWindowViewModel.IsPhotoToolsVisible),
        nameof(MainWindowViewModel.IsPhotoAiTargetVisible),
        nameof(MainWindowViewModel.IsShapeSelected),
        nameof(MainWindowViewModel.CanGroup),
        nameof(MainWindowViewModel.CanUngroup),
        nameof(MainWindowViewModel.CanMaskImageWithShape),
        nameof(MainWindowViewModel.CanRestoreOriginalTarget),
    };

    private MainWindowViewModel? _viewModel;

    public InspectorPropertiesView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Detach();
        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        ScheduleTabSelection();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_viewModel is null && DataContext is MainWindowViewModel vm)
        {
            _viewModel = vm;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        ScheduleTabSelection();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Detach();
        base.OnDetachedFromVisualTree(e);
    }

    private void Detach()
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is { } name && TabAffectingProperties.Contains(name))
        {
            ScheduleTabSelection();
        }
    }

    private void ScheduleTabSelection()
    {
        // Bindings for the same notification run first; select after they settle.
        Dispatcher.UIThread.Post(EnsureVisibleTab, DispatcherPriority.Loaded);
    }

    private void EnsureVisibleTab()
    {
        if (this.FindControl<TabControl>("PropertiesTabs") is not { } tabs)
        {
            return;
        }

        if (tabs.SelectedItem is TabItem { IsVisible: true })
        {
            return;
        }

        TabItem? first = tabs.Items.OfType<TabItem>().FirstOrDefault(tab => tab.IsVisible);
        if (first is not null)
        {
            tabs.SelectedItem = first;
        }
    }
}
