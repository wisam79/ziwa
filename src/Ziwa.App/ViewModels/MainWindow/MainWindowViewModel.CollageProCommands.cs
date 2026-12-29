using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Application.Workspace;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    partial void OnSelectedCollageCutGuideOptionChanged(CollageCutGuideOption? value)
    {
        if (_isSyncingInspectorFields || !IsCollageMode || value is null)
        {
            return;
        }

        _session.ApplyCommand(
            "نمط علامات القص",
            doc => CollageOperations.UpdateSheetFrameStyle(doc, cutGuideStyle: value.Style),
            coalesceKey: "collage.cutStyle");
    }

    partial void OnSelectedCollageShadowOptionChanged(CollageShadowPresetOption? value)
    {
        if (_isSyncingInspectorFields || value is null || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        ShadowSpec? shadow = CollageSlotMath.ResolveShadowPreset(value.Preset);
        _session.ApplyCommand(
            "مستوى ظل الخانة",
            doc => CollageOperations.SetSlotStyle(doc, sid, shadow: shadow, updateShadow: true));
    }

    partial void OnIsCollageMarginLinkedChanged(bool value)
    {
        if (_isSyncingInspectorFields || !IsCollageMode)
        {
            return;
        }

        if (value)
        {
            _session.ApplyCommand(
                "توحيد هوامش الكولاج",
                doc => CollageOperations.UpdateSheetFrameStyle(doc, clearCustomMargins: true));
        }
        else
        {
            ApplyCustomCollageMargins();
        }
    }

    partial void OnCollageMarginTopMmChanged(double value) => ApplyCustomCollageMarginsIfUnlinked();
    partial void OnCollageMarginRightMmChanged(double value) => ApplyCustomCollageMarginsIfUnlinked();
    partial void OnCollageMarginBottomMmChanged(double value) => ApplyCustomCollageMarginsIfUnlinked();
    partial void OnCollageMarginLeftMmChanged(double value) => ApplyCustomCollageMarginsIfUnlinked();

    private void ApplyCustomCollageMarginsIfUnlinked()
    {
        if (!_isSyncingInspectorFields && IsCollageMode && !IsCollageMarginLinked)
        {
            ApplyCustomCollageMargins();
        }
    }

    private void ApplyCustomCollageMargins()
    {
        var margins = new MarginEdgesMm(
            Math.Clamp(CollageMarginTopMm, 0.0, 40.0),
            Math.Clamp(CollageMarginRightMm, 0.0, 40.0),
            Math.Clamp(CollageMarginBottomMm, 0.0, 40.0),
            Math.Clamp(CollageMarginLeftMm, 0.0, 40.0));
        _session.ApplyCommand(
            "تعديل هوامش الكولاج",
            doc => CollageOperations.UpdateSheetFrameStyle(doc, customMargins: margins),
            coalesceKey: "collage.customMargins");
    }

    partial void OnCollageSheetHasBorderChanged(bool value) => ApplyCollageSheetFrameLive(null);
    partial void OnCollageSheetBorderWidthMmChanged(double value) => ApplyCollageSheetFrameLive("collage.sheetBorderW");
    partial void OnCollageSheetBorderColorChanged(Avalonia.Media.Color value) => ApplyCollageSheetFrameLive("collage.sheetBorderC");
    partial void OnCollageSheetCornerRadiusMmChanged(double value) => ApplyCollageSheetFrameLive("collage.sheetRadius");

    private void ApplyCollageSheetFrameLive(string? coalesceKey)
    {
        if (_isSyncingInspectorFields || !IsCollageMode)
        {
            return;
        }

        StrokeSpec? border = CollageSheetHasBorder && CollageSheetBorderWidthMm > 0.05
            ? new StrokeSpec(ToColorRgba(CollageSheetBorderColor), Math.Clamp(CollageSheetBorderWidthMm, 0.1, 12.0))
            : null;
        _session.ApplyCommand(
            "إطار شيت الكولاج",
            doc => CollageOperations.UpdateSheetFrameStyle(
                doc,
                sheetBorder: border,
                updateSheetBorder: true,
                sheetCornerRadiusMm: Math.Clamp(CollageSheetCornerRadiusMm, 0.0, 30.0)),
            coalesceKey: coalesceKey);
    }

    partial void OnCollageSlotZoomPercentChanged(double value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid || SelectedCollageSlot is not { AssignedAssetId: not null } slot)
        {
            return;
        }

        double zoom = Math.Clamp(value / 100.0, 1.0, 5.0);
        CropSpec nextCrop = slot.EffectiveCrop with { Zoom = zoom };
        _session.ApplyCommand(
            "تكبير صورة الخانة",
            doc => CollageOperations.TransformSlotContent(doc, sid, crop: nextCrop),
            coalesceKey: $"slot.zoom:{sid.Value}");
    }

    partial void OnCollageSlotInnerPaddingMmChanged(double value) => ApplySlotMatLive("slot.innerPad");
    partial void OnCollageSlotBottomMatExtraMmChanged(double value) => ApplySlotMatLive("slot.bottomMat");
    partial void OnCollageSlotHasMatColorChanged(bool value) => ApplySlotMatLive(null);
    partial void OnCollageSlotMatColorChanged(Avalonia.Media.Color value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is null)
        {
            return;
        }

        if (!CollageSlotHasMatColor)
        {
            CollageSlotHasMatColor = true;
        }
        else
        {
            ApplySlotMatLive("slot.matColor");
        }
    }

    partial void OnCollageSlotCaptionTextChanged(string value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _session.ApplyCommand(
            "تعديل تعليق الخانة",
            doc => CollageOperations.SetSlotMatAndCaption(doc, sid, caption: value, updateCaption: true),
            coalesceKey: $"slot.caption:{sid.Value}");
    }

    private void ApplySlotMatLive(string? coalesceKey)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        ColorRgba? matColor = CollageSlotHasMatColor ? ToColorRgba(CollageSlotMatColor) : null;
        _session.ApplyCommand(
            "حشوة إطار الخانة",
            doc => CollageOperations.SetSlotMatAndCaption(
                doc,
                sid,
                innerPaddingMm: Math.Clamp(CollageSlotInnerPaddingMm, 0.0, 25.0),
                bottomMatExtraMm: Math.Clamp(CollageSlotBottomMatExtraMm, 0.0, 40.0),
                matColor: matColor,
                updateMatColor: true),
            coalesceKey: coalesceKey);
    }

    private void SyncCollageProInspectorFields()
    {
        bool prev = _isSyncingInspectorFields;
        _isSyncingInspectorFields = true;
        try
        {
            PendingCollageItems.Clear();
            if (ActivePage.CollageLayout is { } layout)
            {
                SelectedCollageCutGuideOption = AvailableCollageCutGuideOptions.FirstOrDefault(o => o.Style == layout.Spec.CutGuideStyle)
                    ?? AvailableCollageCutGuideOptions[0];
                IsCollageMarginLinked = layout.Spec.CustomMargins is null;
                MarginEdgesMm effMargins = layout.Spec.CustomMargins ?? MarginEdgesMm.Uniform(layout.Spec.MarginMm);
                CollageMarginTopMm = Math.Round(effMargins.Top, 1);
                CollageMarginRightMm = Math.Round(effMargins.Right, 1);
                CollageMarginBottomMm = Math.Round(effMargins.Bottom, 1);
                CollageMarginLeftMm = Math.Round(effMargins.Left, 1);

                CollageSheetHasBorder = layout.Spec.SheetBorder is { WidthMm: > 0.0, Color.A: > 0 };
                if (layout.Spec.SheetBorder is { } sb)
                {
                    CollageSheetBorderWidthMm = Math.Round(sb.WidthMm, 1);
                    CollageSheetBorderColor = ToAvaloniaColor(sb.Color);
                }

                CollageSheetCornerRadiusMm = Math.Round(layout.Spec.SheetCornerRadiusMm, 1);

                if (!layout.PendingAssets.IsDefaultOrEmpty)
                {
                    for (int i = 0; i < layout.PendingAssets.Length; i++)
                    {
                        AssetId aid = layout.PendingAssets[i];
                        string label = _assetRegistrar?.TryGetAssetDimensions(aid) is { WidthPx: > 0, HeightPx: > 0 } dims
                            ? $"#{i + 1} · {dims.WidthPx}×{dims.HeightPx}"
                            : $"صورة #{i + 1}";
                        PendingCollageItems.Add(new CollagePendingItemViewModel(i, aid, label));
                    }
                }

                if (SelectedCollageSlot is { } slot)
                {
                    CollageShadowPreset shadowPreset = CollageSlotMath.ClassifyShadowPreset(slot.Shadow);
                    SelectedCollageShadowOption = AvailableCollageShadowOptions.FirstOrDefault(o => o.Preset == shadowPreset)
                        ?? AvailableCollageShadowOptions[0];
                    CollageSlotZoomPercent = Math.Round(Math.Clamp(slot.EffectiveCrop.Zoom * 100.0, 100.0, 500.0), 0);
                    CollageSlotIsLocked = slot.IsLocked;
                    CollageSlotInnerPaddingMm = Math.Round(slot.InnerPaddingMm, 1);
                    CollageSlotBottomMatExtraMm = Math.Round(slot.BottomMatExtraMm, 1);
                    CollageSlotHasMatColor = slot.MatColor is { A: > 0 };
                    if (slot.MatColor is { A: > 0 } mc)
                    {
                        CollageSlotMatColor = ToAvaloniaColor(mc);
                    }

                    CollageSlotCaptionText = slot.Caption ?? string.Empty;
                }
            }
        }
        finally
        {
            _isSyncingInspectorFields = prev;
        }

        OnPropertyChanged(nameof(IsAlbumPresetCategorySelected));
        OnPropertyChanged(nameof(CanPasteSlotStyle));
        OnPropertyChanged(nameof(HasLockedCollageSlots));
        OnPropertyChanged(nameof(ActivePageAspectRatio));
        OnPropertyChanged(nameof(SelectedSlotLockToggleText));
        OnPropertyChanged(nameof(IsCollageAnySlotLowDpi));
        OnPropertyChanged(nameof(CollageMinEffectiveDpiText));
        SyncCollageGeometryInspectorFields();
    }

    [RelayCommand]
    private Task StartCreativeCollageSheetAsync(CancellationToken ct) =>
        _commandRegistry.TryExecuteAsync(new CommandId("quickstart.creativeCollage"), ct);

    private void RegisterCollageProCommands()
    {
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("quickstart.creativeCollage"),
            "بدء سريع: ألبوم كولاج إبداعي A4",
            string.Empty,
            "بداية سريعة",
            () => true,
            async ct =>
            {
                if (await _projects.ReplaceAsync(QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.CreativeCollageA4), ct))
                {
                    StatusMessage = "فُتح ألبوم كولاج إبداعي A4";
                }
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.cycleSmartLayout"), "تبديل تخطيط الكولاج الذكي", string.Empty, "كولاج",
            () => IsCollageMode, _ => { CycleSmartCollageLayout(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.rotateLayout90"), "تدوير تخطيط الكولاج 90°", string.Empty, "كولاج",
            () => CanEditCollageStructure, _ => { RotateCollageLayout90(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.appendRow"), "إضافة صف مخصص للكولاج", string.Empty, "كولاج",
            () => IsCollageMode, _ => { AppendCollageRow(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.appendColumn"), "إضافة عمود مخصص للكولاج", string.Empty, "كولاج",
            () => IsCollageMode, _ => { AppendCollageColumn(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.reverseSlots"), "عكس ترتيب صور الكولاج", string.Empty, "كولاج",
            () => CanShuffleCollage, _ => { ReverseCollageSlots(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.optimizeByAspect"), "مطابقة الصور حسب نسبة الخانات", string.Empty, "كولاج",
            () => CanShuffleCollage, _ => { OptimizeCollageByAspect(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.autoOrientAll"), "توجيه كل صور الكولاج تلقائياً", string.Empty, "كولاج",
            () => IsCollageMode, _ => { AutoOrientAllCollageSlots(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.autoEnhanceAll"), "تحسين تلقائي لكل خانات الكولاج", string.Empty, "كولاج",
            () => IsCollageMode, _ => { AutoEnhanceAllCollageSlots(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.toggleSlotLock"), "قفل/فتح خانة الكولاج", string.Empty, "كولاج",
            () => IsCollageSlotSelected, _ => { ToggleSelectedSlotLock(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.unlockAllSlots"), "فتح كل خلايا الكولاج", string.Empty, "كولاج",
            () => HasLockedCollageSlots, _ => { UnlockAllCollageSlots(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.cloneToNextEmpty"), "نسخ صورة الخانة للتالية الفارغة", string.Empty, "كولاج",
            () => IsCollageSlotWithImageSelected, _ => { CloneSelectedSlotToNextEmpty(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.extractSlotFreeform"), "فك خانة الكولاج كعنصر حر", string.Empty, "كولاج",
            () => IsCollageSlotWithImageSelected, _ => { ExtractSelectedSlotToFreeform(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.copySlotStyle"), "نسخ نمط خانة الكولاج", string.Empty, "كولاج",
            () => IsCollageSlotSelected, _ => { CopySelectedSlotStyle(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.pasteSlotStyle"), "لصق نمط خانة الكولاج", string.Empty, "كولاج",
            () => CanPasteSlotStyle, _ => { PasteSelectedSlotStyle(); return Task.CompletedTask; }));
        RegisterCollageGeometryCommands();
    }
}
