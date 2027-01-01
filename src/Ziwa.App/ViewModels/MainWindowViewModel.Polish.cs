using System.Collections.ObjectModel;
using Avalonia.Controls.Notifications;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private bool _isSyncingInspectorFields;
    private CollageGridSpec? _syncedCollageSpec;
    private SlotId? _syncedCollageSlotId;
    private double _syncedSlotCornerRadiusMm;
    private StrokeSpec? _syncedSlotBorder;
    private double _syncedSlotRotationDeg;
    private double _syncedSlotOpacityPercent = 100.0;
    private double _syncedSlotWidthPercent = 50.0;
    private double _syncedSlotHeightPercent = 50.0;

    public event Action<string, string, NotificationType>? ToastRequested;

    public IReadOnlyList<PaperPresetOption> AvailablePaperPresets { get; } =
    [
        new("A4 (\u200E210×297\u200E مم)", 210.0, 297.0),
        new("A5 (\u200E148×210\u200E مم)", 148.0, 210.0),
        new("\u200E4×6\u200E بوصة (\u200E101.6×152.4\u200E مم)", 101.6, 152.4),
        new("\u200E5×7\u200E بوصة (\u200E127×177.8\u200E مم)", 127.0, 177.8),
        new("بطاقة CR80 (\u200E85.6×54\u200E مم)", 85.6, 54.0),
    ];

    public IReadOnlyList<CollagePresetOption> AvailableCollagePresetOptions { get; } =
    [
        new("custom-2x2-fit", "شبكة 2×2 ملء الورقة", CollagePresets.Custom2x2Fit, CollagePresetCategory.Creative, "2×2", 4),
        new("grid-3x3-fit", "شبكة 3×3 ملء الورقة", CollagePresets.Custom3x3Fit, CollagePresetCategory.Creative, "3×3", 9),
        new("duo-side-1x2", "ثنائي جانبي 1×2 ملء الورقة", CollagePresets.CreativeDuoSide1x2, CollagePresetCategory.Creative, "1×2 جانبي", 2),
        new("story-2x1-fit", "قصتان عموديتان 2×1 ملء الورقة", CollagePresets.CreativeStoryStack2x1, CollagePresetCategory.Creative, "2×1 عمودي", 2),
        new("hero-top-1-2", "كولاج إبداعي 1 كبير + 2 مربع", CollagePresets.CreativeHeroTop1x2, CollagePresetCategory.Creative, "Hero علوي", 3),
        new("hero-side-1-2", "Hero جانبي: صورة طويلة + صورتان", CollagePresets.CreativeHeroSide1x2, CollagePresetCategory.Creative, "Hero جانبي", 3),
        new("triptych-3x1", "ثلاثي طولي 3 أعمدة ملء الورقة", CollagePresets.CreativeTriptych3x1, CollagePresetCategory.Creative, "ثلاثي 1×3", 3),
        new("panorama-stack-3", "ثلاثي أفقي بانوراما 3×1", CollagePresets.CreativePanoramaStack3, CollagePresetCategory.Creative, "بانوراما 3", 3),
        new("polaroid-trio-3", "ثلاثي بولارويد متوازن", CollagePresets.CreativePolaroidTrio3, CollagePresetCategory.Creative, "بولارويد 3", 3),
        new("bento-4", "بنتو عصري 4 صور", CollagePresets.CreativeBento4, CollagePresetCategory.Creative, "بنتو 4", 4),
        new("diagonal-4", "عمود رئيسي + 3 صور", CollagePresets.CreativeDiagonalFeature4, CollagePresetCategory.Creative, "جانبي 1+3", 4),
        new("magazine-1-3", "مجلة 1 رئيسية + 3 سفلية", CollagePresets.CreativeMagazine1Plus3, CollagePresetCategory.Creative, "مجلة 1+3", 4),
        new("film-1x4-fit", "شريط أفلام 1×4 ملء الورقة", CollagePresets.CreativeFilmStrip1x4, CollagePresetCategory.Creative, "شريط 1×4", 4),
        new("mosaic-center-5", "فسيفساء 5 صور بمركز بارز", CollagePresets.CreativeCenterMosaic5, CollagePresetCategory.Creative, "فسيفساء 5", 5),
        new("golden-spiral-5", "نسبة ذهبية 5 صور", CollagePresets.CreativeGoldenSpiral5, CollagePresetCategory.Creative, "ذهبي 5", 5),
        new("grid-2x3-fit", "شبكة 3×2 ملء الورقة (6 صور)", CollagePresets.CreativeGrid2x3Fit, CollagePresetCategory.Album, "3×2", 6),
        new("editorial-6", "ألبوم تحريري 6 صور", CollagePresets.CreativeEditorialShowcase6, CollagePresetCategory.Album, "تحريري 6", 6),
        new("gallery-7", "معرض 7 صور متوازن", CollagePresets.CreativeGallery7, CollagePresetCategory.Album, "معرض 7", 7),
        new("grid-2x4-fit", "شبكة ألبوم 4×2 (8 صور)", CollagePresets.CreativeGrid2x4Fit, CollagePresetCategory.Album, "4×2", 8),
        new("contact-3x4-fit", "شيت معاينة 4×3 (12 صورة)", CollagePresets.CreativeContactSheet3x4, CollagePresetCategory.Album, "12 صورة", 12),
        new("contact-4x4-fit", "شيت معاينة 4×4 (16 صورة)", CollagePresets.ContactPrint4x4, CollagePresetCategory.Album, "16 صورة", 16),
        new("id-35x45", "جواز سفر 35×45 (3×2)", CollagePresets.IdPassport35x45, CollagePresetCategory.Identity, "جواز 35×45", 6),
        new("id-40x60", "هوية رسمية 40×60 مم (2×2)", CollagePresets.IdOfficial40x60, CollagePresetCategory.Identity, "هوية 40×60", 4),
        new("id-40x50", "هوية وطنية 40×50 مم (3×2)", CollagePresets.IdNational40x50, CollagePresetCategory.Identity, "هوية 40×50", 6),
        new("id-30x40", "صورة هوية عربية 30×40 مم (3×3)", CollagePresets.IdArab30x40, CollagePresetCategory.Identity, "هوية 30×40", 9),
        new("visa-50x50", "تأشيرة مربعة 50×50 مم (2×1)", CollagePresets.VisaSquare50x50, CollagePresetCategory.Identity, "تأشيرة 50×50", 2),
        new("visa-us-2x2", "تأشيرة أمريكية 2×2 بوصة (2×2)", CollagePresets.IdVisaUs2x2In, CollagePresetCategory.Identity, "فيزا 2×2\"", 4),
        new("cr80-front-back", "CR80 وجه/ظهر 85.6×54", CollagePresets.IdCardFrontBackCr80, CollagePresetCategory.Identity, "CR80 وجهين", 2),
        new("wallet-60x90", "صور محفظة 60×90 مم (2×2)", CollagePresets.WalletPhotos60x90, CollagePresetCategory.Identity, "محفظة 60×90", 4),
        new("mixed-identity", "هوية مختلط 40×60 + 30×40", CollagePresets.MixedIdentitySheet, CollagePresetCategory.Identity, "هوية مختلط", 11),
    ];

    public IReadOnlyList<CollageSizingModeOption> AvailableCollageSizingOptions { get; } =
    [
        new(CollageSizingMode.FixedPhysicalCellMm, "مقاس خلية ثابت (مم)"),
        new(CollageSizingMode.FitGridToPaper, "تمديد لملء الورقة"),
    ];

    public IReadOnlyList<GridAlignmentOption> AvailableCollageAlignmentOptions { get; } =
    [
        new(GridAlignment9.MiddleCenter, "توسيط كامل"),
        new(GridAlignment9.TopCenter, "أعلى الوسط"),
        new(GridAlignment9.TopRight, "أعلى اليمين"),
        new(GridAlignment9.TopLeft, "أعلى اليسار"),
        new(GridAlignment9.MiddleRight, "وسط اليمين"),
        new(GridAlignment9.MiddleLeft, "وسط اليسار"),
        new(GridAlignment9.BottomCenter, "أسفل الوسط"),
        new(GridAlignment9.BottomRight, "أسفل اليمين"),
        new(GridAlignment9.BottomLeft, "أسفل اليسار"),
    ];

    public ObservableCollection<string> AvailableFontFamilies { get; } =
    [
        "Cairo",
        "Tajawal",
        "IBM Plex Sans Arabic",
    ];

    [ObservableProperty] private Color _selectedTextColor = Colors.Black;
    [ObservableProperty] private double _selectedTextFontSizePt = 24.0;
    [ObservableProperty] private string _selectedTextFontFamily = "Cairo";
    [ObservableProperty] private Color _selectedShapeFillColor = Color.FromRgb(11, 92, 171);
    [ObservableProperty] private double _selectedShapeOpacityPercent = 100.0;
    [ObservableProperty] private Color _selectedSvgTintColor = Color.FromRgb(11, 92, 171);
    [ObservableProperty] private PaperPresetOption? _selectedPaperPreset;
    [ObservableProperty] private double _pageWidthInputMm = 210.0;
    [ObservableProperty] private double _pageHeightInputMm = 297.0;
    [ObservableProperty] private double _pageBleedInputMm;
    [ObservableProperty] private CollagePresetOption? _selectedCollagePresetOption;
    [ObservableProperty] private CollageSizingModeOption? _selectedCollageSizingOption;
    [ObservableProperty] private GridAlignmentOption? _selectedCollageAlignmentOption;
    [ObservableProperty] private double _collageCellWidthInputMm = 40.0;
    [ObservableProperty] private double _collageCellHeightInputMm = 60.0;
    [ObservableProperty] private int _collageRowsInput = 2;
    [ObservableProperty] private int _collageColumnsInput = 2;
    [ObservableProperty] private double _collageGapInputMm = 4.0;
    [ObservableProperty] private double _collageGapYInputMm = 4.0;
    [ObservableProperty] private bool _isCollageGapLinked = true;
    [ObservableProperty] private double _collageMarginInputMm = 6.0;
    [ObservableProperty] private bool _collageShowPrintCutGuides;
    [ObservableProperty] private double _collageSlotCornerRadiusMm;
    [ObservableProperty] private double _collageSlotBorderWidthMm;
    [ObservableProperty] private Color _collageSlotBorderColor = Color.FromRgb(15, 23, 42);
    [ObservableProperty] private bool _collageSlotHasBackground;
    [ObservableProperty] private Color _collageSlotBackgroundColor = Colors.White;
    [ObservableProperty] private bool _collageSlotHasShadow;
    [ObservableProperty] private double _collageSlotRotationDeg;
    [ObservableProperty] private double _collageSlotOpacityPercent = 100.0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsCreativePresetCategorySelected),
        nameof(IsIdentityPresetCategorySelected),
        nameof(IsAlbumPresetCategorySelected),
        nameof(FilteredCollagePresetOptions))]
    private CollagePresetCategory _selectedCollagePresetCategory = CollagePresetCategory.Creative;

    [ObservableProperty] private double _selectedSlotWidthPercent = 50.0;
    [ObservableProperty] private double _selectedSlotWidthMinPercent = 10.0;
    [ObservableProperty] private double _selectedSlotWidthMaxPercent = 90.0;
    [ObservableProperty] private bool _canResizeSelectedSlotWidth;
    [ObservableProperty] private double _selectedSlotHeightPercent = 50.0;
    [ObservableProperty] private double _selectedSlotHeightMinPercent = 10.0;
    [ObservableProperty] private double _selectedSlotHeightMaxPercent = 90.0;
    [ObservableProperty] private bool _canResizeSelectedSlotHeight;
    [ObservableProperty] private bool _canMergeSlotRight;
    [ObservableProperty] private bool _canMergeSlotLeft;
    [ObservableProperty] private bool _canMergeSlotDown;
    [ObservableProperty] private bool _canMergeSlotUp;
    [ObservableProperty] private bool _canDeleteSelectedSlot;

    public bool IsCreativePresetCategorySelected => SelectedCollagePresetCategory == CollagePresetCategory.Creative;
    public bool IsIdentityPresetCategorySelected => SelectedCollagePresetCategory == CollagePresetCategory.Identity;
    public IReadOnlyList<CollagePresetOption> FilteredCollagePresetOptions =>
        AvailableCollagePresetOptions.Where(p => p.Category == SelectedCollagePresetCategory).ToList();

    public bool CanSplitSelectedSlot =>
        IsCollageMode &&
        IsCollageSlotSelected &&
        ActivePage.CollageLayout is { Slots.Length: < CollageCellLayoutEngine.MaxCustomCells };

    public bool CanMergeSelectedSlotAny => CanMergeSlotRight || CanMergeSlotLeft || CanMergeSlotDown || CanMergeSlotUp;
    public bool CanResizeSelectedSlotAny => CanResizeSelectedSlotWidth || CanResizeSelectedSlotHeight;
    public bool CanEditCollageStructure => IsCollageMode && ActivePage.CollageLayout is { Slots.Length: >= 2 };
    public bool CanCompactCollageSlots =>
        IsCollageMode &&
        ActivePage.CollageLayout is { Slots.Length: >= 2 } layout &&
        layout.Slots.Any(s => s.AssignedAssetId is { IsEmpty: false }) &&
        layout.Slots.Any(s => s.AssignedAssetId is null);

    public string SelectedCollageSlotHeaderText => SelectedCollageSlot is { } slot
        ? $"خلية #{slot.Index + 1} · {slot.BoundsMm.Width:0.#} × {slot.BoundsMm.Height:0.#} مم"
        : "بنية الخلية";

    public bool IsCollageAlignTopLeft => ActivePage.CollageLayout?.Spec.Alignment == GridAlignment9.TopLeft;
    public bool IsCollageAlignTopCenter => ActivePage.CollageLayout?.Spec.Alignment == GridAlignment9.TopCenter;
    public bool IsCollageAlignTopRight => ActivePage.CollageLayout?.Spec.Alignment == GridAlignment9.TopRight;
    public bool IsCollageAlignMiddleLeft => ActivePage.CollageLayout?.Spec.Alignment == GridAlignment9.MiddleLeft;
    public bool IsCollageAlignMiddleCenter => (ActivePage.CollageLayout?.Spec.Alignment ?? GridAlignment9.MiddleCenter) == GridAlignment9.MiddleCenter;
    public bool IsCollageAlignMiddleRight => ActivePage.CollageLayout?.Spec.Alignment == GridAlignment9.MiddleRight;
    public bool IsCollageAlignBottomLeft => ActivePage.CollageLayout?.Spec.Alignment == GridAlignment9.BottomLeft;
    public bool IsCollageAlignBottomCenter => ActivePage.CollageLayout?.Spec.Alignment == GridAlignment9.BottomCenter;
    public bool IsCollageAlignBottomRight => ActivePage.CollageLayout?.Spec.Alignment == GridAlignment9.BottomRight;

    public bool IsShapeSelected => SelectedNodes.Count == 1 && SelectedNodes[0] is ShapeNode;
    public bool IsCollageFixedPhysicalSizing => SelectedCollageSizingOption?.Mode != CollageSizingMode.FitGridToPaper;
    public bool CanConvertOrShuffleCollage => IsCollageMode && ActivePage.CollageLayout!.Slots.Any(s => s.AssignedAssetId is { IsEmpty: false });
    public bool CanShuffleCollage => IsCollageMode && ActivePage.CollageLayout!.Slots.Count(s => s.AssignedAssetId is { IsEmpty: false }) >= 2;
    public bool IsSelectedSlotCoverMode => SelectedCollageSlot?.FitMode != CollageFitMode.Contain;
    public bool IsSelectedSlotContainMode => SelectedCollageSlot?.FitMode == CollageFitMode.Contain;
    public bool IsCollageAutoRepeatEnabled => ActivePage.CollageLayout?.AutoRepeatMode == true;
    public string AutoRepeatToggleText => IsCollageAutoRepeatEnabled
        ? "التكرار التلقائي: مُفعّل ✓"
        : "تفعيل التكرار التلقائي";
    public bool CanFillSheetWithSelectedSlot => IsCollageSlotWithImageSelected && IsCollageMode;

    public string CollageSheetSummaryText
    {
        get
        {
            if (ActivePage.CollageLayout is not { } layout)
            {
                return string.Empty;
            }

            int filled = layout.Slots.Count(s => s.AssignedAssetId is { IsEmpty: false });
            int total = layout.Slots.Length;
            string sizeLabel = !layout.Spec.CustomCells.IsDefaultOrEmpty
                ? $"تخطيط مخصص ({total} خلايا)"
                : !layout.Spec.MixedBands.IsDefaultOrEmpty
                    ? "مقاسات مختلطة"
                    : layout.Spec.SizingMode == CollageSizingMode.FitGridToPaper
                        ? $"{layout.Spec.Rows}×{layout.Spec.Columns} ملء الورقة"
                        : $"{layout.Spec.Rows}×{layout.Spec.Columns} · {layout.Spec.CellWidthMm:0.#}×{layout.Spec.CellHeightMm:0.#} مم";
            return string.IsNullOrEmpty(CollageMinEffectiveDpiText)
                ? $"{sizeLabel} · {filled}/{total} ممتلئة"
                : $"{sizeLabel} · {filled}/{total} · {CollageMinEffectiveDpiText}";
        }
    }

    public int CollagePendingCount => ActivePage.CollageLayout is { PendingAssets.IsDefault: false } layout
        ? layout.PendingAssets.Length
        : 0;
    public bool HasPendingCollageAssets => CollagePendingCount > 0;
    public string CollagePendingBadgeText => $"صور في قائمة الانتظار: {CollagePendingCount}";
    public string FilterBrightnessLabel => $"{FilterBrightness * 100.0:+0;-0;0}%";
    public string FilterContrastLabel => $"{FilterContrast * 100.0:+0;-0;0}%";
    public string FilterSaturationLabel => $"{FilterSaturation * 100.0:+0;-0;0}%";
    public string FilterTemperatureLabel => $"{FilterTemperature * 100.0:+0;-0;0}%";
    public string FilterSharpenLabel => $"{FilterSharpen * 100.0:0}%";
    public string FilterBlurLabel => $"{FilterBlurPx:0.#} px";

    public void ShowToast(string title, string message, NotificationType type = NotificationType.Information)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            DispatchToUi(() => ToastRequested?.Invoke(title, message, type));
        }
    }

    partial void OnFilterBrightnessChanged(double value)
    {
        OnPropertyChanged(nameof(FilterBrightnessLabel));
        if (!_isSyncingInspectorFields && IsPhotoToolsVisible) { ApplyImageFiltersInternal("image.filter.live"); }
    }

    partial void OnFilterContrastChanged(double value)
    {
        OnPropertyChanged(nameof(FilterContrastLabel));
        if (!_isSyncingInspectorFields && IsPhotoToolsVisible) { ApplyImageFiltersInternal("image.filter.live"); }
    }

    partial void OnFilterSaturationChanged(double value)
    {
        OnPropertyChanged(nameof(FilterSaturationLabel));
        if (!_isSyncingInspectorFields && IsPhotoToolsVisible) { ApplyImageFiltersInternal("image.filter.live"); }
    }

    partial void OnFilterTemperatureChanged(double value)
    {
        OnPropertyChanged(nameof(FilterTemperatureLabel));
        if (!_isSyncingInspectorFields && IsPhotoToolsVisible) { ApplyImageFiltersInternal("image.filter.live"); }
    }

    partial void OnFilterSharpenChanged(double value)
    {
        OnPropertyChanged(nameof(FilterSharpenLabel));
        if (!_isSyncingInspectorFields && IsPhotoToolsVisible) { ApplyImageFiltersInternal("image.filter.live"); }
    }

    partial void OnFilterBlurPxChanged(double value)
    {
        OnPropertyChanged(nameof(FilterBlurLabel));
        if (!_isSyncingInspectorFields && IsPhotoToolsVisible) { ApplyImageFiltersInternal("image.filter.live"); }
    }

    partial void OnSelectedCollagePresetCategoryChanged(CollagePresetCategory value)
    {
        if (!_isApplyingStickyPreferences)
        {
            _preferences.Update(p => p with { LastCollagePresetCategory = value.ToString() });
        }
    }
}
