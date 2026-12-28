using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using SkiaSharp;
using Ziwa.Domain.Scanner;

namespace Ziwa.App.Controls;

public sealed partial class ScannerQuadCanvasControl : Control
{
    public static readonly StyledProperty<SKBitmap?> SourceBitmapProperty =
        AvaloniaProperty.Register<ScannerQuadCanvasControl, SKBitmap?>(nameof(SourceBitmap));

    public static readonly StyledProperty<int> FullImageWidthPxProperty =
        AvaloniaProperty.Register<ScannerQuadCanvasControl, int>(nameof(FullImageWidthPx), defaultValue: 0);

    public static readonly StyledProperty<int> FullImageHeightPxProperty =
        AvaloniaProperty.Register<ScannerQuadCanvasControl, int>(nameof(FullImageHeightPx), defaultValue: 0);

    public static readonly StyledProperty<IReadOnlyList<DetectedDocumentRegion>?> RegionsProperty =
        AvaloniaProperty.Register<ScannerQuadCanvasControl, IReadOnlyList<DetectedDocumentRegion>?>(nameof(Regions));

    public static readonly StyledProperty<int> SelectedRegionIndexProperty =
        AvaloniaProperty.Register<ScannerQuadCanvasControl, int>(
            nameof(SelectedRegionIndex),
            defaultValue: 0,
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<IBrush?> PasteboardBrushProperty =
        AvaloniaProperty.Register<ScannerQuadCanvasControl, IBrush?>(nameof(PasteboardBrush));

    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<ScannerQuadCanvasControl, IBrush?>(nameof(AccentBrush));

    public static readonly StyledProperty<IBrush?> SecondaryQuadBrushProperty =
        AvaloniaProperty.Register<ScannerQuadCanvasControl, IBrush?>(nameof(SecondaryQuadBrush));

    private Point _loupeCursorDip;
    private INotifyCollectionChanged? _subscribedRegions;

    static ScannerQuadCanvasControl()
    {
        AffectsRender<ScannerQuadCanvasControl>(
            SourceBitmapProperty,
            FullImageWidthPxProperty,
            FullImageHeightPxProperty,
            RegionsProperty,
            SelectedRegionIndexProperty,
            PasteboardBrushProperty,
            AccentBrushProperty,
            SecondaryQuadBrushProperty);
    }

    public ScannerQuadCanvasControl()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public event Action<int, int, PointPx>? CornerMoved;
    public event Action? CornerDragCompleted;

    public bool IsMagnifierLoupeVisible { get; private set; }
    public int DraggedCornerIndex { get; private set; } = -1;

    public SKBitmap? SourceBitmap { get => GetValue(SourceBitmapProperty); set => SetValue(SourceBitmapProperty, value); }
    public int FullImageWidthPx { get => GetValue(FullImageWidthPxProperty); set => SetValue(FullImageWidthPxProperty, value); }
    public int FullImageHeightPx { get => GetValue(FullImageHeightPxProperty); set => SetValue(FullImageHeightPxProperty, value); }
    public IReadOnlyList<DetectedDocumentRegion>? Regions { get => GetValue(RegionsProperty); set => SetValue(RegionsProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == RegionsProperty)
        {
            UpdateRegionsSubscription(change.NewValue as INotifyCollectionChanged);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateRegionsSubscription(Regions as INotifyCollectionChanged);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        UpdateRegionsSubscription(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void UpdateRegionsSubscription(INotifyCollectionChanged? next)
    {
        if (ReferenceEquals(_subscribedRegions, next))
        {
            return;
        }

        if (_subscribedRegions is not null)
        {
            _subscribedRegions.CollectionChanged -= OnRegionsCollectionChanged;
        }

        _subscribedRegions = next;
        if (_subscribedRegions is not null)
        {
            _subscribedRegions.CollectionChanged += OnRegionsCollectionChanged;
        }
    }

    private void OnRegionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    private (int Width, int Height) ResolveFullDimensions(SKBitmap bmp) =>
        (FullImageWidthPx > 0 ? FullImageWidthPx : bmp.Width,
         FullImageHeightPx > 0 ? FullImageHeightPx : bmp.Height);
    public int SelectedRegionIndex { get => GetValue(SelectedRegionIndexProperty); set => SetValue(SelectedRegionIndexProperty, value); }
    public IBrush? PasteboardBrush { get => GetValue(PasteboardBrushProperty); set => SetValue(PasteboardBrushProperty, value); }
    public IBrush? AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public IBrush? SecondaryQuadBrush { get => GetValue(SecondaryQuadBrushProperty); set => SetValue(SecondaryQuadBrushProperty, value); }

    public bool TryGetCornerDipPosition(int regionIndex, int cornerIndex, out Point dipPoint)
    {
        if (SourceBitmap is null || Regions is null || regionIndex < 0 || regionIndex >= Regions.Count || cornerIndex is < 0 or > 3)
        {
            dipPoint = default;
            return false;
        }

        SKRect dest = ComputeDestRect();
        if (dest.Width <= 0f || dest.Height <= 0f)
        {
            dipPoint = default;
            return false;
        }

        (int fullW, int fullH) = ResolveFullDimensions(SourceBitmap);
        dipPoint = ImageToDip(Regions[regionIndex].Quad.GetCorner(cornerIndex), dest, fullW, fullH);
        return true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0) { return; }

        SKColor pasteboard = SkiaBrushColor.Resolve(PasteboardBrush, new SKColor(22, 22, 24, 255));
        SKColor accent = SkiaBrushColor.Resolve(AccentBrush, new SKColor(77, 163, 255, 255));
        SKColor secondary = SkiaBrushColor.Resolve(SecondaryQuadBrush, new SKColor(174, 174, 178, 255));
        SKBitmap? sourceBmp = SourceBitmap is { Handle: not 0 } b ? b : null;

        SKRect dest = ComputeDestRect(sourceBmp);
        SKImage? sourceImageSnapshot = sourceBmp is not null ? SKImage.FromBitmap(sourceBmp) : null;
        int fullW = sourceBmp is not null ? (FullImageWidthPx > 0 ? FullImageWidthPx : sourceBmp.Width) : 0;
        int fullH = sourceBmp is not null ? (FullImageHeightPx > 0 ? FullImageHeightPx : sourceBmp.Height) : 0;
        IReadOnlyList<DetectedDocumentRegion> snapshotRegions = Regions is null ? [] : Regions.ToArray();

        context.Custom(new QuadDrawOperation(
            new Rect(0, 0, Bounds.Width, Bounds.Height),
            dest,
            sourceImageSnapshot,
            fullW,
            fullH,
            snapshotRegions,
            SelectedRegionIndex,
            DraggedCornerIndex,
            IsMagnifierLoupeVisible,
            _loupeCursorDip,
            pasteboard,
            accent,
            secondary));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsEnabled || SourceBitmap is null || Regions is null || Regions.Count == 0) { return; }

        Focus();
        PointerPoint point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) { return; }

        SKRect dest = ComputeDestRect();
        if (dest.Width <= 0f || dest.Height <= 0f) { return; }

        int selIdx = Math.Clamp(SelectedRegionIndex, 0, Regions.Count - 1);
        DocumentQuadPx activeQuad = Regions[selIdx].Quad;
        (int fullW, int fullH) = ResolveFullDimensions(SourceBitmap);

        for (int c = 0; c < 4; c++)
        {
            Point handleDip = ImageToDip(activeQuad.GetCorner(c), dest, fullW, fullH);
            if (double.Hypot(point.Position.X - handleDip.X, point.Position.Y - handleDip.Y) <= 14.0)
            {
                DraggedCornerIndex = c;
                IsMagnifierLoupeVisible = true;
                _loupeCursorDip = point.Position;
                e.Pointer.Capture(this);
                InvalidateVisual();
                e.Handled = true;
                return;
            }
        }

        PointPx imgClick = DipToImage(point.Position, dest, fullW, fullH);
        for (int r = 0; r < Regions.Count; r++)
        {
            if (IsPointInsideQuad(imgClick, Regions[r].Quad))
            {
                SetCurrentValue(SelectedRegionIndexProperty, r);
                InvalidateVisual();
                e.Handled = true;
                return;
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!IsEnabled || DraggedCornerIndex is < 0 or > 3 || SourceBitmap is null || Regions is null || Regions.Count == 0) { return; }

        SKRect dest = ComputeDestRect();
        if (dest.Width <= 0f || dest.Height <= 0f) { return; }

        Point pos = e.GetPosition(this);
        _loupeCursorDip = pos;
        int selIdx = Math.Clamp(SelectedRegionIndex, 0, Regions.Count - 1);
        (int fullW, int fullH) = ResolveFullDimensions(SourceBitmap);
        CornerMoved?.Invoke(selIdx, DraggedCornerIndex, DipToImage(pos, dest, fullW, fullH));
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (CompleteCornerDrag())
        {
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        CompleteCornerDrag();
    }

    private bool CompleteCornerDrag()
    {
        if (DraggedCornerIndex < 0) { return false; }
        DraggedCornerIndex = -1;
        IsMagnifierLoupeVisible = false;
        CornerDragCompleted?.Invoke();
        InvalidateVisual();
        return true;
    }

    private SKRect ComputeDestRect() => ComputeDestRect(SourceBitmap);

    private SKRect ComputeDestRect(SKBitmap? bmp) =>
        bmp is null || bmp.Handle == IntPtr.Zero || Bounds.Width <= 0 || Bounds.Height <= 0
            ? SKRect.Empty
            : FittedImageRect.Compute(Bounds.Width, Bounds.Height, bmp.Width, bmp.Height);

    private static Point ImageToDip(PointPx p, SKRect dest, int imgW, int imgH) =>
        new(dest.Left + ((p.X / Math.Max(1, imgW)) * dest.Width), dest.Top + ((p.Y / Math.Max(1, imgH)) * dest.Height));

    private static PointPx DipToImage(Point dip, SKRect dest, int imgW, int imgH)
    {
        double x = ((dip.X - dest.Left) / Math.Max(1f, dest.Width)) * imgW;
        double y = ((dip.Y - dest.Top) / Math.Max(1f, dest.Height)) * imgH;
        return new PointPx(Math.Clamp(x, 0.0, imgW), Math.Clamp(y, 0.0, imgH));
    }

    private static bool IsPointInsideQuad(PointPx p, DocumentQuadPx quad)
    {
        bool inside = false;
        for (int i = 0, j = 3; i < 4; j = i++)
        {
            PointPx pi = quad.GetCorner(i);
            PointPx pj = quad.GetCorner(j);
            bool intersect = ((pi.Y > p.Y) != (pj.Y > p.Y)) && (p.X < ((pj.X - pi.X) * (p.Y - pi.Y) / ((pj.Y - pi.Y) + 1e-9)) + pi.X);
            if (intersect) { inside = !inside; }
        }

        return inside;
    }
}
