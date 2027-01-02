using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ziwa.App.ViewModels;

namespace Ziwa.App.Controls;

public partial class FontFamilyPicker : ComboBox
{
    public static readonly StyledProperty<FontPreviewTarget> PreviewTargetProperty =
        AvaloniaProperty.Register<FontFamilyPicker, FontPreviewTarget>(nameof(PreviewTarget));

    public FontPreviewTarget PreviewTarget
    {
        get => GetValue(PreviewTargetProperty);
        set => SetValue(PreviewTargetProperty, value);
    }

    private Border? _menu;
    private TextBox? _search;
    private ListBox? _results;
    private MainWindowViewModel? _previewHost;
    private FontPickerItem? _hovered;

    protected override Type StyleKeyOverride => typeof(ComboBox);

    public FontFamilyPicker()
    {
        InitializeComponent();
        DropDownOpened += OnMenuOpened;
        DropDownClosed += (_, _) => ReleaseMenu();
        DataContextChanged += (_, _) => IsDropDownOpen = false;
        DetachedFromVisualTree += (_, _) => IsDropDownOpen = false;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        ReleaseMenu();
        _menu?.RemoveHandler(KeyDownEvent, OnMenuKeyDown);
        if (_results is not null)
        {
            _results.Tapped -= OnResultTapped;
            _results.PointerMoved -= OnResultPointerMoved;
            _results.PointerExited -= OnResultsExited;
        }
        base.OnApplyTemplate(e);
        _menu = e.NameScope.Get<Border>("FontPickerMenu");
        _search = e.NameScope.Get<TextBox>("FontPickerSearch");
        _results = e.NameScope.Get<ListBox>("FontPickerResults");
        _menu.AddHandler(KeyDownEvent, OnMenuKeyDown, RoutingStrategies.Tunnel);
        _results.Tapped += OnResultTapped;
        _results.PointerMoved += OnResultPointerMoved;
        _results.PointerExited += OnResultsExited;
    }

    private void ReleaseMenu()
    {
        if (_results is not null) { _results.PropertyChanged -= OnHighlightChanged; }
        if (_menu?.DataContext is FontPickerViewModel draft) { _previewHost?.EndFontPreview(draft); }
        _previewHost = null;
        _hovered = null;
        _menu?.DataContext = null;
    }

    private void OnMenuOpened(object? sender, EventArgs e)
    {
        if (_menu is null || _results is null) { return; }
        var draft = new FontPickerViewModel(ItemsSource as IEnumerable<string> ?? Items.OfType<string>(), SelectedItem as string);
        _menu.DataContext = draft;
        if (PreviewTarget != FontPreviewTarget.None)
        {
            _previewHost = DataContext as MainWindowViewModel;
            _previewHost?.BeginFontPreview(draft, PreviewTarget);
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsDropDownOpen || _menu?.DataContext != draft) { return; }
            if (PreviewTarget != FontPreviewTarget.None && _previewHost?.CanChooseFont(draft) != true)
            {
                IsDropDownOpen = false;
                return;
            }
            _search?.Focus();
            if (draft.Results.FirstOrDefault(item => item.IsCurrent) is { } current)
            {
                _results.SelectedItem = current;
                _results.ScrollIntoView(current);
            }
            // AlwaysSelected initializes a row even for mixed text. Opening isn't a preview.
            _results.PropertyChanged += OnHighlightChanged;
        }, DispatcherPriority.Loaded);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Native ComboBox navigation (even Shift/Ctrl+arrows) writes SelectedItem immediately.
        // Only the menu may navigate, and only a tap or Enter may write the binding.
        if (IsDropDownOpen || e.Handled) { return; }
        if (e.Key is Key.Down or Key.Up or Key.Enter or Key.Space or Key.F4 && e.KeyModifiers == KeyModifiers.None ||
            e.Key == Key.Down && e.KeyModifiers == KeyModifiers.Alt)
        {
            IsDropDownOpen = true;
            e.Handled = true;
        }
        else if (e.Key is Key.Down or Key.Up or Key.Left or Key.Right or Key.Home or Key.End or Key.PageDown or Key.PageUp)
        {
            e.Handled = true;
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        // Scrolling the inspector past a focused picker must not change the document.
        if (IsDropDownOpen) { e.Handled = true; }
    }

    private void OnMenuKeyDown(object? sender, KeyEventArgs e)
    {
        if (_results is null || !IsDropDownOpen) { return; }
        switch (e.Key)
        {
            case Key.Up or Key.Down when e.KeyModifiers == KeyModifiers.None:
                if (_results.ItemCount > 0)
                {
                    int delta = e.Key == Key.Down ? 1 : -1;
                    _results.SelectedIndex = Math.Clamp(_results.SelectedIndex + delta, 0, _results.ItemCount - 1);
                    _results.ScrollIntoView(_results.SelectedIndex);
                }
                break;
            case Key.Enter when e.KeyModifiers == KeyModifiers.None:
                if (_results.SelectedItem is FontPickerItem item) { Commit(item); }
                break;
            case Key.Escape or Key.F4:
                IsDropDownOpen = false;
                break;
            case Key.Tab:
                IsDropDownOpen = false;
                return;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnHighlightChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != SelectedItemProperty) { return; }
        _hovered = null;
        Preview(e.NewValue as FontPickerItem);
    }

    private static FontPickerItem? RowAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.Content as FontPickerItem;

    private void OnResultPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_results is null || _previewHost is null || !IsDropDownOpen) { return; }
        var item = RowAt(e.Source);
        if (ReferenceEquals(item, _hovered)) { return; }
        if (item is null || ReferenceEquals(item, _results.SelectedItem)) { Preview(item); }
        else { _results.SelectedItem = item; }
        _hovered = item;
    }

    private void OnResultsExited(object? sender, PointerEventArgs e)
    {
        if (_hovered is null) { return; }
        _hovered = null;
        Preview(null);
    }

    private void Preview(FontPickerItem? item)
    {
        if (IsDropDownOpen && _menu?.DataContext is FontPickerViewModel draft)
        {
            _previewHost?.PreviewFont(draft, item);
        }
    }

    private void OnResultTapped(object? sender, TappedEventArgs e)
    {
        if (RowAt(e.Source) is { } item)
        {
            e.Handled = true;
            Commit(item);
        }
    }

    private void Commit(FontPickerItem item)
    {
        if (!IsDropDownOpen || _menu?.DataContext is not FontPickerViewModel draft ||
            !draft.Results.Any(row => ReferenceEquals(row, item)) || !Items.Contains(item.Family)) { return; }
        if (PreviewTarget == FontPreviewTarget.None || _previewHost?.CanChooseFont(draft) == true)
        {
            if (!item.IsCurrent) { SetCurrentValue(SelectedItemProperty, item.Family); }
            draft.Remember(item.Family);
        }
        IsDropDownOpen = false;
    }
}
