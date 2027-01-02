using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public enum FontPreviewTarget { None, Inline, Inspector }

public sealed partial class MainWindowViewModel
{
    // Each menu owns a snapshot of its target. Session/draft synchronization revokes it
    // even when a new selection has the same family or a project reuses the same node IDs.
    private sealed record FontPreviewScope(FontPickerViewModel Menu, PageModel Page, TextNode Text, TextStyleRun? Range);
    private FontPreviewScope? _fontPreview;

    public PageModel? FontPreviewPage { get; private set; }

    internal void BeginFontPreview(FontPickerViewModel menu, FontPreviewTarget target)
    {
        ClearFontPreview();
        if (!IsProjectEditable || _session.IsInteracting) { return; }
        if (target == FontPreviewTarget.Inline && CanStyleInlineSelection && _textDraft is { } draft && IsCurrentDraft(draft))
        {
            _fontPreview = new(menu, InlinePreviewPage!, InlinePreviewText!, new(InlineTextSelectionStart, InlineTextSelectionLength));
        }
        else if (target == FontPreviewTarget.Inspector && SelectedNodes is [TextNode { IsLocked: false, IsVisible: true } selected])
        {
            var text = InlinePreviewText is { } inline && inline.Id == selected.Id ? inline : selected;
            _fontPreview = new(menu, InlinePreviewPage ?? ActivePage, text, null);
        }
    }

    internal bool CanChooseFont(FontPickerViewModel menu) =>
        _fontPreview?.Menu == menu && IsProjectEditable && !_session.IsInteracting;

    internal void PreviewFont(FontPickerViewModel menu, FontPickerItem? item)
    {
        if (_fontPreview is not { } scope || scope.Menu != menu) { return; }
        if (!CanChooseFont(menu)) { ClearFontPreview(); return; }
        if (item is null or { IsCurrent: true }) { SetFontPreviewPage(null); return; }

        // Always patch the original, never the previous highlight or the editable draft.
        var text = scope.Text;
        var preview = scope.Range is { } range
            ? text with { StyleRuns = TextRunEditing.Patch(text, range.StartIndex, range.Length, range with { FontFamily = item.Family }) }
            : text with { FontFamily = item.Family };
        SetFontPreviewPage(scope.Page with { Nodes = scope.Page.Nodes.Replace(text, preview) });
    }

    internal void EndFontPreview(FontPickerViewModel menu)
    {
        if (_fontPreview?.Menu == menu) { ClearFontPreview(); }
    }

    private void ClearFontPreview()
    {
        _fontPreview = null;
        SetFontPreviewPage(null);
    }

    private void SetFontPreviewPage(PageModel? page)
    {
        if (ReferenceEquals(FontPreviewPage, page)) { return; }
        FontPreviewPage = page;
        OnPropertyChanged(nameof(FontPreviewPage));
        OnPropertyChanged(nameof(ViewportPreviewPage));
    }
}
