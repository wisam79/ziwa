using CommunityToolkit.Mvvm.ComponentModel;
using Ziwa.Application.Commands;
using Ziwa.Domain.Models;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    private int _inlineTextSelectionStart;

    [ObservableProperty]
    private int _inlineTextSelectionLength;

    public bool IsEmptyFreeformPageActionBarVisible =>
        IsFreeformMode &&
        IsProjectEditable &&
        ActivePage.Nodes.IsDefaultOrEmpty &&
        !HasAnySelection &&
        !IsZenMode &&
        !IsWelcomeOpen &&
        !IsInlineTextEditOpen &&
        !IsTypeToolActive;

    public bool HasPhotoOrDieCutContextAction => IsPhotoAiTargetVisible || CanCreateDieCutContour;

    public bool HasSingleNodeMetrics =>
        SelectedNodes.Count == 1 || (IsCollageSlotSelected && SelectedCollageSlot is not null);

    public string SelectedElementMetricsText
    {
        get
        {
            if (IsCollageSlotSelected && SelectedCollageSlot is { } slot)
            {
                double rot = Math.Abs(slot.FrameRotationDeg);
                return rot >= 0.5
                    ? $"\u200E{slot.BoundsMm.Width:0.#}×{slot.BoundsMm.Height:0.#} mm · {slot.FrameRotationDeg:0.#}°\u200E"
                    : $"\u200E{slot.BoundsMm.Width:0.#}×{slot.BoundsMm.Height:0.#} mm\u200E";
            }

            if (SelectedNodes.Count == 1)
            {
                SceneNode node = SelectedNodes[0];
                double rot = ((node.RotationDeg % 360.0) + 360.0) % 360.0;
                if (rot > 180.0)
                {
                    rot -= 360.0;
                }

                return Math.Abs(rot) >= 0.5
                    ? $"\u200E{node.BoundsMm.Width:0.#}×{node.BoundsMm.Height:0.#} mm · {rot:0.#}°\u200E"
                    : $"\u200E{node.BoundsMm.Width:0.#}×{node.BoundsMm.Height:0.#} mm\u200E";
            }

            return string.Empty;
        }
    }

    internal bool TryActivateContextPrimaryEdit()
    {
        if (!IsProjectEditable)
        {
            return false;
        }

        if (IsTextSelected)
        {
            EnterSelectedTextEditCommand.Execute(null);
            return true;
        }

        if (IsStickerSelected)
        {
            EditSelectedStickerCommand.Execute(null);
            return true;
        }

        if (IsFreeformPhotoTargetSelected || IsCollageSlotWithImageSelected)
        {
            EnterSelectedCropModeCommand.Execute(null);
            return true;
        }

        return false;
    }

    private int GetContextualCommandPriority(CommandDefinition cmd)
    {
        if (!cmd.CanExecute())
        {
            return 2;
        }

        string id = cmd.Id.Value;

        if (CanPerformShapeBoolean && id.StartsWith("shape.boolean.", StringComparison.Ordinal))
        {
            return 0;
        }

        if (IsPhotoAiTargetVisible &&
            (id.StartsWith("ai.", StringComparison.Ordinal) ||
             id is "vector.createDieCut" or "photo.crop" or "image.replace"))
        {
            return 0;
        }

        if (IsTextSelected && id.StartsWith("text.", StringComparison.Ordinal))
        {
            return 0;
        }

        if (IsStickerSelected && id.StartsWith("sticker.", StringComparison.Ordinal))
        {
            return 0;
        }

        if (IsEmptyFreeformPageActionBarVisible &&
            id is "file.importImage" or "sticker.openStudio" or "scanner.open" or "quickstart.idSheet")
        {
            return 0;
        }

        return 1;
    }

    private void NotifyContextualUxProperties()
    {
        OnPropertyChanged(nameof(IsEmptyFreeformPageActionBarVisible));
        OnPropertyChanged(nameof(HasPhotoOrDieCutContextAction));
        OnPropertyChanged(nameof(HasSingleNodeMetrics));
        OnPropertyChanged(nameof(SelectedElementMetricsText));
        OnPropertyChanged(nameof(CanStyleInlineSelection));
    }

    partial void OnIsWelcomeOpenChanged(bool value) =>
        OnPropertyChanged(nameof(IsEmptyFreeformPageActionBarVisible));
}
