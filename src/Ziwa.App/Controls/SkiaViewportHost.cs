using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Ziwa.App.Services;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Application.Session;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Geometry;
using Ziwa.Rendering.Typography;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.Controls;

public enum CanvasDropTargetKind
{
    None,
    FreeformPoint,
    CollageSlot,
    ShapeImageFill,
    ReplaceImage,
}

public readonly record struct CanvasDropTarget(
    CanvasDropTargetKind Kind,
    double PageXMm,
    double PageYMm,
    NodeId? NodeId = null,
    SlotId? SlotId = null,
    string? HintAr = null);

public sealed class SkiaViewportHost : Control
{
    public static readonly StyledProperty<DocumentSession?> SessionProperty =
        AvaloniaProperty.Register<SkiaViewportHost, DocumentSession?>(nameof(Session));

    public static readonly StyledProperty<CommandRegistry?> CommandRegistryProperty =
        AvaloniaProperty.Register<SkiaViewportHost, CommandRegistry?>(nameof(CommandRegistry));

    public static readonly StyledProperty<PageModel?> PageProperty =
        AvaloniaProperty.Register<SkiaViewportHost, PageModel?>(nameof(Page));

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
    private SlotId _sourceSlotId;
    private SlotId? _hoveredSlotId;
    private SlotId? _hoveredSwapTargetSlotId;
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
            PageProperty,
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
            SetCurrentValue(
                ViewportProperty,
                ViewportTransform.FitRectMm(Bounds.Width, Bounds.Height, slot.BoundsMm, paddingDip: 48.0, dpiScale: dpiScale));
            return true;
        }

        return FitToPage();
    }

    public CanvasDropTarget ResolveExternalDropTarget(Point viewportDip, bool altReplaceModifier)
    {
        PageModel? page = Session?.EffectiveDocument.ActivePage ?? Page;
        if (page is null)
        {
            return default;
        }

        (double xMm, double yMm) = Viewport.DipToPageMm(viewportDip.X, viewportDip.Y);
        if (HitTestCollageSlot(page, xMm, yMm) is { } slot)
        {
            return new CanvasDropTarget(
                CanvasDropTargetKind.CollageSlot,
                xMm,
                yMm,
                SlotId: slot.Id,
                HintAr: $"إفلات في الخانة #{slot.Index + 1}");
        }

        SceneNode? hit = HitTestEngine.HitTestTopmostNode(page, xMm, yMm);
        if (hit is ShapeNode shape && shape.Kind != ShapeKind.Line && !shape.IsLocked)
        {
            return new CanvasDropTarget(
                CanvasDropTargetKind.ShapeImageFill,
                xMm,
                yMm,
                NodeId: shape.Id,
                HintAr: "إفلات لتعبئة الشكل بالصورة");
        }

        if (altReplaceModifier && hit is ImageNode img && !img.IsLocked)
        {
            return new CanvasDropTarget(
                CanvasDropTargetKind.ReplaceImage,
                xMm,
                yMm,
                NodeId: img.Id,
                HintAr: "إفلات لاستبدال الصورة");
        }

        return new CanvasDropTarget(
            CanvasDropTargetKind.FreeformPoint,
            Math.Clamp(xMm, 0.0, page.WidthMm),
            Math.Clamp(yMm, 0.0, page.HeightMm),
            HintAr: "إفلات على الورقة");
    }

    public void SetExternalDragPreview(Point viewportDip, bool altReplaceModifier)
    {
        CanvasDropTarget next = ResolveExternalDropTarget(viewportDip, altReplaceModifier);
        if (!Equals(_externalDropTarget, next))
        {
            _externalDropTarget = next;
            InvalidateVisual();
        }
    }

    public void ClearExternalDragPreview()
    {
        if (_externalDropTarget is not null)
        {
            _externalDropTarget = null;
            InvalidateVisual();
        }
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

        PageModel? effectivePage = Session?.EffectiveDocument.ActivePage ?? Page;
        ImmutableArray<NodeId> selectedIds = Session?.SelectedNodeIds ?? [];
        SlotId? selectedSlotId = Session?.SelectedCollageSlotId;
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
            _activeDividerFrame));
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);

        if (!_hasInitialFit && e.NewSize.Width > 0 && e.NewSize.Height > 0)
        {
            FitToPage();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        PageModel? page = Session?.EffectiveDocument.ActivePage ?? Page;
        if (page is null)
        {
            return;
        }

        if (_typePointer is not null)
        {
            // Don't change the transform or start a second gesture while the frame is captured.
            e.Handled = true;
            return;
        }

        if (Session is { ActiveCropNodeId: { } cropId } &&
            TryGetCropTarget(page, cropId, out _, out CropSpec currentCrop, out _, out _, out _))
        {
            double cropFactor = ComputeWheelZoomFactor(e.Delta.Y);
            CropSpec nextCrop = currentCrop with
            {
                Zoom = Math.Clamp(currentCrop.Zoom * cropFactor, 1.0, 20.0),
            };
            Session.UpdateTransientPreview(doc => FreeformSceneOperations.UpdateImageCrop(doc, cropId, nextCrop));
            e.Handled = true;
            return;
        }

        if (Session is { ActiveCropSlotId: { } activeSlotCropId } &&
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == activeSlotCropId) is { AssignedAssetId: not null } activeCropSlot)
        {
            double slotFactor = ComputeWheelZoomFactor(e.Delta.Y);
            CropSpec nextSlotCrop = activeCropSlot.EffectiveCrop with
            {
                Zoom = Math.Clamp(activeCropSlot.EffectiveCrop.Zoom * slotFactor, 1.0, 20.0),
            };
            Session.UpdateTransientPreview(doc =>
                CollageOperations.TransformSlotContent(doc, activeSlotCropId, crop: nextSlotCrop));
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) &&
            Session is { SelectedCollageSlotId: { } slotId } &&
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == slotId) is { AssignedAssetId: not null } slot)
        {
            double slotFactor = ComputeWheelZoomFactor(e.Delta.Y);
            CropSpec nextSlotCrop = slot.EffectiveCrop with
            {
                Zoom = Math.Clamp(slot.EffectiveCrop.Zoom * slotFactor, 1.0, 20.0),
            };
            Session.ApplyCommand(
                "تكبير قص الخانة",
                doc => CollageOperations.TransformSlotContent(doc, slotId, crop: nextSlotCrop),
                coalesceKey: $"slotcropzoom:{slotId.Value}");
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ||
            (Math.Abs(e.Delta.X) > 0.01 && Math.Abs(e.Delta.Y) < 0.01))
        {
            double panX = Math.Abs(e.Delta.X) > 0.01 ? e.Delta.X * 42.0 : e.Delta.Y * 42.0;
            double panY = Math.Abs(e.Delta.X) > 0.01 ? e.Delta.Y * 42.0 : 0.0;
            SetCurrentValue(ViewportProperty, Viewport.PanBy(panX, panY));
            e.Handled = true;
            return;
        }

        Point cursor = e.GetPosition(this);
        (double cxMm, double cyMm) = Viewport.DipToPageMm(cursor.X, cursor.Y);
        UpdatePointerReadoutMm(cxMm, cyMm);
        double factor = ComputeWheelZoomFactor(e.Delta.Y);
        ViewportTransform updated = Viewport.ZoomAroundCursor(cursor.X, cursor.Y, Viewport.Zoom * factor);
        SetCurrentValue(ViewportProperty, updated);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();

        if (_typePointer is not null)
        {
            e.Handled = true;
            return;
        }

        PointerPoint point = e.GetCurrentPoint(this);
        _lastPointerDip = point.Position;

        if (point.Properties.IsMiddleButtonPressed)
        {
            _dragMode = DragMode.ViewportPan;
            SetCursorIfChanged(SizeAllCursor);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (point.Properties.IsRightButtonPressed)
        {
            _isPendingRightPan = true;
            _rightPressOriginDip = point.Position;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed || Session is null)
        {
            return;
        }

        if (_isSpacePressed)
        {
            _dragMode = DragMode.ViewportPan;
            SetCursorIfChanged(SizeAllCursor);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        PageModel page = Session.EffectiveDocument.ActivePage;
        (double xMm, double yMm) = Viewport.DipToPageMm(point.Position.X, point.Position.Y);
        _dragStartMm = (xMm, yMm);

        if (IsTypeToolActive)
        {
            if (xMm >= 0 && yMm >= 0 && xMm <= page.WidthMm && yMm <= page.HeightMm)
            {
                _typePointer = e.Pointer;
                e.Pointer.Capture(this);
            }
            e.Handled = true;
            return;
        }

        if (e.ClickCount >= 2)
        {
            if (SceneRenderer is not null &&
                Session.SelectedNodeIds.Length == 1 &&
                page.Nodes.FirstOrDefault(n => n.Id == Session.SelectedNodeIds[0]) is TextNode { IsLocked: false } selectedTextNode)
            {
                double hScale = Math.Max(0.1, Viewport.DipPerMm);
                TransformHandleKind handleHit = HitTestEngine.HitTestHandles(
                    selectedTextNode.BoundsMm,
                    selectedTextNode.RotationDeg,
                    xMm,
                    yMm,
                    HandleHitRadiusDip / hScale,
                    RotateHandleOffsetDip / hScale);
                if (handleHit is not (TransformHandleKind.None or TransformHandleKind.Rotate))
                {
                    MeasuredTextMetrics metrics = SceneRenderer.MeasureTextMetrics(selectedTextNode);
                    Session.ApplyCommand(
                        "ملاءمة إطار النص",
                        doc => FreeformSceneOperations.FitTextFrameToContent(
                            doc,
                            selectedTextNode.Id,
                            metrics.TightWidthMm,
                            metrics.TightHeightMm));
                    e.Handled = true;
                    return;
                }
            }

            SceneNode? doubleHit = HitTestEngine.HitTestTopmostNode(page, xMm, yMm);
            if (doubleHit is ImageNode or ShapeNode { Fill: ImageShapeFill })
            {
                Session.EnterCropMode(doubleHit.Id);
                e.Handled = true;
                return;
            }

            if (doubleHit is TextNode txt)
            {
                Session.EnterTextEditMode(txt.Id);
                e.Handled = true;
                return;
            }

            if (doubleHit is StickerNode sticker)
            {
                Session.OpenStickerEditor(sticker.Id);
                e.Handled = true;
                return;
            }

            if (doubleHit is null && HitTestCollageDivider(page, xMm, yMm) is { } doubleDivider)
            {
                Session.ApplyCommand(
                    "توسيط فاصل الكولاج",
                    doc => CollageOperations.CenterCollageDivider(doc, doubleDivider));
                e.Handled = true;
                return;
            }

            if (doubleHit is null && HitTestCollageSlot(page, xMm, yMm) is { } doubleSlot)
            {
                if (doubleSlot.AssignedAssetId is { IsEmpty: false })
                {
                    Session.EnterSlotCropMode(doubleSlot.Id);
                    e.Handled = true;
                    return;
                }

                if (CommandRegistry is not null)
                {
                    Session.SelectCollageSlot(doubleSlot.Id);
                    _ = CommandRegistry.TryExecuteAsync(new CommandId("collage.insertIntoSelectedSlot"));
                    e.Handled = true;
                    return;
                }
            }
        }

        if (Session.ActiveCropNodeId is { } cropNodeId)
        {
            if (TryGetCropTarget(page, cropNodeId, out SceneNode? cropNode, out CropSpec currentCrop, out AssetId cropAssetId, out bool flipH, out bool flipV) &&
                cropNode is not null)
            {
                double cropScale = Math.Max(0.1, Viewport.DipPerMm);
                double cropTolMm = Math.Max(HandleHitRadiusDip, 9.0) / cropScale;
                double cropRotOffsetMm = RotateHandleOffsetDip / cropScale;
                TransformHandleKind cropHandle = HitTestEngine.HitTestHandles(
                    cropNode.BoundsMm,
                    cropNode.RotationDeg,
                    xMm,
                    yMm,
                    cropTolMm,
                    cropRotOffsetMm);

                if (cropHandle is not (TransformHandleKind.None or TransformHandleKind.Rotate))
                {
                    (int imgW, int imgH) = ResolveAssetDimensionsForCrop(cropAssetId);
                    if (imgW > 0 && imgH > 0)
                    {
                        _cropDragOrigBounds = cropNode.BoundsMm;
                        _cropDragOrigCrop = currentCrop;
                        _cropDragImgW = imgW;
                        _cropDragImgH = imgH;
                        _cropDragFlipH = flipH;
                        _cropDragFlipV = flipV;
                        _cropDragRotDeg = cropNode.RotationDeg;
                        _activeHandle = cropHandle;
                        _dragMode = DragMode.CropHandleResize;
                        SetCursorIfChanged(ResolveHandleCursor(cropHandle, cropNode.RotationDeg));
                        e.Pointer.Capture(this);
                        e.Handled = true;
                        return;
                    }
                }

                if (HitTestNodeBoundsLocal(cropNode, xMm, yMm))
                {
                    _dragMode = DragMode.CropPan;
                    SetCursorIfChanged(SizeAllCursor);
                    e.Pointer.Capture(this);
                    e.Handled = true;
                    return;
                }
            }

            SceneNode? cropTarget = HitTestEngine.HitTestTopmostNode(page, xMm, yMm);
            if (cropTarget?.Id == cropNodeId)
            {
                _dragMode = DragMode.CropPan;
                SetCursorIfChanged(SizeAllCursor);
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }

            Session.CommitCropMode();
        }

        if (Session.ActiveCropSlotId is { } activeCropSlotId)
        {
            CollageSlot? targetCropSlot = HitTestCollageSlot(page, xMm, yMm);
            if (targetCropSlot?.Id == activeCropSlotId)
            {
                _sourceSlotId = activeCropSlotId;
                _dragMode = DragMode.SlotCropPan;
                SetCursorIfChanged(SizeAllCursor);
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }

            Session.CommitCropMode();
        }

        double scale = Math.Max(0.1, Viewport.DipPerMm);
        double handleToleranceMm = HandleHitRadiusDip / scale;
        double rotateOffsetMm = RotateHandleOffsetDip / scale;

        SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(page, Session.SelectedNodeIds);
        if (selInfo.HasSelection)
        {
            TransformHandleKind handle = HitTestEngine.HitTestHandles(
                selInfo.BoundsMm,
                selInfo.RotationDeg,
                xMm,
                yMm,
                handleToleranceMm,
                rotateOffsetMm);

            if (handle == TransformHandleKind.Rotate)
            {
                _dragMode = DragMode.RotateSelection;
                Session.BeginInteraction("تدوير التحديد");
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }

            if (handle != TransformHandleKind.None)
            {
                _dragMode = DragMode.ResizeSelection;
                _activeHandle = handle;
                _dragSelectedSet = Session.SelectedNodeIds.ToHashSet();
                Session.BeginInteraction("تحجيم التحديد");
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }
        }

        SceneNode? hitNode = HitTestEngine.HitTestTopmostNode(page, xMm, yMm);
        bool shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (hitNode is not null)
        {
            if (shiftHeld)
            {
                ImmutableArray<NodeId> nextSel = Session.SelectedNodeIds.Contains(hitNode.Id)
                    ? Session.SelectedNodeIds.Remove(hitNode.Id)
                    : Session.SelectedNodeIds.Add(hitNode.Id);
                Session.SetSelection(nextSel);
            }
            else if (!Session.SelectedNodeIds.Contains(hitNode.Id))
            {
                Session.SetSelection([hitNode.Id]);
            }

            SelectionBoundsInfo moveBounds = HitTestEngine.ComputeSelectionBounds(page, Session.SelectedNodeIds);
            if (moveBounds.HasSelection)
            {
                _initialMoveBounds = moveBounds.BoundsMm;
                _dragSelectedSet = Session.SelectedNodeIds.ToHashSet();
                _dragMode = DragMode.MoveSelection;
                Session.BeginInteraction("تحريك التحديد");
                e.Pointer.Capture(this);
            }

            e.Handled = true;
            return;
        }

        if (HitTestCollageDivider(page, xMm, yMm) is { } hitDivider)
        {
            CollageGridSpec materialized = CollageCellLayoutEngine.MaterializeSpec(page.WidthMm, page.HeightMm, page.CollageLayout!.Spec);
            _activeDivider = hitDivider;
            _activeDividerVisual = hitDivider;
            _activeDividerFrame = PhysicalGridBuilder.ComputeCustomGridFrame(page.WidthMm, page.HeightMm, materialized);
            _activeDividerSnapGuideNorm = null;
            _dragMode = DragMode.CollageDividerResize;
            Session.BeginInteraction("تحجيم خلايا الكولاج");
            SetCursorIfChanged(hitDivider.Axis == CollageSplitAxis.Vertical ? SizeWestEastCursor : SizeNorthSouthCursor);
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        CollageSlot? hitSlot = HitTestCollageSlot(page, xMm, yMm);
        if (hitSlot is not null)
        {
            Session.SelectCollageSlot(hitSlot.Id);
            _sourceSlotId = hitSlot.Id;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            {
                Session.BeginInteraction("تحريك قص الخانة");
                _dragMode = DragMode.SlotCropPan;
                SetCursorIfChanged(SizeAllCursor);
            }
            else
            {
                _dragMode = DragMode.CollageSlotSwap;
                SetCursorIfChanged(HandCursor);
            }

            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        _marqueeBaseSelection = shiftHeld ? Session.SelectedNodeIds : [];
        if (!shiftHeld)
        {
            Session.ClearSelection();
        }

        _dragMode = DragMode.Marquee;
        _marqueeCurrentMm = (xMm, yMm);
        _activeMarqueeMm = new RectMm(xMm, yMm, 0.0, 0.0);
        SetCursorIfChanged(CrossCursor);
        e.Pointer.Capture(this);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);

        UpdatePointerReadoutMm(null, null);

        if (_dragMode == DragMode.None &&
            (_hoveredNodeId is not null || _hoveredSlotId is not null || _hoveredHandle != TransformHandleKind.None || _hoveredDivider is not null))
        {
            _hoveredNodeId = null;
            _hoveredSlotId = null;
            _hoveredHandle = TransformHandleKind.None;
            _hoveredDivider = null;
            SetCursorIfChanged(_isSpacePressed ? HandCursor : Cursor.Default);
            InvalidateVisual();
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        Point currentDip = e.GetPosition(this);
        (double curXMm, double curYMm) = Viewport.DipToPageMm(currentDip.X, currentDip.Y);
        UpdatePointerReadoutMm(curXMm, curYMm);

        if (_typePointer is not null)
        {
            if (_typePointer == e.Pointer && Session is not null)
            {
                (RectMm bounds, bool wrap) = GetTypeFrame(Session.EffectiveDocument.ActivePage, currentDip);
                _activeMarqueeMm = wrap ? bounds : null;
                InvalidateVisual();
            }
            e.Handled = true;
            return;
        }

        if (_isPendingRightPan)
        {
            double distSq = Math.Pow(currentDip.X - _rightPressOriginDip.X, 2) + Math.Pow(currentDip.Y - _rightPressOriginDip.Y, 2);
            if (distSq > 16.0)
            {
                _isPendingRightPan = false;
                _dragMode = DragMode.ViewportPan;
                SetCursorIfChanged(SizeAllCursor);
            }
            else
            {
                return;
            }
        }

        if (_dragMode == DragMode.None)
        {
            UpdateHoverAndCursor(
                currentDip,
                curXMm,
                curYMm,
                e.KeyModifiers.HasFlag(KeyModifiers.Alt),
                e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            return;
        }

        if (_dragMode == DragMode.ViewportPan)
        {
            double dx = currentDip.X - _lastPointerDip.X;
            double dy = currentDip.Y - _lastPointerDip.Y;
            _lastPointerDip = currentDip;
            SetCurrentValue(ViewportProperty, Viewport.PanBy(dx, dy));
            e.Handled = true;
            return;
        }

        if (Session is null)
        {
            return;
        }

        bool shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool altHeld = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        switch (_dragMode)
        {
            case DragMode.MoveSelection:
                {
                    double rawDx = curXMm - _dragStartMm.XMm;
                    double rawDy = curYMm - _dragStartMm.YMm;
                    RectMm candidate = _initialMoveBounds with
                    {
                        X = _initialMoveBounds.X + rawDx,
                        Y = _initialMoveBounds.Y + rawDy,
                    };

                    PageModel committedPage = Session.CommittedDocument.ActivePage;
                    HashSet<NodeId> selectedSet = _dragSelectedSet ?? Session.SelectedNodeIds.ToHashSet();
                    double snapTolMm = 6.0 / Math.Max(0.1, Viewport.DipPerMm);
                    SnapResult snap = SnapEngine.ComputeMoveSnap(candidate, committedPage, selectedSet, snapTolMm, bypassSnap: altHeld);

                    double finalDx = snap.SnappedBoundsMm.X - _initialMoveBounds.X;
                    double finalDy = snap.SnappedBoundsMm.Y - _initialMoveBounds.Y;
                    _activeSnapGuides = snap.Guides;

                    Session.UpdateTransientPreview(_ =>
                        FreeformSceneOperations.TranslateNodes(Session.CommittedDocument, selectedSet, finalDx, finalDy));
                    break;
                }

            case DragMode.ResizeSelection:
                {
                    ImmutableArray<NodeId> selected = Session.SelectedNodeIds;
                    bool ctrlHeld = e.KeyModifiers.HasFlag(KeyModifiers.Control);
                    PageModel committedPage = Session.CommittedDocument.ActivePage;
                    SceneNode? singleTarget = selected.Length == 1
                        ? committedPage.Nodes.FirstOrDefault(n => n.Id == selected[0])
                        : null;
                    bool isCornerHandle = _activeHandle is TransformHandleKind.TopLeft
                        or TransformHandleKind.TopRight
                        or TransformHandleKind.BottomLeft
                        or TransformHandleKind.BottomRight;
                    bool isPointTextCorner = isCornerHandle &&
                        singleTarget is TextNode { WrapToFrame: false } ptText &&
                        (ptText.Curve is null || ptText.Curve.Kind == TextCurveKind.None);
                    bool defaultAspectLock = isCornerHandle && (singleTarget is ImageNode or SvgNode || isPointTextCorner);
                    bool lockAspect = defaultAspectLock ? !shiftHeld : shiftHeld;

                    ZiwaDocument resizedDoc = FreeformSceneOperations.ResizeSelection(
                        Session.CommittedDocument,
                        selected,
                        _activeHandle,
                        curXMm,
                        curYMm,
                        lockAspectRatio: lockAspect,
                        fromCenter: ctrlHeld,
                        scalePointTextFontSize: isPointTextCorner);

                    _activeSnapGuides = [];
                    if (!altHeld && !lockAspect && (singleTarget is null || Math.Abs(singleTarget.RotationDeg) < 0.0001))
                    {
                        SelectionBoundsInfo resizedBounds = HitTestEngine.ComputeSelectionBounds(resizedDoc.ActivePage, selected);
                        if (resizedBounds.HasSelection)
                        {
                            double snapTolMm = 6.0 / Math.Max(0.1, Viewport.DipPerMm);
                            SnapResult snap = SnapEngine.ComputeResizeSnap(
                                resizedBounds.BoundsMm,
                                _activeHandle,
                                committedPage,
                                _dragSelectedSet ?? selected.ToHashSet(),
                                snapTolMm,
                                bypassSnap: false);
                            _activeSnapGuides = snap.Guides;
                            if (!snap.Guides.IsDefaultOrEmpty)
                            {
                                double snappedX = _activeHandle is TransformHandleKind.TopLeft or TransformHandleKind.Left or TransformHandleKind.BottomLeft
                                    ? snap.SnappedBoundsMm.X
                                    : (_activeHandle is TransformHandleKind.TopRight or TransformHandleKind.Right or TransformHandleKind.BottomRight
                                        ? snap.SnappedBoundsMm.Right
                                        : curXMm);
                                double snappedY = _activeHandle is TransformHandleKind.TopLeft or TransformHandleKind.Top or TransformHandleKind.TopRight
                                    ? snap.SnappedBoundsMm.Y
                                    : (_activeHandle is TransformHandleKind.BottomLeft or TransformHandleKind.Bottom or TransformHandleKind.BottomRight
                                        ? snap.SnappedBoundsMm.Bottom
                                        : curYMm);
                                resizedDoc = FreeformSceneOperations.ResizeSelection(
                                    Session.CommittedDocument,
                                    selected,
                                    _activeHandle,
                                    snappedX,
                                    snappedY,
                                    lockAspectRatio: false,
                                    fromCenter: ctrlHeld,
                                    scalePointTextFontSize: isPointTextCorner);
                            }
                        }
                    }

                    Session.UpdateTransientPreview(_ => resizedDoc);
                    break;
                }

            case DragMode.RotateSelection:
                {
                    ImmutableArray<NodeId> selected = Session.SelectedNodeIds;
                    Session.UpdateTransientPreview(_ => FreeformSceneOperations.RotateSelection(
                        Session.CommittedDocument,
                        selected,
                        curXMm,
                        curYMm,
                        snap15Degrees: shiftHeld));
                    break;
                }

            case DragMode.CropHandleResize:
                {
                    if (Session.ActiveCropNodeId is { } cropId && _cropDragImgW > 0 && _cropDragImgH > 0)
                    {
                        (double lx, double ly) = RotatePointAround(
                            curXMm,
                            curYMm,
                            _cropDragOrigBounds.CenterX,
                            _cropDragOrigBounds.CenterY,
                            -_cropDragRotDeg);

                        double? lockedRatio = CropAspectRatio;
                        if (lockedRatio is null && shiftHeld && _activeHandle is TransformHandleKind.TopLeft or TransformHandleKind.TopRight or TransformHandleKind.BottomLeft or TransformHandleKind.BottomRight)
                        {
                            lockedRatio = _cropDragOrigBounds.Width / Math.Max(0.001, _cropDragOrigBounds.Height);
                        }

                        RectMm proposedLocal = ComputeProposedCropLocalFrame(_cropDragOrigBounds, _activeHandle, lx, ly, lockedRatio);
                        (RectMm nextBounds, CropSpec nextCrop) = CropGeometryMath.ComputeCropFrameTrim(
                            _cropDragOrigBounds,
                            _cropDragOrigCrop,
                            _cropDragImgW,
                            _cropDragImgH,
                            _cropDragRotDeg,
                            _cropDragFlipH,
                            _cropDragFlipV,
                            proposedLocal);

                        Session.UpdateTransientPreview(doc => FreeformSceneOperations.UpdateImageCropFrame(doc, cropId, nextBounds, nextCrop));
                    }

                    break;
                }

            case DragMode.CropPan:
                {
                    if (Session.ActiveCropNodeId is { } cropId &&
                        TryGetCropTarget(Session.EffectiveDocument.ActivePage, cropId, out SceneNode? cropNode, out CropSpec currentCrop, out AssetId cropAssetId, out bool flipH, out bool flipV) &&
                        cropNode is not null)
                    {
                        double dx = curXMm - _dragStartMm.XMm;
                        double dy = curYMm - _dragStartMm.YMm;
                        _dragStartMm = (curXMm, curYMm);
                        (int imgW, int imgH) = ResolveAssetDimensionsForCrop(cropAssetId);
                        CropSpec next = CropGeometryMath.ComputeCursorLockedPan(
                            cropNode.BoundsMm,
                            currentCrop,
                            imgW,
                            imgH,
                            cropNode.RotationDeg,
                            flipH,
                            flipV,
                            dx,
                            dy);
                        Session.UpdateTransientPreview(doc => FreeformSceneOperations.UpdateImageCrop(doc, cropId, next));
                    }

                    break;
                }

            case DragMode.SlotCropPan:
                {
                    CollageSlot? slot = Session.EffectiveDocument.ActivePage.CollageLayout?.Slots
                        .FirstOrDefault(s => s.Id == _sourceSlotId);
                    if (slot is not null)
                    {
                        double dx = curXMm - _dragStartMm.XMm;
                        double dy = curYMm - _dragStartMm.YMm;
                        _dragStartMm = (curXMm, curYMm);
                        CropSpec next = ComputeCursorLockedSlotPan(slot, dx, dy);
                        Session.UpdateTransientPreview(doc => CollageOperations.TransformSlotContent(doc, _sourceSlotId, crop: next));
                    }

                    break;
                }

            case DragMode.CollageSlotSwap:
                {
                    CollageSlot? hoverSlot = HitTestCollageSlot(Session.EffectiveDocument.ActivePage, curXMm, curYMm);
                    SlotId? nextTarget = hoverSlot is not null && hoverSlot.Id != _sourceSlotId ? hoverSlot.Id : null;
                    if (nextTarget != _hoveredSwapTargetSlotId)
                    {
                        _hoveredSwapTargetSlotId = nextTarget;
                        InvalidateVisual();
                    }

                    break;
                }

            case DragMode.CollageDividerResize:
                {
                    if (_activeDivider is { } div)
                    {
                        double targetNorm = div.Axis == CollageSplitAxis.Vertical
                            ? (curXMm - _activeDividerFrame.OriginXMm + (_activeDividerFrame.GapXMm * 0.5)) /
                              Math.Max(1.0, _activeDividerFrame.SpanWidthMm + _activeDividerFrame.GapXMm)
                            : (curYMm - _activeDividerFrame.OriginYMm + (_activeDividerFrame.GapYMm * 0.5)) /
                              Math.Max(1.0, _activeDividerFrame.SpanHeightMm + _activeDividerFrame.GapYMm);

                        double? snapGuide = null;
                        Session.UpdateTransientPreview(_ => CollageOperations.ResizeCollageDivider(
                            Session.CommittedDocument,
                            div,
                            targetNorm,
                            snapToGuides: !altHeld,
                            out snapGuide));
                        _activeDividerSnapGuideNorm = snapGuide;

                        double appliedNorm = snapGuide ?? Math.Clamp(targetNorm, div.MinPositionNorm, div.MaxPositionNorm);
                        if (div.Axis == CollageSplitAxis.Vertical)
                        {
                            double xMm = _activeDividerFrame.OriginXMm + (appliedNorm * (_activeDividerFrame.SpanWidthMm + _activeDividerFrame.GapXMm)) - (_activeDividerFrame.GapXMm * 0.5);
                            _activeDividerVisual = div with { PositionNorm = appliedNorm, X1Mm = xMm, X2Mm = xMm };
                        }
                        else
                        {
                            double yMm = _activeDividerFrame.OriginYMm + (appliedNorm * (_activeDividerFrame.SpanHeightMm + _activeDividerFrame.GapYMm)) - (_activeDividerFrame.GapYMm * 0.5);
                            _activeDividerVisual = div with { PositionNorm = appliedNorm, Y1Mm = yMm, Y2Mm = yMm };
                        }
                    }

                    break;
                }

            case DragMode.Marquee:
                {
                    _marqueeCurrentMm = (curXMm, curYMm);
                    _activeMarqueeMm = new RectMm(
                        _dragStartMm.XMm,
                        _dragStartMm.YMm,
                        _marqueeCurrentMm.XMm - _dragStartMm.XMm,
                        _marqueeCurrentMm.YMm - _dragStartMm.YMm);
                    InvalidateVisual();
                    break;
                }
        }

        e.Handled = true;
    }

    // Threshold is screen-space; geometry and edge limits are paper-space, independent of display DPI.
    private (RectMm Bounds, bool Wrap) GetTypeFrame(PageModel page, Point endDip)
    {
        Vector delta = endDip - _lastPointerDip;
        bool wrap = delta.Length >= TypeDragThresholdDip;
        (double x, double y) = _dragStartMm;
        double width = 60, height = 16;
        if (wrap)
        {
            (double endX, double endY) = Viewport.DipToPageMm(endDip.X, endDip.Y);
            endX = Math.Clamp(endX, 0, page.WidthMm);
            endY = Math.Clamp(endY, 0, page.HeightMm);
            width = Math.Max(2, Math.Abs(endX - x));
            height = Math.Max(2, Math.Abs(endY - y));
            x = Math.Min(x, endX);
            y = Math.Min(y, endY);
        }
        else
        {
            // Arabic point text starts at the click's right edge and runs to the left.
            width = Math.Min(width, Math.Max(2, x));
            x -= width;
        }

        width = Math.Min(width, page.WidthMm);
        height = Math.Min(height, page.HeightMm);
        return (new RectMm(Math.Clamp(x, 0, page.WidthMm - width), Math.Clamp(y, 0, page.HeightMm - height), width, height), wrap);
    }

    private void EndTypeGesture()
    {
        if (_typePointer is not { } pointer) { return; }
        _typePointer = null;
        _activeMarqueeMm = null;
        if (pointer.Captured == this) { pointer.Capture(null); }
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        CancelActivePointerGesture(e.Pointer);
    }

    private void CancelActivePointerGesture(IPointer? pointer)
    {
        if (_typePointer is not null && (pointer is null || _typePointer == pointer))
        {
            EndTypeGesture();
            TypeToolCancelRequested?.Invoke();
        }

        bool changed = false;
        if (_isPendingRightPan)
        {
            _isPendingRightPan = false;
            changed = true;
        }

        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            _activeHandle = TransformHandleKind.None;
            _cropDragImgW = 0;
            _cropDragImgH = 0;
            _dragSelectedSet = null;
            _activeSnapGuides = [];
            _activeMarqueeMm = null;
            _hoveredSwapTargetSlotId = null;
            _activeDivider = null;
            _activeDividerVisual = null;
            _activeDividerSnapGuideNorm = null;
            _sourceSlotId = SlotId.Empty;
            _marqueeBaseSelection = [];
            if (Session is { IsInteracting: true, ActiveCropNodeId: null, ActiveCropSlotId: null })
            {
                Session.CancelInteraction();
            }

            changed = true;
        }

        if (changed)
        {
            SetCursorIfChanged(_isSpacePressed ? HandCursor : Cursor.Default);
            InvalidateVisual();
        }
    }

    private static (double DeltaPanX, double DeltaPanY) ComputeSlotCropPanDelta(double pageDxMm, double pageDyMm, CollageSlot slot)
    {
        double fx = slot.FlipHorizontal ? -pageDxMm : pageDxMm;
        double fy = slot.FlipVertical ? -pageDyMm : pageDyMm;
        int turns = ((slot.QuarterTurns % 4) + 4) % 4;
        (double imgDx, double imgDy) = turns switch
        {
            1 => (fy, -fx),
            2 => (-fx, -fy),
            3 => (-fy, fx),
            _ => (fx, fy),
        };

        double fineRot = double.IsFinite(slot.RotationDeg) ? slot.RotationDeg : 0.0;
        if (Math.Abs(fineRot) > 0.0001)
        {
            double rad = -fineRot * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            double rx = (imgDx * cos) - (imgDy * sin);
            double ry = (imgDx * sin) + (imgDy * cos);
            imgDx = rx;
            imgDy = ry;
        }

        bool swapsAxes = turns is 1 or 3;
        double logicalW = swapsAxes ? slot.BoundsMm.Height : slot.BoundsMm.Width;
        double logicalH = swapsAxes ? slot.BoundsMm.Width : slot.BoundsMm.Height;
        return (-imgDx / Math.Max(1.0, logicalW), -imgDy / Math.Max(1.0, logicalH));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (_typePointer is not null)
        {
            if (e.Pointer == _typePointer && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && Session is not null)
            {
                var page = Session.EffectiveDocument.ActivePage;
                var (bounds, wrap) = GetTypeFrame(page, e.GetPosition(this));
                bool shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                TextNode? hit = (wrap || shiftHeld)
                    ? null
                    : HitTestEngine.HitTestTopmostNode(page, _dragStartMm.XMm, _dragStartMm.YMm) as TextNode;
                EndTypeGesture();
                TextPlacementRequested?.Invoke(bounds, wrap, hit?.Id);
            }
            e.Handled = true;
            return;
        }

        if (_isPendingRightPan)
        {
            _isPendingRightPan = false;
            e.Pointer.Capture(null);
            ContextMenu?.Open(this);
            e.Handled = true;
            return;
        }

        if (_dragMode == DragMode.None)
        {
            return;
        }

        DragMode finishedMode = _dragMode;
        _dragMode = DragMode.None;
        _activeHandle = TransformHandleKind.None;
        _dragSelectedSet = null;
        _activeSnapGuides = [];
        _hoveredSwapTargetSlotId = null;

        if (finishedMode == DragMode.Marquee && _activeMarqueeMm is { } marquee && Session is not null)
        {
            ImmutableArray<NodeId> hits = HitTestEngine.HitTestMarquee(Session.EffectiveDocument.ActivePage, marquee);
            ImmutableArray<NodeId> nextSelection = e.KeyModifiers.HasFlag(KeyModifiers.Shift) && !_marqueeBaseSelection.IsDefaultOrEmpty
                ? _marqueeBaseSelection.Concat(hits).Distinct().ToImmutableArray()
                : hits;
            Session.SetSelection(nextSelection);
            _activeMarqueeMm = null;
            _marqueeBaseSelection = [];
            InvalidateVisual();
        }
        else if (finishedMode == DragMode.CollageSlotSwap && Session is not null)
        {
            Point releaseDip = e.GetPosition(this);
            (double rxMm, double ryMm) = Viewport.DipToPageMm(releaseDip.X, releaseDip.Y);
            CollageSlot? targetSlot = HitTestCollageSlot(Session.EffectiveDocument.ActivePage, rxMm, ryMm);
            if (targetSlot is not null && targetSlot.Id != _sourceSlotId)
            {
                Session.ApplyCommand(
                    "تبديل خانتي الكولاج",
                    doc => CollageOperations.SwapSlots(doc, _sourceSlotId, targetSlot.Id));
                Session.SelectCollageSlot(targetSlot.Id);
            }
        }
        else if (finishedMode == DragMode.SlotCropPan)
        {
            if (Session?.ActiveCropSlotId is null)
            {
                Session?.CommitInteraction();
            }
        }
        else if (finishedMode is DragMode.MoveSelection or DragMode.ResizeSelection or DragMode.RotateSelection or DragMode.CollageDividerResize)
        {
            Session?.CommitInteraction();
        }

        _activeDivider = null;
        _activeDividerVisual = null;
        _activeDividerSnapGuideNorm = null;
        _sourceSlotId = SlotId.Empty;
        _marqueeBaseSelection = [];
        e.Pointer.Capture(null);
        Point endDip = e.GetPosition(this);
        (double endXMm, double endYMm) = Viewport.DipToPageMm(endDip.X, endDip.Y);
        UpdateHoverAndCursor(
            endDip,
            endXMm,
            endYMm,
            e.KeyModifiers.HasFlag(KeyModifiers.Alt),
            e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);

        if (e.Key == Key.Space && _isSpacePressed)
        {
            _isSpacePressed = false;
            if (_dragMode == DragMode.None)
            {
                Cursor = Cursor.Default;
            }
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (Session is null)
        {
            return;
        }

        if (IsTypeToolActive && e.Key == Key.Escape)
        {
            EndTypeGesture();
            TypeToolCancelRequested?.Invoke();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space && Session.ActiveTextEditNodeId is null)
        {
            _isSpacePressed = true;
            if (_dragMode == DragMode.None)
            {
                SetCursorIfChanged(HandCursor);
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            _dragMode = DragMode.None;
            _activeSnapGuides = [];
            _activeMarqueeMm = null;
            _hoveredSwapTargetSlotId = null;
            _activeDivider = null;
            _activeDividerVisual = null;
            _activeDividerSnapGuideNorm = null;
            if (Session.ActiveCropNodeId is not null || Session.ActiveCropSlotId is not null)
            {
                Session.ExitCropMode(cancel: true);
            }
            else if (Session.IsInteracting)
            {
                Session.CancelInteraction();
            }
            else if (Session.ActiveTextEditNodeId is not null)
            {
                Session.ExitTextEditMode();
            }
            else
            {
                Session.ClearSelection();
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (Session.ActiveCropNodeId is not null || Session.ActiveCropSlotId is not null)
            {
                Session.CommitCropMode();
                e.Handled = true;
                return;
            }

            if (Session.ActiveTextEditNodeId is not null)
            {
                Session.ExitTextEditMode();
                e.Handled = true;
                return;
            }

            if (!IsTypeToolActive &&
                !Session.IsInteracting &&
                Session.SelectedNodeIds.Length == 1 &&
                Session.EffectiveDocument.ActivePage.Nodes.FirstOrDefault(n => n.Id == Session.SelectedNodeIds[0]) is TextNode { IsLocked: false, IsVisible: true } selectedTxt)
            {
                Session.EnterTextEditMode(selectedTxt.Id);
                e.Handled = true;
                return;
            }

            if (Session.SelectedNodeIds.IsDefaultOrEmpty &&
                Session.SelectedCollageSlotId is { } selSlotId &&
                Session.EffectiveDocument.ActivePage.CollageLayout?.Slots.FirstOrDefault(s => s.Id == selSlotId) is { } selSlot)
            {
                if (selSlot.AssignedAssetId is { IsEmpty: false })
                {
                    Session.EnterSlotCropMode(selSlotId);
                }
                else if (CommandRegistry is not null)
                {
                    _ = CommandRegistry.TryExecuteAsync(new CommandId("collage.insertIntoSelectedSlot"));
                }

                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Tab &&
            Session.ActiveCropNodeId is null &&
            Session.ActiveCropSlotId is null &&
            Session.ActiveTextEditNodeId is null &&
            Session.SelectedNodeIds.IsDefaultOrEmpty &&
            Session.SelectedCollageSlotId is { } curSlotId &&
            Session.EffectiveDocument.ActivePage.CollageLayout is { Slots.Length: > 1 } collageLayout)
        {
            int curIdx = -1;
            for (int i = 0; i < collageLayout.Slots.Length; i++)
            {
                if (collageLayout.Slots[i].Id == curSlotId)
                {
                    curIdx = i;
                    break;
                }
            }

            if (curIdx >= 0)
            {
                int delta = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1;
                int nextIdx = ((curIdx + delta) % collageLayout.Slots.Length + collageLayout.Slots.Length) % collageLayout.Slots.Length;
                Session.SelectCollageSlot(collageLayout.Slots[nextIdx].Id);
                e.Handled = true;
                return;
            }
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down &&
            Session.ActiveCropSlotId is { } activeCropSlotId &&
            Session.EffectiveDocument.ActivePage.CollageLayout?.Slots.FirstOrDefault(s => s.Id == activeCropSlotId) is { AssignedAssetId: not null } cropSlot)
        {
            double stepMm = (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0.08 : 0.02) * Math.Max(1.0, cropSlot.BoundsMm.Width);
            (double dxMm, double dyMm) = e.Key switch
            {
                Key.Left => (stepMm, 0.0),
                Key.Right => (-stepMm, 0.0),
                Key.Up => (0.0, stepMm),
                Key.Down => (0.0, -stepMm),
                _ => (0.0, 0.0),
            };
            (double dPanX, double dPanY) = ComputeSlotCropPanDelta(dxMm, dyMm, cropSlot);
            CropSpec nextCrop = cropSlot.EffectiveCrop with
            {
                PanX = Math.Clamp(cropSlot.EffectiveCrop.PanX + dPanX, -1.0, 1.0),
                PanY = Math.Clamp(cropSlot.EffectiveCrop.PanY + dPanY, -1.0, 1.0),
            };
            Session.UpdateTransientPreview(doc => CollageOperations.TransformSlotContent(doc, activeCropSlotId, crop: nextCrop));
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down &&
            Session.ActiveCropNodeId is { } activeCropId &&
            TryGetCropTarget(Session.EffectiveDocument.ActivePage, activeCropId, out _, out CropSpec cropSpec, out _, out _, out _))
        {
            double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0.08 : 0.02;
            (double px, double py) = e.Key switch
            {
                Key.Left => (-step, 0.0),
                Key.Right => (step, 0.0),
                Key.Up => (0.0, -step),
                Key.Down => (0.0, step),
                _ => (0.0, 0.0),
            };
            CropSpec nextCrop = cropSpec with
            {
                PanX = Math.Clamp(cropSpec.PanX + px, -1.0, 1.0),
                PanY = Math.Clamp(cropSpec.PanY + py, -1.0, 1.0),
            };
            Session.UpdateTransientPreview(doc => FreeformSceneOperations.UpdateImageCrop(doc, activeCropId, nextCrop));
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down && !Session.SelectedNodeIds.IsDefaultOrEmpty)
        {
            double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 5.0 : 1.0;
            (double dx, double dy) = e.Key switch
            {
                Key.Left => (-step, 0.0),
                Key.Right => (step, 0.0),
                Key.Up => (0.0, -step),
                Key.Down => (0.0, step),
                _ => (0.0, 0.0),
            };

            HashSet<NodeId> selectedSet = Session.SelectedNodeIds.ToHashSet();
            string coalesceKey = $"nudge:{string.Join(',', selectedSet.OrderBy(id => id.Value))}";
            Session.ApplyCommand(
                "تحريك بالأسهم",
                doc => FreeformSceneOperations.TranslateNodes(doc, selectedSet, dx, dy),
                coalesceKey);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Back && e.KeyModifiers == KeyModifiers.None && Session.ActiveTextEditNodeId is null && CommandRegistry is not null)
        {
            _ = CommandRegistry.TryExecuteShortcutAsync("Delete");
            e.Handled = true;
            return;
        }

        if (CommandRegistry is not null)
        {
            string? gesture = KeyboardCommandRouter.GetGesture(e.Key, e.KeyModifiers);
            if (gesture is not null && CommandRegistry.TryGetByShortcut(gesture, out _))
            {
                _ = CommandRegistry.TryExecuteShortcutAsync(gesture);
                e.Handled = true;
            }
        }
    }

    private void UpdateHoverAndCursor(Point currentDip, double curXMm, double curYMm, bool altHeld, bool shiftHeld = false)
    {
        if (_isSpacePressed)
        {
            SetCursorIfChanged(HandCursor);
            return;
        }

        PageModel? page = Session?.EffectiveDocument.ActivePage ?? Page;
        if (page is null || Session is null)
        {
            Cursor = Cursor.Default;
            return;
        }

        if (IsTypeToolActive)
        {
            SetCursorIfChanged(IbeamCursor);
            NodeId? hoverTextId = !shiftHeld && HitTestEngine.HitTestTopmostNode(page, curXMm, curYMm) is TextNode { IsLocked: false } txt
                ? txt.Id
                : null;
            if (hoverTextId != _hoveredNodeId || _hoveredHandle != TransformHandleKind.None || _hoveredSlotId is not null)
            {
                _hoveredNodeId = hoverTextId;
                _hoveredHandle = TransformHandleKind.None;
                _hoveredSlotId = null;
                InvalidateVisual();
            }

            return;
        }

        if (Session.ActiveCropNodeId is { } cropId)
        {
            if (TryGetCropTarget(page, cropId, out SceneNode? cropNode, out _, out _, out _, out _) && cropNode is not null)
            {
                double cropScale = Math.Max(0.1, Viewport.DipPerMm);
                double cropTolMm = Math.Max(HandleHitRadiusDip, 9.0) / cropScale;
                double cropRotOffsetMm = RotateHandleOffsetDip / cropScale;
                TransformHandleKind cropHover = HitTestEngine.HitTestHandles(
                    cropNode.BoundsMm,
                    cropNode.RotationDeg,
                    curXMm,
                    curYMm,
                    cropTolMm,
                    cropRotOffsetMm);
                if (cropHover == TransformHandleKind.Rotate)
                {
                    cropHover = TransformHandleKind.None;
                }

                if (cropHover != TransformHandleKind.None)
                {
                    SetCursorIfChanged(ResolveHandleCursor(cropHover, cropNode.RotationDeg));
                }
                else
                {
                    SetCursorIfChanged(HitTestNodeBoundsLocal(cropNode, curXMm, curYMm) ? SizeAllCursor : Cursor.Default);
                }

                if (cropHover != _hoveredHandle)
                {
                    _hoveredHandle = cropHover;
                    InvalidateVisual();
                }

                return;
            }

            SceneNode? overCrop = HitTestEngine.HitTestTopmostNode(page, curXMm, curYMm);
            SetCursorIfChanged(overCrop?.Id == cropId ? SizeAllCursor : Cursor.Default);
            return;
        }

        if (Session.ActiveCropSlotId is { } activeSlotCropId)
        {
            CollageSlot? overSlot = HitTestCollageSlot(page, curXMm, curYMm);
            SetCursorIfChanged(overSlot?.Id == activeSlotCropId ? SizeAllCursor : Cursor.Default);
            return;
        }

        double scale = Math.Max(0.1, Viewport.DipPerMm);
        double handleToleranceMm = HandleHitRadiusDip / scale;
        double rotateOffsetMm = RotateHandleOffsetDip / scale;

        TransformHandleKind nextHoveredHandle = TransformHandleKind.None;
        NodeId? nextHoveredNode = null;
        SlotId? nextHoveredSlot = null;
        CollageDividerSegment? nextHoveredDivider = null;

        SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(page, Session.SelectedNodeIds);
        if (selInfo.HasSelection)
        {
            nextHoveredHandle = HitTestEngine.HitTestHandles(
                selInfo.BoundsMm,
                selInfo.RotationDeg,
                curXMm,
                curYMm,
                handleToleranceMm,
                rotateOffsetMm);
        }

        if (nextHoveredHandle != TransformHandleKind.None)
        {
            SetCursorIfChanged(ResolveHandleCursor(nextHoveredHandle, selInfo.RotationDeg));
        }
        else
        {
            SceneNode? hit = HitTestEngine.HitTestTopmostNode(page, curXMm, curYMm);
            if (hit is not null)
            {
                nextHoveredNode = hit.Id;
                SetCursorIfChanged(Session.SelectedNodeIds.Contains(hit.Id) ? SizeAllCursor : HandCursor);
            }
            else if (HitTestCollageDivider(page, curXMm, curYMm) is { } divider)
            {
                nextHoveredDivider = divider;
                SetCursorIfChanged(divider.Axis == CollageSplitAxis.Vertical ? SizeWestEastCursor : SizeNorthSouthCursor);
            }
            else if (HitTestCollageSlot(page, curXMm, curYMm) is { } slot)
            {
                nextHoveredSlot = slot.Id;
                SetCursorIfChanged(altHeld && slot.AssignedAssetId is not null ? SizeAllCursor : HandCursor);
            }
            else
            {
                SetCursorIfChanged(Cursor.Default);
            }
        }

        if (nextHoveredHandle != _hoveredHandle ||
            nextHoveredNode != _hoveredNodeId ||
            nextHoveredSlot != _hoveredSlotId ||
            !Equals(nextHoveredDivider, _hoveredDivider))
        {
            _hoveredHandle = nextHoveredHandle;
            _hoveredNodeId = nextHoveredNode;
            _hoveredSlotId = nextHoveredSlot;
            _hoveredDivider = nextHoveredDivider;
            InvalidateVisual();
        }
    }

    private static Cursor ResolveHandleCursor(TransformHandleKind handle, double rotationDeg)
    {
        if (handle == TransformHandleKind.Rotate)
        {
            return HandCursor;
        }

        double baseAngle = handle switch
        {
            TransformHandleKind.Top or TransformHandleKind.Bottom => 90.0,
            TransformHandleKind.Left or TransformHandleKind.Right => 0.0,
            TransformHandleKind.TopLeft or TransformHandleKind.BottomRight => 45.0,
            TransformHandleKind.TopRight or TransformHandleKind.BottomLeft => 135.0,
            _ => 0.0,
        };

        double effective = ((baseAngle + rotationDeg) % 180.0 + 180.0) % 180.0;
        return effective switch
        {
            < 22.5 or >= 157.5 => SizeWestEastCursor,
            < 67.5 => TopLeftCornerCursor,
            < 112.5 => SizeNorthSouthCursor,
            _ => TopRightCornerCursor,
        };
    }

    private string? BuildDragHudText(
        PageModel? page,
        ImmutableArray<NodeId> selectedIds,
        NodeId? activeCropId,
        SlotId? activeCropSlotId)
    {
        if (page is null)
        {
            return null;
        }

        if (activeCropId is { } cId &&
            TryGetCropTarget(page, cId, out SceneNode? cropNode, out CropSpec cropSpec, out AssetId cropAssetId, out _, out _) &&
            cropNode is not null)
        {
            return FormatCropHudText("Crop", cropSpec, cropAssetId, cropNode.BoundsMm.Width, cropNode.BoundsMm.Height);
        }

        SlotId? slotCropTargetId = activeCropSlotId ?? (_dragMode == DragMode.SlotCropPan ? _sourceSlotId : null);
        if (slotCropTargetId is { } sId &&
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == sId) is { AssignedAssetId: { IsEmpty: false } slotAssetId } cropSlot)
        {
            bool swapsAxes = cropSlot.QuarterTurns is 1 or 3;
            double logicalW = swapsAxes ? cropSlot.BoundsMm.Height : cropSlot.BoundsMm.Width;
            double logicalH = swapsAxes ? cropSlot.BoundsMm.Width : cropSlot.BoundsMm.Height;
            return FormatCropHudText($"Slot #{cropSlot.Index + 1}", cropSlot.EffectiveCrop, slotAssetId, logicalW, logicalH);
        }

        if (_dragMode == DragMode.CollageDividerResize &&
            _activeDividerVisual is { } activeDiv &&
            page.CollageLayout is { Slots.IsDefaultOrEmpty: false } divLayout)
        {
            int beforeIdx = activeDiv.BeforeCellIndices.IsDefaultOrEmpty ? -1 : activeDiv.BeforeCellIndices[0];
            int afterIdx = activeDiv.AfterCellIndices.IsDefaultOrEmpty ? -1 : activeDiv.AfterCellIndices[0];
            if (beforeIdx >= 0 && beforeIdx < divLayout.Slots.Length && afterIdx >= 0 && afterIdx < divLayout.Slots.Length)
            {
                RectMm b1 = divLayout.Slots[beforeIdx].BoundsMm;
                RectMm b2 = divLayout.Slots[afterIdx].BoundsMm;
                double d1 = activeDiv.Axis == CollageSplitAxis.Vertical ? b1.Width : b1.Height;
                double d2 = activeDiv.Axis == CollageSplitAxis.Vertical ? b2.Width : b2.Height;
                double sum = Math.Max(0.1, d1 + d2);
                int p1 = (int)Math.Round((d1 / sum) * 100.0);
                int p2 = 100 - p1;
                return $"{p1}% / {p2}% · {d1:0.#} | {d2:0.#} mm";
            }
        }

        if (_dragMode == DragMode.CollageSlotSwap &&
            page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == _sourceSlotId) is { } srcSlot &&
            _hoveredSwapTargetSlotId is { } targetId &&
            page.CollageLayout.Slots.FirstOrDefault(s => s.Id == targetId) is { } dstSlot)
        {
            return $"#{srcSlot.Index + 1} <-> #{dstSlot.Index + 1}";
        }

        if (_dragMode is not (DragMode.MoveSelection or DragMode.ResizeSelection or DragMode.RotateSelection))
        {
            return null;
        }

        SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(page, selectedIds);
        if (!selInfo.HasSelection)
        {
            return null;
        }

        if (_dragMode == DragMode.ResizeSelection &&
            selectedIds.Length == 1 &&
            page.Nodes.FirstOrDefault(n => n.Id == selectedIds[0]) is TextNode selText)
        {
            return $"{selText.FontSizePt:0.#} pt · {selInfo.BoundsMm.Width:0.#} × {selInfo.BoundsMm.Height:0.#} mm";
        }

        return _dragMode switch
        {
            DragMode.MoveSelection => $"X {selInfo.BoundsMm.X:0.#}  Y {selInfo.BoundsMm.Y:0.#} mm",
            DragMode.ResizeSelection => $"{selInfo.BoundsMm.Width:0.#} × {selInfo.BoundsMm.Height:0.#} mm",
            DragMode.RotateSelection => $"{((selInfo.RotationDeg % 360.0) + 360.0) % 360.0:0.#}°",
            _ => null,
        };
    }

    private string FormatCropHudText(string prefix, CropSpec cropSpec, AssetId assetId, double logicalW, double logicalH)
    {
        if (AssetRegistrar?.TryGetAssetDimensions(assetId) is { WidthPx: > 0, HeightPx: > 0 } dims &&
            logicalW > 0.0 && logicalH > 0.0)
        {
            double effZoom = Math.Max(1.0, cropSpec.Zoom);
            double dpiX = (dims.WidthPx / effZoom) / (logicalW / DomainMath.MmPerInch);
            double dpiY = (dims.HeightPx / effZoom) / (logicalH / DomainMath.MmPerInch);
            double effDpi = Math.Min(dpiX, dpiY);
            return $"{prefix} {cropSpec.Zoom:0.00}× · {effDpi:0} DPI";
        }

        return $"{prefix} {cropSpec.Zoom:0.00}×";
    }

    private static bool TryGetCropTarget(
        PageModel page,
        NodeId nodeId,
        out SceneNode? node,
        out CropSpec crop,
        out AssetId assetId,
        out bool flipHorizontal,
        out bool flipVertical)
    {
        node = page.Nodes.FirstOrDefault(n => n.Id == nodeId);
        if (node is ImageNode img)
        {
            crop = img.Crop;
            assetId = img.CurrentAssetId;
            flipHorizontal = img.FlipHorizontal;
            flipVertical = img.FlipVertical;
            return true;
        }

        if (node is ShapeNode { Fill: ImageShapeFill fill } shape)
        {
            crop = fill.Crop;
            assetId = fill.CurrentAssetId;
            flipHorizontal = fill.FlipHorizontal;
            flipVertical = fill.FlipVertical;
            return true;
        }

        crop = CropSpec.Identity;
        assetId = AssetId.Empty;
        flipHorizontal = false;
        flipVertical = false;
        return false;
    }

    private static CollageSlot? HitTestCollageSlot(PageModel page, double xMm, double yMm)
    {
        if (page.CollageLayout is not { Slots.IsDefaultOrEmpty: false } layout)
        {
            return null;
        }

        foreach (CollageSlot slot in layout.Slots)
        {
            RectMm b = slot.BoundsMm;
            if (xMm >= b.X && xMm <= b.Right && yMm >= b.Y && yMm <= b.Bottom)
            {
                return slot;
            }
        }

        return null;
    }

    private CollageDividerSegment? HitTestCollageDivider(PageModel page, double xMm, double yMm)
    {
        if (page.CollageLayout is not { Slots.Length: >= 2 } layout)
        {
            return null;
        }

        ImmutableArray<CollageDividerSegment> dividers = CollageCellLayoutEngine.FindDividers(
            page.WidthMm,
            page.HeightMm,
            layout.Spec);
        if (dividers.IsDefaultOrEmpty)
        {
            return null;
        }

        double scale = Math.Max(0.1, Viewport.DipPerMm);
        double hitTolMm = DividerHitHalfWidthDip / scale;

        CollageDividerSegment? best = null;
        double bestDist = double.PositiveInfinity;

        foreach (CollageDividerSegment d in dividers)
        {
            if (d.Axis == CollageSplitAxis.Vertical)
            {
                double tolX = Math.Max(hitTolMm, (layout.Spec.GapXMm * 0.5) + (2.0 / scale));
                if (yMm < Math.Min(d.Y1Mm, d.Y2Mm) - (hitTolMm * 0.35) ||
                    yMm > Math.Max(d.Y1Mm, d.Y2Mm) + (hitTolMm * 0.35))
                {
                    continue;
                }

                double dist = Math.Abs(xMm - d.X1Mm);
                if (dist <= tolX && dist < bestDist)
                {
                    bestDist = dist;
                    best = d;
                }
            }
            else
            {
                double tolY = Math.Max(hitTolMm, (layout.Spec.GapYMm * 0.5) + (2.0 / scale));
                if (xMm < Math.Min(d.X1Mm, d.X2Mm) - (hitTolMm * 0.35) ||
                    xMm > Math.Max(d.X1Mm, d.X2Mm) + (hitTolMm * 0.35))
                {
                    continue;
                }

                double dist = Math.Abs(yMm - d.Y1Mm);
                if (dist <= tolY && dist < bestDist)
                {
                    bestDist = dist;
                    best = d;
                }
            }
        }

        return best;
    }

    private static bool HitTestNodeBoundsLocal(SceneNode node, double xMm, double yMm)
    {
        (double lx, double ly) = RotatePointAround(xMm, yMm, node.BoundsMm.CenterX, node.BoundsMm.CenterY, -node.RotationDeg);
        return lx >= node.BoundsMm.X && lx <= node.BoundsMm.Right && ly >= node.BoundsMm.Y && ly <= node.BoundsMm.Bottom;
    }

    private static (double X, double Y) RotatePointAround(double px, double py, double cx, double cy, double angleDeg)
    {
        if (Math.Abs(angleDeg) <= 0.0001)
        {
            return (px, py);
        }

        double rad = angleDeg * (Math.PI / 180.0);
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);
        double dx = px - cx;
        double dy = py - cy;
        return (cx + (dx * cos) - (dy * sin), cy + (dx * sin) + (dy * cos));
    }

    private (int WidthPx, int HeightPx) ResolveAssetDimensionsForCrop(AssetId assetId)
    {
        if (AssetRegistrar?.TryGetAssetDimensions(assetId) is { WidthPx: > 0, HeightPx: > 0 } dims)
        {
            return (dims.WidthPx, dims.HeightPx);
        }

        if (SceneRenderer is not null)
        {
            using AssetImageLease lease = SceneRenderer.AcquirePreviewImage(assetId);
            if (lease.Image is not null)
            {
                return (lease.Image.Width, lease.Image.Height);
            }
        }

        return (0, 0);
    }

    private CropSpec ComputeCursorLockedSlotPan(CollageSlot slot, double pageDxMm, double pageDyMm)
    {
        if (slot.AssignedAssetId is { IsEmpty: false } assetId)
        {
            (int imgW, int imgH) = ResolveAssetDimensionsForCrop(assetId);
            if (imgW > 0 && imgH > 0)
            {
                int turns = ((slot.QuarterTurns % 4) + 4) % 4;
                bool swaps = turns is 1 or 3;
                double logicalW = swaps ? slot.BoundsMm.Height : slot.BoundsMm.Width;
                double logicalH = swaps ? slot.BoundsMm.Width : slot.BoundsMm.Height;
                double totalRot = (turns * 90.0) + (double.IsFinite(slot.RotationDeg) ? slot.RotationDeg : 0.0);
                var logicalFrame = new RectMm(0.0, 0.0, logicalW, logicalH);
                return CropGeometryMath.ComputeCursorLockedPan(
                    logicalFrame,
                    slot.EffectiveCrop,
                    imgW,
                    imgH,
                    totalRot,
                    slot.FlipHorizontal,
                    slot.FlipVertical,
                    pageDxMm,
                    pageDyMm);
            }
        }

        (double dPanX, double dPanY) = ComputeSlotCropPanDelta(pageDxMm, pageDyMm, slot);
        return slot.EffectiveCrop with
        {
            PanX = Math.Clamp(slot.EffectiveCrop.PanX + dPanX, -1.0, 1.0),
            PanY = Math.Clamp(slot.EffectiveCrop.PanY + dPanY, -1.0, 1.0),
        };
    }

    private static RectMm ComputeProposedCropLocalFrame(
        RectMm orig,
        TransformHandleKind handle,
        double localX,
        double localY,
        double? lockedAspectRatio)
    {
        double left = orig.X;
        double top = orig.Y;
        double right = orig.Right;
        double bottom = orig.Bottom;

        switch (handle)
        {
            case TransformHandleKind.Left:
                left = localX;
                break;
            case TransformHandleKind.Right:
                right = localX;
                break;
            case TransformHandleKind.Top:
                top = localY;
                break;
            case TransformHandleKind.Bottom:
                bottom = localY;
                break;
            case TransformHandleKind.TopLeft:
                left = localX;
                top = localY;
                break;
            case TransformHandleKind.TopRight:
                right = localX;
                top = localY;
                break;
            case TransformHandleKind.BottomRight:
                right = localX;
                bottom = localY;
                break;
            case TransformHandleKind.BottomLeft:
                left = localX;
                bottom = localY;
                break;
        }

        if (right < left + 2.0)
        {
            if (handle is TransformHandleKind.Left or TransformHandleKind.TopLeft or TransformHandleKind.BottomLeft)
            {
                left = right - 2.0;
            }
            else
            {
                right = left + 2.0;
            }
        }

        if (bottom < top + 2.0)
        {
            if (handle is TransformHandleKind.Top or TransformHandleKind.TopLeft or TransformHandleKind.TopRight)
            {
                top = bottom - 2.0;
            }
            else
            {
                bottom = top + 2.0;
            }
        }

        if (lockedAspectRatio is { } ar && double.IsFinite(ar) && ar > 0.05)
        {
            double w = right - left;
            double h = bottom - top;
            bool isHorizEdge = handle is TransformHandleKind.Left or TransformHandleKind.Right;
            bool isVertEdge = handle is TransformHandleKind.Top or TransformHandleKind.Bottom;

            if (isHorizEdge || (!isVertEdge && (w / Math.Max(0.001, h)) >= ar))
            {
                double newH = Math.Max(2.0, w / ar);
                if (handle is TransformHandleKind.TopLeft or TransformHandleKind.TopRight)
                {
                    top = bottom - newH;
                }
                else if (handle is TransformHandleKind.BottomLeft or TransformHandleKind.BottomRight)
                {
                    bottom = top + newH;
                }
                else
                {
                    double cy = orig.CenterY;
                    top = cy - (newH * 0.5);
                    bottom = cy + (newH * 0.5);
                }
            }
            else
            {
                double newW = Math.Max(2.0, h * ar);
                if (handle is TransformHandleKind.TopLeft or TransformHandleKind.BottomLeft)
                {
                    left = right - newW;
                }
                else if (handle is TransformHandleKind.TopRight or TransformHandleKind.BottomRight)
                {
                    right = left + newW;
                }
                else
                {
                    double cx = orig.CenterX;
                    left = cx - (newW * 0.5);
                    right = cx + (newW * 0.5);
                }
            }
        }

        return new RectMm(left, top, right - left, bottom - top);
    }

    private enum DragMode
    {
        None,
        ViewportPan,
        MoveSelection,
        ResizeSelection,
        RotateSelection,
        CropPan,
        CropHandleResize,
        SlotCropPan,
        CollageSlotSwap,
        CollageDividerResize,
        Marquee,
    }

    private sealed class ViewportDrawOperation : ICustomDrawOperation
    {
        private readonly PageModel? _page;
        private readonly SceneRenderer? _renderer;
        private readonly ViewportTransform _viewport;
        private readonly SKColor _pasteboardColor;
        private readonly SKColor _accentColor;
        private readonly ImmutableArray<NodeId> _selectedIds;
        private readonly SlotId? _selectedSlotId;
        private readonly NodeId? _activeCropId;
        private readonly SlotId? _activeCropSlotId;
        private readonly NodeId? _hoveredNodeId;
        private readonly SlotId? _hoveredSlotId;
        private readonly TransformHandleKind _hoveredHandle;
        private readonly string? _dragHudText;
        private readonly ImmutableArray<SnapGuideLine> _snapGuides;
        private readonly RectMm? _marqueeMm;
        private readonly SlotId? _swapSourceSlotId;
        private readonly SlotId? _swapTargetSlotId;
        private readonly bool _isSlotCropActive;
        private readonly CanvasDropTarget? _externalDropTarget;
        private readonly CollageDividerSegment? _displayDivider;
        private readonly bool _isDraggingDivider;
        private readonly double? _dividerSnapGuideNorm;
        private readonly CollageGridFrameMm _dividerFrame;

        public ViewportDrawOperation(
            Rect bounds,
            PageModel? page,
            SceneRenderer? renderer,
            ViewportTransform viewport,
            SKColor pasteboardColor,
            SKColor accentColor,
            ImmutableArray<NodeId> selectedIds,
            SlotId? selectedSlotId,
            NodeId? activeCropId,
            SlotId? activeCropSlotId,
            NodeId? hoveredNodeId,
            SlotId? hoveredSlotId,
            TransformHandleKind hoveredHandle,
            string? dragHudText,
            ImmutableArray<SnapGuideLine> snapGuides,
            RectMm? marqueeMm,
            SlotId? swapSourceSlotId,
            SlotId? swapTargetSlotId,
            bool isSlotCropActive,
            CanvasDropTarget? externalDropTarget,
            CollageDividerSegment? displayDivider = null,
            bool isDraggingDivider = false,
            double? dividerSnapGuideNorm = null,
            CollageGridFrameMm dividerFrame = default)
        {
            Bounds = bounds;
            _page = page;
            _renderer = renderer;
            _viewport = viewport;
            _pasteboardColor = pasteboardColor;
            _accentColor = accentColor;
            _selectedIds = selectedIds;
            _selectedSlotId = selectedSlotId;
            _activeCropId = activeCropId;
            _activeCropSlotId = activeCropSlotId;
            _hoveredNodeId = hoveredNodeId;
            _hoveredSlotId = hoveredSlotId;
            _hoveredHandle = hoveredHandle;
            _dragHudText = dragHudText;
            _snapGuides = snapGuides;
            _marqueeMm = marqueeMm;
            _swapSourceSlotId = swapSourceSlotId;
            _swapTargetSlotId = swapTargetSlotId;
            _isSlotCropActive = isSlotCropActive;
            _externalDropTarget = externalDropTarget;
            _displayDivider = displayDivider;
            _isDraggingDivider = isDraggingDivider;
            _dividerSnapGuideNorm = dividerSnapGuideNorm;
            _dividerFrame = dividerFrame;
        }

        public Rect Bounds { get; }

        public void Dispose()
        {
        }

        public bool HitTest(Point p) => Bounds.Contains(p);

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Render(ImmediateDrawingContext context)
        {
            ISkiaSharpApiLeaseFeature? leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null)
            {
                return;
            }

            using ISkiaSharpApiLease lease = leaseFeature.Lease();
            SKCanvas canvas = lease.SkCanvas;

            int rootSave = canvas.Save();
            try
            {
                var viewportRect = SKRect.Create(0f, 0f, (float)Bounds.Width, (float)Bounds.Height);
                canvas.ClipRect(viewportRect);

                using var pasteboardPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = _pasteboardColor,
                    IsAntialias = false,
                };
                canvas.DrawRect(viewportRect, pasteboardPaint);

                if (_page is null || _renderer is null)
                {
                    DrawPasteboardDotGrid(canvas, viewportRect, _pasteboardColor, _viewport);
                    return;
                }

                float scale = (float)_viewport.DipPerMm;
                float paperW = (float)_page.WidthMm * scale;
                float paperH = (float)_page.HeightMm * scale;
                var paperRectDip = SKRect.Create((float)_viewport.PanXDip, (float)_viewport.PanYDip, paperW, paperH);

                bool isDarkPasteboard = (_pasteboardColor.Red * 0.299f) + (_pasteboardColor.Green * 0.587f) + (_pasteboardColor.Blue * 0.114f) < 128f;
                bool paperCoversViewport = paperRectDip.Left <= viewportRect.Left &&
                                           paperRectDip.Top <= viewportRect.Top &&
                                           paperRectDip.Right >= viewportRect.Right &&
                                           paperRectDip.Bottom >= viewportRect.Bottom;

                if (!paperCoversViewport)
                {
                    DrawPasteboardDotGrid(canvas, viewportRect, _pasteboardColor, _viewport);
                    byte ambientAlpha = isDarkPasteboard ? (byte)92 : (byte)36;
                    byte contactAlpha = isDarkPasteboard ? (byte)118 : (byte)48;

                    using (var ambientPaint = new SKPaint
                    {
                        Style = SKPaintStyle.Fill,
                        Color = new SKColor(0, 0, 0, ambientAlpha),
                        MaskFilter = AmbientShadowMaskFilter,
                        IsAntialias = true,
                    })
                    {
                        var ambientRect = paperRectDip;
                        ambientRect.Offset(0f, 6f);
                        canvas.DrawRect(ambientRect, ambientPaint);
                    }

                    using (var contactPaint = new SKPaint
                    {
                        Style = SKPaintStyle.Fill,
                        Color = new SKColor(0, 0, 0, contactAlpha),
                        MaskFilter = ContactShadowMaskFilter,
                        IsAntialias = true,
                    })
                    {
                        var contactRect = paperRectDip;
                        contactRect.Offset(0f, 1.5f);
                        canvas.DrawRect(contactRect, contactPaint);
                    }
                }

                int pageSave = canvas.Save();
                try
                {
                    canvas.Translate((float)_viewport.PanXDip, (float)_viewport.PanYDip);
                    canvas.Scale(scale, scale);

                    double effectiveDpi = Math.Max(72.0, 96.0 * _viewport.Zoom * _viewport.DpiScale);
                    _renderer.RenderPage(
                        canvas,
                        _page,
                        new global::Ziwa.Rendering.RenderOptions(
                            Dpi: effectiveDpi,
                            QualityMode: RenderQualityMode.InteractivePreview,
                            IsPreScaledToMillimeters: true,
                            IncludeBleed: false));
                }
                finally
                {
                    canvas.RestoreToCount(pageSave);
                }

                using var framePaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = isDarkPasteboard
                        ? new SKColor(255, 255, 255, 42)
                        : new SKColor(15, 23, 42, 46),
                    StrokeWidth = 1f,
                    IsAntialias = false,
                };
                canvas.DrawRect(paperRectDip, framePaint);

                DrawOverlays(canvas, scale);
            }
            finally
            {
                canvas.RestoreToCount(rootSave);
            }
        }

        private static readonly SKMaskFilter AmbientShadowMaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 14f);
        private static readonly SKMaskFilter ContactShadowMaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3.5f);
        private static readonly SKBitmap DarkDotTile = BuildDotTile(new SKColor(255, 255, 255, 20));
        private static readonly SKBitmap LightDotTile = BuildDotTile(new SKColor(30, 41, 59, 24));

        private static SKBitmap BuildDotTile(SKColor dotColor)
        {
            const int tileSize = 20;
            var bmp = new SKBitmap(new SKImageInfo(tileSize, tileSize, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var tileCanvas = new SKCanvas(bmp);
            tileCanvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = dotColor,
                IsAntialias = true,
            };
            tileCanvas.DrawCircle(1.0f, 1.0f, 0.9f, paint);
            return bmp;
        }

        private static void DrawPasteboardDotGrid(SKCanvas canvas, SKRect viewportRect, SKColor pasteboardColor, ViewportTransform viewport)
        {
            const float step = 20f;
            bool isDark = (pasteboardColor.Red * 0.299f) + (pasteboardColor.Green * 0.587f) + (pasteboardColor.Blue * 0.114f) < 128f;
            SKBitmap tile = isDark ? DarkDotTile : LightDotTile;

            float offsetX = (float)(viewport.PanXDip % step);
            if (offsetX < 0f)
            {
                offsetX += step;
            }

            float offsetY = (float)(viewport.PanYDip % step);
            if (offsetY < 0f)
            {
                offsetY += step;
            }

            using SKShader shader = SKShader.CreateBitmap(
                tile,
                SKShaderTileMode.Repeat,
                SKShaderTileMode.Repeat,
                SKMatrix.CreateTranslation(offsetX - 1f, offsetY - 1f));
            using var dotPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Shader = shader,
                IsAntialias = false,
            };
            canvas.DrawRect(viewportRect, dotPaint);
        }

        private void DrawOverlays(SKCanvas canvas, float scale)
        {
            if (_page is null)
            {
                return;
            }

            if (_page.CollageLayout is { Slots.IsDefaultOrEmpty: false } layout)
            {
                using SKPathEffect slotDash = SKPathEffect.CreateDash([4f, 3f], 0f);
                using var emptySlotPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = new SKColor(148, 163, 184, 145),
                    StrokeWidth = 1f,
                    PathEffect = slotDash,
                };
                using var cutTickPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = new SKColor(100, 116, 139, 130),
                    StrokeWidth = 1f,
                    IsAntialias = false,
                };
                using var selectedSlotPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = _accentColor,
                    StrokeWidth = 2f,
                };
                using var hoverSlotPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = _accentColor.WithAlpha(125),
                    StrokeWidth = 1.25f,
                    IsAntialias = true,
                };
                using var swapFillPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = _accentColor.WithAlpha(48),
                };
                using var swapSourceFillPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = _accentColor.WithAlpha(22),
                };
                using var emptyHintFont = new SKFont(SKTypeface.Default, 11f)
                {
                    Subpixel = true,
                    Edging = SKFontEdging.Antialias,
                };
                using var emptySubFont = new SKFont(SKTypeface.Default, 9.5f)
                {
                    Subpixel = true,
                    Edging = SKFontEdging.Antialias,
                };
                using var emptyHintTextPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = new SKColor(100, 116, 139, 200),
                    IsAntialias = true,
                };

                bool drawCutTicks = layout.Slots.Length > 1;
                SKRect? activeSlotHudRect = null;

                foreach (CollageSlot slot in layout.Slots)
                {
                    (double slx, double sly) = _viewport.PageMmToDip(slot.BoundsMm.X, slot.BoundsMm.Y);
                    var slRect = SKRect.Create(
                        (float)slx,
                        (float)sly,
                        (float)(slot.BoundsMm.Width * scale),
                        (float)(slot.BoundsMm.Height * scale));

                    if (drawCutTicks && slRect.Width >= 16f && slRect.Height >= 16f)
                    {
                        float tick = Math.Min(4.5f, Math.Min(slRect.Width, slRect.Height) * 0.14f);
                        canvas.DrawLine(slRect.Left, slRect.Top + tick, slRect.Left, slRect.Top, cutTickPaint);
                        canvas.DrawLine(slRect.Left, slRect.Top, slRect.Left + tick, slRect.Top, cutTickPaint);
                        canvas.DrawLine(slRect.Right - tick, slRect.Top, slRect.Right, slRect.Top, cutTickPaint);
                        canvas.DrawLine(slRect.Right, slRect.Top, slRect.Right, slRect.Top + tick, cutTickPaint);
                        canvas.DrawLine(slRect.Left, slRect.Bottom - tick, slRect.Left, slRect.Bottom, cutTickPaint);
                        canvas.DrawLine(slRect.Left, slRect.Bottom, slRect.Left + tick, slRect.Bottom, cutTickPaint);
                        canvas.DrawLine(slRect.Right - tick, slRect.Bottom, slRect.Right, slRect.Bottom, cutTickPaint);
                        canvas.DrawLine(slRect.Right, slRect.Bottom - tick, slRect.Right, slRect.Bottom, cutTickPaint);
                    }

                    if (_swapSourceSlotId == slot.Id)
                    {
                        canvas.DrawRect(slRect, swapSourceFillPaint);
                    }

                    if (_swapTargetSlotId == slot.Id)
                    {
                        canvas.DrawRect(slRect, swapFillPaint);
                        canvas.DrawRect(slRect, selectedSlotPaint);
                        activeSlotHudRect = slRect;
                    }
                    else if (_selectedSlotId == slot.Id || _activeCropSlotId == slot.Id)
                    {
                        if (_isSlotCropActive || _activeCropSlotId == slot.Id)
                        {
                            if (_renderer is not null && slot.AssignedAssetId is { IsEmpty: false } slotAssetId)
                            {
                                using AssetImageLease ghostLease = _renderer.AcquirePreviewImage(slotAssetId);
                                if (ghostLease.Image is not null)
                                {
                                    bool swapsAxes = slot.QuarterTurns is 1 or 3;
                                    RectMm logicalMm = swapsAxes
                                        ? new RectMm(
                                            slot.BoundsMm.CenterX - (slot.BoundsMm.Height * 0.5),
                                            slot.BoundsMm.CenterY - (slot.BoundsMm.Width * 0.5),
                                            slot.BoundsMm.Height,
                                            slot.BoundsMm.Width)
                                        : slot.BoundsMm;
                                    RectMm ghostMm = CropViewportMath.ComputeFullImageGhostRect(
                                        ghostLease.Image.Width,
                                        ghostLease.Image.Height,
                                        logicalMm,
                                        slot.EffectiveCrop);
                                    (double gx, double gy) = _viewport.PageMmToDip(ghostMm.X, ghostMm.Y);
                                    var ghostRectDip = SKRect.Create(
                                        (float)gx,
                                        (float)gy,
                                        (float)(ghostMm.Width * scale),
                                        (float)(ghostMm.Height * scale));

                                    int ghostSave = canvas.Save();
                                    try
                                    {
                                        using SKPath slotFrameClip = MaskPathBuilder.BuildMaskPath(
                                            slot.Mask,
                                            slRect,
                                            slot.CornerRadiusMm * scale);
                                        canvas.ClipPath(slotFrameClip, SKClipOperation.Difference, antialias: true);
                                        canvas.Translate(slRect.MidX, slRect.MidY);
                                        if (slot.FlipHorizontal || slot.FlipVertical)
                                        {
                                            canvas.Scale(slot.FlipHorizontal ? -1f : 1f, slot.FlipVertical ? -1f : 1f);
                                        }

                                        if (slot.QuarterTurns != 0)
                                        {
                                            canvas.RotateDegrees(slot.QuarterTurns * 90f);
                                        }

                                        double fineRot = double.IsFinite(slot.RotationDeg) ? slot.RotationDeg : 0.0;
                                        if (Math.Abs(fineRot) > 0.0001)
                                        {
                                            double rad = fineRot * Math.PI / 180.0;
                                            float expand = (float)(Math.Abs(Math.Cos(rad)) + Math.Abs(Math.Sin(rad)));
                                            canvas.RotateDegrees((float)fineRot);
                                            canvas.Scale(expand, expand);
                                        }

                                        var drawGhostRect = SKRect.Create(
                                            ghostRectDip.Left - slRect.MidX,
                                            ghostRectDip.Top - slRect.MidY,
                                            ghostRectDip.Width,
                                            ghostRectDip.Height);
                                        using var ghostPaint = new SKPaint
                                        {
                                            Color = new SKColor(255, 255, 255, 84),
                                            FilterQuality = SKFilterQuality.Medium,
                                            IsAntialias = true,
                                        };
                                        canvas.DrawImage(ghostLease.Image, drawGhostRect, ghostPaint);

                                        using SKPathEffect ghostDash = SKPathEffect.CreateDash([4f, 4f], 0f);
                                        using var ghostBorderPaint = new SKPaint
                                        {
                                            Style = SKPaintStyle.Stroke,
                                            Color = new SKColor(245, 158, 11, 165),
                                            StrokeWidth = 1f,
                                            PathEffect = ghostDash,
                                            IsAntialias = false,
                                        };
                                        canvas.DrawRect(drawGhostRect, ghostBorderPaint);
                                    }
                                    finally
                                    {
                                        canvas.RestoreToCount(ghostSave);
                                    }
                                }
                            }

                            SKColor amberCrop = new(245, 158, 11, 240);
                            using var slotCropPaint = new SKPaint
                            {
                                Style = SKPaintStyle.Stroke,
                                Color = amberCrop,
                                StrokeWidth = 2f,
                                IsAntialias = true,
                            };
                            canvas.DrawRect(slRect, slotCropPaint);
                            DrawCropGuides(canvas, slRect, amberCrop, TransformHandleKind.None);
                        }
                        else
                        {
                            canvas.DrawRect(slRect, selectedSlotPaint);
                        }

                        activeSlotHudRect ??= slRect;
                    }
                    else if (_hoveredSlotId == slot.Id)
                    {
                        canvas.DrawRect(slRect, hoverSlotPaint);
                    }
                    else if (slot.AssignedAssetId is null)
                    {
                        canvas.DrawRect(slRect, emptySlotPaint);
                    }

                    if (slot.AssignedAssetId is null && slRect.Width >= 42f && slRect.Height >= 26f)
                    {
                        using SKTextBlob? badge = SKTextBlob.Create($"+ #{slot.Index + 1}", emptyHintFont);
                        if (badge is not null)
                        {
                            SKRect b = badge.Bounds;
                            float labelY = slRect.Height >= 46f
                                ? slRect.MidY - 5f - b.MidY
                                : slRect.MidY - b.MidY;
                            canvas.DrawText(badge, slRect.MidX - b.MidX, labelY, emptyHintTextPaint);
                        }

                        if (slRect.Width >= 56f && slRect.Height >= 46f)
                        {
                            using SKTextBlob? sizeBlob = SKTextBlob.Create(
                                $"{slot.BoundsMm.Width:0.#}x{slot.BoundsMm.Height:0.#} mm",
                                emptySubFont);
                            if (sizeBlob is not null)
                            {
                                SKRect sb = sizeBlob.Bounds;
                                canvas.DrawText(sizeBlob, slRect.MidX - sb.MidX, slRect.MidY + 9f - sb.MidY, emptyHintTextPaint);
                            }
                        }
                    }
                }

                if (_displayDivider is { } div)
                {
                    DrawCollageDividerHandle(canvas, div, _isDraggingDivider, _dividerSnapGuideNorm, _dividerFrame, _dragHudText);
                }

                if (!string.IsNullOrWhiteSpace(_dragHudText) && !_isDraggingDivider && activeSlotHudRect is { } hudRect && _selectedIds.IsDefaultOrEmpty)
                {
                    DrawHudBadge(canvas, _dragHudText, hudRect.MidX, hudRect.Bottom + 10f);
                }
            }

            if (_page.SafeMarginMm > 0.0)
            {
                (double sx, double sy) = _viewport.PageMmToDip(_page.SafeMarginMm, _page.SafeMarginMm);
                float sw = (float)(_page.WidthMm - (_page.SafeMarginMm * 2.0)) * scale;
                float sh = (float)(_page.HeightMm - (_page.SafeMarginMm * 2.0)) * scale;
                if (sw > 4f && sh > 4f)
                {
                    using SKPathEffect dash = SKPathEffect.CreateDash([4f, 4f], 0f);
                    using var safePaint = new SKPaint
                    {
                        Style = SKPaintStyle.Stroke,
                        Color = new SKColor(148, 163, 184, 95),
                        StrokeWidth = 1f,
                        PathEffect = dash,
                    };
                    canvas.DrawRect(SKRect.Create((float)sx, (float)sy, sw, sh), safePaint);
                }
            }

            if (_page.BleedMm > 0.0)
            {
                (double bx, double by) = _viewport.PageMmToDip(-_page.BleedMm, -_page.BleedMm);
                float bw = (float)(_page.WidthMm + (_page.BleedMm * 2.0)) * scale;
                float bh = (float)(_page.HeightMm + (_page.BleedMm * 2.0)) * scale;
                if (bw > 4f && bh > 4f)
                {
                    using SKPathEffect bleedDash = SKPathEffect.CreateDash([5f, 4f], 0f);
                    using var bleedPaint = new SKPaint
                    {
                        Style = SKPaintStyle.Stroke,
                        Color = new SKColor(239, 68, 68, 115),
                        StrokeWidth = 1f,
                        PathEffect = bleedDash,
                    };
                    canvas.DrawRect(SKRect.Create((float)bx, (float)by, bw, bh), bleedPaint);
                }
            }

            if (!_snapGuides.IsDefaultOrEmpty)
            {
                using var snapPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = new SKColor(236, 72, 153, 220),
                    StrokeWidth = 1.25f,
                    IsAntialias = false,
                };
                foreach (SnapGuideLine guide in _snapGuides)
                {
                    if (guide.IsVertical)
                    {
                        (double x, double y1) = _viewport.PageMmToDip(guide.PositionMm, guide.StartMm);
                        (_, double y2) = _viewport.PageMmToDip(guide.PositionMm, guide.EndMm);
                        canvas.DrawLine((float)x, (float)y1, (float)x, (float)y2, snapPaint);
                    }
                    else
                    {
                        (double x1, double y) = _viewport.PageMmToDip(guide.StartMm, guide.PositionMm);
                        (double x2, _) = _viewport.PageMmToDip(guide.EndMm, guide.PositionMm);
                        canvas.DrawLine((float)x1, (float)y, (float)x2, (float)y, snapPaint);
                    }
                }
            }

            if (_hoveredNodeId is { } hoverId &&
                (_selectedIds.IsDefaultOrEmpty || !_selectedIds.Contains(hoverId)) &&
                _page.Nodes.FirstOrDefault(n => n.Id == hoverId) is { } hoverNode)
            {
                (double hlx, double hly) = _viewport.PageMmToDip(hoverNode.BoundsMm.X, hoverNode.BoundsMm.Y);
                (double hcx, double hcy) = _viewport.PageMmToDip(hoverNode.BoundsMm.CenterX, hoverNode.BoundsMm.CenterY);
                int hoverSave = canvas.Save();
                try
                {
                    if (Math.Abs(hoverNode.RotationDeg) > 0.0001)
                    {
                        canvas.RotateDegrees((float)hoverNode.RotationDeg, (float)hcx, (float)hcy);
                    }

                    var hRect = SKRect.Create(
                        (float)hlx,
                        (float)hly,
                        (float)(hoverNode.BoundsMm.Width * scale),
                        (float)(hoverNode.BoundsMm.Height * scale));
                    using var hoverPaint = new SKPaint
                    {
                        Style = SKPaintStyle.Stroke,
                        Color = _accentColor.WithAlpha(120),
                        StrokeWidth = 1f,
                        IsAntialias = true,
                    };
                    canvas.DrawRect(hRect, hoverPaint);
                }
                finally
                {
                    canvas.RestoreToCount(hoverSave);
                }
            }

            SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(_page, _selectedIds);
            if (selInfo.HasSelection)
            {
                RectMm b = selInfo.BoundsMm;
                (double tlx, double tly) = _viewport.PageMmToDip(b.X, b.Y);
                (double cxDip, double cyDip) = _viewport.PageMmToDip(b.CenterX, b.CenterY);
                var selRectDip = SKRect.Create((float)tlx, (float)tly, (float)(b.Width * scale), (float)(b.Height * scale));

                if (_activeCropId is { } cropId &&
                    _renderer is not null &&
                    TryGetCropTarget(_page, cropId, out SceneNode? cropNode, out CropSpec cropSpec, out AssetId cropAssetId, out bool flipH, out bool flipV) &&
                    cropNode is not null)
                {
                    using AssetImageLease ghostLease = _renderer.AcquirePreviewImage(cropAssetId);
                    if (ghostLease.Image is not null)
                    {
                        RectMm ghostMm = CropViewportMath.ComputeFullImageGhostRect(
                            ghostLease.Image.Width,
                            ghostLease.Image.Height,
                            cropNode.BoundsMm,
                            cropSpec);
                        (double gx, double gy) = _viewport.PageMmToDip(ghostMm.X, ghostMm.Y);
                        var ghostRectDip = SKRect.Create(
                            (float)gx,
                            (float)gy,
                            (float)(ghostMm.Width * scale),
                            (float)(ghostMm.Height * scale));

                        int ghostSave = canvas.Save();
                        try
                        {
                            if (Math.Abs(cropNode.RotationDeg) > 0.0001)
                            {
                                canvas.RotateDegrees((float)cropNode.RotationDeg, (float)cxDip, (float)cyDip);
                            }

                            using SKPath frameClipPath = BuildCropFrameDipPath(cropNode, selRectDip, scale);
                            canvas.ClipPath(frameClipPath, SKClipOperation.Difference, antialias: true);

                            SKRect drawGhostRect = ghostRectDip;
                            if (flipH || flipV)
                            {
                                canvas.Translate(selRectDip.MidX, selRectDip.MidY);
                                canvas.Scale(flipH ? -1f : 1f, flipV ? -1f : 1f);
                                drawGhostRect = SKRect.Create(
                                    ghostRectDip.Left - selRectDip.MidX,
                                    ghostRectDip.Top - selRectDip.MidY,
                                    ghostRectDip.Width,
                                    ghostRectDip.Height);
                            }

                            using var scrimPaint = new SKPaint
                            {
                                Style = SKPaintStyle.Fill,
                                Color = new SKColor(0, 0, 0, 96),
                                IsAntialias = false,
                            };
                            canvas.DrawRect(drawGhostRect, scrimPaint);

                            using var ghostPaint = new SKPaint
                            {
                                Color = new SKColor(255, 255, 255, 110),
                                FilterQuality = SKFilterQuality.Medium,
                                IsAntialias = true,
                            };
                            canvas.DrawImage(ghostLease.Image, drawGhostRect, ghostPaint);

                            using SKPathEffect ghostDash = SKPathEffect.CreateDash([4f, 4f], 0f);
                            using var ghostBorderPaint = new SKPaint
                            {
                                Style = SKPaintStyle.Stroke,
                                Color = new SKColor(245, 158, 11, 165),
                                StrokeWidth = 1f,
                                PathEffect = ghostDash,
                                IsAntialias = false,
                            };
                            canvas.DrawRect(drawGhostRect, ghostBorderPaint);
                        }
                        finally
                        {
                            canvas.RestoreToCount(ghostSave);
                        }
                    }
                }

                int selSave = canvas.Save();
                try
                {
                    if (Math.Abs(selInfo.RotationDeg) > 0.0001)
                    {
                        canvas.RotateDegrees((float)selInfo.RotationDeg, (float)cxDip, (float)cyDip);
                    }

                    SKColor amberCrop = new(245, 158, 11, 240);
                    using var selPaint = new SKPaint
                    {
                        Style = SKPaintStyle.Stroke,
                        Color = _activeCropId is not null ? amberCrop : _accentColor,
                        StrokeWidth = _activeCropId is not null ? 2f : 1.5f,
                        IsAntialias = true,
                    };
                    canvas.DrawRect(selRectDip, selPaint);

                    if (_activeCropId is not null)
                    {
                        DrawCropGuides(canvas, selRectDip, amberCrop, _hoveredHandle);
                    }
                    else
                    {
                        if (_selectedIds.Length == 1 &&
                            _page.Nodes.FirstOrDefault(n => n.Id == _selectedIds[0]) is TextNode selectedText)
                        {
                            DrawSelectedTextGuides(canvas, selectedText, selRectDip, (float)tlx, (float)tly, b, scale);
                        }

                        float rotStemTop = selRectDip.Top - (float)RotateHandleOffsetDip;
                        canvas.DrawLine(selRectDip.MidX, selRectDip.Top, selRectDip.MidX, rotStemTop, selPaint);

                        bool rotHovered = _hoveredHandle == TransformHandleKind.Rotate;
                        float rotRadius = rotHovered ? 5.8f : 4.6f;
                        using var handleShadow = new SKPaint
                        {
                            Style = SKPaintStyle.Fill,
                            Color = new SKColor(0, 0, 0, 55),
                            IsAntialias = true,
                        };
                        using var handleFill = new SKPaint
                        {
                            Style = SKPaintStyle.Fill,
                            Color = rotHovered ? _accentColor : SKColors.White,
                            IsAntialias = true,
                        };
                        canvas.DrawCircle(selRectDip.MidX, rotStemTop + 1f, rotRadius, handleShadow);
                        canvas.DrawCircle(selRectDip.MidX, rotStemTop, rotRadius, handleFill);
                        canvas.DrawCircle(selRectDip.MidX, rotStemTop, rotRadius, selPaint);

                        (TransformHandleKind Kind, float HX, float HY)[] handlePoints =
                        [
                            (TransformHandleKind.TopLeft, selRectDip.Left, selRectDip.Top),
                            (TransformHandleKind.Top, selRectDip.MidX, selRectDip.Top),
                            (TransformHandleKind.TopRight, selRectDip.Right, selRectDip.Top),
                            (TransformHandleKind.Right, selRectDip.Right, selRectDip.MidY),
                            (TransformHandleKind.BottomRight, selRectDip.Right, selRectDip.Bottom),
                            (TransformHandleKind.Bottom, selRectDip.MidX, selRectDip.Bottom),
                            (TransformHandleKind.BottomLeft, selRectDip.Left, selRectDip.Bottom),
                            (TransformHandleKind.Left, selRectDip.Left, selRectDip.MidY),
                        ];

                        using var normalFill = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.White, IsAntialias = true };
                        using var hotFill = new SKPaint { Style = SKPaintStyle.Fill, Color = _accentColor, IsAntialias = true };
                        foreach ((TransformHandleKind kind, float hx, float hy) in handlePoints)
                        {
                            bool isHot = _hoveredHandle == kind;
                            float half = isHot ? 4.6f : 3.6f;
                            var shadowRect = SKRect.Create(hx - half, hy - half + 1f, half * 2f, half * 2f);
                            var hRect = SKRect.Create(hx - half, hy - half, half * 2f, half * 2f);
                            canvas.DrawRoundRect(shadowRect, 2.2f, 2.2f, handleShadow);
                            canvas.DrawRoundRect(hRect, 2.2f, 2.2f, isHot ? hotFill : normalFill);
                            canvas.DrawRoundRect(hRect, 2.2f, 2.2f, selPaint);
                        }
                    }
                }
                finally
                {
                    canvas.RestoreToCount(selSave);
                }

                if (!string.IsNullOrWhiteSpace(_dragHudText))
                {
                    RectMm aabb = HitTestEngine.ComputeRotatedAabb(b, selInfo.RotationDeg);
                    (double hcx, double hBottom) = _viewport.PageMmToDip(aabb.CenterX, aabb.Bottom);
                    DrawHudBadge(canvas, _dragHudText, (float)hcx, (float)hBottom + 10f);
                }
            }

            if (_marqueeMm is { } m)
            {
                double x0 = m.Width < 0 ? m.X + m.Width : m.X;
                double y0 = m.Height < 0 ? m.Y + m.Height : m.Y;
                (double mx, double my) = _viewport.PageMmToDip(x0, y0);
                var mRect = SKRect.Create((float)mx, (float)my, (float)(Math.Abs(m.Width) * scale), (float)(Math.Abs(m.Height) * scale));
                using var mFill = new SKPaint { Style = SKPaintStyle.Fill, Color = _accentColor.WithAlpha(35) };
                using var mStroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = _accentColor, StrokeWidth = 1f };
                canvas.DrawRect(mRect, mFill);
                canvas.DrawRect(mRect, mStroke);
            }

            if (_renderer is not null)
            {
                DrawTextOversetIndicators(canvas, scale);
            }

            if (_externalDropTarget is { Kind: not CanvasDropTargetKind.None } drop)
            {
                DrawExternalDropTargetOverlay(canvas, scale, drop);
            }
        }

        private void DrawCollageDividerHandle(
            SKCanvas canvas,
            CollageDividerSegment divider,
            bool isDragging,
            double? snapGuideNorm,
            CollageGridFrameMm frame,
            string? hudText)
        {
            (double x1d, double y1d) = _viewport.PageMmToDip(divider.X1Mm, divider.Y1Mm);
            (double x2d, double y2d) = _viewport.PageMmToDip(divider.X2Mm, divider.Y2Mm);
            float x1 = (float)x1d;
            float y1 = (float)y1d;
            float x2 = (float)x2d;
            float y2 = (float)y2d;

            if (isDragging && snapGuideNorm is { } snapNorm && frame.SpanWidthMm > 0.0 && frame.SpanHeightMm > 0.0)
            {
                using SKPathEffect snapDash = SKPathEffect.CreateDash([4f, 3f], 0f);
                using var snapPaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = new SKColor(245, 158, 11, 220),
                    StrokeWidth = 1.25f,
                    PathEffect = snapDash,
                    IsAntialias = false,
                };
                if (divider.Axis == CollageSplitAxis.Vertical)
                {
                    double sxMm = frame.OriginXMm + (snapNorm * (frame.SpanWidthMm + frame.GapXMm)) - (frame.GapXMm * 0.5);
                    (double sxd, double syd0) = _viewport.PageMmToDip(sxMm, frame.OriginYMm);
                    (_, double syd1) = _viewport.PageMmToDip(sxMm, frame.OriginYMm + frame.SpanHeightMm);
                    canvas.DrawLine((float)sxd, (float)syd0, (float)sxd, (float)syd1, snapPaint);
                }
                else
                {
                    double syMm = frame.OriginYMm + (snapNorm * (frame.SpanHeightMm + frame.GapYMm)) - (frame.GapYMm * 0.5);
                    (double sxd0, double syd) = _viewport.PageMmToDip(frame.OriginXMm, syMm);
                    (double sxd1, _) = _viewport.PageMmToDip(frame.OriginXMm + frame.SpanWidthMm, syMm);
                    canvas.DrawLine((float)sxd0, (float)syd, (float)sxd1, (float)syd, snapPaint);
                }
            }

            using var linePaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = isDragging ? _accentColor : _accentColor.WithAlpha(185),
                StrokeWidth = isDragging ? 2.4f : 1.8f,
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = true,
            };
            canvas.DrawLine(x1, y1, x2, y2, linePaint);

            float mx = (x1 + x2) * 0.5f;
            float my = (y1 + y2) * 0.5f;
            float segLen = MathF.Sqrt(((x2 - x1) * (x2 - x1)) + ((y2 - y1) * (y2 - y1)));
            float pillLong = Math.Clamp(segLen * 0.28f, 16f, 32f);
            float pillShort = isDragging ? 7f : 6f;

            SKRect pillRect = divider.Axis == CollageSplitAxis.Vertical
                ? SKRect.Create(mx - (pillShort * 0.5f), my - (pillLong * 0.5f), pillShort, pillLong)
                : SKRect.Create(mx - (pillLong * 0.5f), my - (pillShort * 0.5f), pillLong, pillShort);

            using var shadowPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = new SKColor(0, 0, 0, 60),
                IsAntialias = true,
            };
            var shadowRect = pillRect;
            shadowRect.Offset(0f, 1f);
            canvas.DrawRoundRect(shadowRect, pillShort * 0.5f, pillShort * 0.5f, shadowPaint);

            using var pillFill = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = isDragging ? _accentColor : SKColors.White,
                IsAntialias = true,
            };
            using var pillBorder = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = _accentColor,
                StrokeWidth = 1.5f,
                IsAntialias = true,
            };
            canvas.DrawRoundRect(pillRect, pillShort * 0.5f, pillShort * 0.5f, pillFill);
            canvas.DrawRoundRect(pillRect, pillShort * 0.5f, pillShort * 0.5f, pillBorder);

            if (isDragging && !string.IsNullOrWhiteSpace(hudText))
            {
                float hudX = divider.Axis == CollageSplitAxis.Vertical ? mx : mx;
                float hudY = divider.Axis == CollageSplitAxis.Vertical ? (y2 + 12f) : (my - 18f);
                DrawHudBadge(canvas, hudText, hudX, hudY);
            }
        }

        private SKPath BuildCropFrameDipPath(SceneNode cropNode, SKRect frameRectDip, float scale)
        {
            if (cropNode is ImageNode img)
            {
                return MaskPathBuilder.BuildMaskPath(img.Mask, frameRectDip, img.CornerRadiusMm * scale);
            }

            if (cropNode is ShapeNode shape)
            {
                SKPath path = MaskPathBuilder.BuildShapePath(shape);
                path.Transform(SKMatrix.CreateScaleTranslation(scale, scale, (float)_viewport.PanXDip, (float)_viewport.PanYDip));
                return path;
            }

            var fallback = new SKPath();
            fallback.AddRect(frameRectDip);
            return fallback;
        }

        private void DrawExternalDropTargetOverlay(SKCanvas canvas, float scale, CanvasDropTarget drop)
        {
            if (_page is null)
            {
                return;
            }

            using var fillPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = _accentColor.WithAlpha(42),
                IsAntialias = true,
            };
            using var strokePaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = _accentColor,
                StrokeWidth = 2f,
                IsAntialias = true,
            };

            if (drop.Kind == CanvasDropTargetKind.CollageSlot &&
                drop.SlotId is { } sid &&
                _page.CollageLayout?.Slots.FirstOrDefault(s => s.Id == sid) is { } slot)
            {
                (double x, double y) = _viewport.PageMmToDip(slot.BoundsMm.X, slot.BoundsMm.Y);
                var rect = SKRect.Create((float)x, (float)y, (float)(slot.BoundsMm.Width * scale), (float)(slot.BoundsMm.Height * scale));
                canvas.DrawRect(rect, fillPaint);
                canvas.DrawRect(rect, strokePaint);
                if (!string.IsNullOrWhiteSpace(drop.HintAr))
                {
                    DrawHudBadge(canvas, drop.HintAr, rect.MidX, rect.Bottom + 8f);
                }

                return;
            }

            if (drop.Kind is CanvasDropTargetKind.ShapeImageFill or CanvasDropTargetKind.ReplaceImage &&
                drop.NodeId is { } nid &&
                _page.Nodes.FirstOrDefault(n => n.Id == nid) is { } node)
            {
                (double nx, double ny) = _viewport.PageMmToDip(node.BoundsMm.X, node.BoundsMm.Y);
                (double ncx, double ncy) = _viewport.PageMmToDip(node.BoundsMm.CenterX, node.BoundsMm.CenterY);
                var rect = SKRect.Create((float)nx, (float)ny, (float)(node.BoundsMm.Width * scale), (float)(node.BoundsMm.Height * scale));
                int save = canvas.Save();
                try
                {
                    if (Math.Abs(node.RotationDeg) > 0.0001)
                    {
                        canvas.RotateDegrees((float)node.RotationDeg, (float)ncx, (float)ncy);
                    }

                    canvas.DrawRect(rect, fillPaint);
                    canvas.DrawRect(rect, strokePaint);
                }
                finally
                {
                    canvas.RestoreToCount(save);
                }

                if (!string.IsNullOrWhiteSpace(drop.HintAr))
                {
                    DrawHudBadge(canvas, drop.HintAr, (float)ncx, rect.Bottom + 8f);
                }

                return;
            }

            if (drop.Kind == CanvasDropTargetKind.FreeformPoint)
            {
                (double px, double py) = _viewport.PageMmToDip(drop.PageXMm, drop.PageYMm);
                canvas.DrawCircle((float)px, (float)py, 6f, fillPaint);
                canvas.DrawCircle((float)px, (float)py, 6f, strokePaint);
                if (!string.IsNullOrWhiteSpace(drop.HintAr))
                {
                    DrawHudBadge(canvas, drop.HintAr, (float)px, (float)py + 12f);
                }
            }
        }

        private static void DrawCropGuides(SKCanvas canvas, SKRect rect, SKColor cropColor, TransformHandleKind hotHandle)
        {
            if (rect.Width < 18f || rect.Height < 18f)
            {
                return;
            }

            using var gridPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = new SKColor(255, 255, 255, 160),
                StrokeWidth = 1f,
                IsAntialias = false,
            };

            float thirdW = rect.Width / 3f;
            float thirdH = rect.Height / 3f;
            canvas.DrawLine(rect.Left + thirdW, rect.Top, rect.Left + thirdW, rect.Bottom, gridPaint);
            canvas.DrawLine(rect.Left + (thirdW * 2f), rect.Top, rect.Left + (thirdW * 2f), rect.Bottom, gridPaint);
            canvas.DrawLine(rect.Left, rect.Top + thirdH, rect.Right, rect.Top + thirdH, gridPaint);
            canvas.DrawLine(rect.Left, rect.Top + (thirdH * 2f), rect.Right, rect.Top + (thirdH * 2f), gridPaint);

            float bracket = Math.Min(14f, Math.Min(rect.Width, rect.Height) * 0.25f);
            float edgeBarLen = Math.Min(18f, Math.Min(rect.Width, rect.Height) * 0.30f);

            SKPaint MakeGripPaint(TransformHandleKind kind) => new()
            {
                Style = SKPaintStyle.Stroke,
                Color = hotHandle == kind ? SKColors.White : cropColor,
                StrokeWidth = hotHandle == kind ? 4f : 3.2f,
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = true,
            };

            using (SKPaint p = MakeGripPaint(TransformHandleKind.TopLeft))
            {
                canvas.DrawLine(rect.Left, rect.Top + bracket, rect.Left, rect.Top, p);
                canvas.DrawLine(rect.Left, rect.Top, rect.Left + bracket, rect.Top, p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.TopRight))
            {
                canvas.DrawLine(rect.Right - bracket, rect.Top, rect.Right, rect.Top, p);
                canvas.DrawLine(rect.Right, rect.Top, rect.Right, rect.Top + bracket, p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.BottomLeft))
            {
                canvas.DrawLine(rect.Left, rect.Bottom - bracket, rect.Left, rect.Bottom, p);
                canvas.DrawLine(rect.Left, rect.Bottom, rect.Left + bracket, rect.Bottom, p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.BottomRight))
            {
                canvas.DrawLine(rect.Right - bracket, rect.Bottom, rect.Right, rect.Bottom, p);
                canvas.DrawLine(rect.Right, rect.Bottom - bracket, rect.Right, rect.Bottom, p);
            }

            // 4 centered edge grip bars (Left, Right, Top, Bottom)
            using (SKPaint p = MakeGripPaint(TransformHandleKind.Top))
            {
                canvas.DrawLine(rect.MidX - (edgeBarLen * 0.5f), rect.Top, rect.MidX + (edgeBarLen * 0.5f), rect.Top, p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.Bottom))
            {
                canvas.DrawLine(rect.MidX - (edgeBarLen * 0.5f), rect.Bottom, rect.MidX + (edgeBarLen * 0.5f), rect.Bottom, p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.Left))
            {
                canvas.DrawLine(rect.Left, rect.MidY - (edgeBarLen * 0.5f), rect.Left, rect.MidY + (edgeBarLen * 0.5f), p);
            }

            using (SKPaint p = MakeGripPaint(TransformHandleKind.Right))
            {
                canvas.DrawLine(rect.Right, rect.MidY - (edgeBarLen * 0.5f), rect.Right, rect.MidY + (edgeBarLen * 0.5f), p);
            }
        }

        private void DrawHudBadge(SKCanvas canvas, string text, float centerX, float topY)
        {
            using var font = new SKFont(SKTypeface.Default, 11f)
            {
                Subpixel = true,
                Edging = SKFontEdging.Antialias,
            };

            using SKTextBlob? blob = SKTextBlob.Create(text, font);
            if (blob is null)
            {
                return;
            }

            SKRect textBounds = blob.Bounds;
            float padX = 10f;
            float pillW = Math.Max(40f, textBounds.Width + (padX * 2f));
            float pillH = 22f;

            float x = Math.Clamp(centerX - (pillW * 0.5f), 8f, Math.Max(8f, (float)Bounds.Width - pillW - 8f));
            float y = Math.Clamp(topY, 8f, Math.Max(8f, (float)Bounds.Height - pillH - 8f));
            var pillRect = SKRect.Create(x, y, pillW, pillH);

            using var bgPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = new SKColor(20, 22, 26, 232),
                IsAntialias = true,
            };
            using var borderPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = new SKColor(255, 255, 255, 52),
                StrokeWidth = 1f,
                IsAntialias = true,
            };
            using var textPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = SKColors.White,
                IsAntialias = true,
            };

            canvas.DrawRoundRect(pillRect, 11f, 11f, bgPaint);
            canvas.DrawRoundRect(pillRect, 11f, 11f, borderPaint);
            canvas.DrawText(blob, pillRect.MidX - textBounds.MidX, pillRect.MidY - textBounds.MidY, textPaint);
        }

        private void DrawSelectedTextGuides(
            SKCanvas canvas,
            TextNode textNode,
            SKRect selRectDip,
            float tlx,
            float tly,
            RectMm boxMm,
            float scale)
        {
            if (textNode.Curve is { Kind: not TextCurveKind.None } curve)
            {
                using SKPath guidePath = TextOnCurveRenderer.BuildCurvePreviewPath(
                    textNode.BoundsMm,
                    curve,
                    textNode.FontSizePt,
                    textNode.EffectiveEffects.Outline?.WidthMm ?? 0.0);
                using SKPathEffect dash = SKPathEffect.CreateDash([4f / scale, 3f / scale], 0f);
                using var guidePaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = _accentColor.WithAlpha(165),
                    StrokeWidth = 1.15f / scale,
                    PathEffect = dash,
                    IsAntialias = true,
                };
                int guideSave = canvas.Save();
                try
                {
                    canvas.Translate(tlx, tly);
                    canvas.Scale(scale, scale);
                    canvas.Translate((float)-boxMm.X, (float)-boxMm.Y);
                    canvas.DrawPath(guidePath, guidePaint);
                }
                finally
                {
                    canvas.RestoreToCount(guideSave);
                }

                return;
            }

            if (textNode.WrapToFrame && selRectDip.Width > 18f && selRectDip.Height > 18f)
            {
                float inset = 4f;
                float tick = Math.Min(6f, Math.Min(selRectDip.Width, selRectDip.Height) * 0.2f);
                using var frameGuidePaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = _accentColor.WithAlpha(115),
                    StrokeWidth = 1f,
                    IsAntialias = false,
                };
                canvas.DrawLine(selRectDip.Left + inset, selRectDip.Top + inset, selRectDip.Left + inset + tick, selRectDip.Top + inset, frameGuidePaint);
                canvas.DrawLine(selRectDip.Left + inset, selRectDip.Top + inset, selRectDip.Left + inset, selRectDip.Top + inset + tick, frameGuidePaint);
                canvas.DrawLine(selRectDip.Right - inset - tick, selRectDip.Bottom - inset, selRectDip.Right - inset, selRectDip.Bottom - inset, frameGuidePaint);
                canvas.DrawLine(selRectDip.Right - inset, selRectDip.Bottom - inset - tick, selRectDip.Right - inset, selRectDip.Bottom - inset, frameGuidePaint);
            }
        }

        private void DrawTextOversetIndicators(SKCanvas canvas, float scale)
        {
            if (_page is null || _renderer is null)
            {
                return;
            }

            foreach (SceneNode node in _page.Nodes)
            {
                if (node is not TextNode { IsVisible: true, WrapToFrame: true } textNode ||
                    textNode.Curve is { Kind: not TextCurveKind.None } ||
                    !_renderer.HasTextOverflow(textNode))
                {
                    continue;
                }

                (double nx, double ny) = _viewport.PageMmToDip(textNode.BoundsMm.X, textNode.BoundsMm.Y);
                (double ncx, double ncy) = _viewport.PageMmToDip(textNode.BoundsMm.CenterX, textNode.BoundsMm.CenterY);
                var nRect = SKRect.Create(
                    (float)nx,
                    (float)ny,
                    (float)(textNode.BoundsMm.Width * scale),
                    (float)(textNode.BoundsMm.Height * scale));
                if (nRect.Width < 12f || nRect.Height < 12f)
                {
                    continue;
                }

                int save = canvas.Save();
                try
                {
                    if (Math.Abs(textNode.RotationDeg) > 0.0001)
                    {
                        canvas.RotateDegrees((float)textNode.RotationDeg, (float)ncx, (float)ncy);
                    }

                    const float boxSize = 10f;
                    float bx = nRect.Width > 22f ? nRect.Right - boxSize - 3f : nRect.Right - (boxSize * 0.5f);
                    float by = nRect.Height > 22f ? nRect.Bottom - boxSize - 3f : nRect.Bottom - (boxSize * 0.5f);
                    var badgeRect = SKRect.Create(bx, by, boxSize, boxSize);

                    using var fillPaint = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.White, IsAntialias = true };
                    using var redStroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = new SKColor(220, 38, 38, 255), StrokeWidth = 1.4f, IsAntialias = false };
                    canvas.DrawRect(badgeRect, fillPaint);
                    canvas.DrawRect(badgeRect, redStroke);
                    canvas.DrawLine(badgeRect.MidX - 2.6f, badgeRect.MidY, badgeRect.MidX + 2.6f, badgeRect.MidY, redStroke);
                    canvas.DrawLine(badgeRect.MidX, badgeRect.MidY - 2.6f, badgeRect.MidX, badgeRect.MidY + 2.6f, redStroke);
                }
                finally
                {
                    canvas.RestoreToCount(save);
                }
            }
        }
    }
}
