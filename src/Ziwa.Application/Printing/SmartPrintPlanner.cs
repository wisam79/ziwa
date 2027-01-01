using System.Collections.Immutable;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Application.Printing;

public static class SmartPrintPlanner
{
    public const int MaxCopies = 256;
    private const double MarkClearanceMm = 2;
    private const double Epsilon = 1e-9;

    public static ImmutableArray<SmartPrintLayout> Plan(
        PageModel page,
        IReadOnlyList<SmartPrintItem> items,
        RectMm printableArea,
        SmartPrintSettings settings,
        int maxPages,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (maxPages is < 1 or > SchemaValidator.MaxPages)
        {
            throw new ArgumentException("عدد الأوراق المسموح به غير صالح.");
        }

        RectMm usable = PrintableBounds(page, printableArea, settings);
        List<Photo> photos = PreparePhotos(page, items, usable, settings, ct);
        var first = new Sheet(usable);
        foreach (Photo photo in photos.Where(p => p.Fixed))
        {
            ct.ThrowIfCancellationRequested();
            RectMm frame = photo.Image.BoundsMm;
            RectMm footprint = photo.Current.AtCenter(frame.CenterX, frame.CenterY);
            if (!Contains(usable, footprint))
            {
                throw new InvalidOperationException("صورة مثبتة خارج مساحة الطباعة.");
            }

            if (!first.Free.Any(rect => Contains(rect, footprint)))
            {
                throw new InvalidOperationException("الصور المثبتة متداخلة أو متقاربة جداً.");
            }

            first.Place(new(photo.Image.Id, frame, photo.Image.RotationDeg, true), footprint, settings.GapMm, ct);
        }

        double nominalArea = photos.Sum(p => p.Item.WidthMm * p.Item.HeightMm * p.Item.Copies);
        var layouts = new List<SmartPrintLayout>(3);
        foreach (Strategy strategy in Enum.GetValues<Strategy>())
        {
            ct.ThrowIfCancellationRequested();
            List<Sheet>? sheets = Pack(photos, first, usable, settings.GapMm, maxPages, strategy, ct);
            if (sheets is null || layouts.Any(layout => SameLayout(layout, sheets)))
            {
                continue;
            }

            string name = strategy switch
            {
                Strategy.Tight => "توزيع متراص",
                Strategy.Low => "صفوف أفقية",
                _ => "حسب الارتفاع",
            };
            layouts.Add(new SmartPrintLayout(
                name,
                sheets.Select(s => s.Placements.ToImmutableArray()).ToImmutableArray(),
                nominalArea / (page.WidthMm * page.HeightMm * sheets.Count) * 100,
                sheets.SelectMany(s => s.Free).Select(r => r.Width * r.Height).DefaultIfEmpty().Max()));
        }

        ct.ThrowIfCancellationRequested();
        if (layouts.Count == 0)
        {
            throw new InvalidOperationException("لا تتسع الأوراق المتاحة لكل النسخ.");
        }

        return layouts.OrderBy(layout => layout.Sheets.Length)
            .ThenByDescending(layout => layout.LargestFreeAreaMm2).ToImmutableArray();
    }

    private static RectMm PrintableBounds(PageModel page, RectMm hardware, SmartPrintSettings settings)
    {
        if (page is null || !SchemaValidator.IsFinitePositive(page.WidthMm * page.HeightMm) ||
            page.WidthMm is <= 0 or > SchemaValidator.MaxPageDimensionMm ||
            page.HeightMm is <= 0 or > SchemaValidator.MaxPageDimensionMm || !ValidRect(hardware))
        {
            throw new ArgumentException("أبعاد الورقة أو مساحة الطباعة غير صالحة.");
        }

        if (settings is null || !SchemaValidator.IsFiniteNonNegative(settings.MarginMm) ||
            !SchemaValidator.IsFiniteNonNegative(settings.GapMm))
        {
            throw new ArgumentException("الهامش أو المسافة بين الصور غير صالحة.");
        }

        double margin = settings.MarginMm;
        double x = Math.Max(hardware.X, margin);
        double y = Math.Max(hardware.Y, margin);
        double width = Math.Min(hardware.Right, page.WidthMm - margin) - x;
        double height = Math.Min(hardware.Bottom, page.HeightMm - margin) - y;
        if (width <= 0 || height <= 0)
        {
            throw new InvalidOperationException("لا توجد مساحة للطباعة داخل الهوامش.");
        }

        return new RectMm(x, y, width, height);
    }

    private static bool ValidRect(RectMm rect) =>
        double.IsFinite(rect.X) && double.IsFinite(rect.Y) &&
        double.IsFinite(rect.Right) && double.IsFinite(rect.Bottom) &&
        rect.Right > rect.X && rect.Bottom > rect.Y;

    private static List<Photo> PreparePhotos(
        PageModel page, IReadOnlyList<SmartPrintItem> items, RectMm usable, SmartPrintSettings settings, CancellationToken ct)
    {
        if (items is null || items is ImmutableArray<SmartPrintItem> { IsDefault: true } ||
            items.Count == 0 || page.Nodes.IsDefaultOrEmpty)
        {
            throw new ArgumentException("اختر صوراً للطباعة.");
        }

        if (items.Count > MaxCopies)
        {
            throw new ArgumentException($"الحد الأقصى {MaxCopies} نسخة.");
        }

        SmartPrintItem[] orders = items.ToArray();
        var requested = new HashSet<NodeId>();
        int total = 0;
        foreach (SmartPrintItem item in orders)
        {
            ct.ThrowIfCancellationRequested();
            if (item is null || item.SourceId.IsEmpty || !requested.Add(item.SourceId))
            {
                throw new ArgumentException("معرّف الصورة غير صالح أو مكرر.");
            }

            if (item.Copies < 1 || item.Copies > MaxCopies - total)
            {
                throw new ArgumentException($"يجب أن يكون مجموع النسخ بين 1 و{MaxCopies}.");
            }

            total += item.Copies;
            if (!SchemaValidator.IsFinitePositive(item.WidthMm) || !SchemaValidator.IsFinitePositive(item.HeightMm) ||
                !SchemaValidator.IsFinitePositive(item.WidthMm * item.HeightMm))
            {
                throw new ArgumentException("مقاس الصورة غير صالح.");
            }
        }

        var sources = new Dictionary<NodeId, ImageNode>();
        foreach (SceneNode node in page.Nodes)
        {
            ct.ThrowIfCancellationRequested();
            if (node is null) { throw new ArgumentException("عنصر غير صالح في الصفحة."); }
            if (!requested.Contains(node.Id)) { continue; }
            if (node is not ImageNode { IsVisible: true, Opacity: > 0 and <= 1 } image)
            {
                throw new ArgumentException("اختر صوراً ظاهرة فقط.");
            }

            if (!sources.TryAdd(node.Id, image))
            {
                throw new ArgumentException("معرّف الصورة مكرر في الصفحة.");
            }
        }

        var photos = new List<Photo>(orders.Length);
        foreach (SmartPrintItem item in orders)
        {
            ct.ThrowIfCancellationRequested();
            if (!sources.TryGetValue(item.SourceId, out ImageNode? image))
            {
                throw new ArgumentException("الصورة غير موجودة في الصفحة الحالية.");
            }

            if (!ValidRect(image.BoundsMm) || !double.IsFinite(image.RotationDeg) ||
                image.Border is { } b && !SchemaValidator.IsFiniteNonNegative(b.WidthMm) ||
                image.Shadow is { } s && (!double.IsFinite(s.OffsetXMm) || !double.IsFinite(s.OffsetYMm) ||
                    !SchemaValidator.IsFiniteNonNegative(s.BlurRadiusMm)))
            {
                throw new ArgumentException("أبعاد الصورة أو تأثيراتها غير صالحة.");
            }

            bool fixedCopy = item.Pinned || image.IsLocked;
            if (fixedCopy && (item.WidthMm != image.BoundsMm.Width || item.HeightMm != image.BoundsMm.Height))
            {
                throw new ArgumentException("لا يمكن تغيير مقاس صورة مثبتة أو مقفلة.");
            }

            if (settings.TrimMarks && image.RotationDeg % 90 != 0)
            {
                throw new ArgumentException("علامات القص تتطلب دوراناً بمضاعفات 90 درجة.");
            }

            Orientation current = Measure(item, image, image.RotationDeg, settings.TrimMarks);
            Orientation? turned = settings.AllowRotation && (!fixedCopy || item.Copies > 1)
                ? Measure(item, image, image.RotationDeg + 90, settings.TrimMarks) : null;
            if (!current.Fits(usable) && turned?.Fits(usable) != true)
            {
                throw new InvalidOperationException("مقاس الصورة مع تأثيراتها يتجاوز مساحة الطباعة.");
            }

            photos.Add(new Photo(item, image, fixedCopy, current, turned));
        }

        return photos;
    }

    // Measure around the frame centre: a shifted shadow need not waste space on the opposite side.
    private static Orientation Measure(SmartPrintItem item, ImageNode image, double angle, bool marks)
    {
        RectMm frame = new(-item.WidthMm / 2, -item.HeightMm / 2, item.WidthMm, item.HeightMm);
        RectMm box = HitTestEngine.ComputeRotatedAabb(frame, angle);
        double border = image.Border is { Color.A: > 0 } stroke ? stroke.WidthMm / 2 : 0;
        double left = border, right = border, top = border, bottom = border;
        if (image.Shadow is { Color.A: > 0 } shadow)
        {
            (double dx, double dy) = HitTestEngine.RotatePoint(shadow.OffsetXMm, shadow.OffsetYMm, 0, 0, angle);
            double spread = 2 * shadow.BlurRadiusMm; // Four sigma in the image renderer.
            left = Math.Max(left, spread - dx);
            right = Math.Max(right, spread + dx);
            top = Math.Max(top, spread - dy);
            bottom = Math.Max(bottom, spread + dy);
        }

        double clearance = marks ? MarkClearanceMm : 0;
        var footprint = new RectMm(box.X - left - clearance, box.Y - top - clearance,
            box.Width + left + right + 2 * clearance, box.Height + top + bottom + 2 * clearance);
        if (!ValidRect(footprint)) { throw new ArgumentException("مساحة الصورة بعد الدوران غير صالحة."); }
        return new Orientation(angle, footprint);
    }

    private sealed record Photo(SmartPrintItem Item, ImageNode Image, bool Fixed, Orientation Current, Orientation? Turned);

    private readonly record struct Orientation(double Angle, RectMm Relative)
    {
        public bool Fits(RectMm free) => Relative.Width <= free.Width + Epsilon && Relative.Height <= free.Height + Epsilon;

        public RectMm AtCenter(double x, double y) => Relative with { X = x + Relative.X, Y = y + Relative.Y };
    }

    private enum Strategy { Tight, Low, Rows }

    private static List<Sheet>? Pack(
        List<Photo> photos, Sheet first, RectMm usable, double gap, int maxPages, Strategy strategy, CancellationToken ct)
    {
        var sheets = new List<Sheet> { new(first) };
        var ordered = photos.OrderByDescending(p => strategy switch
        {
            Strategy.Tight => p.Current.Relative.Width * p.Current.Relative.Height,
            Strategy.Low => Math.Max(p.Current.Relative.Width, p.Current.Relative.Height),
            _ => p.Current.Relative.Height,
        }).ThenByDescending(p => p.Current.Relative.Width);

        foreach (Photo photo in ordered)
        {
            bool preferTurn = strategy == Strategy.Rows && photo.Turned is { } turned &&
                RowHeight(turned, photo.Item.Copies) < RowHeight(photo.Current, photo.Item.Copies) - Epsilon;
            for (int copy = photo.Fixed ? 1 : 0; copy < photo.Item.Copies; copy++)
            {
                ct.ThrowIfCancellationRequested();
                if (sheets.Any(sheet => sheet.TryPlace(photo, gap, strategy, preferTurn, ct))) { continue; }
                if (sheets.Count >= maxPages) { return null; }
                var next = new Sheet(usable);
                if (!next.TryPlace(photo, gap, strategy, preferTurn, ct)) { return null; }
                sheets.Add(next);
            }
        }

        return sheets;

        // Prefer the orientation needing less height for a full batch, not just its first copy.
        double RowHeight(Orientation orientation, int count)
        {
            double columns = Math.Floor((usable.Width + gap + Epsilon) / (orientation.Relative.Width + gap));
            return columns < 1 ? double.PositiveInfinity : Math.Ceiling(count / columns) * (orientation.Relative.Height + gap);
        }
    }

    private static bool SameLayout(SmartPrintLayout layout, List<Sheet> sheets)
    {
        if (layout.Sheets.Length != sheets.Count) { return false; }
        for (int i = 0; i < sheets.Count; i++)
        {
            ImmutableArray<SmartPrintPlacement> previous = layout.Sheets[i];
            if (previous.Length != sheets[i].Placements.Count ||
                !sheets[i].Placements.All(p => previous.Any(other =>
                    p.SourceId == other.SourceId && p.RotationDeg == other.RotationDeg &&
                    Math.Abs(p.BoundsMm.X - other.BoundsMm.X) < Epsilon &&
                    Math.Abs(p.BoundsMm.Y - other.BoundsMm.Y) < Epsilon)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Contains(RectMm outer, RectMm inner) =>
        outer.X <= inner.X + Epsilon && outer.Y <= inner.Y + Epsilon &&
        outer.Right + Epsilon >= inner.Right && outer.Bottom + Epsilon >= inner.Bottom;

    private sealed class Sheet
    {
        public List<RectMm> Free { get; }
        public List<SmartPrintPlacement> Placements { get; }

        public Sheet(RectMm usable)
        {
            Free = [usable];
            Placements = [];
        }

        public Sheet(Sheet first)
        {
            Free = [.. first.Free];
            Placements = [.. first.Placements];
        }

        public bool TryPlace(Photo photo, double gap, Strategy strategy, bool preferTurn, CancellationToken ct)
        {
            (double, double, double, double)? best = null;
            Orientation chosen = default;
            RectMm footprint = default;
            foreach (RectMm free in Free)
            {
                Consider(free, photo.Current);
                if (photo.Turned is { } turned) { Consider(free, turned); }
            }

            if (best is null) { return false; }
            SmartPrintItem item = photo.Item;
            var frame = new RectMm(footprint.X - chosen.Relative.X - item.WidthMm / 2,
                footprint.Y - chosen.Relative.Y - item.HeightMm / 2, item.WidthMm, item.HeightMm);
            Place(new(item.SourceId, frame, chosen.Angle, false), footprint, gap, ct);
            return true;

            void Consider(RectMm free, Orientation orientation)
            {
                if (!orientation.Fits(free)) { return; }
                RectMm size = orientation.Relative;
                double dx = free.Width - size.Width;
                double dy = free.Height - size.Height;
                (double, double, double, double) score = strategy switch
                {
                    Strategy.Tight => (Math.Min(dx, dy), Math.Max(dx, dy), free.Y, free.X),
                    Strategy.Low => (free.Y + size.Height, free.X, free.Y, dx),
                    _ => (free.Y, free.X, (orientation.Angle != photo.Current.Angle) == preferTurn ? 0 : 1, dy),
                };
                if (best.HasValue && score.CompareTo(best.Value) >= 0) { return; }
                best = score;
                chosen = orientation;
                footprint = size with { X = free.X, Y = free.Y };
            }
        }

        // MaxRects: free rectangles may overlap. Split every intersection, not just the winning rectangle.
        // Reserve the gap around occupied footprints only; the sheet edges require no extra gap.
        public void Place(SmartPrintPlacement placement, RectMm used, double gap, CancellationToken ct)
        {
            Placements.Add(placement);
            double left = used.X - gap, right = used.Right + gap;
            double top = used.Y - gap, bottom = used.Bottom + gap;
            var strips = new List<RectMm>();
            for (int i = Free.Count - 1; i >= 0; i--)
            {
                RectMm rect = Free[i];
                if (rect.X >= right || rect.Right <= left || rect.Y >= bottom || rect.Bottom <= top) { continue; }
                Free.RemoveAt(i);
                if (left > rect.X) { strips.Add(rect with { Width = left - rect.X }); }
                if (right < rect.Right) { strips.Add(rect with { X = right, Width = rect.Right - right }); }
                if (top > rect.Y) { strips.Add(rect with { Height = top - rect.Y }); }
                if (bottom < rect.Bottom) { strips.Add(rect with { Y = bottom, Height = rect.Bottom - bottom }); }
            }

            foreach (RectMm strip in strips)
            {
                ct.ThrowIfCancellationRequested();
                if (Free.Any(rect => Contains(rect, strip))) { continue; }
                Free.RemoveAll(rect => Contains(strip, rect));
                Free.Add(strip);
            }
        }
    }
}
