using System.Collections.Immutable;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Application.Printing;

public static class SmartPrintSheets
{
    // At actual size without bleed or page marks, the content origin is page (0, 0).
    public static RectMm PrintableArea(PageModel page, PhysicalPrintCalibrationPlan plan)
    {
        if (plan.ScaleFactor != 1.0)
        {
            throw new ArgumentException("Smart print requires actual-size calibration.", nameof(plan));
        }

        double left = Math.Clamp(plan.PrintableLeftMm - plan.ContentPhysicalLeftMm, 0, page.WidthMm);
        double top = Math.Clamp(plan.PrintableTopMm - plan.ContentPhysicalTopMm, 0, page.HeightMm);
        double right = Math.Clamp(plan.PrintableLeftMm + plan.PrintableWidthMm - plan.ContentPhysicalLeftMm, 0, page.WidthMm);
        double bottom = Math.Clamp(plan.PrintableTopMm + plan.PrintableHeightMm - plan.ContentPhysicalTopMm, 0, page.HeightMm);
        return new RectMm(left, top, right - left, bottom - top);
    }

    public static PageModel CreatePage(PageModel source, SmartPrintLayout layout, int index, bool trimMarks) =>
        CreatePage(source, layout, index, trimMarks, source.Nodes.OfType<ImageNode>().ToDictionary(image => image.Id));

    public static ZiwaDocument Insert(ZiwaDocument document, SmartPrintLayout layout, bool trimMarks, PageModel? draftSource = null)
    {
        if (layout.Sheets.IsDefaultOrEmpty)
        {
            return document;
        }

        if (layout.Sheets.Length > SchemaValidator.MaxPages - document.Pages.Length)
        {
            throw new InvalidOperationException("Smart print sheets exceed the document page limit.");
        }

        PageModel source = document.ActivePage;
        var images = source.Nodes.OfType<ImageNode>().ToDictionary(image => image.Id);
        if (draftSource is not null)
        {
            foreach (ImageNode image in draftSource.Nodes.OfType<ImageNode>())
            {
                images.TryAdd(image.Id, image);
            }
        }

        int first = document.ActivePageIndex + 1;
        var sheets = ImmutableArray.CreateBuilder<PageModel>(layout.Sheets.Length);
        for (int index = 0; index < layout.Sheets.Length; index++)
        {
            sheets.Add(CreatePage(source, layout, index, trimMarks, images));
        }

        return document with
        {
            Pages = document.Pages.InsertRange(first, sheets.MoveToImmutable()),
            ActivePageIndex = first,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    private static PageModel CreatePage(PageModel source, SmartPrintLayout layout, int index, bool trimMarks,
        IReadOnlyDictionary<NodeId, ImageNode> images)
    {
        var nodes = ImmutableArray.CreateBuilder<SceneNode>();
        var placements = layout.Sheets[index];
        foreach (SmartPrintPlacement placement in placements)
        {
            if (!images.TryGetValue(placement.SourceId, out ImageNode? image))
            {
                throw new InvalidOperationException("The source photo is no longer on this page.");
            }

            nodes.Add(image with
            {
                Id = NodeId.New(),
                BoundsMm = placement.BoundsMm,
                RotationDeg = placement.RotationDeg,
                IsLocked = image.IsLocked || placement.Pinned
            });
        }

        if (trimMarks)
        {
            AddTrimMarks(nodes, placements);
        }

        return new PageModel(PageId.New(), $"طباعة ذكية - {layout.NameAr} ({index + 1})",
            layout.Paper?.WidthMm ?? source.WidthMm, layout.Paper?.HeightMm ?? source.HeightMm,
            0, 0, new SolidBackground(ColorRgba.White), nodes.ToImmutable());
    }

    private static void AddTrimMarks(ImmutableArray<SceneNode>.Builder nodes, ImmutableArray<SmartPrintPlacement> placements)
    {
        // Round caps extend by half the stroke: ink lies 0.2..1.8 mm from each edge.
        const double distance = 1.0;
        const double length = 1.5;
        var stroke = new StrokeSpec(ColorRgba.Black, 0.1);
        var fill = new SolidShapeFill(ColorRgba.Transparent);
        var seen = new HashSet<(double X, double Y, bool Vertical)>();
        foreach (SmartPrintPlacement placement in placements)
        {
            if (placement.RotationDeg % 90 != 0)
            {
                throw new ArgumentException("Trim marks require quarter-turn rotations.", nameof(placements));
            }

            RectMm frame = placement.BoundsMm;
            bool swap = placement.RotationDeg % 180 != 0;
            double halfWidth = (swap ? frame.Height : frame.Width) / 2;
            double halfHeight = (swap ? frame.Width : frame.Height) / 2;
            for (int dx = -1; dx <= 1; dx += 2)
            {
                for (int dy = -1; dy <= 1; dy += 2)
                {
                    double x = frame.CenterX + dx * halfWidth;
                    double y = frame.CenterY + dy * halfHeight;
                    AddTick(x + dx * distance, y, vertical: false);
                    AddTick(x, y + dy * distance, vertical: true);
                }
            }
        }

        void AddTick(double x, double y, bool vertical)
        {
            if (!seen.Add((Math.Round(x, 9), Math.Round(y, 9), vertical)))
            {
                return;
            }

            // ShapeKind.Line joins the horizontal midpoints before rotation about the frame centre.
            var bounds = new RectMm(x - length / 2, y - stroke.WidthMm / 2, length, stroke.WidthMm);
            nodes.Add(new ShapeNode(NodeId.New(), "علامة قص", bounds, ShapeKind.Line, fill,
                Stroke: stroke, RotationDeg: vertical ? 90 : 0, IsLocked: true));
        }
    }
}
