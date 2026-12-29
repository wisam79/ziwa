using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    public IReadOnlyList<CollageSlotShapeOption> AvailableCollageSlotShapes { get; } =
    [
        new(CollageSlotShapeKind.InheritMask, MaskShapeKind.None, "مستطيل"),
        new(CollageSlotShapeKind.Squircle, MaskShapeKind.None, "مربع ناعم"),
        new(CollageSlotShapeKind.Pill, MaskShapeKind.None, "كبسولة"),
        new(CollageSlotShapeKind.InheritMask, MaskShapeKind.Circle, "دائرة"),
        new(CollageSlotShapeKind.InheritMask, MaskShapeKind.Arch, "قوس"),
        new(CollageSlotShapeKind.Chamfer, MaskShapeKind.None, "مشطوف"),
        new(CollageSlotShapeKind.Notched, MaskShapeKind.None, "مثلوم"),
        new(CollageSlotShapeKind.Octagon, MaskShapeKind.None, "مثمّن"),
        new(CollageSlotShapeKind.InheritMask, MaskShapeKind.Hexagon, "سداسي"),
        new(CollageSlotShapeKind.Pentagon, MaskShapeKind.None, "خماسي"),
        new(CollageSlotShapeKind.InheritMask, MaskShapeKind.Diamond, "معيّن"),
        new(CollageSlotShapeKind.Triangle, MaskShapeKind.None, "مثلث"),
        new(CollageSlotShapeKind.Shield, MaskShapeKind.None, "درع"),
        new(CollageSlotShapeKind.Teardrop, MaskShapeKind.None, "قطرة"),
        new(CollageSlotShapeKind.Leaf, MaskShapeKind.None, "ورقة"),
        new(CollageSlotShapeKind.SlantedRight, MaskShapeKind.None, "مائل يمين"),
        new(CollageSlotShapeKind.SlantedLeft, MaskShapeKind.None, "مائل يسار"),
        new(CollageSlotShapeKind.WaveTopBottom, MaskShapeKind.None, "متموّج"),
        new(CollageSlotShapeKind.BlobOrganic, MaskShapeKind.None, "عضوي"),
        new(CollageSlotShapeKind.InheritMask, MaskShapeKind.Heart, "قلب"),
        new(CollageSlotShapeKind.InheritMask, MaskShapeKind.Star, "نجمة"),
        new(CollageSlotShapeKind.InheritMask, MaskShapeKind.Seal, "ختم"),
    ];

    public IReadOnlyList<CollageSpatialArrangementOption> AvailableCollageSpatialArrangements { get; } =
    [
        new(CollageSpatialArrangementKind.ScatterPolaroid, "مبعثر"),
        new(CollageSpatialArrangementKind.StaggeredCascade, "مدرّج"),
        new(CollageSpatialArrangementKind.SpotlightCenter, "مركز بارز"),
        new(CollageSpatialArrangementKind.GridReset, "انتظام"),
    ];

    [ObservableProperty] private double _slotCornerTopLeftMm;
    [ObservableProperty] private double _slotCornerTopRightMm;
    [ObservableProperty] private double _slotCornerBottomRightMm;
    [ObservableProperty] private double _slotCornerBottomLeftMm;
    [ObservableProperty] private double _collageSlotOffsetXMm;
    [ObservableProperty] private double _collageSlotOffsetYMm;
    [ObservableProperty] private double _collageSlotFrameScalePercent = 100.0;
    [ObservableProperty] private double _collageSlotFrameRotationDeg;
    [ObservableProperty] private int _collageSlotZOrder;

    partial void OnSlotCornerTopLeftMmChanged(double value) => ApplyCustomSlotCornersLive();
    partial void OnSlotCornerTopRightMmChanged(double value) => ApplyCustomSlotCornersLive();
    partial void OnSlotCornerBottomRightMmChanged(double value) => ApplyCustomSlotCornersLive();
    partial void OnSlotCornerBottomLeftMmChanged(double value) => ApplyCustomSlotCornersLive();

    private void ApplyCustomSlotCornersLive()
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        var radii = new CornerRadiiMm(
            Math.Clamp(SlotCornerTopLeftMm, 0.0, 40.0),
            Math.Clamp(SlotCornerTopRightMm, 0.0, 40.0),
            Math.Clamp(SlotCornerBottomRightMm, 0.0, 40.0),
            Math.Clamp(SlotCornerBottomLeftMm, 0.0, 40.0));
        _session.ApplyCommand(
            "أركان الخانة المستقلة",
            doc => CollageOperations.SetSlotCustomCornerRadii(doc, sid, radii),
            coalesceKey: $"slot.corners:{sid.Value}");
    }

    partial void OnCollageSlotOffsetXMmChanged(double value) => ApplySlotFrameGeometryLive("slot.offsetX");
    partial void OnCollageSlotOffsetYMmChanged(double value) => ApplySlotFrameGeometryLive("slot.offsetY");
    partial void OnCollageSlotFrameScalePercentChanged(double value) => ApplySlotFrameGeometryLive("slot.frameScale");
    partial void OnCollageSlotFrameRotationDegChanged(double value) => ApplySlotFrameGeometryLive("slot.frameRot");

    private void ApplySlotFrameGeometryLive(string coalesceKey)
    {
        if (_isSyncingInspectorFields || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _session.ApplyCommand(
            "تحويل موضع الإطار",
            doc => CollageOperations.SetSlotFrameGeometry(
                doc,
                sid,
                offsetXMm: Math.Clamp(CollageSlotOffsetXMm, -200.0, 200.0),
                offsetYMm: Math.Clamp(CollageSlotOffsetYMm, -200.0, 200.0),
                frameScale: Math.Clamp(CollageSlotFrameScalePercent / 100.0, 0.35, 1.8),
                frameRotationDeg: Math.Clamp(CollageSlotFrameRotationDeg, -45.0, 45.0)),
            coalesceKey: $"{coalesceKey}:{sid.Value}");
    }

    [RelayCommand]
    private void ApplyCollageSlotShape(CollageSlotShapeOption? option)
    {
        if (option is null || _session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        _session.ApplyCommand(
            $"شكل الخانة: {option.TitleAr}",
            doc => CollageOperations.SetSlotShape(doc, sid, option.Shape, option.FallbackMask));
        StatusMessage = $"شكل الخانة: {option.TitleAr}";
    }

    [RelayCommand]
    private void ApplySelectedSlotShapeToAll()
    {
        if (!IsCollageMode || SelectedCollageSlot is not { } slot)
        {
            return;
        }

        _session.ApplyCommand(
            "تعميم شكل الخانة على الكل",
            doc => CollageOperations.SetSlotShape(doc, slot.Id, slot.Shape, slot.Mask, applyToAllSlots: true));
        StatusMessage = "عُمّم الشكل على الكل";
    }

    [RelayCommand]
    private void ApplyAlternatingCollageShapes()
    {
        if (IsCollageMode && _session.ApplyCommand("تنويع أشكال الخانات", CollageOperations.ApplyAlternatingShapes))
        {
            StatusMessage = "طُبّقت أشكال متنوّعة";
        }
    }

    [RelayCommand]
    private void ApplyCornerRadiiPreset(string? presetKey)
    {
        if (_session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        CornerRadiiMm? radii = presetKey switch
        {
            "archTop" => new CornerRadiiMm(22.0, 22.0, 0.0, 0.0),
            "leaf" => new CornerRadiiMm(18.0, 0.0, 18.0, 0.0),
            "ticket" => new CornerRadiiMm(0.0, 18.0, 0.0, 18.0),
            _ => null,
        };
        _session.ApplyCommand("نمط أركان الخانة", doc => CollageOperations.SetSlotCustomCornerRadii(doc, sid, radii));
    }

    [RelayCommand]
    private void ResetSelectedSlotGeometry()
    {
        if (_session.SelectedCollageSlotId is { } sid &&
            _session.ApplyCommand("إعادة موضع الخانة", doc => CollageOperations.ResetSlotFrameGeometry(doc, sid)))
        {
            StatusMessage = "أُعيد موضع وحجم الإطار";
        }
    }

    [RelayCommand]
    private void ResetAllSlotGeometries()
    {
        if (IsCollageMode && _session.ApplyCommand("إعادة مواضع كل الخانات", CollageOperations.ResetAllSlotFrameGeometries))
        {
            StatusMessage = "انتظمت كل الخانات";
        }
    }

    [RelayCommand]
    private void BringSelectedSlotToFront()
    {
        if (_session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("تقديم الخانة للأمام", doc => CollageOperations.SetSlotZOrder(doc, sid, toFront: true));
        }
    }

    [RelayCommand]
    private void SendSelectedSlotToBack()
    {
        if (_session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("تأخير الخانة للخلف", doc => CollageOperations.SetSlotZOrder(doc, sid, toFront: false));
        }
    }

    [RelayCommand]
    private void BringSelectedSlotForward()
    {
        if (_session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("رفع طبقة الخانة", doc => CollageOperations.StepSlotZOrder(doc, sid, 1));
        }
    }

    [RelayCommand]
    private void SendSelectedSlotBackward()
    {
        if (_session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("خفض طبقة الخانة", doc => CollageOperations.StepSlotZOrder(doc, sid, -1));
        }
    }

    [RelayCommand]
    private void AddFloatingCollageSlot()
    {
        if (!IsCollageMode)
        {
            return;
        }

        SlotId? created = null;
        if (_session.ApplyCommand("إضافة خانة عائمة", doc => CollageOperations.AddFloatingSlot(doc, out created)) &&
            created is { } newId)
        {
            _session.SelectCollageSlot(newId);
            StatusMessage = "أُضيفت خانة عائمة";
        }
    }

    [RelayCommand]
    private void DuplicateSelectedSlotAsFloating()
    {
        if (_session.SelectedCollageSlotId is not { } sid)
        {
            return;
        }

        SlotId? created = null;
        if (_session.ApplyCommand("تكرار كخانة عائمة", doc => CollageOperations.DuplicateSlotAsFloating(doc, sid, out created)) &&
            created is { } newId)
        {
            _session.SelectCollageSlot(newId);
            StatusMessage = "كُررت الخانة عائمة";
        }
    }

    [RelayCommand]
    private void ApplyCollageSpatialArrangement(CollageSpatialArrangementOption? option)
    {
        if (!IsCollageMode || option is null)
        {
            return;
        }

        _session.ApplyCommand(
            $"توزيع مكاني: {option.TitleAr}",
            doc => CollageOperations.ApplySpatialArrangement(doc, option.Kind));
        StatusMessage = $"طُبّق توزيع {option.TitleAr}";
    }

    private void SyncCollageGeometryInspectorFields()
    {
        bool prev = _isSyncingInspectorFields;
        _isSyncingInspectorFields = true;
        try
        {
            if (SelectedCollageSlot is { } slot)
            {
                CornerRadiiMm radii = slot.CustomCornerRadii ?? CornerRadiiMm.Uniform(slot.CornerRadiusMm);
                SlotCornerTopLeftMm = Math.Round(radii.TopLeft, 1);
                SlotCornerTopRightMm = Math.Round(radii.TopRight, 1);
                SlotCornerBottomRightMm = Math.Round(radii.BottomRight, 1);
                SlotCornerBottomLeftMm = Math.Round(radii.BottomLeft, 1);
                CollageSlotOffsetXMm = Math.Round(slot.OffsetXMm, 1);
                CollageSlotOffsetYMm = Math.Round(slot.OffsetYMm, 1);
                CollageSlotFrameScalePercent = Math.Round(slot.EffectiveFrameScale * 100.0, 0);
                CollageSlotFrameRotationDeg = Math.Round(slot.FrameRotationDeg, 1);
                CollageSlotZOrder = slot.ZOrder;
            }
        }
        finally
        {
            _isSyncingInspectorFields = prev;
        }
    }

    private void RegisterCollageGeometryCommands()
    {
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.addFloatingSlot"), "إضافة خانة عائمة جديدة", string.Empty, "كولاج",
            () => IsCollageMode, _ => { AddFloatingCollageSlot(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.duplicateFloatingSlot"), "تكرار الخانة كخانة عائمة", string.Empty, "كولاج",
            () => IsCollageSlotSelected, _ => { DuplicateSelectedSlotAsFloating(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.alternatingShapes"), "تنويع أشكال خانات الكولاج", string.Empty, "كولاج",
            () => IsCollageMode, _ => { ApplyAlternatingCollageShapes(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.bringSlotFront"), "تقديم الخانة للمقدمة", string.Empty, "كولاج",
            () => IsCollageSlotSelected, _ => { BringSelectedSlotToFront(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.sendSlotBack"), "تأخير الخانة للخلفية", string.Empty, "كولاج",
            () => IsCollageSlotSelected, _ => { SendSelectedSlotToBack(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.resetSlotGeometry"), "إعادة موضع وحجم الخانة", string.Empty, "كولاج",
            () => IsCollageSlotSelected, _ => { ResetSelectedSlotGeometry(); return Task.CompletedTask; }));
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.resetAllGeometries"), "إعادة انتظام كل الخانات", string.Empty, "كولاج",
            () => IsCollageMode, _ => { ResetAllSlotGeometries(); return Task.CompletedTask; }));
    }
}
