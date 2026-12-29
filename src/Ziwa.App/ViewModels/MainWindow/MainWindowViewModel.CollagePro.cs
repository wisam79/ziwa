using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Collage;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Filters;
using Ziwa.Rendering.Geometry;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private CollageSlot? _copiedCollageSlotStyle;

    public IReadOnlyList<CollageCutGuideOption> AvailableCollageCutGuideOptions { get; } =
    [
        new(CollageCutGuideStyle.CornerTicks, "علامات زوايا"),
        new(CollageCutGuideStyle.DashedGrid, "شبكة متقطعة"),
        new(CollageCutGuideStyle.FullHairline, "خطوط مقصلة كاملة"),
    ];

    public IReadOnlyList<CollageShadowPresetOption> AvailableCollageShadowOptions { get; } =
    [
        new(CollageShadowPreset.None, "بلا ظل"),
        new(CollageShadowPreset.Soft, "ظل ناعم"),
        new(CollageShadowPreset.Elevated, "ظل مرتفع"),
        new(CollageShadowPreset.StudioHard, "ظل استوديو حاد"),
    ];

    public IReadOnlyList<CollageStylePresetOption> AvailableCollageStylePresets { get; } =
        [.. CollageStylePresets.All.Select(s => new CollageStylePresetOption(s.Kind, s.TitleAr))];

    public ObservableCollection<CollagePendingItemViewModel> PendingCollageItems { get; } = [];

    [ObservableProperty] private CollageCutGuideOption? _selectedCollageCutGuideOption;
    [ObservableProperty] private CollageShadowPresetOption? _selectedCollageShadowOption;
    [ObservableProperty] private bool _isCollageMarginLinked = true;
    [ObservableProperty] private double _collageMarginTopMm = 6.0;
    [ObservableProperty] private double _collageMarginRightMm = 6.0;
    [ObservableProperty] private double _collageMarginBottomMm = 6.0;
    [ObservableProperty] private double _collageMarginLeftMm = 6.0;
    [ObservableProperty] private bool _collageSheetHasBorder;
    [ObservableProperty] private double _collageSheetBorderWidthMm = 0.6;
    [ObservableProperty] private Color _collageSheetBorderColor = Color.FromRgb(100, 116, 139);
    [ObservableProperty] private double _collageSheetCornerRadiusMm;
    [ObservableProperty] private double _collageSlotZoomPercent = 100.0;
    [ObservableProperty] private bool _collageSlotIsLocked;
    [ObservableProperty] private double _collageSlotInnerPaddingMm;
    [ObservableProperty] private double _collageSlotBottomMatExtraMm;
    [ObservableProperty] private bool _collageSlotHasMatColor;
    [ObservableProperty] private Color _collageSlotMatColor = Colors.White;
    [ObservableProperty] private string _collageSlotCaptionText = string.Empty;

    public bool IsAlbumPresetCategorySelected => SelectedCollagePresetCategory == CollagePresetCategory.Album;
    public bool IsFreeformCropModeActive => _session.ActiveCropNodeId is not null;
    public bool IsSlotCropModeActive => _session.ActiveCropSlotId is not null;
    public bool CanPasteSlotStyle => IsCollageSlotSelected && _copiedCollageSlotStyle is not null && !CollageSlotIsLocked;
    public bool HasLockedCollageSlots => ActivePage.CollageLayout?.Slots.Any(s => s.IsLocked) == true;
    public double ActivePageAspectRatio => ActivePage.HeightMm > 0.1
        ? Math.Clamp(ActivePage.WidthMm / ActivePage.HeightMm, 0.45, 2.2)
        : (100.0 / 136.0);
    public string SelectedSlotLockToggleText => CollageSlotIsLocked ? "فتح الخلية" : "قفل الخلية";

    public double? ComputeCollageMinEffectiveDpi()
    {
        if (ActivePage.CollageLayout is not { Slots.IsDefaultOrEmpty: false } layout || _assetRegistrar is null)
        {
            return null;
        }

        double? minDpi = null;
        foreach (CollageSlot slot in layout.Slots)
        {
            if (slot.AssignedAssetId is { IsEmpty: false } aid &&
                _assetRegistrar.TryGetAssetDimensions(aid) is { WidthPx: > 0, HeightPx: > 0 } dims)
            {
                double dpi = CollageSlotMath.ComputeEffectiveDpi(dims, slot);
                minDpi = minDpi is { } cur ? Math.Min(cur, dpi) : dpi;
            }
        }

        return minDpi;
    }

    public bool IsCollageAnySlotLowDpi => ComputeCollageMinEffectiveDpi() is < CollageSlotMath.MinimumRecommendedPrintDpi;

    public string CollageMinEffectiveDpiText => ComputeCollageMinEffectiveDpi() is { } minDpi
        ? $"أدنى {minDpi:0} DPI"
        : string.Empty;

    [RelayCommand] private void SelectAlbumPresetsCategory() => SelectedCollagePresetCategory = CollagePresetCategory.Album;

    [RelayCommand]
    private void ApplyCollageStylePreset(CollageStylePresetOption? option)
    {
        if (!IsCollageMode || option is null)
        {
            return;
        }

        _session.ApplyCommand($"نمط كولاج: {option.TitleAr}", doc => CollageOperations.ApplyStylePreset(doc, option.Kind));
        StatusMessage = $"طُبّق نمط {option.TitleAr}";
    }

    [RelayCommand]
    private void CycleSmartCollageLayout()
    {
        if (IsCollageMode && _session.ApplyCommand("تبديل تخطيط ذكي", CollageOperations.SmartCycleLayoutForPhotoCount))
        {
            StatusMessage = "بُدّل التخطيط الذكي";
        }
    }

    [RelayCommand]
    private void RotateCollageLayout90()
    {
        if (CanEditCollageStructure && _session.ApplyCommand("تدوير تخطيط الكولاج 90°", CollageOperations.RotateCollageLayout90))
        {
            StatusMessage = "دُوّر تخطيط الكولاج 90°";
        }
    }

    [RelayCommand]
    private void AppendCollageRow()
    {
        if (IsCollageMode && _session.ApplyCommand("إضافة صف مخصص للكولاج", doc => CollageOperations.AppendCustomGridRow(doc)))
        {
            StatusMessage = "أُضيف صف جديد";
        }
    }

    [RelayCommand]
    private void AppendCollageColumn()
    {
        if (IsCollageMode && _session.ApplyCommand("إضافة عمود مخصص للكولاج", doc => CollageOperations.AppendCustomGridColumn(doc)))
        {
            StatusMessage = "أُضيف عمود جديد";
        }
    }

    [RelayCommand] private void SplitSelectedSlotInto3Vertical() => SplitSelectedSlotIntoCore(CollageSplitAxis.Vertical, 3);
    [RelayCommand] private void SplitSelectedSlotInto3Horizontal() => SplitSelectedSlotIntoCore(CollageSplitAxis.Horizontal, 3);
    [RelayCommand] private void SplitSelectedSlotGoldenVertical() => SplitSelectedSlotGoldenCore(CollageSplitAxis.Vertical);
    [RelayCommand] private void SplitSelectedSlotGoldenHorizontal() => SplitSelectedSlotGoldenCore(CollageSplitAxis.Horizontal);

    private void SplitSelectedSlotIntoCore(CollageSplitAxis axis, int parts)
    {
        if (!CanSplitSelectedSlot || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        if (_session.ApplyCommand($"تقسيم الخلية إلى {parts}", doc => CollageOperations.SplitSlotInto(doc, sid, axis, parts, out _)))
        {
            StatusMessage = $"قُسّمت الخلية إلى {parts} أجزاء";
        }
    }

    private void SplitSelectedSlotGoldenCore(CollageSplitAxis axis)
    {
        if (!CanSplitSelectedSlot || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        if (_session.ApplyCommand("تقسيم بالنسبة الذهبية", doc => CollageOperations.SplitSlot(doc, sid, axis, out _, ratio: 0.618)))
        {
            StatusMessage = "قُسّمت الخلية بالنسبة الذهبية";
        }
    }

    [RelayCommand]
    private void ReverseCollageSlots()
    {
        if (CanShuffleCollage && _session.ApplyCommand("عكس ترتيب صور الكولاج", CollageOperations.ReverseFilledSlots))
        {
            StatusMessage = "عُكس ترتيب الصور";
        }
    }

    [RelayCommand]
    private void OptimizeCollageByAspect()
    {
        if (!CanShuffleCollage || _assetRegistrar is null)
        {
            return;
        }

        if (_session.ApplyCommand("ملاءمة الصور حسب النسبة", doc => CollageOperations.OptimizeSlotPlacementByAspect(doc, _assetRegistrar.TryGetAssetDimensions)))
        {
            StatusMessage = "طُوبقت الصور مع نسب الخانات";
        }
    }

    [RelayCommand]
    private void AutoOrientSelectedSlot()
    {
        if (!IsCollageSlotWithImageSelected || _assetRegistrar is null || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        if (_session.ApplyCommand("توجيه الخانة تلقائياً", doc => CollageOperations.AutoOrientSlotToMatchBounds(doc, sid, _assetRegistrar.TryGetAssetDimensions)))
        {
            StatusMessage = "ضُبط اتجاه الصورة";
        }
    }

    [RelayCommand]
    private void AutoOrientAllCollageSlots()
    {
        if (!IsCollageMode || _assetRegistrar is null)
        {
            return;
        }

        if (_session.ApplyCommand("توجيه كل خانات الكولاج", doc => CollageOperations.AutoOrientAllSlots(doc, _assetRegistrar.TryGetAssetDimensions)))
        {
            StatusMessage = "ضُبط اتجاه الصور تلقائياً";
        }
    }

    [RelayCommand]
    private void AutoEnhanceAllCollageSlots()
    {
        if (!IsCollageMode || _assetStore is null || ActivePage.CollageLayout is not { } layout)
        {
            return;
        }

        var computed = new List<(SlotId Id, ImageFilterSpec Filters)>();
        foreach (CollageSlot slot in layout.Slots)
        {
            if (slot.IsLocked || slot.AssignedAssetId is not { IsEmpty: false } aid)
            {
                continue;
            }

            using AssetImageLease lease = _assetStore.AcquireImage(aid, RenderQualityMode.InteractivePreview);
            if (lease.Image is null)
            {
                continue;
            }

            RectMm inner = CollageSlotMath.ComputeInnerContentRectMm(slot);
            bool swaps = slot.QuarterTurns is 1 or 3;
            double lw = swaps ? inner.Height : inner.Width;
            double lh = swaps ? inner.Width : inner.Height;
            SkiaSharp.SKRect? cropRect = lw > 0.0 && lh > 0.0
                ? CropViewportMath.ComputeCoverSourceRect(lease.Image.Width, lease.Image.Height, lw, lh, slot.EffectiveCrop)
                : null;
            computed.Add((slot.Id, ImageAutoEnhanceAnalyzer.AnalyzeImage(lease.Image, cropRect)));
        }

        if (computed.Count == 0)
        {
            return;
        }

        _session.ApplyCommand("تحسين تلقائي لكل الخانات", doc =>
        {
            ZiwaDocument current = doc;
            foreach ((SlotId id, ImageFilterSpec filters) in computed)
            {
                current = CollageOperations.ApplyFiltersToSlot(current, id, filters);
            }

            return current;
        });
        StatusMessage = $"حُسّنت {computed.Count} خانات تلقائياً";
    }

    [RelayCommand]
    private void ToggleSelectedSlotLock()
    {
        if (_session.SelectedCollageSlotId is { } sid &&
            _session.ApplyCommand("قفل/فتح الخلية", doc => CollageOperations.ToggleSlotLock(doc, sid)))
        {
            StatusMessage = CollageSlotIsLocked ? "قُفلت الخلية" : "فُتحت الخلية";
        }
    }

    [RelayCommand]
    private void UnlockAllCollageSlots()
    {
        if (HasLockedCollageSlots && _session.ApplyCommand("فتح كل الخلايا", CollageOperations.UnlockAllSlots))
        {
            StatusMessage = "فُتحت كل الخلايا";
        }
    }

    [RelayCommand]
    private void CloneSelectedSlotToNextEmpty()
    {
        if (!IsCollageSlotWithImageSelected || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        SlotId? targetId = null;
        if (_session.ApplyCommand("نسخ للخانة الفارغة التالية", doc => CollageOperations.CloneSlotToNextEmpty(doc, sid, out targetId)) &&
            targetId is { } nextId)
        {
            _session.SelectCollageSlot(nextId);
            StatusMessage = "نُسخت الصورة للخانة التالية";
        }
    }

    [RelayCommand]
    private void ExtractSelectedSlotToFreeform()
    {
        if (!IsCollageSlotWithImageSelected || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        NodeId? created = null;
        if (_session.ApplyCommand("فك الخانة كعنصر حر", doc => CollageOperations.ExtractSlotToFreeform(doc, sid, out created)) &&
            created is { } nodeId)
        {
            _session.SetSelection([nodeId]);
            StatusMessage = "فُكّت الخانة كعنصر حر";
        }
    }

    [RelayCommand]
    private void RotateSelectedSlotCcw()
    {
        if (_session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("تدوير الخانة 90° عكسياً", doc => CollageOperations.TransformSlotContent(doc, sid, quarterTurnDelta: -1));
        }
    }

    [RelayCommand] private void SwapSelectedSlotNext() => SwapSelectedSlotByIndexOffset(1);
    [RelayCommand] private void SwapSelectedSlotPrevious() => SwapSelectedSlotByIndexOffset(-1);

    private void SwapSelectedSlotByIndexOffset(int offset)
    {
        if (ActivePage.CollageLayout is not { Slots.Length: >= 2 } layout ||
            _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        int idx = -1;
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            if (layout.Slots[i].Id == sid) { idx = i; break; }
        }

        if (idx < 0)
        {
            return;
        }

        int nextIdx = ((idx + offset) % layout.Slots.Length + layout.Slots.Length) % layout.Slots.Length;
        SlotId targetId = layout.Slots[nextIdx].Id;
        if (_session.ApplyCommand("تبديل الخانة", doc => CollageOperations.SwapSlots(doc, sid, targetId)))
        {
            _session.SelectCollageSlot(targetId);
        }
    }

    [RelayCommand]
    private void CopySelectedSlotStyle()
    {
        if (SelectedCollageSlot is { } slot)
        {
            _copiedCollageSlotStyle = slot;
            OnPropertyChanged(nameof(CanPasteSlotStyle));
            StatusMessage = "نُسخ نمط الخانة";
        }
    }

    [RelayCommand]
    private void PasteSelectedSlotStyle()
    {
        if (_copiedCollageSlotStyle is { } style && _session.SelectedCollageSlotId is { } sid &&
            _session.ApplyCommand("لصق نمط الخانة", doc => CollageOperations.PasteSlotStyle(doc, style, sid)))
        {
            StatusMessage = "لُصق نمط الخانة";
        }
    }

    [RelayCommand]
    private void ApplySlotBackgroundToAll()
    {
        if (!IsCollageMode)
        {
            return;
        }

        ColorRgba? bg = CollageSlotHasBackground ? ToColorRgba(CollageSlotBackgroundColor) : null;
        _session.ApplyCommand("تعميم خلفية الخانة", doc => CollageOperations.ApplyBackgroundToAllSlots(doc, bg));
        StatusMessage = "عُمّمت الخلفية على الكل";
    }

    [RelayCommand]
    private void ApplySlotMatAndCaptionToAll()
    {
        if (!IsCollageMode || ActivePage.CollageLayout is not { Slots.IsDefaultOrEmpty: false } layout)
        {
            return;
        }

        SlotId targetId = _session.SelectedCollageSlotId ?? layout.Slots[0].Id;
        ColorRgba? matColor = CollageSlotHasMatColor ? ToColorRgba(CollageSlotMatColor) : null;
        _session.ApplyCommand("تعميم الحشوة على الكل", doc =>
            CollageOperations.SetSlotMatAndCaption(
                doc,
                targetId,
                innerPaddingMm: CollageSlotInnerPaddingMm,
                bottomMatExtraMm: CollageSlotBottomMatExtraMm,
                matColor: matColor,
                updateMatColor: true,
                applyToAllSlots: true));
        StatusMessage = "عُمّمت الحشوة على الكل";
    }

    [RelayCommand]
    private void AssignPendingItemToSelectedSlot(CollagePendingItemViewModel? item)
    {
        if (item is null || ActivePage.CollageLayout is not { Slots.IsDefaultOrEmpty: false } layout)
        {
            return;
        }

        SlotId targetId = _session.SelectedCollageSlotId
            ?? layout.Slots.FirstOrDefault(s => !s.IsLocked && s.AssignedAssetId is null)?.Id
            ?? layout.Slots[0].Id;
        _session.ApplyCommand("تعيين صورة منتظرة", doc => CollageOperations.AssignPendingAssetAt(doc, item.Index, targetId));
        _session.SelectCollageSlot(targetId);
    }

    [RelayCommand]
    private void RemovePendingItem(CollagePendingItemViewModel? item)
    {
        if (item is not null)
        {
            _session.ApplyCommand("حذف صورة منتظرة", doc => CollageOperations.RemovePendingAssetAt(doc, item.Index));
        }
    }

    [RelayCommand]
    private void PromotePendingItem(CollagePendingItemViewModel? item)
    {
        if (item is not null)
        {
            _session.ApplyCommand("تقديم صورة منتظرة", doc => CollageOperations.PromotePendingAssetToFront(doc, item.Index));
        }
    }
}
