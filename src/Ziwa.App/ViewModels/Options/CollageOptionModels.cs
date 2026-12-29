using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public enum CollagePresetCategory
{
    Creative = 0,
    Identity = 1,
    Album = 2,
}

public sealed record PaperPresetOption(string TitleAr, double WidthMm, double HeightMm);

public sealed record CollagePresetOption(
    string PresetId,
    string TitleAr,
    CollageGridSpec Spec,
    CollagePresetCategory Category = CollagePresetCategory.Creative,
    string ShortTitleAr = "",
    int SlotCount = 0);

public sealed record CollageSizingModeOption(CollageSizingMode Mode, string TitleAr);

public sealed record GridAlignmentOption(GridAlignment9 Alignment, string TitleAr);

public sealed record CollageCutGuideOption(CollageCutGuideStyle Style, string TitleAr);

public sealed record CollageShadowPresetOption(CollageShadowPreset Preset, string TitleAr);

public sealed record CollageStylePresetOption(CollageStylePresetKind Kind, string TitleAr);

public sealed record CollagePendingItemViewModel(int Index, AssetId AssetId, string DisplayLabel);

public sealed record CollageSlotShapeOption(
    CollageSlotShapeKind Shape,
    MaskShapeKind FallbackMask,
    string TitleAr);

public sealed record CollageSpatialArrangementOption(
    CollageSpatialArrangementKind Kind,
    string TitleAr);
