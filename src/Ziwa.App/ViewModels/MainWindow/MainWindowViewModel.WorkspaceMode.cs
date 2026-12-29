using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Application.Pages;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private readonly Dictionary<PageId, CollageGridSpec> _rememberedCollageSpecs = [];

    public ObservableCollection<CollageSlotListItemViewModel> CollageSlotItems { get; } = [];

    public bool IsFreeformMode => !IsCollageMode;
    public string PropertiesTabHeaderText => IsCollageSlotSelected ? "الخانة" : "خصائص";
    public string LayersTabHeaderText => IsCollageMode ? "خانات" : "طبقات";
    public string LayersTabAccessibleName => IsCollageMode ? "خانات الكولاج وطبقات الصفحة" : "طبقات الصفحة";
    public string PageTabHeaderText => IsCollageMode ? "الكولاج" : "صفحة";
    public string PageTabAccessibleName => IsCollageMode ? "إعدادات الكولاج والورقة" : "إعدادات الصفحة";
    public string EmptySelectionTitleText => IsCollageMode ? "اختر خانة" : "لا يوجد تحديد";
    public string EmptyInspectorPrimaryActionText => IsCollageMode ? "إعدادات الكولاج" : "إعدادات الورقة";
    public string ImportImageToolTipText => IsCollageMode ? "إدراج صور للكولاج (Ctrl+Shift+I)" : "إدراج صورة (Ctrl+Shift+I)";
    public string StatusBarModeText => IsCollageMode ? CollageSheetSummaryText : $"وضع حر · {ActivePage.Nodes.Length}";
    public bool HasCollageSlotItems => CollageSlotItems.Count > 0;
    public bool HasFreeformOverlayLayers => IsCollageMode && LayerItems.Count > 0;
    public bool ShowEmptyFreeformLayersMessage => !IsCollageMode && HasNoFreeformLayers;

    private void RememberActiveCollageSpec()
    {
        if (ActivePage.CollageLayout is { } layout)
        {
            _rememberedCollageSpecs[ActivePage.Id] = layout.Spec;
        }
    }

    private CollageGridSpec ResolveCollageSpecForActivePage()
    {
        if (_rememberedCollageSpecs.TryGetValue(ActivePage.Id, out CollageGridSpec? remembered))
        {
            return remembered;
        }

        return SelectedCollagePresetOption?.Spec ?? CollagePresets.IdOfficial40x60;
    }

    [RelayCommand]
    private void SwitchToFreeformMode()
    {
        if (!IsCollageMode)
        {
            return;
        }

        DisableCollageGrid();
    }

    [RelayCommand]
    private void SwitchToCollageMode()
    {
        if (IsCollageMode)
        {
            return;
        }

        EnableCollageOnPage();
        if (IsInspectorOpen && !HasAnySelection)
        {
            InspectorTabIndex = 2;
        }
    }

    [RelayCommand]
    private void AddCollagePage()
    {
        CollageGridSpec spec = ActivePage.CollageLayout?.Spec
            ?? SelectedCollagePresetOption?.Spec
            ?? CollagePresets.IdOfficial40x60;
        _session.ApplyCommand("إضافة صفحة كولاج", doc => MultiPageOperations.AddCollagePage(doc, spec));
        StatusMessage = "أُضيفت صفحة كولاج جديدة";
    }

    [RelayCommand]
    private void SelectCollageSlotItem(CollageSlotListItemViewModel? item)
    {
        if (item is null || !IsCollageMode)
        {
            return;
        }

        _session.SelectCollageSlot(item.Id);
    }

    [RelayCommand]
    private void ToggleCollageSlotItemLock(CollageSlotListItemViewModel? item)
    {
        if (item is null || !IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand(
            item.IsLocked ? "فتح قفل الخانة" : "قفل الخانة",
            doc => CollageOperations.ToggleSlotLock(doc, item.Id));
    }

    internal void TogglePageCollageMode(PageId pageId)
    {
        int idx = Document.Pages.IndexOf(Document.Pages.FirstOrDefault(p => p.Id == pageId)!);
        if (idx < 0)
        {
            return;
        }

        if (idx != Document.ActivePageIndex)
        {
            SelectPageByIndexCommand.Execute(idx);
        }

        ToggleCollageMode();
    }

    private void RefreshCollageSlotRowsAndModeProperties()
    {
        CollageSlotItems.Clear();
        if (ActivePage.CollageLayout is { Slots.IsDefaultOrEmpty: false } layout)
        {
            string query = SceneLayerItemViewModel.SearchKey(LayerSearchQuery ?? string.Empty).Trim();
            SlotId? selectedId = _session.SelectedCollageSlotId;
            foreach (CollageSlot slot in layout.Slots)
            {
                bool hasImage = slot.AssignedAssetId is { IsEmpty: false };
                string title = $"خانة #{slot.Index + 1}";
                string status = hasImage ? "ممتلئة" : "فارغة";
                if (query.Length != 0 &&
                    !SceneLayerItemViewModel.SearchKey(title).Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !status.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !(slot.Caption is { Length: > 0 } cap && SceneLayerItemViewModel.SearchKey(cap).Contains(query, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                CollageSlotItems.Add(new CollageSlotListItemViewModel(
                    slot.Id,
                    slot.Index,
                    slot.BoundsMm.Width,
                    slot.BoundsMm.Height,
                    hasImage,
                    slot.IsLocked,
                    selectedId == slot.Id));
            }
        }

        OnPropertyChanged(nameof(IsFreeformMode));
        OnPropertyChanged(nameof(PropertiesTabHeaderText));
        OnPropertyChanged(nameof(LayersTabHeaderText));
        OnPropertyChanged(nameof(LayersTabAccessibleName));
        OnPropertyChanged(nameof(PageTabHeaderText));
        OnPropertyChanged(nameof(PageTabAccessibleName));
        OnPropertyChanged(nameof(EmptySelectionTitleText));
        OnPropertyChanged(nameof(EmptyInspectorPrimaryActionText));
        OnPropertyChanged(nameof(ImportImageToolTipText));
        OnPropertyChanged(nameof(StatusBarModeText));
        OnPropertyChanged(nameof(HasCollageSlotItems));
        OnPropertyChanged(nameof(HasFreeformOverlayLayers));
        OnPropertyChanged(nameof(ShowEmptyFreeformLayersMessage));
        OnPropertyChanged(nameof(HasNoLayerMatches));
        OnPropertyChanged(nameof(LayerCountBadgeText));
    }

    private void RegisterWorkspaceModeCommands()
    {
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("mode.freeform"),
            "التبديل إلى الوضع الحر",
            string.Empty,
            "عرض",
            () => IsCollageMode,
            _ =>
            {
                SwitchToFreeformMode();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("mode.collage"),
            "التبديل إلى وضع الكولاج",
            string.Empty,
            "عرض",
            () => !IsCollageMode,
            _ =>
            {
                SwitchToCollageMode();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("page.addCollage"),
            "إضافة صفحة كولاج",
            string.Empty,
            "صفحات",
            () => true,
            _ =>
            {
                AddCollagePage();
                return Task.CompletedTask;
            }));
    }
}
