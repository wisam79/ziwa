using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Application.Pages;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [RelayCommand]
    private void CloseInspector()
    {
        _autoOpenedInspector = false;
        IsInspectorOpen = false;
        PersistInspectorOpenPreference();
    }

    [RelayCommand]
    private void OpenInspector()
    {
        _autoOpenedInspector = false;
        IsInspectorOpen = true;
        PersistInspectorOpenPreference();
    }

    [RelayCommand]
    private void ToggleCommandPalette()
    {
        IsCommandPaletteOpen = !IsCommandPaletteOpen;
        if (IsCommandPaletteOpen)
        {
            CommandSearchQuery = string.Empty;
            RefreshFilteredCommands();
        }
    }

    [RelayCommand]
    private async Task ExecutePaletteCommandAsync(CommandDefinition? cmd, CancellationToken ct)
    {
        if (cmd is not null && await _commandRegistry.TryExecuteAsync(cmd.Id, ct))
        {
            IsCommandPaletteOpen = false;
        }
    }

    [RelayCommand]
    private void ApplyImageFilters() => ApplyImageFiltersInternal(coalesceKey: null);

    [RelayCommand]
    private void AutoEnhancePhoto()
    {
        if (_assetStore is null)
        {
            return;
        }

        AssetId targetAsset = AssetId.Empty;
        CropSpec targetCrop = CropSpec.Identity;
        double slotW = 0.0;
        double slotH = 0.0;

        if (IsCollageSlotWithImageSelected && SelectedCollageSlot is { AssignedAssetId: { IsEmpty: false } sid } slot)
        {
            targetAsset = sid;
            targetCrop = slot.EffectiveCrop;
            bool swaps = slot.QuarterTurns is 1 or 3;
            slotW = swaps ? slot.BoundsMm.Height : slot.BoundsMm.Width;
            slotH = swaps ? slot.BoundsMm.Width : slot.BoundsMm.Height;
        }
        else if (SelectedNodes.Count == 1 && SelectedNodes[0] is ImageNode img)
        {
            targetAsset = img.CurrentAssetId;
            targetCrop = img.Crop;
            slotW = img.BoundsMm.Width;
            slotH = img.BoundsMm.Height;
        }
        else if (SelectedNodes.Count == 1 && SelectedNodes[0] is ShapeNode { Fill: ImageShapeFill imgFill } shape)
        {
            targetAsset = imgFill.CurrentAssetId;
            targetCrop = imgFill.Crop;
            slotW = shape.BoundsMm.Width;
            slotH = shape.BoundsMm.Height;
        }

        if (targetAsset.IsEmpty)
        {
            return;
        }

        using AssetImageLease lease = _assetStore.AcquireImage(targetAsset, Ziwa.Rendering.RenderQualityMode.InteractivePreview);
        if (lease.Image is null)
        {
            return;
        }

        SkiaSharp.SKRect? cropRect = slotW > 0.0 && slotH > 0.0
            ? Ziwa.Rendering.Geometry.CropViewportMath.ComputeCoverSourceRect(lease.Image.Width, lease.Image.Height, slotW, slotH, targetCrop)
            : null;
        ImageFilterSpec enhanced = Ziwa.Rendering.Filters.ImageAutoEnhanceAnalyzer.AnalyzeImage(lease.Image, cropRect);

        SyncFilterFields(enhanced);
        if (IsCollageSlotSelected && _session.SelectedCollageSlotId is { } selectedSlotId)
        {
            _session.ApplyCommand("تحسين تلقائي للخانة", doc => CollageOperations.ApplyFiltersToSlot(doc, selectedSlotId, enhanced));
        }
        else if (SelectedNodes.Count == 1 && SelectedNodes[0] is { } target)
        {
            _session.ApplyCommand("تحسين تلقائي للصورة", doc => FreeformSceneOperations.ApplyImageFilters(doc, target.Id, enhanced));
        }

        StatusMessage = "تحسين تلقائي";
    }

    private void ApplyImageFiltersInternal(string? coalesceKey)
    {
        ImageFilterSpec spec = BuildCurrentFilterSpec();
        if (IsCollageSlotSelected && _session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("تطبيق مرشح الخانة", doc => CollageOperations.ApplyFiltersToSlot(doc, sid, spec), coalesceKey);
            if (coalesceKey is null) { StatusMessage = "طُبّق مرشح الخانة"; }
        }
        else if (SelectedNodes.Count == 1 &&
                 SelectedNodes[0] is { } target &&
                 target is ImageNode or ShapeNode { Fill: ImageShapeFill })
        {
            _session.ApplyCommand("تطبيق مرشح الصورة", doc => FreeformSceneOperations.ApplyImageFilters(doc, target.Id, spec), coalesceKey);
            if (coalesceKey is null) { StatusMessage = "طُبّق مرشح الصورة"; }
        }
    }

    [RelayCommand]
    private void ApplyFiltersToAllSlots()
    {
        if (!IsCollageMode)
        {
            return;
        }

        ImageFilterSpec spec = BuildCurrentFilterSpec();
        _session.ApplyCommand("تعميم المرشح", doc => CollageOperations.ApplyFiltersToAllSlots(doc, spec));
        StatusMessage = "عُمّم المرشح";
    }

    [RelayCommand]
    private void ResetImageOrSlotFilters()
    {
        SyncFilterFields(ImageFilterSpec.None);
        if (IsCollageSlotSelected && _session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("إعادة تعيين مرشح الخانة", doc => CollageOperations.ResetSlotFilters(doc, sid));
        }
        else if (SelectedNodes.Count == 1 &&
                 SelectedNodes[0] is { } target &&
                 target is ImageNode or ShapeNode { Fill: ImageShapeFill })
        {
            _session.ApplyCommand("إعادة تعيين مرشح الصورة", doc => FreeformSceneOperations.ResetImageFilters(doc, target.Id));
        }
    }

    [RelayCommand]
    private void RotateSelectedSlot()
    {
        if (_session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("تدوير محتوى الخانة 90°", doc => CollageOperations.TransformSlotContent(doc, sid, quarterTurnDelta: 1));
        }
    }

    [RelayCommand]
    private void FlipSelectedSlot()
    {
        if (_session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("قلب محتوى الخانة أفقياً", doc => CollageOperations.TransformSlotContent(doc, sid, toggleFlipH: true));
        }
    }

    [RelayCommand]
    private void FlipSelectedSlotVertical()
    {
        if (_session.SelectedCollageSlotId is { } sid)
        {
            _session.ApplyCommand("قلب محتوى الخانة رأسياً", doc => CollageOperations.TransformSlotContent(doc, sid, toggleFlipV: true));
        }
    }

    [RelayCommand]
    private void ToggleAutoRepeat()
    {
        if (ActivePage.CollageLayout is { } layout)
        {
            _session.ApplyCommand("تكرار صورة الهوية على الشيت", doc => CollageOperations.SetAutoRepeatMode(doc, !layout.AutoRepeatMode));
        }
    }

    [RelayCommand] private Task UndoAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("edit.undo"), ct);
    [RelayCommand] private Task RedoAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("edit.redo"), ct);
    [RelayCommand] private Task DeleteSelectionAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("edit.delete"), ct);
    [RelayCommand] private Task GroupAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("arrange.group"), ct);
    [RelayCommand] private Task UngroupAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("arrange.ungroup"), ct);
    [RelayCommand] private Task MaskWithShapeAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("image.maskWithShape"), ct);
    [RelayCommand] private Task RestoreOriginalImageAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("image.restoreOriginal"), ct);
    [RelayCommand] private Task ReplaceSelectedPhotoAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("image.replace"), ct);
    [RelayCommand] private Task FlipSelectedPhotoHorizontalAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("image.flipHorizontal"), ct);
    [RelayCommand] private Task FlipSelectedPhotoVerticalAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("image.flipVertical"), ct);
    [RelayCommand] private Task RotateSelectedPhoto90Async(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("image.rotate90Cw"), ct);
    [RelayCommand] private Task FitImageToNaturalAspectAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("image.fitNaturalAspect"), ct);
    [RelayCommand] private Task FillPageWithImageAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("image.fillPage"), ct);
    [RelayCommand] private Task FitSelectionInViewAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("view.fitSelection"), ct);
    [RelayCommand] private Task AddHeadingTextAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("insert.headingText"), ct);
    [RelayCommand] private Task AddSubheadingTextAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("insert.subheadingText"), ct);
    [RelayCommand] private Task AddCapsuleBadgeAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("insert.capsuleBadge"), ct);
    [RelayCommand] private Task AddCurvedSealAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("insert.curvedSeal"), ct);
    [RelayCommand] private Task AddWatermarkTextAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("insert.watermark"), ct);
    [RelayCommand] private Task AddStarShapeAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("insert.starShape"), ct);
    [RelayCommand] private Task OpenStickerStudioAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("sticker.openStudio"), ct);
    [RelayCommand] private Task ToggleSvgTintAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("svg.toggleTint"), ct);
    [RelayCommand] private Task StartIdPhotoSheetAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("quickstart.idPhotoSheet"), ct);
    [RelayCommand] private Task StartBusinessCardAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("quickstart.businessCard"), ct);
    [RelayCommand] private Task StartStickerSheetAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("quickstart.stickerSheet"), ct);
    [RelayCommand] private Task StartFreeformSheetAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("quickstart.blankA4"), ct);
    [RelayCommand] private Task TransferFreeformToCollageAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("collage.transferFreeform"), ct);
    [RelayCommand] private Task InsertBrandLogoAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("brand.insertLogo"), ct);
    [RelayCommand] private Task InsertBrandPhraseAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("brand.insertPhrase"), ct);
    [RelayCommand] private Task ToggleZenModeAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("view.toggleZen"), ct);
    [RelayCommand] private Task ToggleThemeAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("view.toggleTheme"), ct);
    [RelayCommand] private Task ZoomInAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("view.zoomIn"), ct);
    [RelayCommand] private Task ZoomOutAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("view.zoomOut"), ct);
    [RelayCommand] private Task ResetZoomAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("view.resetZoom"), ct);
    [RelayCommand(CanExecute = nameof(CanExecutePrintOrExport))]
    private Task ExportSample300DpiAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("file.export300Dpi"), ct);
    [RelayCommand] private Task AddPageAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("page.add"), ct);
    [RelayCommand] private Task DuplicateActivePageAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("page.duplicate"), ct);
    [RelayCommand] private Task EnsureOrToggleFrontBackAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("page.frontBack"), ct);

    [RelayCommand]
    private void SelectPageByIndex(int index)
    {
        if (index < 0 || index >= Document.Pages.Length)
        {
            return;
        }

        _session.ApplyCommand("الانتقال بين الصفحات", doc => MultiPageOperations.SelectPage(doc, index));
        StatusMessage = $"تم تحديد {ActivePage.Name}";
    }

    [RelayCommand]
    private void SelectPreviousPage()
    {
        if (Document.ActivePageIndex > 0)
        {
            SelectPageByIndex(Document.ActivePageIndex - 1);
        }
    }

    [RelayCommand]
    private void SelectNextPage()
    {
        if (Document.ActivePageIndex < Document.Pages.Length - 1)
        {
            SelectPageByIndex(Document.ActivePageIndex + 1);
        }
    }

    [RelayCommand]
    private void MovePageEarlier() => MovePage(ActivePage.Id, -1);

    [RelayCommand]
    private void MovePageLater() => MovePage(ActivePage.Id, 1);

    [RelayCommand]
    private void DeleteActivePage() => DeletePage(ActivePage.Id);

    internal void DuplicatePage(PageId id)
    {
        if (ApplyPageCommand(id, "تكرار الصفحة", MultiPageOperations.DuplicatePage) is not null)
        {
            StatusMessage = $"تم تكرار الصفحة إلى {ActivePage.Name}";
        }
    }

    internal void MovePage(PageId id, int direction)
    {
        string description = direction < 0 ? "تقديم الصفحة" : "تأخير الصفحة";
        if (ApplyPageCommand(id, description, (doc, i) => MultiPageOperations.MovePage(doc, i, i + direction)) is { } moved)
        {
            StatusMessage = direction < 0 ? $"تم تقديم {moved.Name}" : $"تم تأخير {moved.Name}";
        }
    }

    internal void DeletePage(PageId id)
    {
        if (Document.Pages.Length <= 1)
        {
            StatusMessage = "الصفحة الوحيدة لا تُحذف";
            return;
        }

        if (ApplyPageCommand(id, "حذف الصفحة", MultiPageOperations.DeletePage) is not null)
        {
            StatusMessage = $"حُذفت الصفحة — النشطة: {ActivePage.Name}";
        }
    }

    private PageModel? ApplyPageCommand(PageId id, string description, Func<ZiwaDocument, int, ZiwaDocument> edit)
    {
        PageModel? target = null;
        bool applied = _session.ApplyCommand(description, doc =>
        {
            for (int i = 0; i < doc.Pages.Length; i++)
            {
                if (doc.Pages[i].Id == id)
                {
                    target = doc.Pages[i];
                    return edit(doc, i);
                }
            }

            return doc;
        });
        return applied ? target : null;
    }

    [RelayCommand]
    private void SelectPreflightIssue(PreflightIssue? issue)
    {
        if (issue is null)
        {
            return;
        }

        if (issue.PageIndex >= 0 &&
            issue.PageIndex < Document.Pages.Length &&
            issue.PageIndex != Document.ActivePageIndex)
        {
            _session.ApplyCommand("الانتقال لصفحة التنبيه", doc => MultiPageOperations.SelectPage(doc, issue.PageIndex));
        }

        if (issue.NodeId is { } nodeId)
        {
            // The canvas selects top-level layers; preflight also inspects children of groups.
            static bool ContainsNode(SceneNode layer, NodeId id) => layer.Id == id ||
                (layer is GroupNode group && !group.Children.IsDefaultOrEmpty && group.Children.Any(child => ContainsNode(child, id)));
            if (ActivePage.Nodes.FirstOrDefault(layer => ContainsNode(layer, nodeId)) is { IsVisible: true, IsLocked: false } target)
            {
                _session.SetSelection([target.Id]);
            }
        }
        else if (issue.SlotId is { } slotId)
        {
            _session.SelectCollageSlot(slotId);
        }

        StatusMessage = issue.MessageAr;
    }
}
