using System.Collections.Immutable;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private IVectorPathOperationsService? _vectorPathService;
    private bool _systemFontsLoaded;

    [ObservableProperty]
    private double _dieCutOffsetMm = 2.5;

    [ObservableProperty]
    private string _richRunTargetText = string.Empty;

    [ObservableProperty]
    private Color _richRunColor = Color.FromRgb(220, 38, 38);

    [ObservableProperty]
    private Color _richRunHighlightColor = Color.FromRgb(254, 240, 138);

    [ObservableProperty]
    private bool _richRunBold = true;

    [ObservableProperty]
    private bool _richRunItalic;

    [ObservableProperty]
    private bool _richRunUnderline;

    [ObservableProperty]
    private bool _richRunUseHighlight;

    public bool CanPerformShapeBoolean =>
        _vectorPathService is not null &&
        IsProjectEditable &&
        SelectedNodes.Count >= 2 &&
        SelectedNodes.All(static n => n is ShapeNode { IsLocked: false, Kind: not (ShapeKind.Line or ShapeKind.Arc) });

    public bool CanCreateDieCutContour =>
        _vectorPathService is not null &&
        IsProjectEditable &&
        SelectedNodes.Count == 1 &&
        SelectedNodes[0] is ImageNode or ShapeNode or StickerNode;

    public bool HasSelectedTextStyleRuns =>
        SelectedNodes is [TextNode { HasRichStyleRuns: true }];

    public bool IsDeltaUpdateAvailable => AvailableUpdateInfo is { HasUpdate: true, IsDeltaUpdate: true };

    public string UpdateDeltaBadgeText
    {
        get
        {
            if (AvailableUpdateInfo is not { IsDeltaUpdate: true } info)
            {
                return string.Empty;
            }

            if (info.DownloadSizeBytes is > 0 and long bytes)
            {
                double mb = bytes / (1024.0 * 1024.0);
                return mb >= 1.0 ? $"دلتا · {mb:0.0} MB" : $"دلتا · {bytes / 1024.0:0} KB";
            }

            return "دلتا";
        }
    }

    private void InitializeVectorAndRichTextIntegration(IVectorPathOperationsService? vectorPathService)
    {
        _vectorPathService = vectorPathService;

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("shape.boolean.union"),
            "دمج الأشكال (Union)",
            string.Empty,
            "أشكال",
            () => CanPerformShapeBoolean,
            _ => ExecuteShapeBoolean(VectorBooleanOpKind.Union, "دمج الأشكال")));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("shape.boolean.difference"),
            "طرح الأشكال (Difference)",
            string.Empty,
            "أشكال",
            () => CanPerformShapeBoolean,
            _ => ExecuteShapeBoolean(VectorBooleanOpKind.Difference, "طرح الأشكال")));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("shape.boolean.intersection"),
            "تقاطع الأشكال (Intersection)",
            string.Empty,
            "أشكال",
            () => CanPerformShapeBoolean,
            _ => ExecuteShapeBoolean(VectorBooleanOpKind.Intersection, "تقاطع الأشكال")));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("shape.boolean.xor"),
            "استبعاد التداخل (XOR)",
            string.Empty,
            "أشكال",
            () => CanPerformShapeBoolean,
            _ => ExecuteShapeBoolean(VectorBooleanOpKind.Xor, "استبعاد تداخل الأشكال")));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("vector.createDieCut"),
            "توليد حد قص Die-Cut للملصق",
            string.Empty,
            "ملصقات",
            () => CanCreateDieCutContour,
            _ => CreateDieCutContourCoreAsync()));
    }

    [RelayCommand] private Task BooleanUnionShapesAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("shape.boolean.union"), ct);
    [RelayCommand] private Task BooleanDifferenceShapesAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("shape.boolean.difference"), ct);
    [RelayCommand] private Task BooleanIntersectionShapesAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("shape.boolean.intersection"), ct);
    [RelayCommand] private Task BooleanXorShapesAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("shape.boolean.xor"), ct);
    [RelayCommand] private Task CreateDieCutStickerContourAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("vector.createDieCut"), ct);

    private Task ExecuteShapeBoolean(VectorBooleanOpKind operation, string labelAr)
    {
        if (_vectorPathService is null || !CanPerformShapeBoolean)
        {
            return Task.CompletedTask;
        }

        List<ShapeNode> shapes = SelectedNodes.OfType<ShapeNode>().ToList();
        if (shapes.Count < 2)
        {
            return Task.CompletedTask;
        }

        VectorCustomPathResult? result = _vectorPathService.ComputeBooleanOperation(shapes, operation);
        if (result is null)
        {
            StatusMessage = "لا يوجد تقاطع أو مساحة صالحة للعملية";
            return Task.CompletedTask;
        }

        ShapeNode primary = shapes[0];
        var combined = new ShapeNode(
            Id: NodeId.New(),
            Name: labelAr,
            BoundsMm: result.BoundsMm,
            Kind: ShapeKind.CustomPath,
            Fill: primary.Fill,
            Stroke: primary.Stroke,
            Shadow: primary.Shadow,
            RotationDeg: 0.0,
            Opacity: primary.Opacity,
            CustomPathData: result.NormalizedSvgPathData);

        ImmutableArray<NodeId> sourceIds = [.. shapes.Select(static s => s.Id)];
        _session.ApplyCommand(labelAr, doc => FreeformSceneOperations.ReplaceShapesWithCustomPath(doc, sourceIds, combined));
        _session.SetSelection([combined.Id]);
        StatusMessage = $"تم تنفيذ {labelAr}";
        return Task.CompletedTask;
    }

    private Task CreateDieCutContourCoreAsync()
    {
        if (_vectorPathService is null || !CanCreateDieCutContour)
        {
            return Task.CompletedTask;
        }

        SceneNode target = SelectedNodes[0];
        double offset = double.IsFinite(DieCutOffsetMm) ? Math.Clamp(DieCutOffsetMm, 0.5, 10.0) : 2.5;
        VectorCustomPathResult? result = _vectorPathService.ComputeDieCutContour(target, offset);
        if (result is null)
        {
            StatusMessage = "تعذر حساب حد القص للعنصر";
            return Task.CompletedTask;
        }

        var backingShape = new ShapeNode(
            Id: NodeId.New(),
            Name: $"حد قص {target.Name}",
            BoundsMm: result.BoundsMm,
            Kind: ShapeKind.CustomPath,
            Fill: new SolidShapeFill(ColorRgba.White),
            Stroke: new StrokeSpec(new ColorRgba(236, 0, 140, 220), 0.25),
            Shadow: new ShadowSpec(new ColorRgba(15, 23, 42, 48), 0.0, 0.6, 1.4),
            CustomPathData: result.NormalizedSvgPathData);

        _session.ApplyCommand(
            "توليد حد قص Die-Cut",
            doc => FreeformSceneOperations.InsertNodeBehind(doc, target.Id, backingShape));
        StatusMessage = $"أُنشئ حد قص Die-Cut بهامش {offset:0.#} مم";
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void ApplyRichTextStyleRun()
    {
        if (!IsProjectEditable || SelectedNodes is not [TextNode { IsLocked: false } selected] ||
            (IsInlineTextEditOpen && _textDraft?.Scope.TargetNodeId != selected.Id)) { return; }
        var text = InlinePreviewText ?? selected;
        if (string.IsNullOrEmpty(text.Text) || text.Curve is { Kind: not TextCurveKind.None }) { return; }

        int start = 0;
        int len = text.Text.Length;
        string needle = RichRunTargetText?.Trim() ?? string.Empty;
        if (CanStyleInlineSelection && InlineTextSelectionStart + InlineTextSelectionLength <= text.Text.Length &&
            text.Text.AsSpan(InlineTextSelectionStart, InlineTextSelectionLength).Trim().Equals(needle, StringComparison.OrdinalIgnoreCase))
        {
            start = InlineTextSelectionStart;
            len = InlineTextSelectionLength;
        }
        else if (needle.Length > 0)
        {
            int idx = text.Text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                StatusMessage = "لم يُعثر على العبارة داخل النص";
                return;
            }

            start = idx;
            len = needle.Length;
        }

        var run = new TextStyleRun(
            StartIndex: start,
            Length: len,
            FontWeight: RichRunBold ? 700 : 400,
            Color: ToColorRgba(RichRunColor),
            IsItalic: RichRunItalic,
            IsUnderline: RichRunUnderline,
            HighlightColor: RichRunUseHighlight ? ToColorRgba(RichRunHighlightColor) : null);

        if (IsInlineTextEditOpen)
        {
            PatchDraft(start, len, run);
            return;
        }
        _session.ApplyCommand("تلوين وتنسيق عبارة", doc => FreeformSceneOperations.ApplyTextStyleRun(doc, text.Id, run));
        StatusMessage = "تم تطبيق تنسيق العبارة";
    }

    [RelayCommand]
    private void ClearRichTextStyleRuns()
    {
        if (IsInlineTextEditOpen)
        {
            if (_textDraft?.Scope.TargetNodeId is not null) { PatchDraft(0, InlineTextEditDraft.Length, null); }
            return;
        }
        if (!IsProjectEditable || SelectedNodes is not [TextNode { IsLocked: false, HasRichStyleRuns: true } text])
        {
            return;
        }

        _session.ApplyCommand("مسح التنسيقات الجزئية", doc => FreeformSceneOperations.ClearTextStyleRuns(doc, text.Id));
        StatusMessage = "تمت استعادة النمط الموحّد للنص";
    }

    private void EnsureSystemFontsLoaded()
    {
        if (_systemFontsLoaded)
        {
            return;
        }

        _systemFontsLoaded = true;
        var existing = new HashSet<string>(AvailableFontFamilies, StringComparer.OrdinalIgnoreCase);
        foreach (string family in SceneRenderer.GetAvailableFontFamilies())
        {
            if (existing.Add(family))
            {
                AvailableFontFamilies.Add(family);
            }
        }
    }

    private void NotifyVectorAndRichTextProperties()
    {
        if (IsTextSelected || IsStickerStudioOpen)
        {
            EnsureSystemFontsLoaded();
        }

        OnPropertyChanged(nameof(CanPerformShapeBoolean));
        OnPropertyChanged(nameof(CanCreateDieCutContour));
        OnPropertyChanged(nameof(HasSelectedTextStyleRuns));
    }
}
