using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using SkiaSharp;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Application.Session;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.Controls;

public sealed partial class SkiaViewportHost : Control
{
    public static readonly StyledProperty<DocumentSession?> SessionProperty =
        AvaloniaProperty.Register<SkiaViewportHost, DocumentSession?>(nameof(Session));

    public static readonly StyledProperty<CommandRegistry?> CommandRegistryProperty =
        AvaloniaProperty.Register<SkiaViewportHost, CommandRegistry?>(nameof(CommandRegistry));

    public static readonly StyledProperty<PageModel?> PageProperty =
        AvaloniaProperty.Register<SkiaViewportHost, PageModel?>(nameof(Page));

    public static readonly StyledProperty<PageModel?> InlinePreviewPageProperty =
        AvaloniaProperty.Register<SkiaViewportHost, PageModel?>(nameof(InlinePreviewPage));
    public PageModel? InlinePreviewPage { get => GetValue(InlinePreviewPageProperty); set => SetValue(InlinePreviewPageProperty, value); }

    public static readonly StyledProperty<SceneRenderer?> SceneRendererProperty =
        AvaloniaProperty.Register<SkiaViewportHost, SceneRenderer?>(nameof(SceneRenderer));

    public static readonly StyledProperty<IAssetRegistrar?> AssetRegistrarProperty =
        AvaloniaProperty.Register<SkiaViewportHost, IAssetRegistrar?>(nameof(AssetRegistrar));

    public static readonly StyledProperty<ViewportTransform> ViewportProperty =
        AvaloniaProperty.Register<SkiaViewportHost, ViewportTransform>(
            nameof(Viewport),
            defaultValue: new ViewportTransform(1.0, 32.0, 32.0, 1.0),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<IBrush?> PasteboardBrushProperty =
        AvaloniaProperty.Register<SkiaViewportHost, IBrush?>(nameof(PasteboardBrush));

    public static readonly StyledProperty<IBrush?> SelectionAccentBrushProperty =
        AvaloniaProperty.Register<SkiaViewportHost, IBrush?>(nameof(SelectionAccentBrush));

    public static readonly StyledProperty<double?> PointerPageXMmProperty =
        AvaloniaProperty.Register<SkiaViewportHost, double?>(
            nameof(PointerPageXMm),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double?> PointerPageYMmProperty =
        AvaloniaProperty.Register<SkiaViewportHost, double?>(
            nameof(PointerPageYMm),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsTypeToolActiveProperty =
        AvaloniaProperty.Register<SkiaViewportHost, bool>(nameof(IsTypeToolActive));

    public static readonly StyledProperty<double?> CropAspectRatioProperty =
        AvaloniaProperty.Register<SkiaViewportHost, double?>(nameof(CropAspectRatio));

    public bool IsTypeToolActive
    {
        get => GetValue(IsTypeToolActiveProperty);
        set => SetValue(IsTypeToolActiveProperty, value);
    }

    public double? CropAspectRatio
    {
        get => GetValue(CropAspectRatioProperty);
        set => SetValue(CropAspectRatioProperty, value);
    }

    public event Action<RectMm, bool, NodeId?>? TextPlacementRequested;
    public event Action? TypeToolCancelRequested;

    private const double TypeDragThresholdDip = 4.0;
    private IPointer? _typePointer;

    private const double HandleHitRadiusDip = 7.5;
    private const double RotateHandleOffsetDip = 22.0;
    private const double DividerHitHalfWidthDip = 7.0;

    private static readonly Cursor SizeAllCursor = new(StandardCursorType.SizeAll);
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);
    private static readonly Cursor IbeamCursor = new(StandardCursorType.Ibeam);
    private static readonly Cursor CrossCursor = new(StandardCursorType.Cross);
    private static readonly Cursor SizeWestEastCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor SizeNorthSouthCursor = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor TopLeftCornerCursor = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor TopRightCornerCursor = new(StandardCursorType.TopRightCorner);

    private bool _hasInitialFit;
    private long _lastFittedGeneration = -1;
    private DocumentSession? _attachedSession;
    private DragMode _dragMode;
    private MouseButton _dragMouseButton;
    private Point _lastPointerDip;
    private double? _lastReportedPointerXMm;
    private double? _lastReportedPointerYMm;
    private (double XMm, double YMm) _dragStartMm;
    private (double XMm, double YMm) _marqueeCurrentMm;
    private TransformHandleKind _activeHandle;
    private TransformHandleKind _hoveredHandle;
    private NodeId? _hoveredNodeId;
    private bool _isSpacePressed;
    private bool _isPendingRightPan;
    private Point _rightPressOriginDip;
    private RectMm _initialMoveBounds;
    private RectMm _cropDragOrigBounds;
    private CropSpec _cropDragOrigCrop = CropSpec.Identity;
    private int _cropDragImgW;
    private int _cropDragImgH;
    private bool _cropDragFlipH;
    private bool _cropDragFlipV;
    private double _cropDragRotDeg;
    private HashSet<NodeId>? _dragSelectedSet;
    private ImmutableArray<DistanceGuideSegment> _activeDistanceGuides = [];
    private SlotId _sourceSlotId;
    private SlotId? _hoveredSlotId;
    private SlotId? _hoveredSwapTargetSlotId;
    private bool _isSlotCopyDrag;
    private (double OffsetXMm, double OffsetYMm) _slotOffsetDragStart;
    private CollageDividerSegment? _hoveredDivider;
    private CollageDividerSegment? _activeDivider;
    private CollageDividerSegment? _activeDividerVisual;
    private CollageGridFrameMm _activeDividerFrame;
    private double? _activeDividerSnapGuideNorm;
    private ImmutableArray<NodeId> _marqueeBaseSelection = [];
    private ImmutableArray<SnapGuideLine> _activeSnapGuides = [];
    private RectMm? _activeMarqueeMm;
    private CanvasDropTarget? _externalDropTarget;

    static SkiaViewportHost()
    {
        AffectsRender<SkiaViewportHost>(
            SessionProperty,
            PageProperty, InlinePreviewPageProperty,
            SceneRendererProperty,
            AssetRegistrarProperty,
            ViewportProperty,
            PasteboardBrushProperty,
            SelectionAccentBrushProperty);
    }

    public SkiaViewportHost()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public DocumentSession? Session
    {
        get => GetValue(SessionProperty);
        set => SetValue(SessionProperty, value);
    }

    public CommandRegistry? CommandRegistry
    {
        get => GetValue(CommandRegistryProperty);
        set => SetValue(CommandRegistryProperty, value);
    }

    public PageModel? Page
    {
        get => GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    public SceneRenderer? SceneRenderer
    {
        get => GetValue(SceneRendererProperty);
        set => SetValue(SceneRendererProperty, value);
    }

    public IAssetRegistrar? AssetRegistrar
    {
        get => GetValue(AssetRegistrarProperty);
        set => SetValue(AssetRegistrarProperty, value);
    }

    public ViewportTransform Viewport
    {
        get => GetValue(ViewportProperty);
        set => SetValue(ViewportProperty, value);
    }

    public IBrush? PasteboardBrush
    {
        get => GetValue(PasteboardBrushProperty);
        set => SetValue(PasteboardBrushProperty, value);
    }

    public IBrush? SelectionAccentBrush
    {
        get => GetValue(SelectionAccentBrushProperty);
        set => SetValue(SelectionAccentBrushProperty, value);
    }

    public double? PointerPageXMm
    {
        get => GetValue(PointerPageXMmProperty);
        set => SetValue(PointerPageXMmProperty, value);
    }

    public double? PointerPageYMm
    {
        get => GetValue(PointerPageYMmProperty);
        set => SetValue(PointerPageYMmProperty, value);
    }

    public bool FitToPage()
    {
        PageModel? page = Session?.EffectiveDocument.ActivePage ?? Page;
        if (page is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return false;
        }

        double dpiScale = VisualRoot?.RenderScaling ?? 1.0;
        SetCurrentValue(
            ViewportProperty,
            ViewportTransform.FitPage(
                Bounds.Width,
                Bounds.Height,
                page.WidthMm,
                page.HeightMm,
                paddingDip: 28.0,
                dpiScale: dpiScale));
        _hasInitialFit = true;
        if (Session is not null)
        {
            _lastFittedGeneration = Session.Generation;
        }

        return true;
    }

    public void ZoomByFactorAroundCenter(double factor)
    {
        if (factor <= 0.0 || !double.IsFinite(factor))
        {
            return;
        }

        double dpiScale = VisualRoot?.RenderScaling ?? 1.0;
        ViewportTransform updated = (Viewport with { DpiScale = dpiScale })
            .ZoomAroundCenter(Bounds.Width, Bounds.Height, Viewport.Zoom * factor);
        SetCurrentValue(ViewportProperty, updated);
    }

    /// <summary>Opens the same element actions menu the canvas shows on right-click.</summary>
    public void OpenActionsMenu() => ContextMenu?.Open(this);

    public void ResetZoomActualSize()
    {
        PageModel? page = Session?.EffectiveDocument.ActivePage ?? Page;
        if (page is null)
        {
            return;
        }

        double dpiScale = VisualRoot?.RenderScaling ?? 1.0;
        SetCurrentValue(
            ViewportProperty,
            ViewportTransform.CenterAtActualSize(
                Bounds.Width,
                Bounds.Height,
                page.WidthMm,
                page.HeightMm,
                dpiScale));
    }

    public bool FitSelectionOrPage()
    {
        PageModel? page = Session?.EffectiveDocument.ActivePage ?? Page;
        if (page is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return false;
        }

        double dpiScale = VisualRoot?.RenderScaling ?? 1.0;
        if (Session is not null && !Session.SelectedNodeIds.IsDefaultOrEmpty)
        {
            SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(page, Session.SelectedNodeIds);
            if (selInfo.HasSelection)
            {
                RectMm aabb = HitTestEngine.ComputeRotatedAabb(selInfo.BoundsMm, selInfo.RotationDeg);
                SetCurrentValue(
                    ViewportProperty,
                    ViewportTransform.FitRectMm(Bounds.Width, Bounds.Height, aabb, paddingDip: 48.0, dpiScale: dpiScale));
                return true;
            }
        }

        if (Session?.SelectedCollageSlotId is { } sid &&
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == sid) is { } slot)
        {
            RectMm slotAabb = HitTestEngine.ComputeRotatedAabb(
                CollageSlotMath.ComputeEffectiveBoundsMm(slot),
                slot.FrameRotationDeg);
            SetCurrentValue(
                ViewportProperty,
                ViewportTransform.FitRectMm(Bounds.Width, Bounds.Height, slotAabb, paddingDip: 48.0, dpiScale: dpiScale));
            return true;
        }

        return FitToPage();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsTypeToolActiveProperty)
        {
            if (!IsTypeToolActive) { EndTypeGesture(); }
            _hoveredNodeId = null;
            _hoveredHandle = TransformHandleKind.None;
            SetCursorIfChanged(IsTypeToolActive ? IbeamCursor : Cursor.Default);
            InvalidateVisual();
        }

        if (change.Property == SessionProperty)
        {
            AttachSession(change.NewValue as DocumentSession);
            _lastFittedGeneration = -1;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachSession(Session);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _isSpacePressed = false;
        AttachSession(null);
    }

    private void AttachSession(DocumentSession? next)
    {
        if (ReferenceEquals(_attachedSession, next))
        {
            return;
        }

        if (_attachedSession is not null)
        {
            _attachedSession.SessionChanged -= OnSessionChanged;
            _attachedSession.TransientPreviewChanged -= OnTransientPreviewChanged;
        }

        _attachedSession = next;
        if (_attachedSession is not null)
        {
            _attachedSession.SessionChanged += OnSessionChanged;
            _attachedSession.TransientPreviewChanged += OnTransientPreviewChanged;
        }
    }

    private void OnTransientPreviewChanged() => InvalidateVisual();

    private void SetCursorIfChanged(Cursor cursor)
    {
        if (!ReferenceEquals(Cursor, cursor))
        {
            Cursor = cursor;
        }
    }

    private void UpdatePointerReadoutMm(double? xMm, double? yMm)
    {
        if (xMm is null || yMm is null)
        {
            if (_lastReportedPointerXMm is not null || _lastReportedPointerYMm is not null)
            {
                _lastReportedPointerXMm = null;
                _lastReportedPointerYMm = null;
                SetCurrentValue(PointerPageXMmProperty, null);
                SetCurrentValue(PointerPageYMmProperty, null);
            }

            return;
        }

        bool xChanged = _lastReportedPointerXMm is null || Math.Abs(_lastReportedPointerXMm.Value - xMm.Value) >= 0.05;
        bool yChanged = _lastReportedPointerYMm is null || Math.Abs(_lastReportedPointerYMm.Value - yMm.Value) >= 0.05;
        if (xChanged)
        {
            _lastReportedPointerXMm = xMm;
            SetCurrentValue(PointerPageXMmProperty, xMm);
        }

        if (yChanged)
        {
            _lastReportedPointerYMm = yMm;
            SetCurrentValue(PointerPageYMmProperty, yMm);
        }
    }

    private static double ComputeWheelZoomFactor(double deltaY)
    {
        double clamped = Math.Clamp(deltaY, -3.0, 3.0);
        return Math.Abs(clamped) < 0.0001 ? 1.0 : Math.Pow(1.12, clamped);
    }

    private void OnSessionChanged()
    {
        if (Session is not null &&
            Session.Generation != _lastFittedGeneration &&
            Bounds.Width > 0 &&
            Bounds.Height > 0)
        {
            FitToPage();
        }

        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        double dpiScale = VisualRoot?.RenderScaling ?? 1.0;
        ViewportTransform effectiveViewport = Viewport with { DpiScale = dpiScale };
        SKColor pasteboardColor = SkiaBrushColor.Resolve(PasteboardBrush, new SKColor(18, 20, 24, 255));
        SKColor accentColor = SkiaBrushColor.Resolve(SelectionAccentBrush, new SKColor(88, 166, 255, 255));

        PageModel? effectivePage = InlinePreviewPage ?? Session?.EffectiveDocument.ActivePage ?? Page;
        ImmutableArray<NodeId> selectedIds = InlinePreviewPage is null ? Session?.SelectedNodeIds ?? [] : [];
        SlotId? selectedSlotId = InlinePreviewPage is null ? Session?.SelectedCollageSlotId : null;
        NodeId? activeCropId = Session?.ActiveCropNodeId;
        SlotId? activeCropSlotId = Session?.ActiveCropSlotId;
        string? dragHudText = BuildDragHudText(effectivePage, selectedIds, activeCropId, activeCropSlotId);
        SlotId? swapSourceSlotId = _dragMode == DragMode.CollageSlotSwap ? _sourceSlotId : null;
        SlotId? swapTargetSlotId = _dragMode == DragMode.CollageSlotSwap ? _hoveredSwapTargetSlotId : null;
        bool isSlotCropActive = _dragMode == DragMode.SlotCropPan || activeCropSlotId is not null;
        CollageDividerSegment? displayDivider = _dragMode == DragMode.CollageDividerResize
            ? (_activeDividerVisual ?? _activeDivider)
            : (_dragMode == DragMode.None ? _hoveredDivider : null);
        bool isDraggingDivider = _dragMode == DragMode.CollageDividerResize;

        context.Custom(new ViewportDrawOperation(
            new Rect(0, 0, Bounds.Width, Bounds.Height),
            effectivePage,
            SceneRenderer,
            effectiveViewport,
            pasteboardColor,
            accentColor,
            selectedIds,
            selectedSlotId,
            activeCropId,
            activeCropSlotId,
            _dragMode == DragMode.None ? _hoveredNodeId : null,
            _dragMode == DragMode.None ? _hoveredSlotId : null,
            _hoveredHandle,
            dragHudText,
            _activeSnapGuides,
            _activeMarqueeMm,
            swapSourceSlotId,
            swapTargetSlotId,
            isSlotCropActive,
            _externalDropTarget,
            displayDivider,
            isDraggingDivider,
            isDraggingDivider ? _activeDividerSnapGuideNorm : null,
            _activeDividerFrame,
            _isSlotCopyDrag,
            AssetRegistrar,
            _hoveredSlotHandle != CollageSlotHandleKind.None ? _hoveredSlotHandle : _activeSlotHandle,
            _hoveredDirectHandle != DirectNodeHandleKind.None ? _hoveredDirectHandle : _activeDirectHandle,
            _activeDistanceGuides));
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);

        if (!_hasInitialFit && e.NewSize.Width > 0 && e.NewSize.Height > 0)
        {
            FitToPage();
        }
    }
}
