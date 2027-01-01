using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Ziwa.App.Services;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Ai;
using Ziwa.Application.Auth;
using Ziwa.Application.Bridge;
using Ziwa.Application.Commands;
using Ziwa.Application.Persistence;
using Ziwa.Application.Printing;
using Ziwa.Application.Scanner;
using Ziwa.Application.Session;
using Ziwa.Application.Workspace;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly DocumentSession _session;
    private readonly CommandRegistry _commandRegistry;
    private readonly IPageExportService _exportService;
    private readonly IFreeformToCollageService _transferService;
    private readonly IPlatformCapabilities _platformCapabilities;
    private readonly StudioBrandKit _brandKit;
    private readonly IAssetRegistrar? _assetRegistrar;
    private readonly IPrintSpooler? _printSpooler;
    private readonly IFileExplorerService? _fileExplorer;

    private string? _internalClipboard;
    private CollageSlot? _copiedCollageSlot;
    private bool _autoOpenedInspector;
    private int _collageShuffleCounter = 1;

    [ObservableProperty]
    private ViewportTransform _viewport = new(1.0, 32.0, 32.0, 1.0);

    [ObservableProperty]
    private bool _isDarkTheme = true;

    [ObservableProperty]
    private string _statusMessage = "جاهز";

    [ObservableProperty]
    private MaskShapeKind _selectedImageMask = MaskShapeKind.None;

    [ObservableProperty]
    private bool _isInspectorOpen = true;

    [ObservableProperty]
    private bool _isZenMode;

    [ObservableProperty]
    private bool _isCommandPaletteOpen;

    [ObservableProperty]
    private string _commandSearchQuery = string.Empty;

    [ObservableProperty]
    private double _filterBrightness;

    [ObservableProperty]
    private double _filterContrast;

    [ObservableProperty]
    private double _filterSaturation;

    [ObservableProperty]
    private double _filterTemperature;

    [ObservableProperty]
    private double _filterSharpen;

    [ObservableProperty]
    private double _filterBlurPx;

    [ObservableProperty]
    private PhotoFilterPreset _selectedFilterPreset = PhotoFilterPreset.None;

    public MainWindowViewModel(
        DocumentSession session,
        CommandRegistry commandRegistry,
        SceneRenderer sceneRenderer,
        IPageExportService exportService,
        IFreeformToCollageService transferService,
        StudioBrandKit brandKit,
        IPlatformCapabilities platformCapabilities,
        ProjectWorkspace projects,
        IAssetRegistrar? assetRegistrar = null,
        IPrintSpooler? printSpooler = null,
        OfflineAiCoordinator? aiCoordinator = null,
        IImageAssetImporter? imageImporter = null,
        AssetStore? assetStore = null,
        IProjectDialogs? dialogs = null,
        DocumentScannerCoordinator? scannerCoordinator = null,
        CloudAiCoordinator? cloudAiCoordinator = null,
        AccountSessionCoordinator? accountCoordinator = null,
        PhoneBridgeCoordinator? phoneBridgeCoordinator = null,
        IStructuredAppLogger? appLogger = null,
        IAppUpdaterService? appUpdater = null,
        IDropFileFilter? dropFileFilter = null,
        IUserPreferencesService? preferences = null,
        IVectorPathOperationsService? vectorPathService = null,
        IFileExplorerService? fileExplorer = null)
    {
        _preferences = preferences ?? new InMemoryUserPreferencesService();
        _fileExplorer = fileExplorer;
        _session = session;
        _commandRegistry = commandRegistry;
        _commandRegistry.CommandFailed += OnCommandFailed;
        SceneRenderer = sceneRenderer;
        _exportService = exportService;
        _transferService = transferService;
        _brandKit = brandKit;
        _platformCapabilities = platformCapabilities;
        _assetRegistrar = assetRegistrar;
        _printSpooler = printSpooler;
        _projects = projects;
        _projects.Changed += OnProjectsChanged;
        _projects.CommitPendingEditsRequested += CommitPendingInlineTextEdit;

        _session.SessionChanged += OnSessionChanged;
        _session.TransientPreviewChanged += OnTransientPreviewChanged;
        RegisterUnifiedCommands();
        RegisterProjectCommands();
        InitializeAiIntegration(aiCoordinator, imageImporter, assetStore, dialogs, cloudAiCoordinator);
        InitializeAccountIntegration(accountCoordinator);
        InitializeScannerIntegration(scannerCoordinator);
        InitializePhoneBridgeIntegration(phoneBridgeCoordinator);
        InitializeDiagnosticsAndUpdateIntegration(appLogger, appUpdater, dropFileFilter);
        InitializeVectorAndRichTextIntegration(vectorPathService);
        InitializeStickerStudio();
        RefreshPrinters();
        RefreshFromSession();
        ApplyStickyStudioPreferences();
        RefreshFilteredCommands();

        // القيمة الافتراضية فقط؛ App.axaml.cs يزامن التفضيل المحفوظ قبل عرض النافذة.
        SyncSelectedThemeOption(ThemePreference.Dark);
    }

    private void RegisterUnifiedCommands()
    {
        RegisterCoreCommands();
        RegisterLayoutAndCollageCommands();
        RegisterAppAndViewCommands();
        RegisterPrintExportCommands();
        RegisterSmartPrintCommand();
    }

    private void OnCommandFailed(CommandDefinition definition, Exception exception)
    {
        // الأوامر تُنفّذ عبر مسارات "أطلق وانسَ"، لذا تُسجَّل هنا وتُعرض بدل الاختفاء الصامت.
        _appLogger?.LogError(
            "Command",
            $"Command '{definition.Id.Value}' failed: {exception.GetType().Name}: {exception.Message}",
            exception);

        void ApplyStatus() => StatusMessage = $"تعذّر تنفيذ الأمر: {definition.TitleAr}";
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplyStatus();
        }
        else
        {
            Dispatcher.UIThread.Post(ApplyStatus);
        }
    }

    public DocumentSession Session => _session;
    public CommandRegistry CommandRegistry => _commandRegistry;
    public ZiwaDocument Document => _session.EffectiveDocument;
    public PageModel ActivePage => Document.ActivePage;
    public SceneRenderer SceneRenderer { get; }
    public IAssetRegistrar? AssetRegistrar => _assetRegistrar;
    public ObservableCollection<string> NodeSummaries { get; } = [];
    public ObservableCollection<CommandDefinition> FilteredCommands { get; } = [];
    public ObservableCollection<PageTabItemViewModel> PageTabs { get; } = [];
    public ObservableCollection<PreflightIssue> PreflightIssues { get; } = [];

    public IReadOnlyList<MaskShapeKind> AvailableMasks { get; } = Enum.GetValues<MaskShapeKind>();
    public IReadOnlyList<PhotoFilterPreset> AvailableFilterPresets { get; } = Enum.GetValues<PhotoFilterPreset>();

    public string DocumentTitle => Document.Title;
    public string PageName => ActivePage.Name;
    public double PageWidthMm => ActivePage.WidthMm;
    public double PageHeightMm => ActivePage.HeightMm;
    public string PageSizeMmText => $"{ActivePage.WidthMm:0.#} × {ActivePage.HeightMm:0.#} mm";
    public string PlatformStatusText => _platformCapabilities.PlatformName;
    public string ZoomPercentText => $"{Viewport.Zoom * 100.0:0}%";
    public string ThemeToggleText => IsDarkTheme ? "المظهر الفاتح" : "المظهر الداكن";
    public string ActivePageCounterText => $"{Document.ActivePageIndex + 1} / {Document.Pages.Length}";
    public string ActivePageDisplayText => $"صفحة {Document.ActivePageIndex + 1} من {Document.Pages.Length} — {ActivePage.Name}";
    public bool IsMultiPage => Document.Pages.Length > 1;
    public bool CanDeleteActivePage => Document.Pages.Length > 1;
    public bool CanMovePageEarlier => Document.ActivePageIndex > 0;
    public bool CanMovePageLater => Document.ActivePageIndex < Document.Pages.Length - 1;
    public bool HasPreflightWarnings => PreflightIssues.Count > 0;
    public string PreflightSummaryText => $"فحص الطباعة ({PreflightIssues.Count})";

    public bool CanUndo => _session.CanUndo;
    public bool CanRedo => _session.CanRedo;
    public bool HasSelection => !_session.SelectedNodeIds.IsDefaultOrEmpty;
    public bool IsCollageMode => ActivePage.CollageLayout is not null;
    public bool IsCollageSlotSelected => _session.SelectedCollageSlotId is not null;
    public bool HasAnySelection => HasSelection || IsCollageSlotSelected;
    public int SelectedNodeCount => _session.SelectedNodeIds.Length;
    public bool HasMultipleNodesSelected => SelectedNodeCount > 1;
    public bool CanGroup => HasMultipleNodesSelected;
    public bool CanUngroup => SelectedNodes.Any(n => n is GroupNode);
    public bool IsTextSelected => SelectedNodes.Count == 1 && SelectedNodes[0] is TextNode;
    public bool IsImageSelected => SelectedNodes.Count == 1 && SelectedNodes[0] is ImageNode;
    public bool IsImageFillShapeSelected => SelectedNodes.Count == 1 && SelectedNodes[0] is ShapeNode { Fill: ImageShapeFill };
    public bool IsFreeformPhotoTargetSelected => IsImageSelected || IsImageFillShapeSelected;
    public bool IsSvgSelected => SelectedNodes.Count == 1 && SelectedNodes[0] is SvgNode;
    public bool IsStickerSelected => SelectedNodes.Count == 1 && SelectedNodes[0] is StickerNode;
    public bool IsPhotoToolsVisible => (IsImageSelected || IsImageFillShapeSelected || IsCollageSlotSelected) && !IsStickerSelected;
    public bool CanReplaceSelectedPhoto => (_imageImporter is not null && _dialogs is not null) && (IsImageSelected || IsImageFillShapeSelected || IsCollageSlotSelected);
    public bool CanTransformSelectedPhoto => IsFreeformPhotoTargetSelected || IsCollageSlotWithImageSelected;
    public bool CanFitSelectedImageNaturalAspect => IsImageSelected && SelectedNodes[0] is ImageNode img && _assetRegistrar?.TryGetAssetDimensions(img.CurrentAssetId) is { WidthPx: > 0, HeightPx: > 0 };
    public bool IsQuickBarVisible => HasAnySelection && !IsZenMode && !IsTypeToolActive && !IsInlineTextEditOpen;
    public bool IsChromeVisible => !IsZenMode;
    public bool EffectiveInspectorVisible => !IsZenMode && IsInspectorOpen;
    public bool CanShowReopenInspectorButton => !IsZenMode && !IsInspectorOpen;
    public string WorkspaceModeBadgeText => IsCollageMode ? "شيت كولاج" : "وضع حر";
    public string CollageModeToggleText => IsCollageMode ? "إلغاء الكولاج" : "كولاج";
    public string CollageModeToggleToolTip => IsCollageMode
        ? "إلغاء شبكة الكولاج"
        : "تفعيل شبكة الكولاج";
    public bool HasNoFilteredCommands => FilteredCommands.Count == 0;

    public bool CanMaskImageWithShape =>
        SelectedNodes.Count == 2 &&
        SelectedNodes.OfType<ImageNode>().Any() &&
        SelectedNodes.OfType<ShapeNode>().Any(s => s.Kind != ShapeKind.Line);

    public string SelectionSummary
    {
        get
        {
            if (IsCollageSlotSelected && SelectedCollageSlot is { } slot)
            {
                return $"خانة كولاج #{slot.Index + 1} (\u200E{slot.BoundsMm.Width:0.#}×{slot.BoundsMm.Height:0.#}\u200E مم)";
            }

            return SelectedNodes.Count switch
            {
                0 => "لا تحديد",
                1 => SelectedNodes[0].Name,
                _ => $"{SelectedNodes.Count} عناصر محددة",
            };
        }
    }

    private CollageSlot? SelectedCollageSlot =>
        _session.SelectedCollageSlotId is { } sid
            ? ActivePage.CollageLayout?.Slots.FirstOrDefault(s => s.Id == sid)
            : null;

    private IReadOnlyList<SceneNode> SelectedNodes
    {
        get
        {
            if (_session.SelectedNodeIds.IsDefaultOrEmpty)
            {
                return [];
            }

            HashSet<NodeId> idSet = _session.SelectedNodeIds.ToHashSet();
            return ActivePage.Nodes.Where(n => idSet.Contains(n.Id)).ToList();
        }
    }

    private void OnSessionChanged()
    {
        if (_session.EditingStickerNodeId is { } editStickerId &&
            ActivePage.Nodes.FirstOrDefault(n => n.Id == editStickerId) is StickerNode sticker)
        {
            OpenStickerStudioForExisting(sticker);
        }

        UpdateContextualInspectorLifecycle();
        RefreshFromSession();
        OnSmartPrintSourceChanged();
    }

    private void OnTransientPreviewChanged()
    {
        UpdateSelectionRulerSpan();
        SyncLiveTransformFieldsOnly();
        OnPropertyChanged(nameof(SelectedElementMetricsText));
        if (IsCropModeActive)
        {
            OnPropertyChanged(nameof(CropZoomPercentText));
        }
    }

    private void UpdateContextualInspectorLifecycle()
    {
        if (HasAnySelection)
        {
            if (!IsInspectorOpen)
            {
                InspectorTabIndex = PropertiesTabIndex;
                _autoOpenedInspector = true;
                IsInspectorOpen = true;
            }
        }
        else if (_autoOpenedInspector)
        {
            _autoOpenedInspector = false;
            IsInspectorOpen = false;
        }
    }
}
