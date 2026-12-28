using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Scanner;
using Ziwa.Domain.Stickers;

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

public sealed record MaskPreviewModeOption(MaskPreviewMode Mode, string TitleAr);

public sealed record IdPhotoFramingPresetOption(IdPhotoFramingPreset Preset, string TitleAr);

public sealed record DocumentScanFilterOption(DocumentScanFilterKind Filter, string TitleAr);

public sealed record DocumentScanModeOption(ScanDetectionMode Mode, string TitleAr);
