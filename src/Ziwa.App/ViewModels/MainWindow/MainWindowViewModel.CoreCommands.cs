using System.Collections.Immutable;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Application.Typography;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private void RegisterCoreCommands()
    {
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("edit.undo"),
            "تراجع",
            "Ctrl+Z",
            "تحرير",
            () => _session.CanUndo,
            _ =>
            {
                if (_session.Undo())
                {
                    StatusMessage = "تم التراجع";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("edit.redo"),
            "إعادة",
            "Ctrl+Y",
            "تحرير",
            () => _session.CanRedo,
            _ =>
            {
                if (_session.Redo())
                {
                    StatusMessage = "تمت إعادة الخطوة";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("edit.copy"),
            "نسخ التحديد",
            "Ctrl+C",
            "تحرير",
            () => HasSelection || IsCollageSlotWithImageSelected,
            async ct =>
            {
                if (SelectedNodes.Count > 0)
                {
                    _copiedCollageSlot = null;
                    _internalClipboard = ClipboardPayloadSerializer.SerializeNodes(SelectedNodes);
                    if (_dialogs is { HasClipboardAccess: true })
                    {
                        await _dialogs.TrySetClipboardTextAsync(_internalClipboard, ct);
                    }

                    StatusMessage = $"تم نسخ {SelectedNodes.Count} عنصر";
                }
                else if (IsCollageSlotWithImageSelected && SelectedCollageSlot is { } slotCopy)
                {
                    _copiedCollageSlot = slotCopy;
                    StatusMessage = $"نُسخت الخانة #{slotCopy.Index + 1}";
                }
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("edit.paste"),
            "لصق",
            "Ctrl+V",
            "تحرير",
            () => !string.IsNullOrEmpty(_internalClipboard) || _copiedCollageSlot is not null || (_dialogs?.HasClipboardAccess == true),
            PasteFromClipboardCoreAsync));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("edit.delete"),
            "حذف التحديد",
            "Delete",
            "تحرير",
            () => HasAnySelection,
            _ =>
            {
                if (IsCollageSlotSelected && _session.SelectedCollageSlotId is { } sid)
                {
                    _session.ApplyCommand("تفريغ خانة الكولاج", doc => CollageOperations.ClearSlot(doc, sid));
                    StatusMessage = "تم تفريغ خانة الكولاج";
                    return Task.CompletedTask;
                }

                HashSet<NodeId> ids = _session.SelectedNodeIds.ToHashSet();
                if (_session.ApplyCommand("حذف التحديد", doc => FreeformSceneOperations.DeleteNodes(doc, ids)))
                {
                    StatusMessage = "تم حذف العناصر المحددة";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("arrange.group"),
            "تجميع",
            "Ctrl+G",
            "ترتيب",
            () => CanGroup,
            _ =>
            {
                NodeId groupId = NodeId.Empty;
                ImmutableArray<NodeId> ids = _session.SelectedNodeIds;
                if (_session.ApplyCommand("تجميع العناصر", doc => FreeformSceneOperations.GroupNodes(doc, ids, out groupId)))
                {
                    _session.SetSelection([groupId]);
                    StatusMessage = "تم تجميع العناصر";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("arrange.ungroup"),
            "فك التجميع",
            "Ctrl+Shift+G",
            "ترتيب",
            () => CanUngroup,
            _ =>
            {
                ImmutableArray<NodeId> restored = [];
                ImmutableArray<NodeId> ids = _session.SelectedNodeIds;
                if (_session.ApplyCommand("فك التجميع", doc => FreeformSceneOperations.UngroupNodes(doc, ids, out restored)))
                {
                    _session.SetSelection(restored);
                    StatusMessage = "تم فك التجميع";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("image.maskWithShape"),
            "قنّع الصورة بهذا الشكل",
            string.Empty,
            "أدوات",
            () => CanMaskImageWithShape,
            _ =>
            {
                NodeId resultId = NodeId.Empty;
                ImmutableArray<NodeId> ids = _session.SelectedNodeIds;
                if (_session.ApplyCommand("تقنيع الصورة بالشكل", doc => FreeformSceneOperations.MaskSelectedImageWithShape(doc, ids, out resultId)))
                {
                    _session.SetSelection([resultId]);
                    StatusMessage = "دُمجت الصورة بالشكل";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("image.restoreOriginal"),
            "استعادة الأصل",
            string.Empty,
            "صور",
            () => CanRestoreOriginalTarget,
            _ =>
            {
                if (IsCollageSlotSelected && _session.SelectedCollageSlotId is { } sid)
                {
                    _session.ApplyCommand("استعادة صورة الخانة الأصلية", doc => CollageOperations.RestoreOriginalSlotImage(doc, sid));
                    StatusMessage = "استُعيدت صورة الخانة";
                }
                else if (SelectedNodes.FirstOrDefault() is { } target &&
                         target is ImageNode or ShapeNode { Fill: ImageShapeFill })
                {
                    _session.ApplyCommand("استعادة الصورة الأصلية", doc => FreeformSceneOperations.RestoreOriginalImage(doc, target.Id));
                    StatusMessage = "تمت استعادة الصورة الأصلية";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("image.replace"),
            "استبدال الصورة…",
            string.Empty,
            "صور",
            () => CanReplaceSelectedPhoto,
            ReplaceSelectedPhotoCoreAsync));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("image.flipHorizontal"),
            "قلب الصورة أفقياً",
            string.Empty,
            "صور",
            () => CanTransformSelectedPhoto,
            _ =>
            {
                if (IsCollageSlotWithImageSelected && _session.SelectedCollageSlotId is { } sid)
                {
                    _session.ApplyCommand("قلب الخانة أفقياً", doc => CollageOperations.TransformSlotContent(doc, sid, toggleFlipH: true));
                    StatusMessage = "قُلبت الخانة أفقياً";
                }
                else if (SelectedNodes.Count == 1 &&
                         SelectedNodes[0] is { } target &&
                         target is ImageNode or ShapeNode { Fill: ImageShapeFill })
                {
                    _session.ApplyCommand("قلب الصورة أفقياً", doc => FreeformSceneOperations.TransformImageOrientation(doc, target.Id, toggleFlipHorizontal: true));
                    StatusMessage = "تم قلب الصورة أفقياً";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("image.flipVertical"),
            "قلب الصورة رأسياً",
            string.Empty,
            "صور",
            () => CanTransformSelectedPhoto,
            _ =>
            {
                if (IsCollageSlotWithImageSelected && _session.SelectedCollageSlotId is { } sid)
                {
                    _session.ApplyCommand("قلب الخانة رأسياً", doc => CollageOperations.TransformSlotContent(doc, sid, toggleFlipV: true));
                    StatusMessage = "قُلبت الخانة رأسياً";
                }
                else if (SelectedNodes.Count == 1 &&
                         SelectedNodes[0] is { } target &&
                         target is ImageNode or ShapeNode { Fill: ImageShapeFill })
                {
                    _session.ApplyCommand("قلب الصورة رأسياً", doc => FreeformSceneOperations.TransformImageOrientation(doc, target.Id, toggleFlipVertical: true));
                    StatusMessage = "تم قلب الصورة رأسياً";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("image.rotate90Cw"),
            "تدوير الصورة 90°",
            string.Empty,
            "صور",
            () => CanTransformSelectedPhoto,
            _ =>
            {
                if (IsCollageSlotWithImageSelected && _session.SelectedCollageSlotId is { } sid)
                {
                    _session.ApplyCommand("تدوير الخانة 90°", doc => CollageOperations.TransformSlotContent(doc, sid, quarterTurnDelta: 1));
                    StatusMessage = "تم تدوير محتوى الخانة 90°";
                }
                else if (SelectedNodes.Count == 1 &&
                         SelectedNodes[0] is { } target &&
                         target is ImageNode or ShapeNode { Fill: ImageShapeFill })
                {
                    _session.ApplyCommand("تدوير الصورة 90°", doc => FreeformSceneOperations.TransformImageOrientation(doc, target.Id, rotationDeltaDeg: 90.0));
                    StatusMessage = "تم تدوير الصورة 90°";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("image.fitNaturalAspect"),
            "ملاءمة الإطار لنسبة الصورة الأصلية",
            string.Empty,
            "صور",
            () => CanFitSelectedImageNaturalAspect,
            _ =>
            {
                if (SelectedNodes.Count == 1 &&
                    SelectedNodes[0] is ImageNode img &&
                    _assetRegistrar?.TryGetAssetDimensions(img.CurrentAssetId) is { WidthPx: > 0, HeightPx: > 0 } dims)
                {
                    if (_session.ActiveCropNodeId == img.Id)
                    {
                        _session.UpdateTransientPreview(doc => FreeformSceneOperations.FitImageToNaturalAspect(doc, img.Id, dims.WidthPx, dims.HeightPx));
                    }
                    else
                    {
                        _session.ApplyCommand(
                            "ملاءمة نسبة الصورة الأصلية",
                            doc => FreeformSceneOperations.FitImageToNaturalAspect(doc, img.Id, dims.WidthPx, dims.HeightPx));
                    }

                    StatusMessage = "ضُبط الإطار على الأصل";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("image.fillPage"),
            "تمديد الصورة لملء الورقة",
            string.Empty,
            "صور",
            () => IsImageSelected,
            _ =>
            {
                if (SelectedNodes.Count == 1 && SelectedNodes[0] is ImageNode img)
                {
                    _session.ApplyCommand("تمديد الصورة لملء الورقة", doc => FreeformSceneOperations.FillPageWithImage(doc, img.Id, includeBleed: true));
                    StatusMessage = "مُدّدت الصورة للورقة";
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("image.autoEnhance"),
            "تحسين تلقائي للصورة",
            string.Empty,
            "صور",
            () => IsPhotoToolsVisible && _assetStore is not null,
            _ =>
            {
                AutoEnhancePhoto();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("insert.headingText"),
            "إدراج عنوان عربي",
            string.Empty,
            "إدراج",
            () => true,
            _ =>
            {
                TextNode heading = TypographyPresets.CreateHeading();
                _session.ApplyCommand("إدراج عنوان", doc => FreeformSceneOperations.AddNode(doc, heading));
                _session.SetSelection([heading.Id]);
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("insert.curvedSeal"),
            "إدراج ختم عربي منحنٍ",
            string.Empty,
            "إدراج",
            () => true,
            _ =>
            {
                TextNode seal = TypographyPresets.CreateCurvedSeal();
                _session.ApplyCommand("إدراج ختم منحنٍ", doc => FreeformSceneOperations.AddNode(doc, seal));
                _session.SetSelection([seal.Id]);
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("insert.subheadingText"),
            "إدراج نص فرعي",
            string.Empty,
            "إدراج",
            () => true,
            _ =>
            {
                TextNode sub = TypographyPresets.CreateSubheading();
                _session.ApplyCommand("إدراج نص فرعي", doc => FreeformSceneOperations.AddNode(doc, sub));
                _session.SetSelection([sub.Id]);
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("insert.capsuleBadge"),
            "إدراج شارة نصية كبسولة",
            string.Empty,
            "إدراج",
            () => true,
            _ =>
            {
                TextNode badge = TypographyPresets.CreateCapsuleBadge();
                _session.ApplyCommand("إدراج شارة كبسولة", doc => FreeformSceneOperations.AddNode(doc, badge));
                _session.SetSelection([badge.Id]);
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("insert.watermark"),
            "إدراج علامة مائية مائلة",
            string.Empty,
            "إدراج",
            () => true,
            _ =>
            {
                TextNode wm = TypographyPresets.CreateWatermark();
                _session.ApplyCommand("إدراج علامة مائية", doc => FreeformSceneOperations.AddNode(doc, wm));
                _session.SetSelection([wm.Id]);
                return Task.CompletedTask;
            }));
    }
}
