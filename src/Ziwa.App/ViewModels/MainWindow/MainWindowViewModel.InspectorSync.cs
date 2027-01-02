using Avalonia.Media;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private void SyncLiveTransformFieldsOnly()
    {
        if (_session.SelectedNodeIds.Length != 1)
        {
            return;
        }

        NodeId id = _session.SelectedNodeIds[0];
        SceneNode? single = ActivePage.Nodes.FirstOrDefault(n => n.Id == id);
        if (single is null)
        {
            return;
        }

        bool prev = _isSyncingInspectorFields;
        _isSyncingInspectorFields = true;
        try
        {
            if (_syncedTransformNodeId != single.Id ||
                !Equals(_syncedTransformBounds, single.BoundsMm) ||
                Math.Abs(_syncedTransformRotation - single.RotationDeg) > 0.0001)
            {
                _syncedTransformNodeId = single.Id;
                _syncedTransformBounds = single.BoundsMm;
                _syncedTransformRotation = single.RotationDeg;
                SelectedNodeXMm = Math.Round(single.BoundsMm.X, 1);
                SelectedNodeYMm = Math.Round(single.BoundsMm.Y, 1);
                SelectedNodeWidthMm = Math.Round(single.BoundsMm.Width, 1);
                SelectedNodeHeightMm = Math.Round(single.BoundsMm.Height, 1);
                SelectedNodeRotationDeg = Math.Round(((single.RotationDeg % 360.0) + 360.0) % 360.0, 1);
            }

            if (single is TextNode textNode)
            {
                double roundedPt = Math.Round(textNode.FontSizePt, 2);
                if (Math.Abs(SelectedTextFontSizePt - roundedPt) > 0.001)
                {
                    SelectedTextFontSizePt = roundedPt;
                }
            }
        }
        finally
        {
            _isSyncingInspectorFields = prev;
        }
    }

    private void SyncExtendedInspectorFields()
    {
        _isSyncingInspectorFields = true;
        try
        {
            if (SelectedNodes.Count == 1)
            {
                SceneNode single = SelectedNodes[0];
                if (_syncedTransformNodeId != single.Id ||
                    !Equals(_syncedTransformBounds, single.BoundsMm) ||
                    Math.Abs(_syncedTransformRotation - single.RotationDeg) > 0.0001)
                {
                    _syncedTransformNodeId = single.Id;
                    _syncedTransformBounds = single.BoundsMm;
                    _syncedTransformRotation = single.RotationDeg;
                    SelectedNodeXMm = Math.Round(single.BoundsMm.X, 1);
                    SelectedNodeYMm = Math.Round(single.BoundsMm.Y, 1);
                    SelectedNodeWidthMm = Math.Round(single.BoundsMm.Width, 1);
                    SelectedNodeHeightMm = Math.Round(single.BoundsMm.Height, 1);
                    SelectedNodeRotationDeg = Math.Round(((single.RotationDeg % 360.0) + 360.0) % 360.0, 1);
                }

                SelectedNodeOpacityPercent = Math.Round(single.Opacity * 100.0);

                if (single is ImageNode imgNode)
                {
                    SelectedImageCornerRadiusMm = Math.Round(imgNode.CornerRadiusMm, 1);
                    if (imgNode.Border is { } ib)
                    {
                        SelectedImageBorderWidthMm = Math.Round(ib.WidthMm, 1);
                        SelectedImageBorderColor = ToAvaloniaColor(ib.Color);
                    }
                    else
                    {
                        SelectedImageBorderWidthMm = 0.0;
                    }

                    SelectedImageHasShadow = imgNode.Shadow is { Color.A: > 0 };
                }
                else if (single is ShapeNode shape)
                {
                    SelectedShapeCornerRadiusMm = Math.Round(shape.Radii.TopLeft, 1);
                    if (shape.Stroke is { } stroke)
                    {
                        SelectedShapeStrokeColor = ToAvaloniaColor(stroke.Color);
                        SelectedShapeStrokeWidthMm = Math.Round(stroke.WidthMm, 1);
                    }
                    else
                    {
                        SelectedShapeStrokeWidthMm = 0.0;
                    }
                }
                else if (single is TextNode txt)
                {
                    if (_weightFamily != txt.FontFamily)
                    {
                        _weightFamily = txt.FontFamily;
                        SelectedFamilyWeights = SceneRenderer.GetAvailableFontWeights(txt.FontFamily)
                            .Select(weight => AvailableFontWeights.FirstOrDefault(option => option.Weight == weight)
                                ?? new FontWeightOption(weight, weight.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                            .ToArray();
                        OnPropertyChanged(nameof(SelectedFamilyWeights));
                    }
                    SelectedTextFontWeightOption = SelectedFamilyWeights.MinBy(w => Math.Abs(w.Weight - txt.FontWeight));
                    SelectedTextBold = SelectedTextFontWeightOption?.Weight >= 600;
                    SelectedTextItalic = txt.IsItalic;
                    SelectedTextUnderline = txt.IsUnderline;
                    SelectedTextStrikethrough = txt.IsStrikethrough;
                    SelectedTextParagraphSpacingPt = txt.ParagraphSpacingPt;
                    SelectedTextDirectionOption = AvailableTextDirections.FirstOrDefault(o => o.Mode == txt.Direction);
                    SelectedTextLineHeight = txt.LineHeight;
                    SelectedTextWrapToFrame = txt.WrapToFrame;
                    TextCurveKind ck = txt.Curve?.Kind ?? TextCurveKind.None;
                    SelectedTextCurveOption = AvailableTextCurveOptions.FirstOrDefault(o => o.Kind == ck)
                        ?? AvailableTextCurveOptions[0];
                    SelectedTextCurveBend = txt.Curve?.BendFactor ?? 0.65;
                    SelectedTextLetterSpacingEm = txt.LetterSpacingEm;

                    TextEffectSpec fx = txt.EffectiveEffects;
                    SelectedTextHasOutline = fx.Outline is not null;
                    SelectedTextOutlineColor = ToAvaloniaColor(fx.Outline?.Color ?? ColorRgba.White);
                    SelectedTextOutlineWidthMm = fx.Outline?.WidthMm ?? DefaultOutlineWidthMm;
                    SelectedTextHasPill = fx.PillBackgroundColor is not null;
                    SelectedTextPillColor = ToAvaloniaColor(fx.PillBackgroundColor ?? DefaultPillColor);
                    SelectedTextHasShadow = fx.Shadow is not null;
                }
            }
            else
            {
                _syncedTransformNodeId = null;
            }

            SyncTextEffectDetails();
            SyncTextOpenType();
            SelectedMaskOption = AvailableMaskOptions.FirstOrDefault(m => m.Kind == SelectedImageMask)
                ?? AvailableMaskOptions[0];
            SelectedFilterPresetOption = AvailableFilterPresetOptions.FirstOrDefault(p => p.Preset == SelectedFilterPreset)
                ?? AvailableFilterPresetOptions[0];

            var scope = (_session.Generation, ActivePage.Id);
            if (_layerSearchScope != scope)
            {
                _layerSearchScope = scope;
                ClearLayerSearch();
            }

            RefreshLayerRows();
        }
        finally
        {
            _isSyncingInspectorFields = false;
        }

        OnPropertyChanged(nameof(IsSingleNodeSelected));
        OnPropertyChanged(nameof(IsRectangleShapeSelected));
        OnPropertyChanged(nameof(SelectedPhotoResolutionAndDpiText));
        OnPropertyChanged(nameof(IsSelectedPhotoLowDpi));
        OnPropertyChanged(nameof(IsTextAlignRight));
        OnPropertyChanged(nameof(IsTextAlignCenter));
        OnPropertyChanged(nameof(IsTextAlignLeft));
        OnPropertyChanged(nameof(SelectedTextExcerpt));
        OnPropertyChanged(nameof(SelectedTextHasOverflow));
        OnPropertyChanged(nameof(SelectedTextIsParagraphFrame));
        OnPropertyChanged(nameof(SelectedTextFramingModeBadgeText));
        OnPropertyChanged(nameof(ToggleTextFramingModeMenuText));
        OnPropertyChanged(nameof(SelectedStickerTemplateTitle));
        OnPropertyChanged(nameof(SelectedStickerPrimaryBrush));
        OnPropertyChanged(nameof(SelectedStickerSecondaryBrush));
        OnPropertyChanged(nameof(SelectedStickerAccentBrush));
        OnPropertyChanged(nameof(SelectedStickerSurfaceBrush));
    }

    private void RefreshLayerRows()
    {
        string query = ArabicSearch.Key(LayerSearchQuery ?? string.Empty).Trim();
        HashSet<NodeId> selected = _session.SelectedNodeIds.ToHashSet();
        LayerItems.Clear();
        for (int i = ActivePage.Nodes.Length - 1; i >= 0; i--)
        {
            SceneNode node = ActivePage.Nodes[i];
            string kind = ResolveNodeKindBadge(node);
            string? snippet = null;
            if (query.Length != 0)
            {
                snippet = node is TextNode text ? SceneLayerItemViewModel.FindContentSnippet(text.Text, query) : null;
                if (snippet is null && !ArabicSearch.Key(node.Name).Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !ArabicSearch.Key(kind).Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            LayerItems.Add(new SceneLayerItemViewModel(node.Id, node.Name, kind,
                $"{node.BoundsMm.Width:0.#}×{node.BoundsMm.Height:0.#} mm", node.IsVisible, node.IsLocked, selected.Contains(node.Id))
            {
                MatchSnippet = snippet,
                IsEditingName = EditingLayerId == node.Id,
                CanMoveUp = i < ActivePage.Nodes.Length - 1,
                CanMoveDown = i > 0,
            });
        }

        OnPropertyChanged(nameof(HasNoFreeformLayers));
        OnPropertyChanged(nameof(HasNoLayerMatches));
        OnPropertyChanged(nameof(LayerCountBadgeText));
        RefreshCollageSlotRowsAndModeProperties();
    }

    private static string ResolveNodeKindBadge(SceneNode node) => node switch
    {
        ImageNode => "صورة",
        TextNode => "نص",
        ShapeNode => "شكل",
        SvgNode => "شعار",
        StickerNode => "ملصق",
        GroupNode => "مجموعة",
        _ => "عنصر",
    };

    partial void OnSelectedMaskOptionChanged(MaskOption? value)
    {
        if (!_isSyncingInspectorFields && value is not null)
        {
            SelectedImageMask = value.Kind;
        }
    }

    partial void OnSelectedFilterPresetOptionChanged(FilterPresetOption? value)
    {
        if (_isSyncingInspectorFields || value is null)
        {
            return;
        }

        SelectedFilterPreset = value.Preset;
        if (IsPhotoToolsVisible)
        {
            ApplyImageFilters();
        }
    }

    partial void OnSelectedNodeXMmChanged(double value) => ApplyLiveNumericTransform("node.x", "تحريك أفقي");
    partial void OnSelectedNodeYMmChanged(double value) => ApplyLiveNumericTransform("node.y", "تحريك رأسي");
    partial void OnSelectedNodeWidthMmChanged(double value) => ApplyLiveNumericTransform("node.w", "تعديل العرض");
    partial void OnSelectedNodeHeightMmChanged(double value) => ApplyLiveNumericTransform("node.h", "تعديل الارتفاع");
    partial void OnSelectedNodeRotationDegChanged(double value) => ApplyLiveNumericTransform("node.rot", "تعديل الدوران");

    private void ApplyLiveNumericTransform(string coalesceKey, string descriptionAr)
    {
        if (_isSyncingInspectorFields || !IsProjectEditable || SelectedNodes is not [{ IsLocked: false } target])
        {
            return;
        }

        double x = double.IsFinite(SelectedNodeXMm) ? SelectedNodeXMm : target.BoundsMm.X;
        double y = double.IsFinite(SelectedNodeYMm) ? SelectedNodeYMm : target.BoundsMm.Y;
        double w = double.IsFinite(SelectedNodeWidthMm) ? Math.Max(2.0, SelectedNodeWidthMm) : target.BoundsMm.Width;
        double h = double.IsFinite(SelectedNodeHeightMm) ? Math.Max(2.0, SelectedNodeHeightMm) : target.BoundsMm.Height;
        double rot = double.IsFinite(SelectedNodeRotationDeg) ? ((SelectedNodeRotationDeg % 360.0) + 360.0) % 360.0 : target.RotationDeg;
        double targetRotNorm = ((target.RotationDeg % 360.0) + 360.0) % 360.0;

        if (Math.Abs(x - target.BoundsMm.X) <= 0.05 &&
            Math.Abs(y - target.BoundsMm.Y) <= 0.05 &&
            Math.Abs(w - target.BoundsMm.Width) <= 0.05 &&
            Math.Abs(h - target.BoundsMm.Height) <= 0.05 &&
            Math.Abs(rot - targetRotNorm) <= 0.05)
        {
            return;
        }

        var nextRect = new RectMm(x, y, w, h);
        _session.ApplyCommand(
            descriptionAr,
            doc => FreeformSceneOperations.SetNodeTransform(doc, target.Id, nextRect, rot),
            coalesceKey: coalesceKey);
    }

    partial void OnSelectedShapeOpacityPercentChanged(double value)
    {
        if (_isSyncingInspectorFields || !IsProjectEditable || SelectedNodes is not [ShapeNode { IsLocked: false } shape] || !double.IsFinite(value))
        {
            return;
        }

        double op = Math.Clamp(value / 100.0, 0.05, 1.0);
        if (Math.Abs(op - shape.Opacity) <= 0.005)
        {
            return;
        }

        _session.ApplyCommand(
            "تغيير شفافية الشكل",
            doc => FreeformSceneOperations.UpdateShapeNodeStyle(doc, shape.Id, opacity: op),
            coalesceKey: "shape.opacity");
    }

    partial void OnSelectedShapeStrokeWidthMmChanged(double value)
    {
        if (_isSyncingInspectorFields || !IsProjectEditable || SelectedNodes is not [ShapeNode { IsLocked: false } shape] || !double.IsFinite(value))
        {
            return;
        }

        double width = Math.Clamp(value, 0.0, 20.0);
        double currentWidth = shape.Stroke?.WidthMm ?? 0.0;
        if (Math.Abs(width - currentWidth) <= 0.05)
        {
            return;
        }

        ColorRgba col = ToColorRgba(SelectedShapeStrokeColor);
        _session.ApplyCommand(
            "تغيير سُمك حدود الشكل",
            doc => FreeformSceneOperations.UpdateShapeNodeStyle(doc, shape.Id, strokeColor: col, strokeWidthMm: width),
            coalesceKey: "shape.stroke.width");
    }

    partial void OnSelectedShapeCornerRadiusMmChanged(double value)
    {
        if (_isSyncingInspectorFields || !IsProjectEditable || SelectedNodes is not [ShapeNode { Kind: ShapeKind.Rectangle, IsLocked: false } shape] || !double.IsFinite(value))
        {
            return;
        }

        double corner = Math.Clamp(value, 0.0, 100.0);
        if (Math.Abs(corner - shape.Radii.TopLeft) <= 0.05)
        {
            return;
        }

        _session.ApplyCommand(
            "تعديل استدارة زوايا الشكل",
            doc => FreeformSceneOperations.UpdateShapeNodeStyle(doc, shape.Id, radii: CornerRadiiMm.Uniform(corner)),
            coalesceKey: "shape.corner");
    }

    partial void OnSelectedNodeOpacityPercentChanged(double value)
    {
        if (_isSyncingInspectorFields || SelectedNodes.Count != 1)
        {
            return;
        }

        SceneNode target = SelectedNodes[0];
        double op = Math.Clamp(value / 100.0, 0.05, 1.0);
        _session.ApplyCommand(
            "تغيير شفافية العنصر",
            doc => FreeformSceneOperations.SetNodeTransform(doc, target.Id, opacity: op),
            coalesceKey: "node.opacity");
    }

    partial void OnSelectedShapeStrokeColorChanged(Color value)
    {
        if (_isSyncingInspectorFields || SelectedNodes.Count != 1 || SelectedNodes[0] is not ShapeNode shape)
        {
            return;
        }

        ColorRgba rgba = ToColorRgba(value);
        double width = Math.Max(0.4, SelectedShapeStrokeWidthMm);
        _session.ApplyCommand(
            "تغيير لون حدود الشكل",
            doc => FreeformSceneOperations.UpdateShapeNodeStyle(doc, shape.Id, strokeColor: rgba, strokeWidthMm: width),
            coalesceKey: "shape.stroke.color");
    }

    partial void OnSelectedImageCornerRadiusMmChanged(double value) =>
        ApplyLiveImageFrameStyle("image.frame.corner", "تعديل استدارة زوايا الصورة");

    partial void OnSelectedImageBorderWidthMmChanged(double value) =>
        ApplyLiveImageFrameStyle("image.frame.border", "تعديل سُمك إطار الصورة");

    partial void OnSelectedImageBorderColorChanged(Color value)
    {
        if (!_isSyncingInspectorFields && SelectedImageBorderWidthMm > 0.05)
        {
            ApplyLiveImageFrameStyle("image.frame.borderColor", "تغيير لون إطار الصورة");
        }
    }

    partial void OnSelectedImageHasShadowChanged(bool value) =>
        ApplyLiveImageFrameStyle(null, value ? "إضافة ظل للصورة" : "إزالة ظل الصورة");

    private void ApplyLiveImageFrameStyle(string? coalesceKey, string descriptionAr)
    {
        if (_isSyncingInspectorFields || !IsProjectEditable || SelectedNodes is not [ImageNode { IsLocked: false } img])
        {
            return;
        }

        double corner = double.IsFinite(SelectedImageCornerRadiusMm) ? Math.Clamp(SelectedImageCornerRadiusMm, 0.0, 50.0) : 0.0;
        double borderW = double.IsFinite(SelectedImageBorderWidthMm) ? Math.Clamp(SelectedImageBorderWidthMm, 0.0, 20.0) : 0.0;
        StrokeSpec? border = borderW > 0.05 ? new StrokeSpec(ToColorRgba(SelectedImageBorderColor), borderW) : null;
        ShadowSpec? shadow = SelectedImageHasShadow ? (img.Shadow ?? new ShadowSpec(new ColorRgba(15, 23, 42, 72), 0.8, 1.4, 2.6)) : null;

        _session.ApplyCommand(
            descriptionAr,
            doc => FreeformSceneOperations.UpdateImageFrameStyle(
                doc,
                img.Id,
                cornerRadiusMm: corner,
                border: border,
                updateBorder: true,
                shadow: shadow,
                updateShadow: true),
            coalesceKey: coalesceKey);
    }

    private void EditSelectedText(string description, string property, Func<ZiwaDocument, NodeId, ZiwaDocument> edit)
    {
        if (!_isSyncingInspectorFields && IsProjectEditable && SelectedNodes is [TextNode { IsLocked: false, IsVisible: true } text])
        {
            _session.ApplyCommand(description, doc => edit(doc, text.Id), $"text.{text.Id.Value:N}.{property}");
        }
    }

    partial void OnSelectedTextFontSizePtChanged(double value) =>
        EditSelectedText("تغيير حجم الخط", nameof(SelectedTextFontSizePt),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, fontSizePt: value));

    partial void OnSelectedTextFontFamilyChanged(string value) =>
        EditSelectedText("تغيير نوع الخط", nameof(SelectedTextFontFamily),
            (doc, id) => FreeformSceneOperations.UpdateTextNodeStyle(doc, id, fontFamily: value));
}
