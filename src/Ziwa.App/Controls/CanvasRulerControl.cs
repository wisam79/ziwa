using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.Controls;

public sealed class CanvasRulerControl : Control
{
    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<CanvasRulerControl, Orientation>(nameof(Orientation), Orientation.Horizontal);

    public static readonly StyledProperty<ViewportTransform> ViewportProperty =
        AvaloniaProperty.Register<CanvasRulerControl, ViewportTransform>(
            nameof(Viewport),
            new ViewportTransform(1.0, 32.0, 32.0, 1.0));

    public static readonly StyledProperty<double> PageLengthMmProperty =
        AvaloniaProperty.Register<CanvasRulerControl, double>(nameof(PageLengthMm), 148.0);

    public static readonly StyledProperty<IBrush?> BackgroundBrushProperty =
        AvaloniaProperty.Register<CanvasRulerControl, IBrush?>(nameof(BackgroundBrush));

    public static readonly StyledProperty<IBrush?> TickBrushProperty =
        AvaloniaProperty.Register<CanvasRulerControl, IBrush?>(nameof(TickBrush));

    public static readonly StyledProperty<IBrush?> PaperHighlightBrushProperty =
        AvaloniaProperty.Register<CanvasRulerControl, IBrush?>(nameof(PaperHighlightBrush));

    public static readonly StyledProperty<IBrush?> OriginBrushProperty =
        AvaloniaProperty.Register<CanvasRulerControl, IBrush?>(nameof(OriginBrush));

    public static readonly StyledProperty<double?> PointerPositionMmProperty =
        AvaloniaProperty.Register<CanvasRulerControl, double?>(nameof(PointerPositionMm));

    public static readonly StyledProperty<double?> SelectionStartMmProperty =
        AvaloniaProperty.Register<CanvasRulerControl, double?>(nameof(SelectionStartMm));

    public static readonly StyledProperty<double?> SelectionEndMmProperty =
        AvaloniaProperty.Register<CanvasRulerControl, double?>(nameof(SelectionEndMm));

    private static readonly double[] StepCandidatesMm = [1.0, 2.0, 5.0, 10.0, 20.0, 50.0, 100.0];

    private IBrush? _cachedTickBrush;
    private IBrush? _cachedOriginBrush;
    private FontFamily? _cachedFontFamily;
    private SolidColorBrush? _majorTickBrush;
    private SolidColorBrush? _selectionBandBrush;
    private Pen? _majorTickPen;
    private Pen? _minorTickPen;
    private Pen? _originPen;
    private Pen? _trackerPen;
    private Typeface _cachedTypeface;
    private readonly Dictionary<(int Value, bool IsOrigin), FormattedText> _labelCache = new();

    static CanvasRulerControl()
    {
        AffectsRender<CanvasRulerControl>(
            OrientationProperty,
            ViewportProperty,
            PageLengthMmProperty,
            BackgroundBrushProperty,
            TickBrushProperty,
            PaperHighlightBrushProperty,
            OriginBrushProperty,
            PointerPositionMmProperty,
            SelectionStartMmProperty,
            SelectionEndMmProperty);
    }

    public CanvasRulerControl()
    {
        ClipToBounds = true;
    }

    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public ViewportTransform Viewport
    {
        get => GetValue(ViewportProperty);
        set => SetValue(ViewportProperty, value);
    }

    public double PageLengthMm
    {
        get => GetValue(PageLengthMmProperty);
        set => SetValue(PageLengthMmProperty, value);
    }

    public IBrush? BackgroundBrush
    {
        get => GetValue(BackgroundBrushProperty);
        set => SetValue(BackgroundBrushProperty, value);
    }

    public IBrush? TickBrush
    {
        get => GetValue(TickBrushProperty);
        set => SetValue(TickBrushProperty, value);
    }

    public IBrush? PaperHighlightBrush
    {
        get => GetValue(PaperHighlightBrushProperty);
        set => SetValue(PaperHighlightBrushProperty, value);
    }

    public IBrush? OriginBrush
    {
        get => GetValue(OriginBrushProperty);
        set => SetValue(OriginBrushProperty, value);
    }

    public double? PointerPositionMm
    {
        get => GetValue(PointerPositionMmProperty);
        set => SetValue(PointerPositionMmProperty, value);
    }

    public double? SelectionStartMm
    {
        get => GetValue(SelectionStartMmProperty);
        set => SetValue(SelectionStartMmProperty, value);
    }

    public double? SelectionEndMm
    {
        get => GetValue(SelectionEndMmProperty);
        set => SetValue(SelectionEndMmProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        IBrush bgBrush = BackgroundBrush ?? Brushes.Transparent;
        IBrush tickBrush = TickBrush ?? Brushes.Gray;
        IBrush highlightBrush = PaperHighlightBrush ?? Brushes.Transparent;
        IBrush originBrush = OriginBrush ?? tickBrush;
        FontFamily fontFamily = GetValue(TextBlock.FontFamilyProperty);
        EnsureCachedResources(tickBrush, originBrush, fontFamily);

        context.FillRectangle(bgBrush, new Rect(0, 0, Bounds.Width, Bounds.Height));

        double scale = Viewport.DipPerMm;
        if (scale <= 0.001)
        {
            return;
        }

        bool isHorizontal = Orientation == Orientation.Horizontal;
        double panDip = isHorizontal ? Viewport.PanXDip : Viewport.PanYDip;
        double controlSpanDip = isHorizontal ? Bounds.Width : Bounds.Height;

        double paperStartDip = panDip;
        double paperEndDip = panDip + (PageLengthMm * scale);
        double clampedStart = Math.Max(0, paperStartDip);
        double clampedEnd = Math.Min(controlSpanDip, paperEndDip);
        if (clampedEnd > clampedStart)
        {
            context.FillRectangle(highlightBrush, CreateSpanRect(isHorizontal, clampedStart, clampedEnd - clampedStart));
        }

        if (SelectionStartMm is { } selStartMm &&
            SelectionEndMm is { } selEndMm &&
            selEndMm > selStartMm)
        {
            double selStartDip = Math.Max(0, panDip + (selStartMm * scale));
            double selEndDip = Math.Min(controlSpanDip, panDip + (selEndMm * scale));
            if (selEndDip > selStartDip)
            {
                context.FillRectangle(_selectionBandBrush!, CreateSpanRect(isHorizontal, selStartDip, selEndDip - selStartDip));

                Rect edgeStrip = isHorizontal
                    ? new Rect(selStartDip, Bounds.Height - 2.0, selEndDip - selStartDip, 2.0)
                    : new Rect(Bounds.Width - 2.0, selStartDip, 2.0, selEndDip - selStartDip);
                context.FillRectangle(originBrush, edgeStrip);
            }
        }

        double majorStepMm = ChooseMajorStepMm(scale);
        double minorStepMm = majorStepMm / 5.0;
        double minMm = Math.Floor((-panDip) / scale / majorStepMm) * majorStepMm;
        double maxMm = Math.Ceiling((controlSpanDip - panDip) / scale / majorStepMm) * majorStepMm;

        for (double mm = minMm; mm <= maxMm; mm += minorStepMm)
        {
            double posDip = panDip + (mm * scale);
            if (posDip < -2.0 || posDip > controlSpanDip + 2.0)
            {
                continue;
            }

            double snappedMajor = Math.Round(mm / majorStepMm) * majorStepMm;
            bool isMajor = Math.Abs(mm - snappedMajor) < (minorStepMm * 0.15);
            bool isOriginOrEnd = Math.Abs(mm) < 0.05 || Math.Abs(mm - PageLengthMm) < 0.05;

            double tickLen = isOriginOrEnd ? 11.0 : (isMajor ? 8.5 : 4.0);
            Pen pen = isOriginOrEnd ? _originPen! : (isMajor ? _majorTickPen! : _minorTickPen!);

            if (isHorizontal)
            {
                context.DrawLine(pen, new Point(posDip, Bounds.Height - tickLen), new Point(posDip, Bounds.Height));
                if (isMajor && posDip >= 12.0 && posDip <= controlSpanDip - 22.0)
                {
                    FormattedText ft = GetOrCreateLabel((int)Math.Round(snappedMajor), isOriginOrEnd, originBrush);
                    context.DrawText(ft, new Point(posDip + 2.5, 1.5));
                }
            }
            else
            {
                context.DrawLine(pen, new Point(Bounds.Width - tickLen, posDip), new Point(Bounds.Width, posDip));
                if (isMajor && posDip >= 12.0 && posDip <= controlSpanDip - 14.0)
                {
                    FormattedText ft = GetOrCreateLabel((int)Math.Round(snappedMajor), isOriginOrEnd, originBrush);
                    if (posDip + ft.Width + 2.5 <= controlSpanDip - 2.0)
                    {
                        using (context.PushTransform(Matrix.CreateRotation(-Math.PI / 2.0) * Matrix.CreateTranslation(1.5, posDip + ft.Width + 2.5)))
                        {
                            context.DrawText(ft, default);
                        }
                    }
                }
            }
        }

        if (PointerPositionMm is { } ptrMm && double.IsFinite(ptrMm))
        {
            double ptrDip = panDip + (ptrMm * scale);
            if (ptrDip >= 0.0 && ptrDip <= controlSpanDip)
            {
                DrawPointerTracker(context, isHorizontal, ptrDip, originBrush);
            }
        }
    }

    private Rect CreateSpanRect(bool isHorizontal, double startDip, double lengthDip) =>
        isHorizontal
            ? new Rect(startDip, 0, lengthDip, Bounds.Height)
            : new Rect(0, startDip, Bounds.Width, lengthDip);

    private void DrawPointerTracker(DrawingContext context, bool isHorizontal, double ptrDip, IBrush originBrush)
    {
        if (isHorizontal)
        {
            context.DrawLine(_trackerPen!, new Point(ptrDip, 0), new Point(ptrDip, Bounds.Height));
        }
        else
        {
            context.DrawLine(_trackerPen!, new Point(0, ptrDip), new Point(Bounds.Width, ptrDip));
        }

        context.DrawGeometry(originBrush, null, CreateTrackerNotch(isHorizontal, ptrDip));
    }

    private StreamGeometry CreateTrackerNotch(bool isHorizontal, double ptrDip)
    {
        var notch = new StreamGeometry();
        using (StreamGeometryContext g = notch.Open())
        {
            g.BeginFigure(
                isHorizontal
                    ? new Point(ptrDip - 3.5, Bounds.Height)
                    : new Point(Bounds.Width, ptrDip - 3.5),
                true);
            g.LineTo(
                isHorizontal
                    ? new Point(ptrDip + 3.5, Bounds.Height)
                    : new Point(Bounds.Width, ptrDip + 3.5));
            g.LineTo(
                isHorizontal
                    ? new Point(ptrDip, Bounds.Height - 4.5)
                    : new Point(Bounds.Width - 4.5, ptrDip));
            g.EndFigure(true);
        }

        return notch;
    }

    private void EnsureCachedResources(IBrush tickBrush, IBrush originBrush, FontFamily fontFamily)
    {
        bool tickChanged = !ReferenceEquals(_cachedTickBrush, tickBrush);
        bool originChanged = !ReferenceEquals(_cachedOriginBrush, originBrush);
        bool fontChanged = !Equals(_cachedFontFamily, fontFamily);
        if (!tickChanged && !originChanged && !fontChanged)
        {
            return;
        }

        if (tickChanged)
        {
            _cachedTickBrush = tickBrush;
            Color baseTickColor = tickBrush is ISolidColorBrush solidTick ? solidTick.Color : Colors.Gray;
            _majorTickBrush = new SolidColorBrush(Color.FromArgb(190, baseTickColor.R, baseTickColor.G, baseTickColor.B));
            var minorTickBrush = new SolidColorBrush(Color.FromArgb(95, baseTickColor.R, baseTickColor.G, baseTickColor.B));
            _majorTickPen = new Pen(_majorTickBrush, 1.0);
            _minorTickPen = new Pen(minorTickBrush, 0.75);
        }

        if (originChanged)
        {
            _cachedOriginBrush = originBrush;
            Color accentColor = originBrush is ISolidColorBrush solidOrigin ? solidOrigin.Color : Colors.DodgerBlue;
            _selectionBandBrush = new SolidColorBrush(Color.FromArgb(30, accentColor.R, accentColor.G, accentColor.B));
            _originPen = new Pen(originBrush, 1.5);
            _trackerPen = new Pen(originBrush, 1.25);
        }

        if (fontChanged)
        {
            _cachedFontFamily = fontFamily;
            _cachedTypeface = new Typeface(fontFamily);
        }

        _labelCache.Clear();
    }

    private FormattedText GetOrCreateLabel(int mmValue, bool isOrigin, IBrush originBrush)
    {
        var key = (mmValue, isOrigin);
        if (_labelCache.TryGetValue(key, out FormattedText? cached))
        {
            return cached;
        }

        if (_labelCache.Count >= 256)
        {
            _labelCache.Clear();
        }

        var ft = new FormattedText(
            mmValue.ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            _cachedTypeface,
            9.0,
            isOrigin ? originBrush : _majorTickBrush!);
        _labelCache[key] = ft;
        return ft;
    }

    private static double ChooseMajorStepMm(double dipPerMm)
    {
        foreach (double candidate in StepCandidatesMm)
        {
            if (candidate * dipPerMm >= 38.0)
            {
                return candidate;
            }
        }

        return 100.0;
    }
}
