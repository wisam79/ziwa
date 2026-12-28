using Ziwa.Domain.Collage;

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
