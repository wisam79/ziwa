using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [RelayCommand]
    private void ApplyNumericTransform()
    {
        if (SelectedNodes.Count != 1)
        {
            return;
        }

        SceneNode single = SelectedNodes[0];
        var nextRect = new RectMm(
            SelectedNodeXMm,
            SelectedNodeYMm,
            Math.Max(2.0, SelectedNodeWidthMm),
            Math.Max(2.0, SelectedNodeHeightMm));
        double opacity = Math.Clamp(SelectedNodeOpacityPercent / 100.0, 0.05, 1.0);
        _session.ApplyCommand(
            "ضبط الأبعاد والموقع",
            doc => FreeformSceneOperations.SetNodeTransform(doc, single.Id, nextRect, SelectedNodeRotationDeg, opacity));
        StatusMessage = "حُدّث الموضع والأبعاد";
    }

    [RelayCommand] private void AlignSelectionLeft() => AlignSelectedNodes(PageAlignmentKind.Left, "محاذاة لليسار");
    [RelayCommand] private void AlignSelectionCenterH() => AlignSelectedNodes(PageAlignmentKind.CenterH, "توسيط أفقي");
    [RelayCommand] private void AlignSelectionRight() => AlignSelectedNodes(PageAlignmentKind.Right, "محاذاة لليمين");
    [RelayCommand] private void AlignSelectionTop() => AlignSelectedNodes(PageAlignmentKind.Top, "محاذاة للأعلى");
    [RelayCommand] private void AlignSelectionCenterV() => AlignSelectedNodes(PageAlignmentKind.CenterV, "توسيط رأسي");
    [RelayCommand] private void AlignSelectionBottom() => AlignSelectedNodes(PageAlignmentKind.Bottom, "محاذاة للأسفل");

    private void AlignSelectedNodes(PageAlignmentKind kind, string descriptionAr)
    {
        if (HasSelection && _session.ApplyCommand(descriptionAr, doc => FreeformSceneOperations.AlignSelectionToPage(doc, _session.SelectedNodeIds, kind)))
        {
            StatusMessage = $"تم تنفيذ: {descriptionAr}";
        }
    }

    [RelayCommand] private void AlignTextRight() => ApplyTextAlignment(TextAlignmentKind.Right);
    [RelayCommand] private void AlignTextCenter() => ApplyTextAlignment(TextAlignmentKind.Center);
    [RelayCommand] private void AlignTextLeft() => ApplyTextAlignment(TextAlignmentKind.Left);

    private void ApplyTextAlignment(TextAlignmentKind alignment)
    {
        if (!HasSelectedTextCurve)
        {
            EditSelectedText("تغيير محاذاة النص", nameof(TextNode.Alignment),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, alignment: alignment));
        }
    }

    partial void OnSelectedTextDirectionOptionChanged(TextDirectionOption? value)
    {
        if (value is not null)
        {
            EditSelectedText("تغيير اتجاه قراءة النص", nameof(SelectedTextDirectionOption),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, direction: value.Mode));
        }
    }

    partial void OnSelectedTextLineHeightChanged(double value)
    {
        if (!HasSelectedTextCurve)
        {
            EditSelectedText("تغيير تباعد الأسطر", nameof(SelectedTextLineHeight),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, lineHeight: value));
        }
    }

    partial void OnSelectedTextWrapToFrameChanged(bool value)
    {
        if (!HasSelectedTextCurve)
        {
            EditSelectedText("تغيير التفاف النص", nameof(SelectedTextWrapToFrame),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, wrapToFrame: value));
        }
    }

    partial void OnSelectedTextBoldChanged(bool value) =>
        EditSelectedText("تغيير سُمك الخط", nameof(SelectedTextBold),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, fontWeight: value ? 700 : 400));

    partial void OnSelectedTextFontWeightOptionChanged(FontWeightOption? value)
    {
        if (value is not null)
        {
            EditSelectedText("تغيير وزن الخط", nameof(SelectedTextFontWeightOption),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, fontWeight: value.Weight));
        }
    }

    partial void OnSelectedTextItalicChanged(bool value) =>
        EditSelectedText("تغيير إمالة النص", nameof(SelectedTextItalic),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, isItalic: value));

    partial void OnSelectedTextUnderlineChanged(bool value) =>
        EditSelectedText("تغيير تسطير النص", nameof(SelectedTextUnderline),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, isUnderline: value));

    partial void OnSelectedTextStrikethroughChanged(bool value) =>
        EditSelectedText("تغيير شطب النص", nameof(SelectedTextStrikethrough),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, isStrikethrough: value));

    partial void OnSelectedTextParagraphSpacingPtChanged(double value)
    {
        if (!HasSelectedTextCurve && double.IsFinite(value))
        {
            EditSelectedText("تعديل تباعد الفقرات", nameof(SelectedTextParagraphSpacingPt),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, paragraphSpacingPt: value));
        }
    }

    [RelayCommand]
    private void ToggleTextFramingMode()
    {
        if (!IsProjectEditable || SelectedNodes is not [TextNode { IsLocked: false, IsVisible: true } text])
        {
            return;
        }

        bool toParagraph = !text.WrapToFrame;
        TextNode sample = toParagraph && text.Curve is not null ? text with { Curve = null } : text;
        Rendering.MeasuredTextMetrics metrics = SceneRenderer.MeasureTextMetrics(sample);
        if (_session.ApplyCommand(
            toParagraph ? "تحويل إلى نص فقرة" : "تحويل إلى نص نقطي",
            doc => FreeformSceneOperations.ConvertTextFramingMode(
                doc,
                text.Id,
                toParagraph,
                metrics.TightWidthMm,
                metrics.TightHeightMm,
                metrics.VisualLines)))
        {
            StatusMessage = toParagraph ? "نص فقرة" : "نص نقطي";
        }
    }

    [RelayCommand]
    private void FitTextFrameToContent()
    {
        if (!IsProjectEditable || SelectedNodes is not [TextNode { IsLocked: false, IsVisible: true } text])
        {
            return;
        }

        Rendering.MeasuredTextMetrics metrics = SceneRenderer.MeasureTextMetrics(text);
        if (_session.ApplyCommand(
            "ملاءمة إطار النص",
            doc => FreeformSceneOperations.FitTextFrameToContent(
                doc,
                text.Id,
                metrics.TightWidthMm,
                metrics.TightHeightMm)))
        {
            StatusMessage = "ضُبط إطار النص";
        }
    }

    [RelayCommand] private void IncreaseTextFontSize() => StepSelectedTextSize(2.0, "تكبير الخط");
    [RelayCommand] private void DecreaseTextFontSize() => StepSelectedTextSize(-2.0, "تصغير الخط");

    private void StepSelectedTextSize(double deltaPt, string labelAr)
    {
        if (!IsProjectEditable || SelectedNodes is not [TextNode { IsLocked: false, IsVisible: true } text])
        {
            return;
        }

        _session.ApplyCommand(
            labelAr,
            doc => FreeformSceneOperations.StepTextFontSize(doc, text.Id, deltaPt),
            $"text.{text.Id.Value:N}.stepSize");
    }

    [RelayCommand] private void TransformTextUpperCase() => ApplyTextCase(TextCaseTransformKind.Upper, "تحويل الأحرف اللاتينية لكبيرة");
    [RelayCommand] private void TransformTextLowerCase() => ApplyTextCase(TextCaseTransformKind.Lower, "تحويل الأحرف اللاتينية لصغيرة");
    [RelayCommand] private void TransformTextTitleCase() => ApplyTextCase(TextCaseTransformKind.Title, "تحويل لأحرف كبيرة");

    private void ApplyTextCase(TextCaseTransformKind kind, string descriptionAr)
    {
        if (IsProjectEditable && SelectedNodes is [TextNode { IsLocked: false, IsVisible: true } text])
        {
            _session.ApplyCommand(descriptionAr, doc => FreeformSceneOperations.TransformTextCase(doc, text.Id, kind));
        }
    }

    partial void OnSelectedTextCurveOptionChanged(TextCurveOption? value)
    {
        OnPropertyChanged(nameof(HasSelectedTextCurve));
        OnPropertyChanged(nameof(HasSelectedTextArc));
        if (value is not null)
        {
            EditSelectedText("تغيير مسار النص", nameof(SelectedTextCurveOption),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, curveKind: value.Kind));
        }
    }

    partial void OnSelectedTextCurveBendChanged(double value)
    {
        if (HasSelectedTextArc)
        {
            EditSelectedText("تعديل شدة انحناء النص", nameof(SelectedTextCurveBend),
                (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, curveBendFactor: value));
        }
    }

    partial void OnSelectedTextLetterSpacingEmChanged(double value) =>
        EditSelectedText("تعديل تباعد أحرف النص", nameof(SelectedTextLetterSpacingEm),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, letterSpacingEm: value));

    private void EditTextEffect(string description, string property, Func<TextEffectSpec, TextEffectSpec> change) =>
        EditSelectedText(description, property, (doc, id) => FreeformSceneOperations.UpdateTextNodeEffects(doc, id, change));

    partial void OnSelectedTextHasOutlineChanged(bool value) =>
        EditTextEffect("تغيير حد النص", nameof(SelectedTextHasOutline), fx => fx with
        {
            Outline = value ? fx.Outline ?? new StrokeSpec(ColorRgba.White, DefaultOutlineWidthMm) : null,
        });

    partial void OnSelectedTextOutlineColorChanged(Color value) =>
        EditTextEffect("تغيير لون حد النص", nameof(SelectedTextOutlineColor), fx => fx.Outline is { } outline
            ? fx with { Outline = outline with { Color = ToColorRgba(value) } } : fx);

    partial void OnSelectedTextOutlineWidthMmChanged(double value)
    {
        if (double.IsFinite(value))
        {
            EditTextEffect("تغيير سُمك حد النص", nameof(SelectedTextOutlineWidthMm), fx => fx.Outline is { } outline
                ? fx with { Outline = outline with { WidthMm = Math.Clamp(value, 0.1, 5.0) } } : fx);
        }
    }

    partial void OnSelectedTextHasPillChanged(bool value)
    {
        if (!HasSelectedTextCurve)
        {
            EditTextEffect("تغيير خلفية النص", nameof(SelectedTextHasPill), fx => fx with
            {
                PillBackgroundColor = value ? fx.PillBackgroundColor ?? DefaultPillColor : null,
            });
        }
    }

    partial void OnSelectedTextPillColorChanged(Color value)
    {
        if (!HasSelectedTextCurve)
        {
            EditTextEffect("تغيير لون خلفية النص", nameof(SelectedTextPillColor), fx => fx.PillBackgroundColor is not null
                ? fx with { PillBackgroundColor = ToColorRgba(value) } : fx);
        }
    }

    partial void OnSelectedTextHasShadowChanged(bool value) =>
        EditTextEffect("تغيير ظل النص", nameof(SelectedTextHasShadow), fx => fx with
        {
            Shadow = value ? fx.Shadow ?? new ShadowSpec(new ColorRgba(15, 23, 42, 70), 0.4, 0.8, 1.4) : null,
        });

    private bool CanEditLayers => IsProjectEditable && !IsInlineTextEditOpen && (!_session.IsInteracting || IsCropModeActive);

    private bool TryPrepareLayerEdit()
    {
        if (!CanEditLayers) { return false; }

        // ApplyCommand cancels previews. Commit only a crop, as its own undo step.
        if (IsCropModeActive) { _session.CommitCropMode(); }
        return !_session.IsInteracting;
    }

    [RelayCommand]
    private void SelectLayer(SceneLayerItemViewModel? layer)
    {
        if (layer is { CanSelectOnCanvas: true } && CanEditLayers)
        {
            _session.SetSelection([layer.Id]);
        }
    }

    [RelayCommand]
    private void ToggleLayerVisibility(SceneLayerItemViewModel? layer)
    {
        if (layer is not null && TryPrepareLayerEdit())
        {
            _session.ApplyCommand(
                layer.IsVisible ? "إخفاء طبقة" : "إظهار طبقة",
                doc => FreeformSceneOperations.ToggleNodeVisibility(doc, layer.Id));
        }
    }

    [RelayCommand]
    private void ToggleLayerLock(SceneLayerItemViewModel? layer)
    {
        if (layer is not null && TryPrepareLayerEdit())
        {
            _session.ApplyCommand(
                layer.IsLocked ? "فتح قفل طبقة" : "قفل طبقة",
                doc => FreeformSceneOperations.ToggleNodeLock(doc, layer.Id));
        }
    }

    [RelayCommand]
    private void MoveLayerUp(SceneLayerItemViewModel? layer)
    {
        if (layer is null || !TryPrepareLayerEdit())
        {
            return;
        }

        if (_session.ApplyCommand("تقديم طبقة للأمام", doc => FreeformSceneOperations.BringForward(doc, [layer.Id])))
        {
            StatusMessage = "قُدّمت الطبقة خطوة";
        }
    }

    [RelayCommand]
    private void MoveLayerDown(SceneLayerItemViewModel? layer)
    {
        if (layer is null || !TryPrepareLayerEdit())
        {
            return;
        }

        if (_session.ApplyCommand("تأخير طبقة للخلف", doc => FreeformSceneOperations.SendBackward(doc, [layer.Id])))
        {
            StatusMessage = "أُخّرت الطبقة خطوة";
        }
    }

    [RelayCommand]
    private void BeginRenameLayer(SceneLayerItemViewModel? layer)
    {
        if (layer is null || !TryPrepareLayerEdit())
        {
            return;
        }

        EditingLayerName = layer.Name;
        EditingLayerId = layer.Id;
        RefreshLayerRows();
    }

    [RelayCommand]
    private void CommitRenameLayer()
    {
        if (EditingLayerId is not { } nodeId || !TryPrepareLayerEdit())
        {
            return;
        }

        string nextName = EditingLayerName?.Trim() ?? string.Empty;
        EditingLayerId = null;
        if (!string.IsNullOrEmpty(nextName) &&
            _session.ApplyCommand("إعادة تسمية طبقة", doc => FreeformSceneOperations.RenameNode(doc, nodeId, nextName)))
        {
            StatusMessage = $"أُعيدت تسمية الطبقة: {nextName}";
        }
        else
        {
            RefreshLayerRows();
        }
    }

    [RelayCommand]
    private void CancelRenameLayer()
    {
        if (EditingLayerId is null)
        {
            return;
        }

        EditingLayerId = null;
        RefreshLayerRows();
    }
}
