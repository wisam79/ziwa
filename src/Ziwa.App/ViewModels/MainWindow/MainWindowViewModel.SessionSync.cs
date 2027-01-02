using Avalonia.Styling;
using Ziwa.App.Services;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Application.PrePress;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private void RefreshFromSession()
    {
        ClearFontPreview();
        NodeSummaries.Clear();
        foreach (SceneNode n in ActivePage.Nodes)
        {
            NodeSummaries.Add($"{n.Name} ({n.BoundsMm.Width:0.#}×{n.BoundsMm.Height:0.#} mm)");
        }

        if (ActivePage.CollageLayout is { Slots.IsDefaultOrEmpty: false } layout)
        {
            foreach (CollageSlot slot in layout.Slots)
            {
                string state = slot.AssignedAssetId is null ? "فارغة" : "ممتلئة";
                NodeSummaries.Add($"خانة #{slot.Index + 1} — {state} ({slot.BoundsMm.Width:0.#}×{slot.BoundsMm.Height:0.#} mm)");
            }
        }

        if (SelectedNodes.Count == 1 && SelectedNodes[0] is ImageNode imageNode)
        {
            SelectedImageMask = imageNode.Mask;
            SyncFilterFields(imageNode.EffectiveFilters);
        }
        else if (SelectedNodes.Count == 1 && SelectedNodes[0] is ShapeNode { Fill: ImageShapeFill shapeImgFill })
        {
            SyncFilterFields(shapeImgFill.EffectiveFilters);
        }
        else if (IsCollageSlotSelected && SelectedCollageSlot is { } slot)
        {
            SelectedImageMask = slot.Mask;
            SyncFilterFields(slot.EffectiveFilters);
        }

        for (int i = 0; i < Document.Pages.Length; i++)
        {
            PageModel page = Document.Pages[i];
            if (i == PageTabs.Count || PageTabs[i].Id != page.Id)
            {
                // Keep the tab (and its commands) associated with the page through reorders and renames.
                PageTabItemViewModel? existing = PageTabs.Skip(i).FirstOrDefault(tab => tab.Id == page.Id);
                if (existing is null)
                {
                    PageTabs.Insert(i, new PageTabItemViewModel(this, page.Id));
                }
                else
                {
                    PageTabs.Move(PageTabs.IndexOf(existing), i);
                }
            }

            PageTabItemViewModel tab = PageTabs[i];
            tab.Index = i;
            tab.Name = page.Name;
            tab.IsCollagePage = page.CollageLayout is not null;
            tab.IsActive = i == Document.ActivePageIndex;
            tab.PageCount = Document.Pages.Length;
        }

        while (PageTabs.Count > Document.Pages.Length)
        {
            PageTabs.RemoveAt(PageTabs.Count - 1);
        }

        PreflightIssues.Clear();
        Func<AssetId, AssetPixelDimensions?>? resolver = _assetRegistrar is null
            ? null
            : _assetRegistrar.TryGetAssetDimensions;
        HashSet<string> seenPreflightMessages = new(StringComparer.Ordinal);
        foreach (PreflightIssue issue in PreflightChecker.CheckDocument(Document, resolver,
                     SceneRenderer.HasTextOverflow, SceneRenderer.IsFontFamilyAvailable))
        {
            // Show repeated warnings once, even when the same missing family differs only by case.
            if (seenPreflightMessages.Add($"{issue.Kind}|{issue.FontFamily?.ToUpperInvariant() ?? issue.MessageAr}"))
            {
                PreflightIssues.Add(issue);
            }
        }

        if (IsPrintDialogOpen)
        {
            RefreshPrintCalibrationAndPreview();
        }

        EditableDocumentTitle = Document.Title;
        OnPropertyChanged(nameof(ActivePage));
        OnPropertyChanged(nameof(Document));
        OnPropertyChanged(nameof(DocumentTitle));
        OnPropertyChanged(nameof(ProjectWindowTitle));
        OnPropertyChanged(nameof(PageName));
        OnPropertyChanged(nameof(PageWidthMm));
        OnPropertyChanged(nameof(PageHeightMm));
        OnPropertyChanged(nameof(PageSizeMmText));
        OnPropertyChanged(nameof(ActivePageCounterText));
        OnPropertyChanged(nameof(ActivePageDisplayText));
        OnPropertyChanged(nameof(IsMultiPage));
        OnPropertyChanged(nameof(CanDeleteActivePage));
        OnPropertyChanged(nameof(CanMovePageEarlier));
        OnPropertyChanged(nameof(CanMovePageLater));
        OnPropertyChanged(nameof(HasPreflightWarnings));
        OnPropertyChanged(nameof(PreflightSummaryText));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(IsCollageMode));
        OnPropertyChanged(nameof(IsCollageSlotSelected));
        OnPropertyChanged(nameof(IsCollageSlotWithImageSelected));
        OnPropertyChanged(nameof(HasAnySelection));
        OnPropertyChanged(nameof(SelectedNodeCount));
        OnPropertyChanged(nameof(HasMultipleNodesSelected));
        OnPropertyChanged(nameof(CanGroup));
        OnPropertyChanged(nameof(CanUngroup));
        OnPropertyChanged(nameof(IsTextSelected));
        OnPropertyChanged(nameof(IsImageSelected));
        OnPropertyChanged(nameof(IsImageFillShapeSelected));
        OnPropertyChanged(nameof(IsFreeformPhotoTargetSelected));
        OnPropertyChanged(nameof(IsSvgSelected));
        OnPropertyChanged(nameof(IsStickerSelected));
        OnPropertyChanged(nameof(IsPhotoToolsVisible));
        OnPropertyChanged(nameof(CanReplaceSelectedPhoto));
        OnPropertyChanged(nameof(CanTransformSelectedPhoto));
        OnPropertyChanged(nameof(CanFitSelectedImageNaturalAspect));
        OnPropertyChanged(nameof(IsPhotoAiTargetVisible));
        OnPropertyChanged(nameof(CanRestoreOriginalTarget));
        OnPropertyChanged(nameof(IsQuickBarVisible));
        OnPropertyChanged(nameof(CanMaskImageWithShape));
        NotifyVectorAndRichTextProperties();
        NotifyContextualUxProperties();
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(WorkspaceModeBadgeText));
        OnPropertyChanged(nameof(CollageModeToggleText));
        OnPropertyChanged(nameof(CollageModeToggleToolTip));
        SyncInspectorPolishFields();
        SyncCanvasInteractionFields();
        SyncPrintExportOptions();
        RefreshCollageSlotRowsAndModeProperties();
    }

    private void SyncFilterFields(ImageFilterSpec filters)
    {
        bool prev = _isSyncingInspectorFields;
        _isSyncingInspectorFields = true;
        try
        {
            FilterBrightness = filters.Brightness;
            FilterContrast = filters.Contrast;
            FilterSaturation = filters.Saturation;
            FilterTemperature = filters.Temperature;
            FilterSharpen = filters.Sharpen;
            FilterBlurPx = filters.BlurPx;
            SelectedFilterPreset = filters.Preset;
        }
        finally
        {
            _isSyncingInspectorFields = prev;
        }
    }

    private ImageFilterSpec BuildCurrentFilterSpec() =>
        new(
            Brightness: FilterBrightness,
            Contrast: FilterContrast,
            Saturation: FilterSaturation,
            BlurPx: FilterBlurPx,
            Preset: SelectedFilterPreset,
            Temperature: FilterTemperature,
            Sharpen: FilterSharpen);

    private void RefreshFilteredCommands()
    {
        FilteredCommands.Clear();
        string query = CommandSearchQuery.Trim();
        _commandRegistry.TryGetByShortcut(query, out CommandDefinition? exact);
        if (exact is not null)
        {
            FilteredCommands.Add(exact);
        }

        string key = ArabicSearch.Key(query).Trim();
        string shortcutQuery = exact?.ShortcutGesture ?? query;
        IEnumerable<CommandDefinition> matches = _commandRegistry.GetAll()
            .Where(cmd => cmd != exact && (key.Length == 0 ||
                ArabicSearch.Key(cmd.TitleAr).Contains(key, StringComparison.OrdinalIgnoreCase) ||
                ArabicSearch.Key(cmd.Category).Contains(key, StringComparison.OrdinalIgnoreCase) ||
                cmd.ShortcutGesture.Contains(shortcutQuery, StringComparison.OrdinalIgnoreCase)));

        if (key.Length == 0)
        {
            matches = matches.OrderBy(GetContextualCommandPriority);
        }

        foreach (CommandDefinition cmd in matches)
        {
            FilteredCommands.Add(cmd);
        }

        OnPropertyChanged(nameof(HasNoFilteredCommands));
    }

    partial void OnViewportChanged(ViewportTransform value) => OnPropertyChanged(nameof(ZoomPercentText));

    partial void OnIsDarkThemeChanged(bool value)
    {
        if (!_isApplyingTheme)
        {
            if (global::Avalonia.Application.Current is { } app)
            {
                app.RequestedThemeVariant = value ? ThemeVariant.Dark : ThemeVariant.Light;
            }

            // لا تُبدَّل «حسب النظام» عند تغيّر سمة النظام؛ التفضيل المحفوظ يبقى المصدر.
            if (_preferences.Current.Theme != ThemePreference.System)
            {
                SyncSelectedThemeOption(value ? ThemePreference.Dark : ThemePreference.Light);
            }
        }

        OnPropertyChanged(nameof(ThemeToggleText));
    }

    /// <summary>يزامن أيقونة المظهر مع السمة الفعلية عند تغيّر سمة النظام.</summary>
    public void SyncThemeFromApplication()
    {
        if (_isApplyingTheme || global::Avalonia.Application.Current is not { } app)
        {
            return;
        }

        _isApplyingTheme = true;
        try
        {
            IsDarkTheme = app.ActualThemeVariant == ThemeVariant.Dark;
        }
        finally
        {
            _isApplyingTheme = false;
        }
    }

    partial void OnIsInspectorOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(EffectiveInspectorVisible));
        OnPropertyChanged(nameof(CanShowReopenInspectorButton));
    }

    partial void OnIsZenModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsChromeVisible));
        OnPropertyChanged(nameof(IsQuickBarVisible));
        OnPropertyChanged(nameof(EffectiveInspectorVisible));
        OnPropertyChanged(nameof(CanShowReopenInspectorButton));
        OnPropertyChanged(nameof(IsEmptyFreeformPageActionBarVisible));
    }

    partial void OnCommandSearchQueryChanged(string value) => RefreshFilteredCommands();

    partial void OnSelectedImageMaskChanged(MaskShapeKind value)
    {
        if (SelectedNodes.Count == 1 && SelectedNodes[0] is ImageNode img && img.Mask != value)
        {
            _session.ApplyCommand("تغيير قناع الصورة", doc => FreeformSceneOperations.SetImageMask(doc, img.Id, value));
        }
        else if (IsCollageSlotSelected &&
                 _session.SelectedCollageSlotId is { } sid &&
                 SelectedCollageSlot is { } slot &&
                 slot.Mask != value)
        {
            _session.ApplyCommand("تغيير قناع الخانة", doc => CollageOperations.SetSlotMask(doc, sid, value));
        }
    }
}
