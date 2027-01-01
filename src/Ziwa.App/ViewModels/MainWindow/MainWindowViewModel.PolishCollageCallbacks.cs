using Avalonia.Controls.Notifications;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Collage;
using Ziwa.Application.Interaction;
using Ziwa.Application.Pages;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    partial void OnSelectedCollagePresetOptionChanged(CollagePresetOption? value)
    {
        if (_isSyncingInspectorFields || value is null || !IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand($"تطبيق قالب الكولاج: {value.TitleAr}", doc => CollageOperations.EnableOrUpdateCollageSpec(doc, value.Spec));
        StatusMessage = $"تم تطبيق قالب {value.TitleAr}";
    }

    partial void OnSelectedCollageSizingOptionChanged(CollageSizingModeOption? value)
    {
        OnPropertyChanged(nameof(IsCollageFixedPhysicalSizing));
        if (_isSyncingInspectorFields || value is null || !IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand(
            "تغيير نمط مقاس الكولاج",
            doc => CollageOperations.UpdateCollageLayoutStyle(doc, sizingMode: value.Mode),
            coalesceKey: "collage.sizingMode");
    }

    partial void OnSelectedCollageAlignmentOptionChanged(GridAlignmentOption? value)
    {
        if (_isSyncingInspectorFields || value is null || !IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand(
            "محاذاة شبكة الكولاج",
            doc => CollageOperations.UpdateCollageLayoutStyle(doc, alignment: value.Alignment),
            coalesceKey: "collage.alignment");
    }

    partial void OnCollageGapInputMmChanged(double value)
    {
        if (_isSyncingInspectorFields)
        {
            return;
        }

        if (IsCollageGapLinked)
        {
            _isSyncingInspectorFields = true;
            try
            {
                CollageGapYInputMm = value;
            }
            finally
            {
                _isSyncingInspectorFields = false;
            }
        }

        if (IsCollageMode)
        {
            double gx = Math.Clamp(value, 0.0, 25.0);
            double? gy = IsCollageGapLinked ? gx : null;
            _session.ApplyCommand(
                "تعديل فجوة الكولاج",
                doc => CollageOperations.UpdateCollageLayoutStyle(doc, gapXMm: gx, gapYMm: gy),
                coalesceKey: "collage.gap");
        }
    }

    partial void OnCollageGapYInputMmChanged(double value)
    {
        if (_isSyncingInspectorFields || !IsCollageMode || IsCollageGapLinked)
        {
            return;
        }

        double gy = Math.Clamp(value, 0.0, 25.0);
        _session.ApplyCommand(
            "تعديل الفجوة الرأسية",
            doc => CollageOperations.UpdateCollageLayoutStyle(doc, gapYMm: gy),
            coalesceKey: "collage.gapY");
    }

    partial void OnCollageMarginInputMmChanged(double value)
    {
        if (_isSyncingInspectorFields || !IsCollageMode)
        {
            return;
        }

        double margin = Math.Clamp(value, 0.0, 30.0);
        _session.ApplyCommand(
            "تعديل هامش الكولاج",
            doc => CollageOperations.UpdateCollageLayoutStyle(doc, marginMm: margin),
            coalesceKey: "collage.margin");
    }

    partial void OnIsCollageGapLinkedChanged(bool value)
    {
        if (!_isSyncingInspectorFields && value)
        {
            CollageGapYInputMm = CollageGapInputMm;
            if (IsCollageMode)
            {
                double gx = Math.Clamp(CollageGapInputMm, 0.0, 25.0);
                _session.ApplyCommand(
                    "توحيد فجوات الكولاج",
                    doc => CollageOperations.UpdateCollageLayoutStyle(doc, gapXMm: gx, gapYMm: gx),
                    coalesceKey: "collage.gap");
            }
        }
    }

    partial void OnSelectedSlotWidthPercentChanged(double value)
    {
        if (_isSyncingInspectorFields || !CanResizeSelectedSlotWidth || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _syncedSlotWidthPercent = value;
        _session.ApplyCommand(
            "تعديل عرض الخلية",
            doc => CollageOperations.ResizeSlotProportion(doc, sid, CollageSplitAxis.Vertical, value),
            coalesceKey: $"slot.size.w:{sid.Value}");
    }

    partial void OnSelectedSlotHeightPercentChanged(double value)
    {
        if (_isSyncingInspectorFields || !CanResizeSelectedSlotHeight || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _syncedSlotHeightPercent = value;
        _session.ApplyCommand(
            "تعديل ارتفاع الخلية",
            doc => CollageOperations.ResizeSlotProportion(doc, sid, CollageSplitAxis.Horizontal, value),
            coalesceKey: $"slot.size.h:{sid.Value}");
    }

    partial void OnCollageShowPrintCutGuidesChanged(bool value)
    {
        if (_isSyncingInspectorFields || !IsCollageMode)
        {
            return;
        }

        _session.ApplyCommand(
            value ? "إظهار علامات القص" : "إخفاء علامات القص",
            doc => CollageOperations.SetPrintCutGuides(doc, value));
    }

    partial void OnCollageSlotCornerRadiusMmChanged(double value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        double corner = Math.Clamp(value, 0.0, 25.0);
        _syncedSlotCornerRadiusMm = corner;
        _session.ApplyCommand(
            "تدوير زوايا الخانة",
            doc => CollageOperations.SetSlotStyle(doc, sid, cornerRadiusMm: corner),
            coalesceKey: $"slot.corner:{sid.Value}");
    }

    partial void OnCollageSlotBorderWidthMmChanged(double value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        double borderWidth = Math.Clamp(value, 0.0, 10.0);
        StrokeSpec? border = borderWidth > 0.05
            ? new StrokeSpec(ToColorRgba(CollageSlotBorderColor), borderWidth)
            : null;
        _syncedSlotBorder = border;
        _session.ApplyCommand(
            "سمك إطار الخانة",
            doc => CollageOperations.SetSlotBorder(doc, sid, border),
            coalesceKey: $"slot.border.width:{sid.Value}");
    }

    partial void OnCollageSlotBorderColorChanged(Color value)
    {
        if (_isSyncingInspectorFields ||
            _session.SelectedCollageSlotId is not { } sid ||
            CollageSlotBorderWidthMm <= 0.0)
        {
            return;
        }

        var border = new StrokeSpec(ToColorRgba(value), Math.Clamp(CollageSlotBorderWidthMm, 0.1, 10.0));
        _session.ApplyCommand(
            "تغيير لون إطار الخانة",
            doc => CollageOperations.SetSlotBorder(doc, sid, border),
            coalesceKey: "slot.border.color");
    }

    partial void OnCollageSlotHasBackgroundChanged(bool value) =>
        ApplyLiveSlotBackground(coalesceKey: null);

    partial void OnCollageSlotBackgroundColorChanged(Color value)
    {
        if (!_isSyncingInspectorFields && _session.SelectedCollageSlotId is not null)
        {
            if (!CollageSlotHasBackground)
            {
                CollageSlotHasBackground = true;
            }
            else
            {
                ApplyLiveSlotBackground("slot.bg.color");
            }
        }
    }

    partial void OnCollageSlotHasShadowChanged(bool value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        ShadowSpec? shadow = value ? new ShadowSpec(new ColorRgba(15, 23, 42, 72), 0.7, 1.3, 2.4) : null;
        _session.ApplyCommand(
            value ? "إضافة ظل لخانة الكولاج" : "إزالة ظل خانة الكولاج",
            doc => CollageOperations.SetSlotStyle(doc, sid, shadow: shadow, updateShadow: true));
    }

    partial void OnCollageSlotRotationDegChanged(double value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _session.ApplyCommand(
            "تدوير دقيق لصورة الخانة",
            doc => CollageOperations.TransformSlotContent(doc, sid, rotationDeg: value),
            coalesceKey: "slot.rotation");
    }

    partial void OnCollageSlotOpacityPercentChanged(double value)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        double opacity = Math.Clamp(value / 100.0, 0.0, 1.0);
        _session.ApplyCommand(
            "شفافية صورة الخانة",
            doc => CollageOperations.TransformSlotContent(doc, sid, opacity: opacity),
            coalesceKey: "slot.opacity");
    }

    private void ApplyLiveSlotBackground(string? coalesceKey)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        ColorRgba? bg = CollageSlotHasBackground ? ToColorRgba(CollageSlotBackgroundColor) : null;
        _session.ApplyCommand(
            CollageSlotHasBackground ? "تلوين خلفية خانة الكولاج" : "إلغاء خلفية خانة الكولاج",
            doc => CollageOperations.SetSlotStyle(doc, sid, backgroundColor: bg, updateBackground: true),
            coalesceKey: coalesceKey);
    }

    partial void OnSelectedPaperPresetChanged(PaperPresetOption? value)
    {
        if (_isSyncingInspectorFields || value is null)
        {
            return;
        }

        PageWidthInputMm = value.WidthMm;
        PageHeightInputMm = value.HeightMm;
        ApplyPageGeometry();
    }

    partial void OnSelectedTextColorChanged(Color value) =>
        EditSelectedText("تغيير لون النص", nameof(SelectedTextColor),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, color: ToColorRgba(value)));

    partial void OnSelectedShapeFillColorChanged(Color value)
    {
        if (!_isSyncingInspectorFields && SelectedNodes.Count == 1 && SelectedNodes[0] is ShapeNode shape)
        {
            var rgba = ToColorRgba(value);
            _session.ApplyCommand("تغيير لون الشكل", doc =>
                FreeformSceneOperations.UpdateShapeNodeStyle(doc, shape.Id, fillColor: rgba), coalesceKey: "shape.fill");
        }
    }

    partial void OnSelectedSvgTintColorChanged(Color value)
    {
        if (!_isSyncingInspectorFields && SelectedNodes.Count == 1 && SelectedNodes[0] is SvgNode svg)
        {
            var rgba = ToColorRgba(value);
            _session.ApplyCommand("تلوين الشعار", doc =>
                FreeformSceneOperations.SetSvgTint(doc, svg.Id, rgba), coalesceKey: "svg.tint");
        }
    }

    [RelayCommand]
    private void ApplySelectedShapeStyle()
    {
        if (SelectedNodes.Count != 1 || SelectedNodes[0] is not ShapeNode shape)
        {
            return;
        }

        ColorRgba fillRgba = ToColorRgba(SelectedShapeFillColor);
        ColorRgba strokeRgba = ToColorRgba(SelectedShapeStrokeColor);
        double opacity = Math.Clamp(SelectedShapeOpacityPercent / 100.0, 0.05, 1.0);
        double strokeW = Math.Clamp(SelectedShapeStrokeWidthMm, 0.0, 20.0);
        _session.ApplyCommand("تعديل نمط الشكل", doc =>
            FreeformSceneOperations.UpdateShapeNodeStyle(
                doc,
                shape.Id,
                fillColor: fillRgba,
                strokeColor: strokeRgba,
                opacity: opacity,
                strokeWidthMm: strokeW));
        StatusMessage = "تم تحديث نمط الشكل";
    }

    [RelayCommand]
    private void ClearSvgTint()
    {
        if (SelectedNodes.Count != 1 || SelectedNodes[0] is not SvgNode svg)
        {
            return;
        }

        _session.ApplyCommand("إزالة تلوين الشعار", doc => FreeformSceneOperations.SetSvgTint(doc, svg.Id, null));
        StatusMessage = "استُعيدت ألوان الشعار";
    }

    [RelayCommand]
    private void SwapPageOrientation()
    {
        if (Math.Abs(PageWidthInputMm - PageHeightInputMm) < 0.1)
        {
            return;
        }

        double prevWidth = PageWidthInputMm;
        PageWidthInputMm = PageHeightInputMm;
        PageHeightInputMm = prevWidth;
        ApplyPageGeometry();
    }

    [RelayCommand]
    private void ApplyPageGeometry()
    {
        double w = Math.Clamp(PageWidthInputMm, 10.0, 2000.0);
        double h = Math.Clamp(PageHeightInputMm, 10.0, 2000.0);
        double bleed = Math.Clamp(PageBleedInputMm, 0.0, 25.0);

        _session.ApplyCommand("تغيير مقاس الورقة والنزيف", doc =>
        {
            ZiwaDocument updated = MultiPageOperations.SyncPaperAndBleedAcrossAllPages(
                doc,
                w,
                h,
                bleed,
                doc.ActivePage.SafeMarginMm);

            return CollageOperations.ReflowAllPagesCollageAfterPaperChange(updated);
        });

        StatusMessage = $"مقاس الورقة: {w:0.#}×{h:0.#} مم";
        ShowToast("مقاس الورقة", StatusMessage, NotificationType.Success);
    }

    [RelayCommand]
    private void ApplyCollageGridAdjustments()
    {
        if (ActivePage.CollageLayout is not { } layout)
        {
            return;
        }

        int rows = Math.Clamp(CollageRowsInput, 1, 12);
        int cols = Math.Clamp(CollageColumnsInput, 1, 12);
        double cellW = Math.Clamp(CollageCellWidthInputMm, 10.0, 250.0);
        double cellH = Math.Clamp(CollageCellHeightInputMm, 10.0, 250.0);
        double gapX = Math.Clamp(CollageGapInputMm, 0.0, 25.0);
        double gapY = IsCollageGapLinked ? gapX : Math.Clamp(CollageGapYInputMm, 0.0, 25.0);
        double margin = Math.Clamp(CollageMarginInputMm, 0.0, 30.0);
        CollageSizingMode sizing = SelectedCollageSizingOption?.Mode ?? CollageSizingMode.FixedPhysicalCellMm;
        GridAlignment9 alignment = SelectedCollageAlignmentOption?.Alignment ?? GridAlignment9.MiddleCenter;

        CollageGridSpec nextSpec = layout.Spec with
        {
            PresetId = "custom",
            SizingMode = sizing,
            Rows = rows,
            Columns = cols,
            CellWidthMm = cellW,
            CellHeightMm = cellH,
            GapXMm = gapX,
            GapYMm = gapY,
            MarginMm = margin,
            Alignment = alignment,
            MixedBands = default,
            CustomCells = default,
            ShowPrintCutGuides = CollageShowPrintCutGuides,
        };

        _session.ApplyCommand("تعديل شبكة الكولاج", doc => CollageOperations.EnableOrUpdateCollageSpec(doc, nextSpec));
        StatusMessage = $"تم تحديث شبكة الكولاج ({rows}×{cols})";
    }

    [RelayCommand] private void SelectCreativePresetsCategory() => SelectedCollagePresetCategory = CollagePresetCategory.Creative;
    [RelayCommand] private void SelectIdentityPresetsCategory() => SelectedCollagePresetCategory = CollagePresetCategory.Identity;

    [RelayCommand]
    private void ApplyCollagePreset(CollagePresetOption? option)
    {
        if (option is null)
        {
            return;
        }

        SelectedCollagePresetOption = option;
        if (!IsCollageMode)
        {
            EnableCollageOnPage();
        }
    }
}
