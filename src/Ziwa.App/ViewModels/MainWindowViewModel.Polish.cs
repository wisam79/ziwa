using System.Collections.Immutable;
using Avalonia.Controls.Notifications;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Collage;
using Ziwa.Application.Interaction;
using Ziwa.Application.Pages;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public enum CollagePresetCategory
{
    Creative = 0,
    Identity = 1,
}

public sealed record PaperPresetOption(string TitleAr, double WidthMm, double HeightMm);

public sealed record CollagePresetOption(
    string PresetId,
    string TitleAr,
    CollageGridSpec Spec,
    CollagePresetCategory Category = CollagePresetCategory.Creative,
    string ShortTitleAr = "");

public sealed record CollageSizingModeOption(CollageSizingMode Mode, string TitleAr);

public sealed record GridAlignmentOption(GridAlignment9 Alignment, string TitleAr);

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
        new("custom-2x2-fit", "شبكة 2×2 ملء الورقة", CollagePresets.Custom2x2Fit, CollagePresetCategory.Creative, "2×2"),
        new("grid-3x3-fit", "شبكة 3×3 ملء الورقة", CollagePresets.Custom3x3Fit, CollagePresetCategory.Creative, "3×3"),
        new("duo-side-1x2", "ثنائي جانبي 1×2 ملء الورقة", CollagePresets.CreativeDuoSide1x2, CollagePresetCategory.Creative, "1×2 جانبي"),
        new("story-2x1-fit", "قصتان عموديتان 2×1 ملء الورقة", CollagePresets.CreativeStoryStack2x1, CollagePresetCategory.Creative, "2×1 عمودي"),
        new("hero-top-1-2", "كولاج إبداعي 1 كبير + 2 مربع", CollagePresets.CreativeHeroTop1x2, CollagePresetCategory.Creative, "Hero علوي"),
        new("hero-side-1-2", "Hero جانبي: صورة طويلة + صورتان", CollagePresets.CreativeHeroSide1x2, CollagePresetCategory.Creative, "Hero جانبي"),
        new("triptych-3x1", "ثلاثي طولي 3 أعمدة ملء الورقة", CollagePresets.CreativeTriptych3x1, CollagePresetCategory.Creative, "ثلاثي 1×3"),
        new("magazine-1-3", "مجلة 1 رئيسية + 3 سفلية", CollagePresets.CreativeMagazine1Plus3, CollagePresetCategory.Creative, "مجلة 1+3"),
        new("film-1x4-fit", "شريط أفلام 1×4 ملء الورقة", CollagePresets.CreativeFilmStrip1x4, CollagePresetCategory.Creative, "شريط 1×4"),
        new("mosaic-center-5", "فسيفساء 5 صور بمركز بارز", CollagePresets.CreativeCenterMosaic5, CollagePresetCategory.Creative, "فسيفساء 5"),
        new("grid-2x3-fit", "شبكة 3×2 ملء الورقة (6 صور)", CollagePresets.CreativeGrid2x3Fit, CollagePresetCategory.Creative, "3×2"),
        new("editorial-6", "ألبوم تحريري 6 صور", CollagePresets.CreativeEditorialShowcase6, CollagePresetCategory.Creative, "تحريري 6"),
        new("id-35x45", "جواز سفر 35×45 (3×2)", CollagePresets.IdPassport35x45, CollagePresetCategory.Identity, "جواز 35×45"),
        new("id-40x60", "هوية رسمية 40×60 مم (2×2)", CollagePresets.IdOfficial40x60, CollagePresetCategory.Identity, "هوية 40×60"),
        new("id-30x40", "صورة هوية عربية 30×40 مم (3×3)", CollagePresets.IdArab30x40, CollagePresetCategory.Identity, "هوية 30×40"),
        new("visa-50x50", "تأشيرة مربعة 50×50 مم (2×1)", CollagePresets.VisaSquare50x50, CollagePresetCategory.Identity, "تأشيرة 50×50"),
        new("cr80-front-back", "CR80 وجه/ظهر 85.6×54", CollagePresets.IdCardFrontBackCr80, CollagePresetCategory.Identity, "CR80 وجهين"),
        new("wallet-60x90", "صور محفظة 60×90 مم (2×2)", CollagePresets.WalletPhotos60x90, CollagePresetCategory.Identity, "محفظة 60×90"),
        new("mixed-identity", "هوية مختلط 40×60 + 30×40", CollagePresets.MixedIdentitySheet, CollagePresetCategory.Identity, "هوية مختلط"),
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

    public IReadOnlyList<string> AvailableFontFamilies { get; } =
    [
        "Cairo",
        "Tajawal",
        "IBM Plex Sans Arabic",
    ];

    [ObservableProperty]
    private Color _selectedTextColor = Colors.Black;

    [ObservableProperty]
    private double _selectedTextFontSizePt = 24.0;

    [ObservableProperty]
    private string _selectedTextFontFamily = "Cairo";

    [ObservableProperty]
    private Color _selectedShapeFillColor = Color.FromRgb(11, 92, 171);

    [ObservableProperty]
    private double _selectedShapeOpacityPercent = 100.0;

    [ObservableProperty]
    private Color _selectedSvgTintColor = Color.FromRgb(11, 92, 171);

    [ObservableProperty]
    private PaperPresetOption? _selectedPaperPreset;

    [ObservableProperty]
    private double _pageWidthInputMm = 210.0;

    [ObservableProperty]
    private double _pageHeightInputMm = 297.0;

    [ObservableProperty]
    private double _pageBleedInputMm;

    [ObservableProperty]
    private CollagePresetOption? _selectedCollagePresetOption;

    [ObservableProperty]
    private CollageSizingModeOption? _selectedCollageSizingOption;

    [ObservableProperty]
    private GridAlignmentOption? _selectedCollageAlignmentOption;

    [ObservableProperty]
    private double _collageCellWidthInputMm = 40.0;

    [ObservableProperty]
    private double _collageCellHeightInputMm = 60.0;

    [ObservableProperty]
    private int _collageRowsInput = 2;

    [ObservableProperty]
    private int _collageColumnsInput = 2;

    [ObservableProperty]
    private double _collageGapInputMm = 4.0;

    [ObservableProperty]
    private double _collageGapYInputMm = 4.0;

    [ObservableProperty]
    private bool _isCollageGapLinked = true;

    [ObservableProperty]
    private double _collageMarginInputMm = 6.0;

    [ObservableProperty]
    private bool _collageShowPrintCutGuides;

    [ObservableProperty]
    private double _collageSlotCornerRadiusMm;

    [ObservableProperty]
    private double _collageSlotBorderWidthMm;

    [ObservableProperty]
    private Color _collageSlotBorderColor = Color.FromRgb(15, 23, 42);

    [ObservableProperty]
    private bool _collageSlotHasBackground;

    [ObservableProperty]
    private Color _collageSlotBackgroundColor = Colors.White;

    [ObservableProperty]
    private bool _collageSlotHasShadow;

    [ObservableProperty]
    private double _collageSlotRotationDeg;

    [ObservableProperty]
    private double _collageSlotOpacityPercent = 100.0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCreativePresetCategorySelected), nameof(IsIdentityPresetCategorySelected), nameof(FilteredCollagePresetOptions))]
    private CollagePresetCategory _selectedCollagePresetCategory = CollagePresetCategory.Creative;

    [ObservableProperty]
    private double _selectedSlotWidthPercent = 50.0;

    [ObservableProperty]
    private double _selectedSlotWidthMinPercent = 10.0;

    [ObservableProperty]
    private double _selectedSlotWidthMaxPercent = 90.0;

    [ObservableProperty]
    private bool _canResizeSelectedSlotWidth;

    [ObservableProperty]
    private double _selectedSlotHeightPercent = 50.0;

    [ObservableProperty]
    private double _selectedSlotHeightMinPercent = 10.0;

    [ObservableProperty]
    private double _selectedSlotHeightMaxPercent = 90.0;

    [ObservableProperty]
    private bool _canResizeSelectedSlotHeight;

    [ObservableProperty]
    private bool _canMergeSlotRight;

    [ObservableProperty]
    private bool _canMergeSlotLeft;

    [ObservableProperty]
    private bool _canMergeSlotDown;

    [ObservableProperty]
    private bool _canMergeSlotUp;

    [ObservableProperty]
    private bool _canDeleteSelectedSlot;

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
            return $"{sizeLabel} · {filled}/{total} ممتلئة";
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
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        DispatchToUi(() => ToastRequested?.Invoke(title, message, type));
    }

    partial void OnFilterBrightnessChanged(double value)
    {
        OnPropertyChanged(nameof(FilterBrightnessLabel));
        if (!_isSyncingInspectorFields && IsPhotoToolsVisible)
        {
            ApplyImageFiltersInternal("image.filter.live");
        }
    }

    partial void OnFilterContrastChanged(double value)
    {
        OnPropertyChanged(nameof(FilterContrastLabel));
        if (!_isSyncingInspectorFields && IsPhotoToolsVisible)
        {
            ApplyImageFiltersInternal("image.filter.live");
        }
    }

    partial void OnFilterSaturationChanged(double value)
    {
        OnPropertyChanged(nameof(FilterSaturationLabel));
        if (!_isSyncingInspectorFields && IsPhotoToolsVisible)
        {
            ApplyImageFiltersInternal("image.filter.live");
        }
    }

    partial void OnFilterTemperatureChanged(double value)
    {
        OnPropertyChanged(nameof(FilterTemperatureLabel));
        if (!_isSyncingInspectorFields && IsPhotoToolsVisible)
        {
            ApplyImageFiltersInternal("image.filter.live");
        }
    }

    partial void OnFilterSharpenChanged(double value)
    {
        OnPropertyChanged(nameof(FilterSharpenLabel));
        if (!_isSyncingInspectorFields && IsPhotoToolsVisible)
        {
            ApplyImageFiltersInternal("image.filter.live");
        }
    }

    partial void OnFilterBlurPxChanged(double value)
    {
        OnPropertyChanged(nameof(FilterBlurLabel));
        if (!_isSyncingInspectorFields && IsPhotoToolsVisible)
        {
            ApplyImageFiltersInternal("image.filter.live");
        }
    }

    partial void OnSelectedCollagePresetOptionChanged(CollagePresetOption? value)
    {
        if (_isSyncingInspectorFields || value is null || !IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand($"تطبيق قالب الكولاج: {value.TitleAr}", doc => CollageOperations.EnableOrUpdateCollageSpec(doc, value.Spec));
        StatusMessage = $"تم تطبيق قالب {value.TitleAr}";
    }

    partial void OnSelectedCollageSizingOptionChanged(CollageSizingModeOption? value)
    {
        OnPropertyChanged(nameof(IsCollageFixedPhysicalSizing));
        if (_isSyncingInspectorFields || value is null || !IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand(
            "تغيير نمط مقاس الكولاج",
            doc => CollageOperations.UpdateCollageLayoutStyle(doc, sizingMode: value.Mode),
            coalesceKey: "collage.sizingMode");
    }

    partial void OnSelectedCollageAlignmentOptionChanged(GridAlignmentOption? value)
    {
        if (_isSyncingInspectorFields || value is null || !IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand(
            "محاذاة شبكة الكولاج",
            doc => CollageOperations.UpdateCollageLayoutStyle(doc, alignment: value.Alignment),
            coalesceKey: "collage.alignment");
    }

    partial void OnCollageGapInputMmChanged(double value)
    {
        if (_isSyncingInspectorFields)
        {
            return;
        }

        if (IsCollageGapLinked)
        {
            _isSyncingInspectorFields = true;
            try
            {
                CollageGapYInputMm = value;
            }
            finally
            {
                _isSyncingInspectorFields = false;
            }
        }

        if (IsCollageMode)
        {
            double gx = Math.Clamp(value, 0.0, 25.0);
            double? gy = IsCollageGapLinked ? gx : null;
            _session.ApplyCommand(
                "تعديل فجوة الكولاج",
                doc => CollageOperations.UpdateCollageLayoutStyle(doc, gapXMm: gx, gapYMm: gy),
                coalesceKey: "collage.gap");
        }
    }

    partial void OnCollageGapYInputMmChanged(double value)
    {
        if (_isSyncingInspectorFields || !IsCollageMode || IsCollageGapLinked)
        {
            return;
        }

        double gy = Math.Clamp(value, 0.0, 25.0);
        _session.ApplyCommand(
            "تعديل الفجوة الرأسية",
            doc => CollageOperations.UpdateCollageLayoutStyle(doc, gapYMm: gy),
            coalesceKey: "collage.gapY");
    }

    partial void OnCollageMarginInputMmChanged(double value)
    {
        if (_isSyncingInspectorFields || !IsCollageMode)
        {
            return;
        }

        double margin = Math.Clamp(value, 0.0, 30.0);
        _session.ApplyCommand(
            "تعديل هامش الكولاج",
            doc => CollageOperations.UpdateCollageLayoutStyle(doc, marginMm: margin),
            coalesceKey: "collage.margin");
    }

    partial void OnIsCollageGapLinkedChanged(bool value)
    {
        if (!_isSyncingInspectorFields && value)
        {
            CollageGapYInputMm = CollageGapInputMm;
            if (IsCollageMode)
            {
                double gx = Math.Clamp(CollageGapInputMm, 0.0, 25.0);
                _session.ApplyCommand(
                    "توحيد فجوات الكولاج",
                    doc => CollageOperations.UpdateCollageLayoutStyle(doc, gapXMm: gx, gapYMm: gx),
                    coalesceKey: "collage.gap");
            }
        }
    }

    partial void OnSelectedSlotWidthPercentChanged(double value)
    {
        if (_isSyncingInspectorFields || !CanResizeSelectedSlotWidth || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _syncedSlotWidthPercent = value;
        _session.ApplyCommand(
            "تعديل عرض الخلية",
            doc => CollageOperations.ResizeSlotProportion(doc, sid, CollageSplitAxis.Vertical, value),
            coalesceKey: $"slot.size.w:{sid.Value}");
    }

    partial void OnSelectedSlotHeightPercentChanged(double value)
    {
        if (_isSyncingInspectorFields || !CanResizeSelectedSlotHeight || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _syncedSlotHeightPercent = value;
        _session.ApplyCommand(
            "تعديل ارتفاع الخلية",
            doc => CollageOperations.ResizeSlotProportion(doc, sid, CollageSplitAxis.Horizontal, value),
            coalesceKey: $"slot.size.h:{sid.Value}");
    }

    partial void OnCollageShowPrintCutGuidesChanged(bool value)
    {
        if (_isSyncingInspectorFields || !IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand(
            value ? "إظهار علامات القص" : "إخفاء علامات القص",
            doc => CollageOperations.SetPrintCutGuides(doc, value));
    }

    partial void OnCollageSlotCornerRadiusMmChanged(double value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        double corner = Math.Clamp(value, 0.0, 25.0);
        _syncedSlotCornerRadiusMm = corner;
        _session.ApplyCommand(
            "تدوير زوايا الخانة",
            doc => CollageOperations.SetSlotStyle(doc, sid, cornerRadiusMm: corner),
            coalesceKey: $"slot.corner:{sid.Value}");
    }

    partial void OnCollageSlotBorderWidthMmChanged(double value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        double borderWidth = Math.Clamp(value, 0.0, 10.0);
        StrokeSpec? border = borderWidth > 0.05
            ? new StrokeSpec(ToColorRgba(CollageSlotBorderColor), borderWidth)
            : null;
        _syncedSlotBorder = border;
        _session.ApplyCommand(
            "سمك إطار الخانة",
            doc => CollageOperations.SetSlotBorder(doc, sid, border),
            coalesceKey: $"slot.border.width:{sid.Value}");
    }

    partial void OnCollageSlotBorderColorChanged(Color value)
    {
        if (_isSyncingInspectorFields ||
            _session.SelectedCollageSlotId is not { } sid ||
            CollageSlotBorderWidthMm <= 0.0)
        {
            return;
        }

        var border = new StrokeSpec(ToColorRgba(value), Math.Clamp(CollageSlotBorderWidthMm, 0.1, 10.0));
        _session.ApplyCommand(
            "تغيير لون إطار الخانة",
            doc => CollageOperations.SetSlotBorder(doc, sid, border),
            coalesceKey: "slot.border.color");
    }

    partial void OnCollageSlotHasBackgroundChanged(bool value) =>
        ApplyLiveSlotBackground(coalesceKey: null);

    partial void OnCollageSlotBackgroundColorChanged(Color value)
    {
        if (!_isSyncingInspectorFields && _session.SelectedCollageSlotId is not null)
        {
            if (!CollageSlotHasBackground)
            {
                CollageSlotHasBackground = true;
            }
            else
            {
                ApplyLiveSlotBackground("slot.bg.color");
            }
        }
    }

    partial void OnCollageSlotHasShadowChanged(bool value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        ShadowSpec? shadow = value ? new ShadowSpec(new ColorRgba(15, 23, 42, 72), 0.7, 1.3, 2.4) : null;
        _session.ApplyCommand(
            value ? "إضافة ظل لخانة الكولاج" : "إزالة ظل خانة الكولاج",
            doc => CollageOperations.SetSlotStyle(doc, sid, shadow: shadow, updateShadow: true));
    }

    partial void OnCollageSlotRotationDegChanged(double value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _session.ApplyCommand(
            "تدوير دقيق لصورة الخانة",
            doc => CollageOperations.TransformSlotContent(doc, sid, rotationDeg: value),
            coalesceKey: "slot.rotation");
    }

    partial void OnCollageSlotOpacityPercentChanged(double value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        double opacity = Math.Clamp(value / 100.0, 0.0, 1.0);
        _session.ApplyCommand(
            "شفافية صورة الخانة",
            doc => CollageOperations.TransformSlotContent(doc, sid, opacity: opacity),
            coalesceKey: "slot.opacity");
    }

    private void ApplyLiveSlotBackground(string? coalesceKey)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        ColorRgba? bg = CollageSlotHasBackground ? ToColorRgba(CollageSlotBackgroundColor) : null;
        _session.ApplyCommand(
            CollageSlotHasBackground ? "تلوين خلفية خانة الكولاج" : "إلغاء خلفية خانة الكولاج",
            doc => CollageOperations.SetSlotStyle(doc, sid, backgroundColor: bg, updateBackground: true),
            coalesceKey: coalesceKey);
    }

    partial void OnSelectedPaperPresetChanged(PaperPresetOption? value)
    {
        if (_isSyncingInspectorFields || value is null)
        {
            return;
        }

        PageWidthInputMm = value.WidthMm;
        PageHeightInputMm = value.HeightMm;
        ApplyPageGeometry();
    }

    partial void OnSelectedTextColorChanged(Color value) =>
        EditSelectedText("تغيير لون النص", nameof(SelectedTextColor),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, color: ToColorRgba(value)));

    partial void OnSelectedShapeFillColorChanged(Color value)
    {
        if (!_isSyncingInspectorFields && SelectedNodes.Count == 1 && SelectedNodes[0] is ShapeNode shape)
        {
            var rgba = ToColorRgba(value);
            _session.ApplyCommand("تغيير لون الشكل", doc =>
                FreeformSceneOperations.UpdateShapeNodeStyle(doc, shape.Id, fillColor: rgba), coalesceKey: "shape.fill");
        }
    }

    partial void OnSelectedSvgTintColorChanged(Color value)
    {
        if (!_isSyncingInspectorFields && SelectedNodes.Count == 1 && SelectedNodes[0] is SvgNode svg)
        {
            var rgba = ToColorRgba(value);
            _session.ApplyCommand("تلوين الشعار", doc =>
                FreeformSceneOperations.SetSvgTint(doc, svg.Id, rgba), coalesceKey: "svg.tint");
        }
    }

    [RelayCommand]
    private void ApplySelectedShapeStyle()
    {
        if (SelectedNodes.Count != 1 || SelectedNodes[0] is not ShapeNode shape)
        {
            return;
        }

        ColorRgba fillRgba = ToColorRgba(SelectedShapeFillColor);
        ColorRgba strokeRgba = ToColorRgba(SelectedShapeStrokeColor);
        double opacity = Math.Clamp(SelectedShapeOpacityPercent / 100.0, 0.05, 1.0);
        double strokeW = Math.Clamp(SelectedShapeStrokeWidthMm, 0.0, 20.0);
        _session.ApplyCommand("تعديل نمط الشكل", doc =>
            FreeformSceneOperations.UpdateShapeNodeStyle(
                doc,
                shape.Id,
                fillColor: fillRgba,
                strokeColor: strokeRgba,
                opacity: opacity,
                strokeWidthMm: strokeW));
        StatusMessage = "تم تحديث نمط الشكل";
    }

    [RelayCommand]
    private void ClearSvgTint()
    {
        if (SelectedNodes.Count != 1 || SelectedNodes[0] is not SvgNode svg)
        {
            return;
        }

        _session.ApplyCommand("إزالة تلوين الشعار", doc => FreeformSceneOperations.SetSvgTint(doc, svg.Id, null));
        StatusMessage = "استُعيدت ألوان الشعار";
    }

    [RelayCommand]
    private void ApplyPageGeometry()
    {
        double w = Math.Clamp(PageWidthInputMm, 10.0, 2000.0);
        double h = Math.Clamp(PageHeightInputMm, 10.0, 2000.0);
        double bleed = Math.Clamp(PageBleedInputMm, 0.0, 25.0);

        _session.ApplyCommand("تغيير مقاس الورقة والنزيف", doc =>
        {
            ZiwaDocument updated = MultiPageOperations.SyncPaperAndBleedAcrossAllPages(
                doc,
                w,
                h,
                bleed,
                doc.ActivePage.SafeMarginMm);

            if (updated.ActivePage.CollageLayout is { } layout)
            {
                updated = CollageOperations.EnableOrUpdateCollageSpec(updated, layout.Spec);
            }

            return updated;
        });

        StatusMessage = $"مقاس الورقة: {w:0.#}×{h:0.#} مم";
        ShowToast("مقاس الورقة", StatusMessage, NotificationType.Success);
    }

    [RelayCommand]
    private void ApplyCollageGridAdjustments()
    {
        if (ActivePage.CollageLayout is not { } layout)
        {
            return;
        }

        int rows = Math.Clamp(CollageRowsInput, 1, 12);
        int cols = Math.Clamp(CollageColumnsInput, 1, 12);
        double cellW = Math.Clamp(CollageCellWidthInputMm, 10.0, 250.0);
        double cellH = Math.Clamp(CollageCellHeightInputMm, 10.0, 250.0);
        double gapX = Math.Clamp(CollageGapInputMm, 0.0, 25.0);
        double gapY = IsCollageGapLinked ? gapX : Math.Clamp(CollageGapYInputMm, 0.0, 25.0);
        double margin = Math.Clamp(CollageMarginInputMm, 0.0, 30.0);
        CollageSizingMode sizing = SelectedCollageSizingOption?.Mode ?? CollageSizingMode.FixedPhysicalCellMm;
        GridAlignment9 alignment = SelectedCollageAlignmentOption?.Alignment ?? GridAlignment9.MiddleCenter;

        CollageGridSpec nextSpec = layout.Spec with
        {
            PresetId = "custom",
            SizingMode = sizing,
            Rows = rows,
            Columns = cols,
            CellWidthMm = cellW,
            CellHeightMm = cellH,
            GapXMm = gapX,
            GapYMm = gapY,
            MarginMm = margin,
            Alignment = alignment,
            MixedBands = default,
            CustomCells = default,
            ShowPrintCutGuides = CollageShowPrintCutGuides,
        };

        _session.ApplyCommand("تعديل شبكة الكولاج", doc => CollageOperations.EnableOrUpdateCollageSpec(doc, nextSpec));
        StatusMessage = $"تم تحديث شبكة الكولاج ({rows}×{cols})";
    }

    [RelayCommand]
    private void SelectCreativePresetsCategory() => SelectedCollagePresetCategory = CollagePresetCategory.Creative;

    [RelayCommand]
    private void SelectIdentityPresetsCategory() => SelectedCollagePresetCategory = CollagePresetCategory.Identity;

    [RelayCommand]
    private void ApplyCollagePreset(CollagePresetOption? option)
    {
        if (option is null)
        {
            return;
        }

        SelectedCollagePresetOption = option;
        if (!IsCollageMode)
        {
            EnableCollageOnPage();
        }
    }

    [RelayCommand]
    private void IncrementCollageRows() => AdjustCollageUniformGrid(rowsDelta: 1, colsDelta: 0);

    [RelayCommand]
    private void DecrementCollageRows() => AdjustCollageUniformGrid(rowsDelta: -1, colsDelta: 0);

    [RelayCommand]
    private void IncrementCollageColumns() => AdjustCollageUniformGrid(rowsDelta: 0, colsDelta: 1);

    [RelayCommand]
    private void DecrementCollageColumns() => AdjustCollageUniformGrid(rowsDelta: 0, colsDelta: -1);

    private void AdjustCollageUniformGrid(int rowsDelta, int colsDelta)
    {
        if (ActivePage.CollageLayout is not { } layout)
        {
            return;
        }

        int nextRows = Math.Clamp(CollageRowsInput + rowsDelta, 1, 12);
        int nextCols = Math.Clamp(CollageColumnsInput + colsDelta, 1, 12);
        if (nextRows == layout.Spec.Rows && nextCols == layout.Spec.Columns &&
            layout.Spec.CustomCells.IsDefaultOrEmpty && layout.Spec.MixedBands.IsDefaultOrEmpty)
        {
            return;
        }

        CollageRowsInput = nextRows;
        CollageColumnsInput = nextCols;
        ApplyCollageGridAdjustments();
    }

    [RelayCommand]
    private void SetCollageAlignment(string? alignmentName)
    {
        if (!IsCollageMode || string.IsNullOrWhiteSpace(alignmentName) ||
            !Enum.TryParse<GridAlignment9>(alignmentName, ignoreCase: true, out GridAlignment9 parsed))
        {
            return;
        }

        _session.ApplyCommand(
            "محاذاة شبكة الكولاج",
            doc => CollageOperations.UpdateCollageLayoutStyle(doc, alignment: parsed),
            coalesceKey: "collage.alignment");
    }

    [RelayCommand]
    private void SplitSelectedSlotVertical() => SplitSelectedSlotCore(CollageSplitAxis.Vertical);

    [RelayCommand]
    private void SplitSelectedSlotHorizontal() => SplitSelectedSlotCore(CollageSplitAxis.Horizontal);

    private void SplitSelectedSlotCore(CollageSplitAxis axis)
    {
        if (!CanSplitSelectedSlot || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        SlotId? createdId = null;
        string desc = axis == CollageSplitAxis.Vertical ? "تقسيم الخلية عمودياً" : "تقسيم الخلية أفقياً";
        if (_session.ApplyCommand(desc, doc => CollageOperations.SplitSlot(doc, sid, axis, out createdId)))
        {
            StatusMessage = desc;
        }
    }

    [RelayCommand]
    private void MergeSelectedSlotRight() => MergeSelectedSlotCore(CollageMergeDirection.Right);

    [RelayCommand]
    private void MergeSelectedSlotLeft() => MergeSelectedSlotCore(CollageMergeDirection.Left);

    [RelayCommand]
    private void MergeSelectedSlotDown() => MergeSelectedSlotCore(CollageMergeDirection.Down);

    [RelayCommand]
    private void MergeSelectedSlotUp() => MergeSelectedSlotCore(CollageMergeDirection.Up);

    private void MergeSelectedSlotCore(CollageMergeDirection direction)
    {
        if (!IsCollageMode || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        if (_session.ApplyCommand("دمج خلايا الكولاج", doc => CollageOperations.MergeSlotWithNeighbor(doc, sid, direction)))
        {
            _session.SelectCollageSlot(sid);
            StatusMessage = "دُمجت الخلية مع جارتها";
        }
    }

    [RelayCommand]
    private void DeleteSelectedSlot()
    {
        if (!CanDeleteSelectedSlot || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        if (_session.ApplyCommand("حذف خلية من الكولاج", doc => CollageOperations.DeleteSlot(doc, sid)))
        {
            StatusMessage = "حُذفت الخلية وتوسّعت جارتها";
        }
    }

    [RelayCommand]
    private void EqualizeCollageCells()
    {
        if (!CanEditCollageStructure)
        {
            return;
        }

        if (_session.ApplyCommand("توزيع متساوٍ للخلايا", CollageOperations.EqualizeCollageCells))
        {
            StatusMessage = "وُزّعت الخلايا بالتساوي";
        }
    }

    [RelayCommand]
    private void MirrorCollageHorizontal()
    {
        if (!CanEditCollageStructure)
        {
            return;
        }

        if (_session.ApplyCommand("قلب تخطيط الكولاج أفقياً", doc => CollageOperations.MirrorCollageLayout(doc, horizontal: true)))
        {
            StatusMessage = "قُلب التخطيط أفقياً";
        }
    }

    [RelayCommand]
    private void MirrorCollageVertical()
    {
        if (!CanEditCollageStructure)
        {
            return;
        }

        if (_session.ApplyCommand("قلب تخطيط الكولاج رأسياً", doc => CollageOperations.MirrorCollageLayout(doc, horizontal: false)))
        {
            StatusMessage = "قُلب التخطيط رأسياً";
        }
    }

    [RelayCommand]
    private void CompactCollageSlots()
    {
        if (!CanCompactCollageSlots)
        {
            return;
        }

        if (_session.ApplyCommand("ضغط الفراغات بين الصور", CollageOperations.CompactFilledSlots))
        {
            StatusMessage = "ضُغطت الفراغات بين الصور";
        }
    }

    [RelayCommand]
    private void ShiftCollageSlotsForward()
    {
        if (!CanShuffleCollage)
        {
            return;
        }

        if (_session.ApplyCommand("إزاحة صور الكولاج", doc => CollageOperations.ShiftFilledSlots(doc, 1)))
        {
            StatusMessage = "أُزيحت الصور خطوة للأمام";
        }
    }

    [RelayCommand]
    private void ShiftCollageSlotsBackward()
    {
        if (!CanShuffleCollage)
        {
            return;
        }

        if (_session.ApplyCommand("إزاحة صور الكولاج للخلف", doc => CollageOperations.ShiftFilledSlots(doc, -1)))
        {
            StatusMessage = "أُزيحت الصور خطوة للخلف";
        }
    }

    [RelayCommand]
    private void SmartFitCollageLayout()
    {
        if (!IsCollageMode)
        {
            return;
        }

        if (_session.ApplyCommand("توزيع ذكي حسب عدد الصور", CollageOperations.SmartFitLayoutForPhotoCount))
        {
            StatusMessage = "ضُبط التخطيط تلقائياً حسب الصور";
        }
    }

    [RelayCommand]
    private void EnableCollageOnPage()
    {
        if (IsCollageMode)
        {
            return;
        }

        CollageGridSpec spec = SelectedCollagePresetOption?.Spec ?? CollagePresets.IdOfficial40x60;
        _session.ApplyCommand("تفعيل شبكة الكولاج", doc => CollageOperations.EnableOrUpdateCollageSpec(doc, spec));
        StatusMessage = "فُعّلت شبكة الكولاج";
    }

    [RelayCommand]
    private void DisableCollageGrid()
    {
        if (!IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand("إلغاء شبكة الكولاج", CollageOperations.DisableCollageGrid);
        StatusMessage = "أُزيلت شبكة الكولاج";
    }

    [RelayCommand]
    private void ToggleCollageMode()
    {
        if (IsCollageMode)
        {
            DisableCollageGrid();
        }
        else
        {
            EnableCollageOnPage();
        }
    }

    [RelayCommand]
    private void ConvertCollageToFreeform()
    {
        if (!CanConvertOrShuffleCollage)
        {
            return;
        }

        System.Collections.Immutable.ImmutableArray<NodeId> created = [];
        if (_session.ApplyCommand("تحويل الكولاج لعناصر حرة", doc => CollageOperations.ConvertCollageToFreeformNodes(doc, out created)))
        {
            if (!created.IsDefaultOrEmpty)
            {
                _session.SetSelection(created);
            }

            StatusMessage = $"حُوّلت {created.Length} خانات لعناصر حرة";
        }
    }

    [RelayCommand]
    private void AutoPackCollageSheet()
    {
        if (!IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand("أقصى تعبئة تلقائية للورقة", doc => CollageOperations.AutoPackMaxCellsOnSheet(doc));
        if (ActivePage.CollageLayout is { } layout)
        {
            StatusMessage = $"أقصى تعبئة: {layout.Spec.Rows}×{layout.Spec.Columns} ({layout.Slots.Length} خانات)";
        }
    }

    [RelayCommand]
    private void TransposeCollageGrid()
    {
        if (!IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand("تبديل صفوف وأعمدة الكولاج", CollageOperations.TransposeGrid);
        StatusMessage = "عُكست صفوف وأعمدة الشبكة";
    }

    [RelayCommand]
    private void ApplyCollageSpecToAllPages()
    {
        if (ActivePage.CollageLayout is not { } layout)
        {
            return;
        }

        CollageGridSpec spec = layout.Spec;
        _session.ApplyCommand(
            "تطبيق الشبكة الكل",
            doc => CollageOperations.ApplyCollageSpecToAllPages(doc, spec));
        StatusMessage = $"طُبّقت الشبكة ({Document.Pages.Length} صفحات)";
    }

    [RelayCommand]
    private void ResetAllSlotTransforms()
    {
        if (!IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand("إعادة ضبط الخانات", CollageOperations.ResetAllSlotsTransformAndCrop);
        StatusMessage = "أُعيد ضبط كل الخانات";
    }

    [RelayCommand]
    private void ShuffleCollageSlots()
    {
        if (!CanShuffleCollage)
        {
            return;
        }

        int seed = _collageShuffleCounter++;
        _session.ApplyCommand("خلط ترتيب صور الكولاج", doc => CollageOperations.ShuffleFilledSlots(doc, seed));
        StatusMessage = "خُلطت صور الشيت";
    }

    [RelayCommand]
    private void SyncSelectedSlotToSheet()
    {
        if (!IsCollageMode || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _session.ApplyCommand("تعميم إعدادات ومظهر الخانة", doc => CollageOperations.SyncSlotSettingsToAll(doc, sid));
        StatusMessage = "عُمّمت تعديلات الخانة";
    }

    [RelayCommand]
    private void SetSelectedSlotCoverMode() => SetSelectedSlotFitMode(CollageFitMode.Cover);

    [RelayCommand]
    private void SetSelectedSlotContainMode() => SetSelectedSlotFitMode(CollageFitMode.Contain);

    private void SetSelectedSlotFitMode(CollageFitMode fitMode)
    {
        if (_session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        string label = fitMode == CollageFitMode.Contain ? "احتواء كامل" : "ملء الخانة";
        _session.ApplyCommand(label, doc => CollageOperations.SetSlotStyle(doc, sid, fitMode: fitMode));
        StatusMessage = label;
    }

    [RelayCommand]
    private void SetSlotPresetWhiteBg() => ApplySlotPresetBackground(ColorRgba.White, "خلفية بيضاء للهوية");

    [RelayCommand]
    private void SetSlotPresetBlueBg() => ApplySlotPresetBackground(new ColorRgba(24, 90, 189, 255), "خلفية زرقاء رسمية");

    [RelayCommand]
    private void SetSlotPresetSkyBg() => ApplySlotPresetBackground(new ColorRgba(214, 236, 255, 255), "خلفية سماوية ناعمة");

    [RelayCommand]
    private void SetSlotPresetClearBg() => ApplySlotPresetBackground(null, "إزالة خلفية الخانة");

    private void ApplySlotPresetBackground(ColorRgba? color, string descriptionAr)
    {
        if (_session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _session.ApplyCommand(descriptionAr, doc =>
            CollageOperations.SetSlotStyle(doc, sid, backgroundColor: color, updateBackground: true));
        StatusMessage = descriptionAr;
    }

    [RelayCommand]
    private void DistributePendingAcrossPages()
    {
        if (!HasPendingCollageAssets)
        {
            return;
        }

        _session.ApplyCommand("توزيع الصور الفائضة", CollageOperations.DistributePendingAcrossPages);
        StatusMessage = $"وُزّعت الصور على {Document.Pages.Length} صفحات";
    }

    [RelayCommand]
    private void ClearPendingCollageAssets()
    {
        if (!HasPendingCollageAssets)
        {
            return;
        }

        _session.ApplyCommand("مسح قائمة انتظار الكولاج", CollageOperations.ClearPendingAssets);
        StatusMessage = "فُرّغت قائمة الانتظار";
    }

    [RelayCommand]
    private void ApplyMaskToAllSlots()
    {
        if (!IsCollageMode || ActivePage.CollageLayout is not { Slots.IsDefaultOrEmpty: false } layout)
        {
            return;
        }

        SlotId targetId = _session.SelectedCollageSlotId ?? layout.Slots[0].Id;
        double corner = Math.Clamp(CollageSlotCornerRadiusMm, 0.0, 25.0);
        _session.ApplyCommand(
            "تعميم القناع",
            doc => CollageOperations.SetSlotMask(doc, targetId, SelectedImageMask, corner, applyToAllSlots: true));
        StatusMessage = "طُبّق القناع على الكل";
    }

    [RelayCommand]
    private void ApplySlotStyle() => ApplySlotStyleCore(applyToAllSlots: false);

    [RelayCommand]
    private void ApplySlotStyleToAll() => ApplySlotStyleCore(applyToAllSlots: true);

    private void ApplySlotStyleCore(bool applyToAllSlots)
    {
        if (!IsCollageMode || ActivePage.CollageLayout is not { Slots.IsDefaultOrEmpty: false } layout)
        {
            return;
        }

        SlotId? targetId = _session.SelectedCollageSlotId ?? (applyToAllSlots ? layout.Slots[0].Id : null);
        if (targetId is not { } sid)
        {
            return;
        }

        double corner = Math.Clamp(CollageSlotCornerRadiusMm, 0.0, 25.0);
        double borderWidth = Math.Clamp(CollageSlotBorderWidthMm, 0.0, 10.0);
        StrokeSpec? border = borderWidth > 0.05
            ? new StrokeSpec(ToColorRgba(CollageSlotBorderColor), borderWidth)
            : null;
        ColorRgba? bgColor = CollageSlotHasBackground ? ToColorRgba(CollageSlotBackgroundColor) : null;
        ShadowSpec? shadow = CollageSlotHasShadow
            ? new ShadowSpec(new ColorRgba(15, 23, 42, 72), 0.7, 1.3, 2.4)
            : null;

        string label = applyToAllSlots ? "تعميم الإطار" : "تعديل إطار وزوايا الخانة";
        _session.ApplyCommand(label, doc =>
            CollageOperations.SetSlotStyle(
                doc,
                sid,
                mask: SelectedImageMask,
                cornerRadiusMm: corner,
                border: border,
                updateBorder: true,
                backgroundColor: bgColor,
                updateBackground: true,
                shadow: shadow,
                updateShadow: true,
                applyToAllSlots: applyToAllSlots));
        StatusMessage = applyToAllSlots ? "عُمّم الإطار على الكل" : "حُدّث إطار الخانة";
    }

    [RelayCommand]
    private void FillAllSlotsWithSelectedSlot()
    {
        if (!IsCollageMode || SelectedCollageSlot?.AssignedAssetId is not { IsEmpty: false } asset)
        {
            return;
        }

        _session.ApplyCommand(
            "تكرار صورة الخانة",
            doc => CollageOperations.SetAutoRepeatMode(doc, enabled: true, seedAsset: asset));
        StatusMessage = "عُمّمت الصورة على الكل";
    }

    [RelayCommand]
    private void ClearSelectedSlot()
    {
        if (_session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("تفريغ خانة الكولاج", doc => CollageOperations.ClearSlot(doc, sid));
            StatusMessage = "تم تفريغ خانة الكولاج";
        }
    }

    [RelayCommand]
    private void ClearAllCollageSlots()
    {
        if (!IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand("تفريغ جميع خانات الكولاج", CollageOperations.ClearAllSlots);
        StatusMessage = "فُرّغت خانات الكولاج";
    }

    [RelayCommand]
    private void ResetSelectedSlotTransform()
    {
        if (_session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("إعادة ضبط تأطير الخانة", doc => CollageOperations.ResetSlotTransformAndCrop(doc, sid));
            StatusMessage = "أُعيد ضبط تأطير الخانة";
        }
    }

    [RelayCommand]
    private void AutoDistributePendingCollageAssets()
    {
        if (!HasPendingCollageAssets)
        {
            return;
        }

        _session.ApplyCommand("توزيع الصور المنتظرة", CollageOperations.AutoDistributePendingToSlots);
        StatusMessage = "وُزّعت الصور المنتظرة";
    }

    private void SyncInspectorPolishFields()
    {
        _isSyncingInspectorFields = true;
        try
        {
            PageWidthInputMm = ActivePage.WidthMm;
            PageHeightInputMm = ActivePage.HeightMm;
            PageBleedInputMm = ActivePage.BleedMm;
            SelectedPaperPreset = AvailablePaperPresets.FirstOrDefault(p =>
                Math.Abs(p.WidthMm - ActivePage.WidthMm) < 0.5 &&
                Math.Abs(p.HeightMm - ActivePage.HeightMm) < 0.5);

            if (ActivePage.CollageLayout is { } layout)
            {
                if (!Equals(_syncedCollageSpec, layout.Spec))
                {
                    CollageGridSpec? prevSpec = _syncedCollageSpec;
                    CollageGridSpec nextSpec = layout.Spec;
                    _syncedCollageSpec = nextSpec;

                    if (prevSpec is null || !string.Equals(prevSpec.PresetId, nextSpec.PresetId, StringComparison.OrdinalIgnoreCase))
                    {
                        SelectedCollagePresetOption = AvailableCollagePresetOptions.FirstOrDefault(p =>
                            string.Equals(p.PresetId, nextSpec.PresetId, StringComparison.OrdinalIgnoreCase));
                    }

                    if (prevSpec is null || prevSpec.SizingMode != nextSpec.SizingMode)
                    {
                        SelectedCollageSizingOption = AvailableCollageSizingOptions.FirstOrDefault(s => s.Mode == nextSpec.SizingMode)
                            ?? AvailableCollageSizingOptions[0];
                    }

                    if (prevSpec is null || prevSpec.Alignment != nextSpec.Alignment)
                    {
                        SelectedCollageAlignmentOption = AvailableCollageAlignmentOptions.FirstOrDefault(a => a.Alignment == nextSpec.Alignment)
                            ?? AvailableCollageAlignmentOptions[0];
                    }

                    if (prevSpec is null || Math.Abs(prevSpec.CellWidthMm - nextSpec.CellWidthMm) > 0.0001)
                    {
                        CollageCellWidthInputMm = Math.Round(nextSpec.CellWidthMm, 1);
                    }

                    if (prevSpec is null || Math.Abs(prevSpec.CellHeightMm - nextSpec.CellHeightMm) > 0.0001)
                    {
                        CollageCellHeightInputMm = Math.Round(nextSpec.CellHeightMm, 1);
                    }

                    if (prevSpec is null || prevSpec.Rows != nextSpec.Rows)
                    {
                        CollageRowsInput = nextSpec.Rows;
                    }

                    if (prevSpec is null || prevSpec.Columns != nextSpec.Columns)
                    {
                        CollageColumnsInput = nextSpec.Columns;
                    }

                    if (prevSpec is null || Math.Abs(prevSpec.GapXMm - nextSpec.GapXMm) > 0.0001)
                    {
                        CollageGapInputMm = nextSpec.GapXMm;
                    }

                    if (prevSpec is null || Math.Abs(prevSpec.GapYMm - nextSpec.GapYMm) > 0.0001)
                    {
                        CollageGapYInputMm = nextSpec.GapYMm;
                    }

                    if (prevSpec is null ||
                        Math.Abs(prevSpec.GapXMm - nextSpec.GapXMm) > 0.0001 ||
                        Math.Abs(prevSpec.GapYMm - nextSpec.GapYMm) > 0.0001)
                    {
                        IsCollageGapLinked = Math.Abs(nextSpec.GapXMm - nextSpec.GapYMm) < 0.05;
                    }

                    if (prevSpec is null || Math.Abs(prevSpec.MarginMm - nextSpec.MarginMm) > 0.0001)
                    {
                        CollageMarginInputMm = nextSpec.MarginMm;
                    }

                    if (prevSpec is null || prevSpec.ShowPrintCutGuides != nextSpec.ShowPrintCutGuides)
                    {
                        CollageShowPrintCutGuides = nextSpec.ShowPrintCutGuides;
                    }
                }

                if (SelectedCollageSlot is { } slot)
                {
                    bool slotChanged = _syncedCollageSlotId != slot.Id;
                    if (slotChanged || Math.Abs(_syncedSlotCornerRadiusMm - slot.CornerRadiusMm) > 0.0001)
                    {
                        _syncedSlotCornerRadiusMm = slot.CornerRadiusMm;
                        CollageSlotCornerRadiusMm = Math.Round(slot.CornerRadiusMm, 1);
                    }

                    if (slotChanged || !Equals(_syncedSlotBorder, slot.Border))
                    {
                        _syncedSlotBorder = slot.Border;
                        if (slot.Border is { } sb)
                        {
                            CollageSlotBorderWidthMm = Math.Round(sb.WidthMm, 1);
                            CollageSlotBorderColor = ToAvaloniaColor(sb.Color);
                        }
                        else
                        {
                            CollageSlotBorderWidthMm = 0.0;
                        }
                    }

                    if (slotChanged || Math.Abs(_syncedSlotRotationDeg - slot.RotationDeg) > 0.0001)
                    {
                        _syncedSlotRotationDeg = slot.RotationDeg;
                        CollageSlotRotationDeg = Math.Round(slot.RotationDeg, 1);
                    }

                    double slotOpacityPercent = Math.Round(slot.EffectiveOpacity * 100.0, 1);
                    if (slotChanged || Math.Abs(_syncedSlotOpacityPercent - slotOpacityPercent) > 0.0001)
                    {
                        _syncedSlotOpacityPercent = slotOpacityPercent;
                        CollageSlotOpacityPercent = slotOpacityPercent;
                    }

                    CollageSlotHasBackground = slot.BackgroundColor is { A: > 0 };
                    if (slot.BackgroundColor is { A: > 0 } bg)
                    {
                        CollageSlotBackgroundColor = ToAvaloniaColor(bg);
                    }

                    CollageSlotHasShadow = slot.Shadow is { Color.A: > 0 };

                    int slotIdx = -1;
                    for (int i = 0; i < layout.Slots.Length; i++)
                    {
                        if (layout.Slots[i].Id == slot.Id)
                        {
                            slotIdx = i;
                            break;
                        }
                    }

                    if (slotIdx >= 0)
                    {
                        CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(ActivePage.WidthMm, ActivePage.HeightMm, layout.Spec);
                        ImmutableArray<NormalizedCellSpec> cells = materialized.CustomCells;
                        CanMergeSlotRight = !CollageCellLayoutEngine.FindMergeNeighbors(cells, slotIdx, CollageMergeDirection.Right).IsDefaultOrEmpty;
                        CanMergeSlotLeft = !CollageCellLayoutEngine.FindMergeNeighbors(cells, slotIdx, CollageMergeDirection.Left).IsDefaultOrEmpty;
                        CanMergeSlotDown = !CollageCellLayoutEngine.FindMergeNeighbors(cells, slotIdx, CollageMergeDirection.Down).IsDefaultOrEmpty;
                        CanMergeSlotUp = !CollageCellLayoutEngine.FindMergeNeighbors(cells, slotIdx, CollageMergeDirection.Up).IsDefaultOrEmpty;
                        CanDeleteSelectedSlot = CollageCellLayoutEngine.CanDeleteCell(cells, slotIdx);

                        CellSizeRangeInfo wRange = CollageCellLayoutEngine.ComputeCellSizeRange(ActivePage.WidthMm, ActivePage.HeightMm, materialized, slotIdx, CollageSplitAxis.Vertical);
                        CanResizeSelectedSlotWidth = wRange.CanResize;
                        SelectedSlotWidthMinPercent = wRange.MinPercent;
                        SelectedSlotWidthMaxPercent = wRange.MaxPercent;
                        if (slotChanged || Math.Abs(_syncedSlotWidthPercent - wRange.CurrentPercent) > 0.05)
                        {
                            _syncedSlotWidthPercent = wRange.CurrentPercent;
                            SelectedSlotWidthPercent = wRange.CurrentPercent;
                        }

                        CellSizeRangeInfo hRange = CollageCellLayoutEngine.ComputeCellSizeRange(ActivePage.WidthMm, ActivePage.HeightMm, materialized, slotIdx, CollageSplitAxis.Horizontal);
                        CanResizeSelectedSlotHeight = hRange.CanResize;
                        SelectedSlotHeightMinPercent = hRange.MinPercent;
                        SelectedSlotHeightMaxPercent = hRange.MaxPercent;
                        if (slotChanged || Math.Abs(_syncedSlotHeightPercent - hRange.CurrentPercent) > 0.05)
                        {
                            _syncedSlotHeightPercent = hRange.CurrentPercent;
                            SelectedSlotHeightPercent = hRange.CurrentPercent;
                        }
                    }
                    else
                    {
                        ResetSelectedSlotStructureState();
                    }

                    _syncedCollageSlotId = slot.Id;
                }
                else
                {
                    _syncedCollageSlotId = null;
                    ResetSelectedSlotStructureState();
                }
            }
            else
            {
                _syncedCollageSpec = null;
                _syncedCollageSlotId = null;
                ResetSelectedSlotStructureState();
                SelectedCollagePresetOption ??= AvailableCollagePresetOptions.FirstOrDefault(p =>
                    string.Equals(p.PresetId, "id-40x60", StringComparison.OrdinalIgnoreCase))
                    ?? AvailableCollagePresetOptions[0];
            }

            if (SelectedNodes.Count == 1 && SelectedNodes[0] is TextNode txt)
            {
                SelectedTextColor = ToAvaloniaColor(txt.Color);
                SelectedTextFontSizePt = txt.FontSizePt;
                SelectedTextFontFamily = AvailableFontFamilies.FirstOrDefault(f =>
                    string.Equals(f, txt.FontFamily, StringComparison.OrdinalIgnoreCase)) ?? "Cairo";
            }
            else if (SelectedNodes.Count == 1 && SelectedNodes[0] is ShapeNode shape)
            {
                if (shape.Fill is SolidShapeFill solid)
                {
                    SelectedShapeFillColor = ToAvaloniaColor(solid.Color);
                }

                SelectedShapeOpacityPercent = Math.Round(shape.Opacity * 100.0);
            }
            else if (SelectedNodes.Count == 1 && SelectedNodes[0] is SvgNode svg && svg.TintColor is { } tint)
            {
                SelectedSvgTintColor = ToAvaloniaColor(tint);
            }
        }
        finally
        {
            _isSyncingInspectorFields = false;
        }

        OnPropertyChanged(nameof(IsShapeSelected));
        OnPropertyChanged(nameof(IsCollageFixedPhysicalSizing));
        OnPropertyChanged(nameof(CanConvertOrShuffleCollage));
        OnPropertyChanged(nameof(CanShuffleCollage));
        OnPropertyChanged(nameof(IsSelectedSlotCoverMode));
        OnPropertyChanged(nameof(IsSelectedSlotContainMode));
        OnPropertyChanged(nameof(IsCollageAutoRepeatEnabled));
        OnPropertyChanged(nameof(AutoRepeatToggleText));
        OnPropertyChanged(nameof(CanFillSheetWithSelectedSlot));
        OnPropertyChanged(nameof(CollageSheetSummaryText));
        OnPropertyChanged(nameof(CollagePendingCount));
        OnPropertyChanged(nameof(HasPendingCollageAssets));
        OnPropertyChanged(nameof(CollagePendingBadgeText));
        OnPropertyChanged(nameof(CanSplitSelectedSlot));
        OnPropertyChanged(nameof(CanMergeSelectedSlotAny));
        OnPropertyChanged(nameof(CanResizeSelectedSlotAny));
        OnPropertyChanged(nameof(CanEditCollageStructure));
        OnPropertyChanged(nameof(CanCompactCollageSlots));
        OnPropertyChanged(nameof(SelectedCollageSlotHeaderText));
        OnPropertyChanged(nameof(IsCollageAlignTopLeft));
        OnPropertyChanged(nameof(IsCollageAlignTopCenter));
        OnPropertyChanged(nameof(IsCollageAlignTopRight));
        OnPropertyChanged(nameof(IsCollageAlignMiddleLeft));
        OnPropertyChanged(nameof(IsCollageAlignMiddleCenter));
        OnPropertyChanged(nameof(IsCollageAlignMiddleRight));
        OnPropertyChanged(nameof(IsCollageAlignBottomLeft));
        OnPropertyChanged(nameof(IsCollageAlignBottomCenter));
        OnPropertyChanged(nameof(IsCollageAlignBottomRight));
        SyncExtendedInspectorFields();
    }

    private void ResetSelectedSlotStructureState()
    {
        CanMergeSlotRight = false;
        CanMergeSlotLeft = false;
        CanMergeSlotDown = false;
        CanMergeSlotUp = false;
        CanDeleteSelectedSlot = false;
        CanResizeSelectedSlotWidth = false;
        CanResizeSelectedSlotHeight = false;
    }

    private static Color ToAvaloniaColor(ColorRgba c) => Color.FromArgb(c.A, c.R, c.G, c.B);
    private static ColorRgba ToColorRgba(Color c) => new(c.R, c.G, c.B, c.A);
}
