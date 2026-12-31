using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SkiaSharp;
using Ziwa.Application.Stickers;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private int _paletteSeed = 42;
    private NodeId? _editingStickerTargetId;
    private bool _isSyncingStickerStudio;
    private bool _hasCustomStickerPalette;
    private double _stickerAspectRatio = 1.0;
    private SKBitmap? _stickerPreviewBitmap;

    [ObservableProperty] private bool _isStickerStudioOpen;
    [ObservableProperty] private StickerTemplateDefinition _selectedStickerTemplate = ParametricStickerCatalog.CommercialSeal;
    [ObservableProperty] private StickerPalette _currentStickerPalette = ParametricStickerCatalog.CommercialSeal.DefaultPalette;
    [ObservableProperty] private Color _stickerCustomPrimaryColor = Color.FromRgb(27, 83, 148);
    [ObservableProperty] private string _selectedStickerFontFamily = "Cairo";
    [ObservableProperty] private double _stickerWidthMm = ParametricStickerCatalog.CommercialSeal.DefaultWidthMm;
    [ObservableProperty] private double _stickerHeightMm = ParametricStickerCatalog.CommercialSeal.DefaultHeightMm;
    [ObservableProperty] private bool _isStickerAspectLocked = true;
    [ObservableProperty] private StickerHarmonyOption _selectedStickerHarmonyOption = new(StickerHarmonyMode.Complementary, "متكامل");
    [ObservableProperty] private string _selectedStickerCategory = "الكل";
    [ObservableProperty] private bool _isStickerSerialNumberingEnabled;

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

    public bool HasSelectedStickerCode =>
        SelectedStickerTemplate.CodeKind != StickerCodeKind.None;

    public string StickerCodeBadgeText =>
        ParametricStickerCatalog.GetCodeKindBadgeText(SelectedStickerTemplate.CodeKind);

    public bool SelectedStickerHasSerialField =>
        !string.IsNullOrWhiteSpace(SelectedStickerTemplate.SerialFieldKey);

    public string StickerSheetFillToolTip =>
        IsStickerSerialNumberingEnabled && SelectedStickerHasSerialField
            ? $"تعبئة بـ {StickerSheetTileCount} نسخ · ترقيم تسلسلي"
            : $"تعبئة بـ {StickerSheetTileCount} نسخ";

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
        EnsureSystemFontsLoaded();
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

        if (!SelectedStickerHasSerialField)
        {
            IsStickerSerialNumberingEnabled = false;
        }

        OnPropertyChanged(nameof(StickerPreviewMetaText));
        OnPropertyChanged(nameof(StickerSheetTileCount));
        OnPropertyChanged(nameof(StickerSheetFillToolTip));
        OnPropertyChanged(nameof(StickerStudioApplyButtonText));
        OnPropertyChanged(nameof(HasSelectedStickerCode));
        OnPropertyChanged(nameof(StickerCodeBadgeText));
        OnPropertyChanged(nameof(SelectedStickerHasSerialField));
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

    partial void OnIsStickerSerialNumberingEnabledChanged(bool value) =>
        OnPropertyChanged(nameof(StickerSheetFillToolTip));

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
}
