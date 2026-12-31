using System.Collections.Immutable;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using Ziwa.Application.Interaction;
using Ziwa.Application.Stickers;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;
using Ziwa.Rendering;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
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
                new RenderOptions(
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
        StatusMessage = "طُبّقت الهوية على الملصق";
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
    private void ToggleStickerSerialNumbering()
    {
        if (SelectedStickerHasSerialField)
        {
            IsStickerSerialNumberingEnabled = !IsStickerSerialNumberingEnabled;
        }
    }

    [RelayCommand]
    private void FillPageWithStudioSticker()
    {
        StickerNode prototype = BuildCurrentStudioStickerPrototype(ActivePage.WidthMm * 0.5, ActivePage.HeightMm * 0.5);
        bool useSerial = IsStickerSerialNumberingEnabled && SelectedStickerHasSerialField;
        ImmutableArray<NodeId> createdIds = [];
        _session.ApplyCommand("تعبئة الورقة بالملصقات", doc =>
            StickerOperations.FillPageWithStickerSheet(doc, prototype, out createdIds, autoIncrementSerial: useSerial));

        if (createdIds.IsDefaultOrEmpty)
        {
            StatusMessage = "تعذّرت تعبئة الورقة بالملصقات";
            return;
        }

        _session.SetSelection(createdIds);
        StatusMessage = useSerial
            ? $"عُبّئت الورقة: {createdIds.Length} ملصقات (تسلسلي)"
            : $"عُبّئت الورقة: {createdIds.Length} ملصقات";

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
                StatusMessage = $"عُبّئت الورقة: {createdIds.Length} ملصقات";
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

        bool applied;
        if (_editingStickerTargetId is { } existingId)
        {
            applied = _session.ApplyCommand("تعديل الملصق في مكانه", doc =>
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
            applied = _session.ApplyCommand("إدراج ملصق بارامتري", doc => FreeformSceneOperations.AddNode(doc, created));
            if (applied)
            {
                _session.SetSelection([created.Id]);
            }
        }

        if (!applied)
        {
            StatusMessage = "تعذّر حفظ الملصق — لم يتغير المستند";
            return;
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
