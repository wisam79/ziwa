using System.Collections.Immutable;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Collage;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [RelayCommand] private void IncrementCollageRows() => AdjustCollageUniformGrid(rowsDelta: 1, colsDelta: 0);
    [RelayCommand] private void DecrementCollageRows() => AdjustCollageUniformGrid(rowsDelta: -1, colsDelta: 0);
    [RelayCommand] private void IncrementCollageColumns() => AdjustCollageUniformGrid(rowsDelta: 0, colsDelta: 1);
    [RelayCommand] private void DecrementCollageColumns() => AdjustCollageUniformGrid(rowsDelta: 0, colsDelta: -1);

    private void AdjustCollageUniformGrid(int rowsDelta, int colsDelta)
    {
        if (ActivePage.CollageLayout is not { } layout)
        {
            return;
        }

        int nextRows = Math.Clamp(CollageRowsInput + rowsDelta, 1, 12);
        int nextCols = Math.Clamp(CollageColumnsInput + colsDelta, 1, 12);
        if (nextRows == layout.Spec.Rows && nextCols == layout.Spec.Columns &&
            layout.Spec.CustomCells.IsDefaultOrEmpty && layout.Spec.MixedBands.IsDefaultOrEmpty)
        {
            return;
        }

        CollageRowsInput = nextRows;
        CollageColumnsInput = nextCols;
        ApplyCollageGridAdjustments();
    }

    [RelayCommand]
    private void SetCollageAlignment(string? alignmentName)
    {
        if (!IsCollageMode || string.IsNullOrWhiteSpace(alignmentName) ||
            !Enum.TryParse<GridAlignment9>(alignmentName, ignoreCase: true, out GridAlignment9 parsed))
        {
            return;
        }

        _session.ApplyCommand(
            "محاذاة شبكة الكولاج",
            doc => CollageOperations.UpdateCollageLayoutStyle(doc, alignment: parsed),
            coalesceKey: "collage.alignment");
    }

    [RelayCommand] private void SplitSelectedSlotVertical() => SplitSelectedSlotCore(CollageSplitAxis.Vertical);
    [RelayCommand] private void SplitSelectedSlotHorizontal() => SplitSelectedSlotCore(CollageSplitAxis.Horizontal);

    private void SplitSelectedSlotCore(CollageSplitAxis axis)
    {
        if (!CanSplitSelectedSlot || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        SlotId? createdId = null;
        string desc = axis == CollageSplitAxis.Vertical ? "تقسيم الخلية عمودياً" : "تقسيم الخلية أفقياً";
        if (_session.ApplyCommand(desc, doc => CollageOperations.SplitSlot(doc, sid, axis, out createdId)))
        {
            StatusMessage = desc;
        }
    }

    [RelayCommand] private void MergeSelectedSlotRight() => MergeSelectedSlotCore(CollageMergeDirection.Right);
    [RelayCommand] private void MergeSelectedSlotLeft() => MergeSelectedSlotCore(CollageMergeDirection.Left);
    [RelayCommand] private void MergeSelectedSlotDown() => MergeSelectedSlotCore(CollageMergeDirection.Down);
    [RelayCommand] private void MergeSelectedSlotUp() => MergeSelectedSlotCore(CollageMergeDirection.Up);

    private void MergeSelectedSlotCore(CollageMergeDirection direction)
    {
        if (!IsCollageMode || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        if (_session.ApplyCommand("دمج خلايا الكولاج", doc => CollageOperations.MergeSlotWithNeighbor(doc, sid, direction)))
        {
            _session.SelectCollageSlot(sid);
            StatusMessage = "دُمجت الخلية مع جارتها";
        }
    }

    [RelayCommand]
    private void DeleteSelectedSlot()
    {
        if (!CanDeleteSelectedSlot || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        if (_session.ApplyCommand("حذف خلية من الكولاج", doc => CollageOperations.DeleteSlot(doc, sid)))
        {
            StatusMessage = "حُذفت الخلية وتوسّعت جارتها";
        }
    }

    [RelayCommand]
    private void EqualizeCollageCells()
    {
        if (CanEditCollageStructure && _session.ApplyCommand("توزيع متساوٍ للخلايا", CollageOperations.EqualizeCollageCells))
        {
            StatusMessage = "وُزّعت الخلايا بالتساوي";
        }
    }

    [RelayCommand]
    private void MirrorCollageHorizontal()
    {
        if (CanEditCollageStructure && _session.ApplyCommand("قلب تخطيط الكولاج أفقياً", doc => CollageOperations.MirrorCollageLayout(doc, horizontal: true)))
        {
            StatusMessage = "قُلب التخطيط أفقياً";
        }
    }

    [RelayCommand]
    private void MirrorCollageVertical()
    {
        if (CanEditCollageStructure && _session.ApplyCommand("قلب تخطيط الكولاج رأسياً", doc => CollageOperations.MirrorCollageLayout(doc, horizontal: false)))
        {
            StatusMessage = "قُلب التخطيط رأسياً";
        }
    }

    [RelayCommand]
    private void CompactCollageSlots()
    {
        if (CanCompactCollageSlots && _session.ApplyCommand("ضغط الفراغات بين الصور", CollageOperations.CompactFilledSlots))
        {
            StatusMessage = "ضُغطت الفراغات بين الصور";
        }
    }

    [RelayCommand]
    private void ShiftCollageSlotsForward()
    {
        if (CanShuffleCollage && _session.ApplyCommand("إزاحة صور الكولاج", doc => CollageOperations.ShiftFilledSlots(doc, 1)))
        {
            StatusMessage = "أُزيحت الصور خطوة للأمام";
        }
    }

    [RelayCommand]
    private void ShiftCollageSlotsBackward()
    {
        if (CanShuffleCollage && _session.ApplyCommand("إزاحة صور الكولاج للخلف", doc => CollageOperations.ShiftFilledSlots(doc, -1)))
        {
            StatusMessage = "أُزيحت الصور خطوة للخلف";
        }
    }

    [RelayCommand]
    private void SmartFitCollageLayout()
    {
        if (IsCollageMode && _session.ApplyCommand("توزيع ذكي حسب عدد الصور", CollageOperations.SmartFitLayoutForPhotoCount))
        {
            StatusMessage = "ضُبط التخطيط تلقائياً حسب الصور";
        }
    }

    [RelayCommand]
    private void EnableCollageOnPage()
    {
        if (IsCollageMode)
        {
            return;
        }

        CollageGridSpec spec = ResolveCollageSpecForActivePage();
        _session.ApplyCommand("تفعيل شبكة الكولاج", doc => CollageOperations.EnableOrUpdateCollageSpec(doc, spec));
        StatusMessage = "فُعّلت شبكة الكولاج";
    }

    [RelayCommand]
    private void DisableCollageGrid()
    {
        if (IsCollageMode)
        {
            RememberActiveCollageSpec();
            _session.ApplyCommand("إلغاء شبكة الكولاج", CollageOperations.DisableCollageGrid);
            StatusMessage = "أُزيلت شبكة الكولاج";
        }
    }

    [RelayCommand]
    private void ToggleCollageMode()
    {
        if (IsCollageMode)
        {
            DisableCollageGrid();
        }
        else
        {
            EnableCollageOnPage();
        }
    }

    [RelayCommand]
    private void ConvertCollageToFreeform()
    {
        if (!CanConvertOrShuffleCollage)
        {
            return;
        }

        ImmutableArray<NodeId> created = [];
        if (_session.ApplyCommand("تحويل الكولاج لعناصر حرة", doc => CollageOperations.ConvertCollageToFreeformNodes(doc, out created)))
        {
            if (!created.IsDefaultOrEmpty)
            {
                _session.SetSelection(created);
            }

            StatusMessage = $"حُوّلت {created.Length} خانات لعناصر حرة";
        }
    }

    [RelayCommand]
    private void AutoPackCollageSheet()
    {
        if (!IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand("أقصى تعبئة تلقائية للورقة", doc => CollageOperations.AutoPackMaxCellsOnSheet(doc));
        if (ActivePage.CollageLayout is { } layout)
        {
            StatusMessage = $"أقصى تعبئة: {layout.Spec.Rows}×{layout.Spec.Columns} ({layout.Slots.Length} خانات)";
        }
    }

    [RelayCommand]
    private void TransposeCollageGrid()
    {
        if (IsCollageMode)
        {
            _session.ApplyCommand("تبديل صفوف وأعمدة الكولاج", CollageOperations.TransposeGrid);
            StatusMessage = "عُكست صفوف وأعمدة الشبكة";
        }
    }

    [RelayCommand]
    private void ApplyCollageSpecToAllPages()
    {
        if (ActivePage.CollageLayout is not { } layout)
        {
            return;
        }

        CollageGridSpec spec = layout.Spec;
        _session.ApplyCommand(
            "تطبيق الشبكة الكل",
            doc => CollageOperations.ApplyCollageSpecToAllPages(doc, spec));
        StatusMessage = $"طُبّقت الشبكة ({Document.Pages.Length} صفحات)";
    }

    [RelayCommand]
    private void ResetAllSlotTransforms()
    {
        if (IsCollageMode)
        {
            _session.ApplyCommand("إعادة ضبط الخانات", CollageOperations.ResetAllSlotsTransformAndCrop);
            StatusMessage = "أُعيد ضبط كل الخانات";
        }
    }

    [RelayCommand]
    private void ShuffleCollageSlots()
    {
        if (!CanShuffleCollage)
        {
            return;
        }

        int seed = _collageShuffleCounter++;
        _session.ApplyCommand("خلط ترتيب صور الكولاج", doc => CollageOperations.ShuffleFilledSlots(doc, seed));
        StatusMessage = "خُلطت صور الشيت";
    }

    [RelayCommand]
    private void SyncSelectedSlotToSheet()
    {
        if (!IsCollageMode || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _session.ApplyCommand("تعميم إعدادات ومظهر الخانة", doc => CollageOperations.SyncSlotSettingsToAll(doc, sid));
        StatusMessage = "عُمّمت تعديلات الخانة";
    }

    [RelayCommand] private void SetSelectedSlotCoverMode() => SetSelectedSlotFitMode(CollageFitMode.Cover);
    [RelayCommand] private void SetSelectedSlotContainMode() => SetSelectedSlotFitMode(CollageFitMode.Contain);

    private void SetSelectedSlotFitMode(CollageFitMode fitMode)
    {
        if (_session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        string label = fitMode == CollageFitMode.Contain ? "احتواء كامل" : "ملء الخانة";
        _session.ApplyCommand(label, doc => CollageOperations.SetSlotStyle(doc, sid, fitMode: fitMode));
        StatusMessage = label;
    }

    [RelayCommand] private void SetSlotPresetWhiteBg() => ApplySlotPresetBackground(ColorRgba.White, "خلفية بيضاء للهوية");
    [RelayCommand] private void SetSlotPresetBlueBg() => ApplySlotPresetBackground(new ColorRgba(24, 90, 189, 255), "خلفية زرقاء رسمية");
    [RelayCommand] private void SetSlotPresetSkyBg() => ApplySlotPresetBackground(new ColorRgba(214, 236, 255, 255), "خلفية سماوية ناعمة");
    [RelayCommand] private void SetSlotPresetClearBg() => ApplySlotPresetBackground(null, "إزالة خلفية الخانة");

    private void ApplySlotPresetBackground(ColorRgba? color, string descriptionAr)
    {
        if (_session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _session.ApplyCommand(descriptionAr, doc =>
            CollageOperations.SetSlotStyle(doc, sid, backgroundColor: color, updateBackground: true));
        StatusMessage = descriptionAr;
    }

    [RelayCommand]
    private void DistributePendingAcrossPages()
    {
        if (HasPendingCollageAssets)
        {
            _session.ApplyCommand("توزيع الصور الفائضة", CollageOperations.DistributePendingAcrossPages);
            StatusMessage = $"وُزّعت الصور على {Document.Pages.Length} صفحات";
        }
    }

    [RelayCommand]
    private void ClearPendingCollageAssets()
    {
        if (HasPendingCollageAssets)
        {
            _session.ApplyCommand("مسح قائمة انتظار الكولاج", CollageOperations.ClearPendingAssets);
            StatusMessage = "فُرّغت قائمة الانتظار";
        }
    }

    [RelayCommand]
    private void ApplyMaskToAllSlots()
    {
        if (!IsCollageMode || ActivePage.CollageLayout is not { Slots.IsDefaultOrEmpty: false } layout)
        {
            return;
        }

        SlotId targetId = _session.SelectedCollageSlotId ?? layout.Slots[0].Id;
        double corner = Math.Clamp(CollageSlotCornerRadiusMm, 0.0, 25.0);
        _session.ApplyCommand(
            "تعميم القناع",
            doc => CollageOperations.SetSlotMask(doc, targetId, SelectedImageMask, corner, applyToAllSlots: true));
        StatusMessage = "طُبّق القناع على الكل";
    }

    [RelayCommand] private void ApplySlotStyle() => ApplySlotStyleCore(applyToAllSlots: false);
    [RelayCommand] private void ApplySlotStyleToAll() => ApplySlotStyleCore(applyToAllSlots: true);

    private void ApplySlotStyleCore(bool applyToAllSlots)
    {
        if (!IsCollageMode || ActivePage.CollageLayout is not { Slots.IsDefaultOrEmpty: false } layout)
        {
            return;
        }

        SlotId? targetId = _session.SelectedCollageSlotId ?? (applyToAllSlots ? layout.Slots[0].Id : null);
        if (targetId is not { } sid)
        {
            return;
        }

        double corner = Math.Clamp(CollageSlotCornerRadiusMm, 0.0, 25.0);
        double borderWidth = Math.Clamp(CollageSlotBorderWidthMm, 0.0, 10.0);
        StrokeSpec? border = borderWidth > 0.05
            ? new StrokeSpec(ToColorRgba(CollageSlotBorderColor), borderWidth)
            : null;
        ColorRgba? bgColor = CollageSlotHasBackground ? ToColorRgba(CollageSlotBackgroundColor) : null;
        ShadowSpec? shadow = CollageSlotHasShadow
            ? new ShadowSpec(new ColorRgba(15, 23, 42, 72), 0.7, 1.3, 2.4)
            : null;

        string label = applyToAllSlots ? "تعميم الإطار" : "تعديل إطار وزوايا الخانة";
        _session.ApplyCommand(label, doc =>
            CollageOperations.SetSlotStyle(
                doc,
                sid,
                mask: SelectedImageMask,
                cornerRadiusMm: corner,
                border: border,
                updateBorder: true,
                backgroundColor: bgColor,
                updateBackground: true,
                shadow: shadow,
                updateShadow: true,
                applyToAllSlots: applyToAllSlots));
        StatusMessage = applyToAllSlots ? "عُمّم الإطار على الكل" : "حُدّث إطار الخانة";
    }

    [RelayCommand]
    private void FillAllSlotsWithSelectedSlot()
    {
        if (!IsCollageMode || SelectedCollageSlot?.AssignedAssetId is not { IsEmpty: false } asset)
        {
            return;
        }

        _session.ApplyCommand(
            "تكرار صورة الخانة",
            doc => CollageOperations.SetAutoRepeatMode(doc, enabled: true, seedAsset: asset));
        StatusMessage = "عُمّمت الصورة على الكل";
    }

    [RelayCommand]
    private void ClearSelectedSlot()
    {
        if (_session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("تفريغ خانة الكولاج", doc => CollageOperations.ClearSlot(doc, sid));
            StatusMessage = "تم تفريغ خانة الكولاج";
        }
    }

    [RelayCommand]
    private void ClearAllCollageSlots()
    {
        if (IsCollageMode)
        {
            _session.ApplyCommand("تفريغ جميع خانات الكولاج", CollageOperations.ClearAllSlots);
            StatusMessage = "فُرّغت خانات الكولاج";
        }
    }

    [RelayCommand]
    private void ResetSelectedSlotTransform()
    {
        if (_session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("إعادة ضبط تأطير الخانة", doc => CollageOperations.ResetSlotTransformAndCrop(doc, sid));
            StatusMessage = "أُعيد ضبط تأطير الخانة";
        }
    }

    [RelayCommand]
    private void AutoDistributePendingCollageAssets()
    {
        if (HasPendingCollageAssets)
        {
            _session.ApplyCommand("توزيع الصور المنتظرة", CollageOperations.AutoDistributePendingToSlots);
            StatusMessage = "وُزّعت الصور المنتظرة";
        }
    }
}
