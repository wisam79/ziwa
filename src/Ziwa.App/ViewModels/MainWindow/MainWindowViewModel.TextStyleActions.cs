using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.App.Services;
using Ziwa.Domain.Models;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private TextStyleSnapshot? _copiedTextStyle;

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveTextStyleFavoriteCommand))]
    private string _textStyleFavoriteName = string.Empty;

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ApplyTextStyleFavoriteCommand)),
        NotifyCanExecuteChangedFor(nameof(DeleteTextStyleFavoriteCommand))]
    private TextStyleFavorite? _selectedTextStyleFavorite;

    public IReadOnlyList<TextStyleFavorite> TextStyleFavorites => _preferences.Current.TextStyleFavorites;

    private TextNode? TextStyleTarget()
    {
        if (!IsProjectEditable || !IsFreeformMode || _session.IsInteracting) { return null; }
        if (IsInlineTextEditOpen)
        {
            // Never fall back to the selected layer when the draft has no valid range.
            return CanStyleInlineSelection && InlineTextSelectionStart >= 0 &&
                InlineTextSelectionLength <= InlineTextEditDraft.Length - InlineTextSelectionStart &&
                _textDraft is { } draft && IsCurrentDraft(draft) ? InlinePreviewText : null;
        }

        return SelectedNodes is [TextNode { IsLocked: false, IsVisible: true } node] ? node : null;
    }

    private TextStyleSnapshot? CaptureTextStyle() => TextStyleTarget() is { } text
        ? TextStyleSnapshot.Capture(text, IsInlineTextEditOpen ? InlineTextSelectionStart : null) : null;

    [RelayCommand]
    private void CopyTextStyle()
    {
        if (CaptureTextStyle() is not { IsValid: true } style) { return; }
        _copiedTextStyle = style;
        PasteTextStyleCommand.NotifyCanExecuteChanged();
        StatusMessage = "نُسخ تنسيق النص";
    }

    private bool HasCopiedTextStyle => _copiedTextStyle is not null;

    [RelayCommand(CanExecute = nameof(HasCopiedTextStyle))]
    private void PasteTextStyle() => ApplyTextStyle(_copiedTextStyle);

    private void ApplyTextStyle(TextStyleSnapshot? style)
    {
        if (style is not { IsValid: true } || TextStyleTarget() is not { } target) { return; }
        if (IsInlineTextEditOpen)
        {
            int start = InlineTextSelectionStart;
            int length = InlineTextSelectionLength;
            PatchDraft(start, length, style.ToRun(start, length));
            return;
        }

        _session.ApplyCommand("تطبيق تنسيق النص", doc => style.ApplyToNode(doc, target.Id));
    }

    private bool CanSaveTextStyleFavorite => TextStyleFavorite.IsValidName(TextStyleFavoriteName?.Trim());

    [RelayCommand(CanExecute = nameof(CanSaveTextStyleFavorite))]
    private void SaveTextStyleFavorite()
    {
        if (!CanSaveTextStyleFavorite || CaptureTextStyle() is not { IsValid: true } style) { return; }
        var favorite = new TextStyleFavorite(TextStyleFavoriteName.Trim(), style);
        var favorites = TextStyleFavorites.ToList();
        int index = favorites.FindIndex(f => string.Equals(f.Name, favorite.Name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            if (favorites[index] == favorite) { return; }
            favorites[index] = favorite;
        }
        else if (favorites.Count < TextStyleFavorite.MaxFavorites)
        {
            favorites.Add(favorite);
        }
        else
        {
            StatusMessage = $"الحد الأقصى {TextStyleFavorite.MaxFavorites} نمطًا";
            return;
        }

        UpdateTextStyleFavorites(favorites, favorite);
    }

    private bool HasSelectedTextStyleFavorite => SelectedTextStyleFavorite is not null;

    [RelayCommand(CanExecute = nameof(HasSelectedTextStyleFavorite))]
    private void ApplyTextStyleFavorite()
    {
        if (SelectedTextStyleFavorite is { } favorite && TextStyleFavorites.Contains(favorite))
        {
            ApplyTextStyle(favorite.Style);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelectedTextStyleFavorite))]
    private void DeleteTextStyleFavorite()
    {
        if (TextStyleTarget() is null || SelectedTextStyleFavorite is not { } favorite ||
            !TextStyleFavorites.Contains(favorite)) { return; }
        UpdateTextStyleFavorites(TextStyleFavorites.Where(f => f != favorite).ToArray(), null);
    }

    private void UpdateTextStyleFavorites(IReadOnlyList<TextStyleFavorite> favorites, TextStyleFavorite? selected)
    {
        _preferences.Update(p => p with { TextStyleFavorites = favorites });
        OnPropertyChanged(nameof(TextStyleFavorites));
        SelectedTextStyleFavorite = selected;
        TextStyleFavoriteName = string.Empty;
    }
}
