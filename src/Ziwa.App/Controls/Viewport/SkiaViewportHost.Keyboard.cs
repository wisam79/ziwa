using Avalonia.Input;
using Ziwa.App.Services;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Controls;

public sealed partial class SkiaViewportHost
{
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);

        if (e.Key == Key.Space && _isSpacePressed)
        {
            _isSpacePressed = false;
            if (_dragMode == DragMode.None)
            {
                Cursor = Cursor.Default;
            }
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (Session is null)
        {
            return;
        }

        if (IsTypeToolActive && e.Key == Key.Escape)
        {
            EndTypeGesture();
            TypeToolCancelRequested?.Invoke();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space && Session.ActiveTextEditNodeId is null)
        {
            _isSpacePressed = true;
            if (_dragMode == DragMode.None)
            {
                SetCursorIfChanged(HandCursor);
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            _dragMode = DragMode.None;
            _activeSnapGuides = [];
            _activeMarqueeMm = null;
            _hoveredSwapTargetSlotId = null;
            _activeDivider = null;
            _activeDividerVisual = null;
            _activeDividerSnapGuideNorm = null;
            if (Session.ActiveCropNodeId is not null || Session.ActiveCropSlotId is not null)
            {
                Session.ExitCropMode(cancel: true);
            }
            else if (Session.IsInteracting)
            {
                Session.CancelInteraction();
            }
            else if (Session.ActiveTextEditNodeId is not null)
            {
                Session.ExitTextEditMode();
            }
            else
            {
                Session.ClearSelection();
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (Session.ActiveCropNodeId is not null || Session.ActiveCropSlotId is not null)
            {
                Session.CommitCropMode();
                e.Handled = true;
                return;
            }

            if (Session.ActiveTextEditNodeId is not null)
            {
                Session.ExitTextEditMode();
                e.Handled = true;
                return;
            }

            if (!IsTypeToolActive &&
                !Session.IsInteracting &&
                Session.SelectedNodeIds.Length == 1 &&
                Session.EffectiveDocument.ActivePage.Nodes.FirstOrDefault(n => n.Id == Session.SelectedNodeIds[0]) is TextNode { IsLocked: false, IsVisible: true } selectedTxt)
            {
                Session.EnterTextEditMode(selectedTxt.Id);
                e.Handled = true;
                return;
            }

            if (Session.SelectedNodeIds.IsDefaultOrEmpty &&
                Session.SelectedCollageSlotId is { } selSlotId &&
                Session.EffectiveDocument.ActivePage.CollageLayout?.Slots.FirstOrDefault(s => s.Id == selSlotId) is { } selSlot)
            {
                if (selSlot.AssignedAssetId is { IsEmpty: false })
                {
                    Session.EnterSlotCropMode(selSlotId);
                }
                else if (CommandRegistry is not null)
                {
                    _ = CommandRegistry.TryExecuteAsync(new CommandId("collage.insertIntoSelectedSlot"));
                }

                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Tab &&
            Session.ActiveCropNodeId is null &&
            Session.ActiveCropSlotId is null &&
            Session.ActiveTextEditNodeId is null &&
            Session.SelectedNodeIds.IsDefaultOrEmpty &&
            Session.SelectedCollageSlotId is { } curSlotId &&
            Session.EffectiveDocument.ActivePage.CollageLayout is { Slots.Length: > 1 } collageLayout)
        {
            int curIdx = -1;
            for (int i = 0; i < collageLayout.Slots.Length; i++)
            {
                if (collageLayout.Slots[i].Id == curSlotId)
                {
                    curIdx = i;
                    break;
                }
            }

            if (curIdx >= 0)
            {
                int delta = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1;
                int nextIdx = ((curIdx + delta) % collageLayout.Slots.Length + collageLayout.Slots.Length) % collageLayout.Slots.Length;
                Session.SelectCollageSlot(collageLayout.Slots[nextIdx].Id);
                e.Handled = true;
                return;
            }
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down &&
            Session.ActiveCropSlotId is { } activeCropSlotId &&
            Session.EffectiveDocument.ActivePage.CollageLayout?.Slots.FirstOrDefault(s => s.Id == activeCropSlotId) is { AssignedAssetId: not null } cropSlot)
        {
            double stepMm = (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0.08 : 0.02) * Math.Max(1.0, cropSlot.BoundsMm.Width);
            (double dxMm, double dyMm) = e.Key switch
            {
                Key.Left => (stepMm, 0.0),
                Key.Right => (-stepMm, 0.0),
                Key.Up => (0.0, stepMm),
                Key.Down => (0.0, -stepMm),
                _ => (0.0, 0.0),
            };
            (double dPanX, double dPanY) = ComputeSlotCropPanDelta(dxMm, dyMm, cropSlot);
            CropSpec nextCrop = cropSlot.EffectiveCrop with
            {
                PanX = Math.Clamp(cropSlot.EffectiveCrop.PanX + dPanX, -1.0, 1.0),
                PanY = Math.Clamp(cropSlot.EffectiveCrop.PanY + dPanY, -1.0, 1.0),
            };
            Session.UpdateTransientPreview(doc => CollageOperations.TransformSlotContent(doc, activeCropSlotId, crop: nextCrop));
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down &&
            Session.ActiveCropNodeId is { } activeCropId &&
            TryGetCropTarget(Session.EffectiveDocument.ActivePage, activeCropId, out _, out CropSpec cropSpec, out _, out _, out _))
        {
            double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0.08 : 0.02;
            (double px, double py) = e.Key switch
            {
                Key.Left => (-step, 0.0),
                Key.Right => (step, 0.0),
                Key.Up => (0.0, -step),
                Key.Down => (0.0, step),
                _ => (0.0, 0.0),
            };
            CropSpec nextCrop = cropSpec with
            {
                PanX = Math.Clamp(cropSpec.PanX + px, -1.0, 1.0),
                PanY = Math.Clamp(cropSpec.PanY + py, -1.0, 1.0),
            };
            Session.UpdateTransientPreview(doc => FreeformSceneOperations.UpdateImageCrop(doc, activeCropId, nextCrop));
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down && !Session.SelectedNodeIds.IsDefaultOrEmpty)
        {
            double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 5.0 : 1.0;
            (double dx, double dy) = e.Key switch
            {
                Key.Left => (-step, 0.0),
                Key.Right => (step, 0.0),
                Key.Up => (0.0, -step),
                Key.Down => (0.0, step),
                _ => (0.0, 0.0),
            };

            HashSet<NodeId> selectedSet = Session.SelectedNodeIds.ToHashSet();
            string coalesceKey = $"nudge:{string.Join(',', selectedSet.OrderBy(id => id.Value))}";
            Session.ApplyCommand(
                "تحريك بالأسهم",
                doc => FreeformSceneOperations.TranslateNodes(doc, selectedSet, dx, dy),
                coalesceKey);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Back && e.KeyModifiers == KeyModifiers.None && Session.ActiveTextEditNodeId is null && CommandRegistry is not null)
        {
            _ = CommandRegistry.TryExecuteShortcutAsync("Delete");
            e.Handled = true;
            return;
        }

        if (CommandRegistry is not null)
        {
            string? gesture = KeyboardCommandRouter.GetGesture(e.Key, e.KeyModifiers);
            if (gesture is not null && CommandRegistry.TryGetByShortcut(gesture, out _))
            {
                _ = CommandRegistry.TryExecuteShortcutAsync(gesture);
                e.Handled = true;
            }
        }
    }
}
