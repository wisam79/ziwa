using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using Ziwa.Application.Interaction;
using Ziwa.Application.Stickers;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;
using Ziwa.Rendering;

namespace Ziwa.App.ViewModels;

public sealed partial class StickerFieldViewModel : ObservableObject
{
    public StickerFieldViewModel(string key, string labelAr, string value)
    {
        Key = key;
        LabelAr = labelAr;
        _value = value;
    }

    public string Key { get; }
    public string LabelAr { get; }

    [ObservableProperty]
    private string _value;
}

public sealed partial class StickerCategoryItemViewModel : ObservableObject
{
    public StickerCategoryItemViewModel(string nameAr, bool isSelected)
    {
        NameAr = nameAr;
        _isSelected = isSelected;
    }

    public string NameAr { get; }

    [ObservableProperty]
    private bool _isSelected;
}

public sealed record StickerHarmonyOption(StickerHarmonyMode Mode, string TitleAr);

public sealed record StickerPresetSwatchViewModel(
    StickerPalettePreset Preset,
    IBrush PrimaryBrush,
    IBrush AccentBrush,
    IBrush SurfaceBrush)
{
    public string TitleAr => Preset.TitleAr;
}

public sealed partial class MainWindowViewModel
{
    private int _paletteSeed = 42;
    private NodeId? _editingStickerTargetId;
    private bool _isSyncingStickerStudio;
    private bool _hasCustomStickerPalette;
    private double _stickerAspectRatio = 1.0;
    private SKBitmap? _stickerPreviewBitmap;

    [ObservableProperty]
    private bool _isStickerStudioOpen;

    [ObservableProperty]
    private StickerTemplateDefinition _selectedStickerTemplate = ParametricStickerCatalog.CommercialSeal;

    [ObservableProperty]
    private StickerPalette _currentStickerPalette = ParametricStickerCatalog.CommercialSeal.DefaultPalette;

    [ObservableProperty]
    private Color _stickerCustomPrimaryColor = Color.FromRgb(27, 83, 148);

    [ObservableProperty]
    private string _selectedStickerFontFamily = "Cairo";

    [ObservableProperty]
    private double _stickerWidthMm = ParametricStickerCatalog.CommercialSeal.DefaultWidthMm;

    [ObservableProperty]
    private double _stickerHeightMm = ParametricStickerCatalog.CommercialSeal.DefaultHeightMm;

    [ObservableProperty]
    private bool _isStickerAspectLocked = true;

    [ObservableProperty]
    private StickerHarmonyOption _selectedStickerHarmonyOption = new(StickerHarmonyMode.Complementary, "متكامل");

    [ObservableProperty]
    private string _selectedStickerCategory = "الكل";

    public ObservableCollection<StickerFieldViewModel> StickerFieldItems { get; } = [];
    public ObservableCollection<StickerCategoryItemViewModel> StickerCategoryItems { get; } = [];
    public ObservableCollection<StickerTemplateDefinition> FilteredStickerTemplates { get; } = [];

    public IReadOnlyList<StickerTemplateDefinition> StickerTemplates { get; } = ParametricStickerCatalog.ExtendedAll;

    public IReadOnlyList<StickerHarmonyOption> AvailableStickerHarmonyOptions { get; } =
    [
        new(StickerHarmonyMode.Complementary, "متكامل (Complementary)"),
        new(StickerHarmonyMode.Analogous, "متناغم (Analogous)"),
        new(StickerHarmonyMode.Triadic, "ثلاثي (Triadic)"),
        new(StickerHarmonyMode.Monochrome, "أحادي (Monochrome)"),
        new(StickerHarmonyMode.DarkLuxury, "فاخر داكن (Dark Luxury)"),
    ];

    public IReadOnlyList<StickerPresetSwatchViewModel> CuratedStickerPalettePresets { get; } =
        OklchPaletteGenerator.CuratedPresets
            .Select(p => new StickerPresetSwatchViewModel(
                p,
                new SolidColorBrush(Color.FromArgb(p.Palette.Primary.A, p.Palette.Primary.R, p.Palette.Primary.G, p.Palette.Primary.B)),
                new SolidColorBrush(Color.FromArgb(p.Palette.Accent.A, p.Palette.Accent.R, p.Palette.Accent.G, p.Palette.Accent.B)),
                new SolidColorBrush(Color.FromArgb(p.Palette.SurfaceBackground.A, p.Palette.SurfaceBackground.R, p.Palette.SurfaceBackground.G, p.Palette.SurfaceBackground.B))))
            .ToArray();

    public SKBitmap? StickerPreviewBitmap => _stickerPreviewBitmap;

    public IBrush StudioPrimaryBrush => new SolidColorBrush(ToAvaloniaColor(CurrentStickerPalette.Primary));
    public IBrush StudioSecondaryBrush => new SolidColorBrush(ToAvaloniaColor(CurrentStickerPalette.Secondary));
    public IBrush StudioAccentBrush => new SolidColorBrush(ToAvaloniaColor(CurrentStickerPalette.Accent));
    public IBrush StudioSurfaceBrush => new SolidColorBrush(ToAvaloniaColor(CurrentStickerPalette.SurfaceBackground));

    public string SelectedStickerTemplateTitle => SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode st
        ? ParametricStickerCatalog.ResolveTemplate(st.TemplateId).TitleAr
        : string.Empty;

    public IBrush SelectedStickerPrimaryBrush => SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode st
        ? new SolidColorBrush(ToAvaloniaColor(st.Palette.Primary))
        : Brushes.Transparent;

    public IBrush SelectedStickerSecondaryBrush => SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode st
        ? new SolidColorBrush(ToAvaloniaColor(st.Palette.Secondary))
        : Brushes.Transparent;

    public IBrush SelectedStickerAccentBrush => SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode st
        ? new SolidColorBrush(ToAvaloniaColor(st.Palette.Accent))
        : Brushes.Transparent;

    public IBrush SelectedStickerSurfaceBrush => SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode st
        ? new SolidColorBrush(ToAvaloniaColor(st.Palette.SurfaceBackground))
        : Brushes.Transparent;

    public string StickerPreviewMetaText =>
        $"{StickerWidthMm:0.#} × {StickerHeightMm:0.#} مم · {ParametricStickerCatalog.GetContourLabelAr(SelectedStickerTemplate.ContourKind)}";

    public string StickerContrastBadgeText
    {
        get
        {
            double primaryRatio = OklchPaletteGenerator.ComputeContrastRatio(
                CurrentStickerPalette.TextOnPrimary,
                CurrentStickerPalette.Primary);
            double surfaceRatio = OklchPaletteGenerator.ComputeContrastRatio(
                CurrentStickerPalette.TextOnSurface,
                CurrentStickerPalette.SurfaceBackground);
            double minRatio = Math.Min(primaryRatio, surfaceRatio);
            return $"WCAG {minRatio:0.0}:1 ✓";
        }
    }

    public int StickerSheetTileCount =>
        StickerOperations.ComputeSheetTileCount(ActivePage, StickerWidthMm, StickerHeightMm);

    public string StickerSheetFillToolTip =>
        $"تعبئة الورقة النشطة بـ {StickerSheetTileCount} نسخ موزّعة بالمليمتر";

    public string StickerStudioApplyButtonText =>
        _editingStickerTargetId.HasValue ? "تحديث الملصق" : "إدراج الملصق";

    private void InitializeStickerStudio()
    {
        StickerCategoryItems.Clear();
        foreach (string cat in ParametricStickerCatalog.Categories)
        {
            StickerCategoryItems.Add(new StickerCategoryItemViewModel(cat, cat == "الكل"));
        }

        _isSyncingStickerStudio = true;
        try
        {
            SelectedStickerHarmonyOption = AvailableStickerHarmonyOptions[0];
        }
        finally
        {
            _isSyncingStickerStudio = false;
        }

        RebuildFilteredStickerTemplates("الكل");
        LoadStickerStudioFromTemplate(ParametricStickerCatalog.CommercialSeal, existingFields: null, palette: null);
    }

    private void RebuildFilteredStickerTemplates(string category)
    {
        FilteredStickerTemplates.Clear();
        foreach (StickerTemplateDefinition template in ParametricStickerCatalog.ExtendedAll)
        {
            if (category == "الكل" || string.Equals(template.CategoryAr, category, StringComparison.Ordinal))
            {
                FilteredStickerTemplates.Add(template);
            }
        }
    }

    private void LoadStickerStudioFromTemplate(
        StickerTemplateDefinition template,
        IReadOnlyDictionary<string, string>? existingFields,
        StickerPalette? palette,
        string? fontFamily = null,
        double? widthMm = null,
        double? heightMm = null)
    {
        bool prevSync = _isSyncingStickerStudio;
        _isSyncingStickerStudio = true;
        try
        {
            if (!FilteredStickerTemplates.Contains(template))
            {
                SelectedStickerCategory = "الكل";
                foreach (StickerCategoryItemViewModel catItem in StickerCategoryItems)
                {
                    catItem.IsSelected = catItem.NameAr == "الكل";
                }

                RebuildFilteredStickerTemplates("الكل");
            }

            SelectedStickerTemplate = template;
            CurrentStickerPalette = palette ?? template.DefaultPalette;
            StickerCustomPrimaryColor = ToAvaloniaColor(CurrentStickerPalette.Primary);

            if (!string.IsNullOrWhiteSpace(fontFamily) && AvailableFontFamilies.Contains(fontFamily))
            {
                SelectedStickerFontFamily = fontFamily;
            }
            else if (string.IsNullOrWhiteSpace(SelectedStickerFontFamily))
            {
                SelectedStickerFontFamily = "Cairo";
            }

            double targetW = widthMm is double w && double.IsFinite(w)
                ? Math.Clamp(w, 15.0, 250.0)
                : template.DefaultWidthMm;
            double targetH = heightMm is double h && double.IsFinite(h)
                ? Math.Clamp(h, 15.0, 250.0)
                : template.DefaultHeightMm;
            StickerWidthMm = targetW;
            StickerHeightMm = targetH;
            _stickerAspectRatio = targetW / Math.Max(1.0, targetH);

            foreach (StickerFieldViewModel item in StickerFieldItems)
            {
                item.PropertyChanged -= OnStickerFieldChanged;
            }

            StickerFieldItems.Clear();
            foreach (StickerFieldSpec spec in template.Fields)
            {
                string val = existingFields is not null && existingFields.TryGetValue(spec.Key, out string? existing)
                    ? existing
                    : spec.DefaultValue;
                var fieldVm = new StickerFieldViewModel(spec.Key, spec.LabelAr, val);
                fieldVm.PropertyChanged += OnStickerFieldChanged;
                StickerFieldItems.Add(fieldVm);
            }
        }
        finally
        {
            _isSyncingStickerStudio = prevSync;
        }

        OnPropertyChanged(nameof(StickerPreviewMetaText));
        OnPropertyChanged(nameof(StickerSheetTileCount));
        OnPropertyChanged(nameof(StickerSheetFillToolTip));
        OnPropertyChanged(nameof(StickerStudioApplyButtonText));
        RefreshStickerPreview();
    }

    private void OnStickerFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_isSyncingStickerStudio && e.PropertyName == nameof(StickerFieldViewModel.Value))
        {
            RefreshStickerPreview();
        }
    }

    private void OpenNewStickerStudio()
    {
        _editingStickerTargetId = null;
        _hasCustomStickerPalette = false;
        LoadStickerStudioFromTemplate(ParametricStickerCatalog.CommercialSeal, null, null, "Cairo");
        IsStickerStudioOpen = true;
    }

    private void OpenStickerStudioForExisting(StickerNode sticker)
    {
        _editingStickerTargetId = sticker.Id;
        _hasCustomStickerPalette = true;
        StickerTemplateDefinition template = ParametricStickerCatalog.ResolveTemplate(sticker.TemplateId);
        LoadStickerStudioFromTemplate(
            template,
            sticker.Fields,
            sticker.Palette,
            sticker.FontFamily ?? "Cairo",
            sticker.BoundsMm.Width,
            sticker.BoundsMm.Height);
        IsStickerStudioOpen = true;
    }

    partial void OnSelectedStickerTemplateChanged(StickerTemplateDefinition value)
    {
        if (_isSyncingStickerStudio || value is null)
        {
            return;
        }

        StickerPalette? preservedPalette = _hasCustomStickerPalette ? CurrentStickerPalette : null;
        LoadStickerStudioFromTemplate(value, null, preservedPalette, SelectedStickerFontFamily);
    }

    partial void OnCurrentStickerPaletteChanged(StickerPalette value)
    {
        OnPropertyChanged(nameof(StudioPrimaryBrush));
        OnPropertyChanged(nameof(StudioSecondaryBrush));
        OnPropertyChanged(nameof(StudioAccentBrush));
        OnPropertyChanged(nameof(StudioSurfaceBrush));
        OnPropertyChanged(nameof(StickerContrastBadgeText));
        if (!_isSyncingStickerStudio)
        {
            _isSyncingStickerStudio = true;
            try
            {
                StickerCustomPrimaryColor = ToAvaloniaColor(value.Primary);
            }
            finally
            {
                _isSyncingStickerStudio = false;
            }

            RefreshStickerPreview();
        }
    }

    partial void OnStickerCustomPrimaryColorChanged(Color value)
    {
        if (_isSyncingStickerStudio)
        {
            return;
        }

        _hasCustomStickerPalette = true;
        _isSyncingStickerStudio = true;
        try
        {
            CurrentStickerPalette = OklchPaletteGenerator.GeneratePaletteFromPrimaryColor(
                ToColorRgba(value),
                SelectedStickerHarmonyOption.Mode);
        }
        finally
        {
            _isSyncingStickerStudio = false;
        }

        RefreshStickerPreview();
    }

    partial void OnSelectedStickerHarmonyOptionChanged(StickerHarmonyOption value)
    {
        if (_isSyncingStickerStudio || value is null)
        {
            return;
        }

        _hasCustomStickerPalette = true;
        _isSyncingStickerStudio = true;
        try
        {
            CurrentStickerPalette = OklchPaletteGenerator.GeneratePaletteFromPrimaryColor(
                ToColorRgba(StickerCustomPrimaryColor),
                value.Mode);
        }
        finally
        {
            _isSyncingStickerStudio = false;
        }

        RefreshStickerPreview();
    }

    partial void OnSelectedStickerFontFamilyChanged(string value)
    {
        if (!_isSyncingStickerStudio && !string.IsNullOrWhiteSpace(value))
        {
            RefreshStickerPreview();
        }
    }

    partial void OnStickerWidthMmChanged(double value)
    {
        if (_isSyncingStickerStudio)
        {
            return;
        }

        double clamped = double.IsFinite(value) ? Math.Clamp(value, 15.0, 250.0) : SelectedStickerTemplate.DefaultWidthMm;
        _isSyncingStickerStudio = true;
        try
        {
            if (Math.Abs(clamped - value) > 0.001)
            {
                StickerWidthMm = clamped;
            }

            if (IsStickerAspectLocked && _stickerAspectRatio > 0.01)
            {
                StickerHeightMm = Math.Round(Math.Clamp(clamped / _stickerAspectRatio, 15.0, 250.0), 1);
            }
        }
        finally
        {
            _isSyncingStickerStudio = false;
        }

        OnPropertyChanged(nameof(StickerPreviewMetaText));
        OnPropertyChanged(nameof(StickerSheetTileCount));
        OnPropertyChanged(nameof(StickerSheetFillToolTip));
        RefreshStickerPreview();
    }

    partial void OnStickerHeightMmChanged(double value)
    {
        if (_isSyncingStickerStudio)
        {
            return;
        }

        double clamped = double.IsFinite(value) ? Math.Clamp(value, 15.0, 250.0) : SelectedStickerTemplate.DefaultHeightMm;
        _isSyncingStickerStudio = true;
        try
        {
            if (Math.Abs(clamped - value) > 0.001)
            {
                StickerHeightMm = clamped;
            }

            if (IsStickerAspectLocked && _stickerAspectRatio > 0.01)
            {
                StickerWidthMm = Math.Round(Math.Clamp(clamped * _stickerAspectRatio, 15.0, 250.0), 1);
            }
        }
        finally
        {
            _isSyncingStickerStudio = false;
        }

        OnPropertyChanged(nameof(StickerPreviewMetaText));
        OnPropertyChanged(nameof(StickerSheetTileCount));
        OnPropertyChanged(nameof(StickerSheetFillToolTip));
        RefreshStickerPreview();
    }

    private void RefreshStickerPreview()
    {
        StickerTemplateDefinition template = SelectedStickerTemplate;
        ImmutableDictionary<string, string> fields = StickerFieldItems
            .ToImmutableDictionary(f => f.Key, f => f.Value);
        double wMm = double.IsFinite(StickerWidthMm) && StickerWidthMm >= 10.0 ? StickerWidthMm : template.DefaultWidthMm;
        double hMm = double.IsFinite(StickerHeightMm) && StickerHeightMm >= 10.0 ? StickerHeightMm : template.DefaultHeightMm;

        var previewNode = new StickerNode(
            Id: NodeId.New(),
            Name: template.TitleAr,
            BoundsMm: new RectMm(0.0, 0.0, wMm, hMm),
            TemplateId: template.Id,
            Fields: fields,
            Palette: CurrentStickerPalette,
            FontFamily: SelectedStickerFontFamily);

        var previewPage = new PageModel(
            PageId.New(),
            "معاينة الملصق",
            wMm,
            hMm,
            0.0,
            0.0,
            new TransparentBackground(),
            [previewNode]);

        const int bmpW = 440;
        const int bmpH = 240;
        var nextBmp = new SKBitmap(bmpW, bmpH, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(nextBmp))
        {
            canvas.Clear(SKColors.Transparent);
            double pad = 12.0;
            double scale = Math.Min(
                (bmpW - (pad * 2.0)) / Math.Max(1.0, wMm),
                (bmpH - (pad * 2.0)) / Math.Max(1.0, hMm));
            float ox = (float)((bmpW - (wMm * scale)) * 0.5);
            float oy = (float)((bmpH - (hMm * scale)) * 0.5);
            canvas.Translate(ox, oy);
            canvas.Scale((float)scale, (float)scale);
            SceneRenderer.RenderPage(
                canvas,
                previewPage,
                new global::Ziwa.Rendering.RenderOptions(
                    Dpi: 96.0,
                    QualityMode: RenderQualityMode.InteractivePreview,
                    IsPreScaledToMillimeters: true));
        }

        SKBitmap? oldBmp = _stickerPreviewBitmap;
        _stickerPreviewBitmap = nextBmp;
        OnPropertyChanged(nameof(StickerPreviewBitmap));
        DisposeBitmapAfterCompositorPass(oldBmp);
    }

    private StickerNode BuildCurrentStudioStickerPrototype(double centerXMm, double centerYMm)
    {
        ImmutableDictionary<string, string> fields = StickerFieldItems
            .ToImmutableDictionary(f => f.Key, f => f.Value);
        double wMm = Math.Clamp(StickerWidthMm, 15.0, 250.0);
        double hMm = Math.Clamp(StickerHeightMm, 15.0, 250.0);

        return StickerOperations.CreateStickerFromTemplate(
            SelectedStickerTemplate.Id,
            centerXMm,
            centerYMm,
            fontFamily: SelectedStickerFontFamily) with
        {
            BoundsMm = new RectMm(centerXMm - (wMm * 0.5), centerYMm - (hMm * 0.5), wMm, hMm),
            Fields = fields,
            Palette = CurrentStickerPalette,
        };
    }

    [RelayCommand]
    private void SelectStickerCategory(StickerCategoryItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        SelectedStickerCategory = item.NameAr;
        foreach (StickerCategoryItemViewModel cat in StickerCategoryItems)
        {
            cat.IsSelected = ReferenceEquals(cat, item);
        }

        RebuildFilteredStickerTemplates(item.NameAr);
        if (!FilteredStickerTemplates.Contains(SelectedStickerTemplate) && FilteredStickerTemplates.Count > 0)
        {
            SelectedStickerTemplate = FilteredStickerTemplates[0];
        }
    }

    [RelayCommand]
    private void ToggleStickerAspectLock()
    {
        IsStickerAspectLocked = !IsStickerAspectLocked;
        if (IsStickerAspectLocked)
        {
            _stickerAspectRatio = StickerWidthMm / Math.Max(1.0, StickerHeightMm);
        }
    }

    [RelayCommand]
    private void EditSelectedSticker()
    {
        if (SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode sticker)
        {
            _session.OpenStickerEditor(sticker.Id);
        }
    }

    [RelayCommand]
    private void RandomizeStickerPalette()
    {
        _paletteSeed += 37;
        _hasCustomStickerPalette = true;
        CurrentStickerPalette = OklchPaletteGenerator.GenerateSmartRandomPalette(
            _paletteSeed,
            SelectedStickerHarmonyOption.Mode);
    }

    [RelayCommand]
    private void InvertStickerPalette()
    {
        _hasCustomStickerPalette = true;
        CurrentStickerPalette = OklchPaletteGenerator.InvertSurfaceAndPrimary(CurrentStickerPalette);
    }

    [RelayCommand]
    private void ApplyStickerPalettePreset(StickerPresetSwatchViewModel? swatch)
    {
        if (swatch is null)
        {
            return;
        }

        _hasCustomStickerPalette = true;
        _isSyncingStickerStudio = true;
        try
        {
            StickerHarmonyOption? matching = AvailableStickerHarmonyOptions
                .FirstOrDefault(o => o.Mode == swatch.Preset.Harmony);
            if (matching is not null)
            {
                SelectedStickerHarmonyOption = matching;
            }

            CurrentStickerPalette = swatch.Preset.Palette;
            StickerCustomPrimaryColor = ToAvaloniaColor(swatch.Preset.Palette.Primary);
        }
        finally
        {
            _isSyncingStickerStudio = false;
        }

        RefreshStickerPreview();
    }

    [RelayCommand]
    private void ApplyBrandKitToStickerStudio()
    {
        Dictionary<string, string> currentFields = StickerFieldItems.ToDictionary(f => f.Key, f => f.Value);
        (ImmutableDictionary<string, string> nextFields, StickerPalette nextPalette) =
            StickerOperations.ApplyBrandKit(
                SelectedStickerTemplate,
                currentFields,
                _brandKit,
                SelectedStickerHarmonyOption.Mode);

        _hasCustomStickerPalette = true;
        _isSyncingStickerStudio = true;
        try
        {
            foreach (StickerFieldViewModel field in StickerFieldItems)
            {
                if (nextFields.TryGetValue(field.Key, out string? updatedVal))
                {
                    field.Value = updatedVal;
                }
            }

            CurrentStickerPalette = nextPalette;
            StickerCustomPrimaryColor = ToAvaloniaColor(nextPalette.Primary);
        }
        finally
        {
            _isSyncingStickerStudio = false;
        }

        RefreshStickerPreview();
        StatusMessage = "تم تطبيق ألوان وعناصر هويتي على الملصق";
    }

    [RelayCommand]
    private void RandomizeSelectedStickerPalette()
    {
        if (SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode sticker)
        {
            _paletteSeed += 41;
            StickerPalette nextPalette = OklchPaletteGenerator.GenerateSmartRandomPalette(_paletteSeed);
            _session.ApplyCommand("توليفة ألوان OKLCH ذكية", doc =>
                StickerOperations.UpdateStickerInPlace(doc, sticker.Id, sticker.TemplateId, sticker.Fields, nextPalette));
        }
    }

    [RelayCommand]
    private void InvertSelectedStickerPalette()
    {
        if (SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode sticker)
        {
            StickerPalette inverted = OklchPaletteGenerator.InvertSurfaceAndPrimary(sticker.Palette);
            _session.ApplyCommand("عكس ألوان الملصق", doc =>
                StickerOperations.UpdateStickerInPlace(doc, sticker.Id, sticker.TemplateId, sticker.Fields, inverted));
        }
    }

    [RelayCommand]
    private void FillPageWithStudioSticker()
    {
        StickerNode prototype = BuildCurrentStudioStickerPrototype(ActivePage.WidthMm * 0.5, ActivePage.HeightMm * 0.5);
        ImmutableArray<NodeId> createdIds = [];
        _session.ApplyCommand("تعبئة الورقة بالملصقات", doc =>
            StickerOperations.FillPageWithStickerSheet(doc, prototype, out createdIds));

        if (!createdIds.IsDefaultOrEmpty)
        {
            _session.SetSelection(createdIds);
            StatusMessage = $"تمت تعبئة الورقة بـ {createdIds.Length} ملصقات موزّعة بالمليمتر";
        }

        _editingStickerTargetId = null;
        _session.OpenStickerEditor(null);
        IsStickerStudioOpen = false;
    }

    [RelayCommand]
    private void FillPageWithSelectedSticker()
    {
        if (SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode sticker)
        {
            ImmutableArray<NodeId> createdIds = [];
            _session.ApplyCommand("تعبئة الورقة بالملصق", doc =>
                StickerOperations.FillPageWithStickerSheet(doc, sticker, out createdIds));

            if (!createdIds.IsDefaultOrEmpty)
            {
                _session.SetSelection(createdIds);
                StatusMessage = $"تمت تعبئة الورقة بـ {createdIds.Length} ملصقات موزّعة بالمليمتر";
            }
        }
    }

    [RelayCommand]
    private void ApplyStickerStudio()
    {
        ImmutableDictionary<string, string> fields = StickerFieldItems
            .ToImmutableDictionary(f => f.Key, f => f.Value);
        double wMm = Math.Clamp(StickerWidthMm, 15.0, 250.0);
        double hMm = Math.Clamp(StickerHeightMm, 15.0, 250.0);

        if (_editingStickerTargetId is { } existingId)
        {
            _session.ApplyCommand("تعديل الملصق في مكانه", doc =>
                StickerOperations.UpdateStickerInPlace(
                    doc,
                    existingId,
                    SelectedStickerTemplate.Id,
                    fields,
                    CurrentStickerPalette,
                    SelectedStickerFontFamily,
                    wMm,
                    hMm));
        }
        else
        {
            StickerNode created = BuildCurrentStudioStickerPrototype(ActivePage.WidthMm * 0.5, ActivePage.HeightMm * 0.5);
            _session.ApplyCommand("إدراج ملصق بارامتري", doc => FreeformSceneOperations.AddNode(doc, created));
            _session.SetSelection([created.Id]);
        }

        _editingStickerTargetId = null;
        _session.OpenStickerEditor(null);
        IsStickerStudioOpen = false;
        StatusMessage = "تم حفظ الملصق البارامتري";
    }

    [RelayCommand]
    private void CloseStickerStudio()
    {
        _editingStickerTargetId = null;
        _session.OpenStickerEditor(null);
        IsStickerStudioOpen = false;
    }
}
