using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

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

    public bool CanStyleInlineSelection =>
        IsInlineTextEditOpen &&
        _textDraft?.Scope.TargetNodeId is not null &&
        InlineTextSelectionLength > 0;

    internal void UpdateInlineTextSelection(int start, int length)
    {
        int safeStart = Math.Max(0, start);
        int safeLen = Math.Max(0, length);
        if (InlineTextSelectionStart != safeStart)
        {
            InlineTextSelectionStart = safeStart;
        }

        if (InlineTextSelectionLength != safeLen)
        {
            InlineTextSelectionLength = safeLen;
        }

        if (safeLen > 0 && !string.IsNullOrEmpty(InlineTextEditDraft) && safeStart < InlineTextEditDraft.Length)
        {
            int clampedLen = Math.Min(safeLen, InlineTextEditDraft.Length - safeStart);
            if (clampedLen > 0)
            {
                RichRunTargetText = InlineTextEditDraft.Substring(safeStart, clampedLen);
            }
        }

        OnPropertyChanged(nameof(CanStyleInlineSelection));
    }

    [RelayCommand]
    private void ApplyInlineSelectionStyle(string? styleAction)
    {
        if (!IsProjectEditable ||
            !IsInlineTextEditOpen ||
            _textDraft?.Scope.TargetNodeId is not { } nodeId ||
            string.IsNullOrWhiteSpace(styleAction))
        {
            return;
        }

        string draft = InlineTextEditDraft;
        int start = InlineTextSelectionStart;
        int len = InlineTextSelectionLength;
        if (len <= 0 || start < 0 || start >= draft.Length)
        {
            return;
        }

        len = Math.Min(len, draft.Length - start);

        if (styleAction.Equals("clear", StringComparison.OrdinalIgnoreCase))
        {
            _session.ApplyCommand("مسح التنسيقات الجزئية", doc => FreeformSceneOperations.ClearTextStyleRuns(doc, nodeId));
            StatusMessage = "تمت استعادة النمط الموحّد للنص";
            return;
        }

        TextStyleRun? run = styleAction.ToLowerInvariant() switch
        {
            "bold" => new TextStyleRun(start, len, FontWeight: 700),
            "italic" => new TextStyleRun(start, len, IsItalic: true),
            "underline" => new TextStyleRun(start, len, IsUnderline: true),
            "highlight" => new TextStyleRun(start, len, HighlightColor: ToColorRgba(RichRunHighlightColor)),
            "color" => new TextStyleRun(start, len, Color: ToColorRgba(RichRunColor)),
            _ => null,
        };

        if (run is null)
        {
            return;
        }

        _session.ApplyCommand("تنسيق المقطع المحدد", doc =>
        {
            ZiwaDocument current = doc;
            if (current.ActivePage.Nodes.FirstOrDefault(n => n.Id == nodeId) is TextNode t &&
                !string.Equals(t.Text, draft, StringComparison.Ordinal))
            {
                current = FreeformSceneOperations.UpdateTextNodeContent(current, nodeId, draft);
            }

            return FreeformSceneOperations.ApplyTextStyleRun(current, nodeId, run);
        });

        // Keep inline editor draft anchor synced with the newly mutated node text.
        if (_textDraft is { } d && ActivePage.Nodes.FirstOrDefault(n => n.Id == nodeId) is TextNode refreshed)
        {
            _textDraft = d with { Original = refreshed };
        }

        StatusMessage = "تم تنسيق المقطع المحدد";
        OnPropertyChanged(nameof(HasSelectedTextStyleRuns));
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
