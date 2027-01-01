using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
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
        nameof(MainWindowViewModel.IsCollageSlotWithImageSelected),
        nameof(MainWindowViewModel.IsPhotoToolsVisible),
        nameof(MainWindowViewModel.IsPhotoAiTargetVisible),
        nameof(MainWindowViewModel.IsShapeSelected),
        nameof(MainWindowViewModel.CanGroup),
        nameof(MainWindowViewModel.CanUngroup),
        nameof(MainWindowViewModel.CanMaskImageWithShape),
        nameof(MainWindowViewModel.CanPerformShapeBoolean),
        nameof(MainWindowViewModel.CanCreateDieCutContour),
        nameof(MainWindowViewModel.CanRestoreOriginalTarget),
    };

    private MainWindowViewModel? _viewModel;
    private TabControl? _propertiesTabs;
    private ScrollViewer? _propertiesScrollViewer;
    private string? _lastSelectionSignature;
    private bool _isSelectingTab;
    private bool _tabCheckScheduled;

    public InspectorPropertiesView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        DetachViewModel();
        _lastSelectionSignature = null;
        AttachViewModel();
        ScheduleTabSelection();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachViewModel();
        AttachVisualControls();
        EnsureVisibleTab();
        ScheduleTabSelection();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachVisualControls();
        DetachViewModel();
        base.OnDetachedFromVisualTree(e);
    }

    private void AttachViewModel()
    {
        if (_viewModel is null && DataContext is MainWindowViewModel vm)
        {
            _viewModel = vm;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void DetachViewModel()
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel = null;
        }
    }

    private void AttachVisualControls()
    {
        DetachVisualControls();
        _propertiesTabs = this.FindControl<TabControl>("PropertiesTabs");
        if (_propertiesTabs is not null)
        {
            _propertiesTabs.SelectionChanged += OnPropertiesTabsSelectionChanged;
            _propertiesTabs.Loaded += OnPropertiesTabsLoaded;
        }

        _propertiesScrollViewer = this.FindControl<ScrollViewer>("PropertiesScrollViewer");
        if (_propertiesScrollViewer is not null)
        {
            _propertiesScrollViewer.PropertyChanged += OnPropertiesScrollViewerPropertyChanged;
        }
    }

    private void DetachVisualControls()
    {
        if (_propertiesTabs is not null)
        {
            _propertiesTabs.SelectionChanged -= OnPropertiesTabsSelectionChanged;
            _propertiesTabs.Loaded -= OnPropertiesTabsLoaded;
            _propertiesTabs = null;
        }

        if (_propertiesScrollViewer is not null)
        {
            _propertiesScrollViewer.PropertyChanged -= OnPropertiesScrollViewerPropertyChanged;
            _propertiesScrollViewer = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || TabAffectingProperties.Contains(e.PropertyName))
        {
            ScheduleTabSelection();
        }
    }

    private void OnPropertiesTabsSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSelectingTab)
        {
            return;
        }

        if (_propertiesTabs?.SelectedItem is TabItem { IsVisible: false })
        {
            EnsureVisibleTab();
        }
    }

    private void OnPropertiesTabsLoaded(object? sender, RoutedEventArgs e)
    {
        EnsureVisibleTab();
    }

    private void OnPropertiesScrollViewerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && e.GetNewValue<bool>())
        {
            ScheduleTabSelection();
        }
    }

    private void ScheduleTabSelection()
    {
        if (_tabCheckScheduled)
        {
            return;
        }

        _tabCheckScheduled = true;
        // Bindings for the same notification batch settle first; pick the tab once they all apply.
        Dispatcher.UIThread.Post(() =>
        {
            _tabCheckScheduled = false;
            EnsureVisibleTab();
        }, DispatcherPriority.Loaded);
    }

    private string ComputeSelectionSignature()
    {
        if (_viewModel is not { HasAnySelection: true } vm)
        {
            return "none";
        }

        return string.Join('|',
            vm.IsTextSelected ? "T" : "",
            vm.IsImageSelected ? "I" : "",
            vm.IsImageFillShapeSelected ? "IF" : "",
            vm.IsSvgSelected ? "SVG" : "",
            vm.IsStickerSelected ? "ST" : "",
            vm.IsCollageSlotSelected ? "CS" : "",
            vm.IsCollageSlotWithImageSelected ? "CSI" : "",
            vm.IsShapeSelected ? "SH" : "",
            vm.CanPerformShapeBoolean ? "PB" : "",
            vm.HasSelection ? "S" : "");
    }

    private void EnsureVisibleTab()
    {
        if (_isSelectingTab)
        {
            return;
        }

        TabControl? tabs = _propertiesTabs ?? this.FindControl<TabControl>("PropertiesTabs");
        if (tabs is null)
        {
            return;
        }

        string sig = ComputeSelectionSignature();
        if (sig == "none")
        {
            _lastSelectionSignature = null;
            return;
        }

        // Wait until at least the tab matching this selection type has updated its visibility binding.
        bool selectionTypeChanged = _lastSelectionSignature != sig;
        if (!selectionTypeChanged && tabs.SelectedItem is TabItem { IsVisible: true })
        {
            return;
        }

        TabItem? first = tabs.Items.OfType<TabItem>().FirstOrDefault(tab => tab.IsVisible);
        if (first is null)
        {
            return;
        }

        _lastSelectionSignature = sig;
        if (ReferenceEquals(tabs.SelectedItem, first))
        {
            return;
        }

        _isSelectingTab = true;
        try
        {
            tabs.SelectedItem = first;
        }
        finally
        {
            _isSelectingTab = false;
        }
    }
}
