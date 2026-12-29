using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed record CollageSlotListItemViewModel(
    SlotId Id,
    int Index,
    double WidthMm,
    double HeightMm,
    bool HasImage,
    bool IsLocked,
    bool IsSelected)
{
    public string Title => $"خانة #{Index + 1}";
    public string StatusBadgeAr => HasImage ? "ممتلئة" : "فارغة";
    public string DimensionsText => $"{WidthMm:0.#}×{HeightMm:0.#} mm";
    public string SelectAccessibleName => $"تحديد خانة {Index + 1}";
    public string LockAccessibleName => IsLocked ? $"فك قفل خانة {Index + 1}" : $"قفل خانة {Index + 1}";
}
