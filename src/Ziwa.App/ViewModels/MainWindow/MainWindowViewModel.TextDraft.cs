using System.Collections.Immutable;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private readonly record struct DraftRange(int Anchor, int Caret)
    {
        public int Start => Math.Min(Anchor, Caret);
        public int Length => Math.Abs(Caret - Anchor);
    }

    private sealed record DraftStep(string Text, ImmutableArray<TextStyleRun> Runs, DraftRange Selection);
    private bool _selectionReversed;
    private DraftRange DraftSelection => _selectionReversed
        ? new(InlineTextSelectionStart + InlineTextSelectionLength, InlineTextSelectionStart)
        : new(InlineTextSelectionStart, InlineTextSelectionStart + InlineTextSelectionLength);

    private readonly List<DraftStep> _draftUndo = [];
    private readonly List<DraftStep> _draftRedo = [];
    private ImmutableArray<TextStyleRun> _draftRuns;
    private bool _restoringDraft;
    private (DraftRange Range, bool BackwardDelete)? _inputSelection;
    internal event Action<int, int>? DraftSelectionRequested;

    // This page is for the viewport only. Autosave, export and the document history still see the original.
    public PageModel? InlinePreviewPage { get; private set; }
    public PageModel? ViewportPreviewPage => FontPreviewPage ?? InlinePreviewPage;
    public TextNode? InlinePreviewText { get; private set; }
    public bool IsInlineStraightText => InlinePreviewText is { Curve: null or { Kind: TextCurveKind.None } };
    public bool CanStyleInlineSelection => IsInlineTextEditOpen && IsInlineStraightText &&
        InlineTextSelectionLength > 0 && InlineTextSelectionStart < InlineTextEditDraft.Length;
    public bool CanClearInlineSelection => CanStyleInlineSelection && !_draftRuns.IsDefaultOrEmpty &&
        _draftRuns.Any(r => r.StartIndex < InlineTextSelectionStart + InlineTextSelectionLength &&
            r.StartIndex + r.Length > InlineTextSelectionStart);
    public string InlineDraftSummary => InlinePreviewText switch
    {
        { Curve.Kind: not TextCurveKind.None } => "نص منحني",
        { WrapToFrame: true } => "فقرة",
        not null => "نص حر",
        _ => string.Empty,
    };
    public bool InlineDraftOverflow => InlinePreviewText is { WrapToFrame: true } text && SceneRenderer.HasTextOverflow(text);
    private TextRunEditing.SelectionFormat _inlineFormat;
    public IReadOnlyList<double> InlineSizes { get; } = [6, 8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 32, 36, 42, 48, 56, 64, 72, 96, 120, 144, 180, 240];
    public bool? InlineBold => _inlineFormat.Bold;
    public bool? InlineItalic => _inlineFormat.Italic;
    public bool? InlineUnderline => _inlineFormat.Underline;
    public bool? InlineStrike => _inlineFormat.Strike;
    public bool? InlineHighlight => _inlineFormat.Highlight;

    public string? InlineFamily
    {
        get => _inlineFormat.Family;
        set
        {
            if (CanStyleInlineSelection && !string.IsNullOrWhiteSpace(value) && value != InlineFamily)
            {
                PatchDraft(InlineTextSelectionStart, InlineTextSelectionLength,
                    new TextStyleRun(InlineTextSelectionStart, InlineTextSelectionLength, FontFamily: value));
            }
        }
    }

    // Zero is outside the accepted range and represents mixed sizes only in the input.
    public double InlineSizeInputPt { get => InlineSizePt ?? 0; set => InlineSizePt = value; }
    public string InlineSizeFormat => InlineSizePt.HasValue ? "0.##" : "'—'";

    public double? InlineSizePt
    {
        get => _inlineFormat.SizePt;
        set
        {
            if (CanStyleInlineSelection && value is >= 6 and <= 240 && value != InlineSizePt)
            {
                PatchDraft(InlineTextSelectionStart, InlineTextSelectionLength,
                    new TextStyleRun(InlineTextSelectionStart, InlineTextSelectionLength, FontSizePt: value));
            }
        }
    }

    private void RefreshDraftPreview()
    {
        ClearFontPreview();
        InlinePreviewPage = null;
        InlinePreviewText = null;
        if (IsInlineTextEditOpen && _textDraft is { } draft && IsCurrentDraft(draft))
        {
            var page = ActivePage;
            var original = draft.Scope.TargetNodeId is { } id
                ? (TextNode)page.Nodes.First(n => n.Id == id) : draft.Original;
            InlinePreviewText = original with { Text = InlineTextEditDraft, StyleRuns = _draftRuns };
            InlinePreviewPage = page with
            {
                Nodes = draft.Scope.TargetNodeId is null
                    ? page.Nodes.Add(InlinePreviewText)
                    : page.Nodes.Replace(original, InlinePreviewText),
            };
        }
        OnPropertyChanged(nameof(InlinePreviewPage));
        OnPropertyChanged(nameof(ViewportPreviewPage));
        OnPropertyChanged(nameof(InlinePreviewText));
        OnPropertyChanged(nameof(InlineDraftSummary));
        OnPropertyChanged(nameof(InlineDraftOverflow));
        OnPropertyChanged(nameof(IsInlineStraightText));
        NotifyDraftSelection();
        UndoInlineDraftCommand.NotifyCanExecuteChanged();
        RedoInlineDraftCommand.NotifyCanExecuteChanged();
    }

    private void NotifyDraftSelection()
    {
        _inlineFormat = InlinePreviewText is { } node
            ? TextRunEditing.Inspect(node, InlineTextSelectionStart, InlineTextSelectionLength) : default;
        OnPropertyChanged(nameof(InlineFamily));
        OnPropertyChanged(nameof(InlineSizePt));
        OnPropertyChanged(nameof(InlineSizeInputPt));
        OnPropertyChanged(nameof(InlineSizeFormat));
        OnPropertyChanged(nameof(CanStyleInlineSelection));
        OnPropertyChanged(nameof(CanClearInlineSelection));
        OnPropertyChanged(nameof(InlineBold));
        OnPropertyChanged(nameof(InlineItalic));
        OnPropertyChanged(nameof(InlineUnderline));
        OnPropertyChanged(nameof(InlineStrike));
        OnPropertyChanged(nameof(InlineHighlight));
    }

    internal void UpdateInlineTextSelection(int anchor, int caret)
    {
        if (_restoringDraft || !IsInlineTextEditOpen) { return; }
        _selectionReversed = anchor > caret;
        var range = new DraftRange(anchor, caret);
        int start = range.Start;
        int length = range.Length;
        if (start != InlineTextSelectionStart || length != InlineTextSelectionLength) { ClearFontPreview(); }
        InlineTextSelectionStart = Math.Max(0, start);
        InlineTextSelectionLength = Math.Max(0, length);
        if (CanStyleInlineSelection)
        {
            RichRunTargetText = InlineTextEditDraft.Substring(start, Math.Min(length, InlineTextEditDraft.Length - start));
        }
        NotifyDraftSelection();
    }

    // Selection can collapse before the TextBox publishes the replacement text.
    internal void CaptureDraftInputSelection(bool backwardDelete = false) =>
        _inputSelection = (DraftSelection, backwardDelete);

    internal void RestoreInlineSelection()
    {
        var current = DraftSelection;
        DraftSelectionRequested?.Invoke(current.Anchor, current.Caret);
    }

    private void RecordDraftStep(string text, DraftRange selection)
    {
        if (_draftUndo.Count >= 100) { _draftUndo.RemoveAt(0); }
        _draftUndo.Add(new DraftStep(text, _draftRuns, selection));
        _draftRedo.Clear();
    }

    partial void OnInlineTextEditDraftChanged(string? oldValue, string newValue)
    {
        if (_restoringDraft || !IsInlineTextEditOpen || _textDraft is null) { return; }
        oldValue ??= string.Empty;
        var (range, backwardDelete) = _inputSelection ?? (DraftSelection, false);
        RecordDraftStep(oldValue, range);
        if (!_draftRuns.IsDefaultOrEmpty)
        {
            // Backspace removes the preceding UTF-16 range (possibly a word or CRLF), not the next one.
            int? editStart = backwardDelete && range.Length == 0 && newValue.Length < oldValue.Length
                ? Math.Max(0, range.Start - (oldValue.Length - newValue.Length)) : _inputSelection?.Range.Start;
            _draftRuns = TextRunEditing.Rebase(oldValue, newValue, _draftRuns, editStart);
        }
        _inputSelection = null;
        RefreshDraftPreview();
    }

    private bool CanUndoInlineDraft() => IsInlineTextEditOpen && _draftUndo.Count != 0;
    private bool CanRedoInlineDraft() => IsInlineTextEditOpen && _draftRedo.Count != 0;

    [RelayCommand(CanExecute = nameof(CanUndoInlineDraft))]
    private void UndoInlineDraft() => RestoreDraftStep(_draftUndo, _draftRedo);

    [RelayCommand(CanExecute = nameof(CanRedoInlineDraft))]
    private void RedoInlineDraft() => RestoreDraftStep(_draftRedo, _draftUndo);

    private void RestoreDraftStep(List<DraftStep> from, List<DraftStep> to)
    {
        if (!IsProjectEditable || from.Count == 0 || _textDraft is not { } draft || !IsCurrentDraft(draft)) { return; }
        to.Add(new DraftStep(InlineTextEditDraft, _draftRuns, DraftSelection));
        var step = from[^1];
        from.RemoveAt(from.Count - 1);
        _inputSelection = null;
        _restoringDraft = true;
        try
        {
            _draftRuns = step.Runs;
            InlineTextEditDraft = step.Text;
        }
        finally { _restoringDraft = false; }
        UpdateInlineTextSelection(step.Selection.Anchor, step.Selection.Caret);
        RefreshDraftPreview();
        DraftSelectionRequested?.Invoke(step.Selection.Anchor, step.Selection.Caret);
    }

    [RelayCommand]
    private void ApplyInlineSelectionStyle(string? styleAction)
    {
        if (!CanStyleInlineSelection) { return; }
        int start = InlineTextSelectionStart;
        int len = Math.Min(InlineTextSelectionLength, InlineTextEditDraft.Length - start);
        var run = new TextStyleRun(start, len);
        TextStyleRun? patch = styleAction switch
        {
            "bold" => run with { FontWeight = InlineBold == true ? 400 : 700 },
            "italic" => run with { IsItalic = InlineItalic != true },
            "underline" => run with { IsUnderline = InlineUnderline != true },
            "strike" => run with { IsStrikethrough = InlineStrike != true },
            "highlight" => run with { HighlightColor = InlineHighlight == true ? ColorRgba.Transparent : ToColorRgba(RichRunHighlightColor) },
            "color" => run with { Color = ToColorRgba(RichRunColor) },
            _ => null,
        };
        if (patch is not null || styleAction == "clear") { PatchDraft(start, len, patch); }
    }

    private void PatchDraft(int start, int length, TextStyleRun? patch)
    {
        if (!IsProjectEditable || !IsInlineStraightText || _textDraft is not { } draft || !IsCurrentDraft(draft)) { return; }
        var selection = DraftSelection;
        var runs = TextRunEditing.Patch(InlinePreviewText!, start, length, patch);
        if (!_draftRuns.AsSpan().SequenceEqual(runs.AsSpan()))
        {
            RecordDraftStep(InlineTextEditDraft, selection);
            _draftRuns = runs;
            RefreshDraftPreview();
        }
        DraftSelectionRequested?.Invoke(selection.Anchor, selection.Caret);
    }
}
