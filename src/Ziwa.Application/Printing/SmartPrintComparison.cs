using System.Collections.Immutable;
using System.Runtime.ExceptionServices;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Printing;

public static class SmartPrintComparison
{
    public static SmartPrintComparisonResult Plan(
        PageModel page,
        IReadOnlyList<SmartPrintItem> items,
        SmartPrintPaper current,
        SmartPrintPaper? alternate,
        SmartPrintSettings settings,
        int maxPages,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (page is null || current is null)
        {
            throw new ArgumentException("أبعاد الورقة أو مساحة الطباعة غير صالحة.");
        }

        var papers = new List<SmartPrintPaper>(2) { current };
        if (alternate is not null && alternate.Orientation != current.Orientation && CanChangePaper(page, items, ct))
        {
            papers.Add(alternate);
        }

        var layouts = new List<SmartPrintLayout>(6);
        Exception? firstFailure = null;
        foreach (SmartPrintPaper paper in papers)
        {
            var plans = TryPlan(paper, settings, maxPages);
            string direction = paper.Orientation == PrintOrientationKind.Portrait ? "عمودي" : "أفقي";
            foreach (SmartPrintLayout plan in plans)
            {
                layouts.Add(plan with { Paper = paper, NameAr = $"{direction} · {plan.NameAr}" });
            }
        }

        ct.ThrowIfCancellationRequested();
        if (layouts.Count == 0)
        {
            ExceptionDispatchInfo.Throw(firstFailure!);
        }

        // Stable ordering keeps the current paper and the planner's strategy order on exact ties.
        var ranked = layouts.OrderBy(layout => layout.Sheets.Length)
            .ThenByDescending(layout => layout.LargestFreeAreaMm2).ToImmutableArray();
        SmartPrintSaving? saving = FindSaving(ranked[0].Sheets.Length);
        ct.ThrowIfCancellationRequested();
        return new SmartPrintComparisonResult(ranked, saving);

        ImmutableArray<SmartPrintLayout> TryPlan(SmartPrintPaper paper, SmartPrintSettings options, int limit)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!Enum.IsDefined(paper.Orientation))
                {
                    throw new ArgumentException("اتجاه الورقة غير صالح.");
                }

                var sheet = page with { WidthMm = paper.WidthMm, HeightMm = paper.HeightMm };
                return SmartPrintPlanner.Plan(sheet, items, paper.PrintableArea, options, limit, ct);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // A calibration or fit failure in one direction need not invalidate the other.
                firstFailure ??= ex;
                return [];
            }
        }

        SmartPrintSaving? FindSaving(int best)
        {
            if (best == 1 || settings.GapMm == 0) { return null; }

            // Even at zero gap the frames (and mandatory trim clearance) must fit.
            double extra = settings.TrimMarks ? 4 : 0;
            double area = items.Sum(i => (i.WidthMm + extra) * (i.HeightMm + extra) * i.Copies);
            var candidates = papers.Where(p => UsableArea(p, settings.MarginMm) * (best - 1) >= area - 1e-7).ToArray();
            if (candidates.Length == 0) { return null; }

            // Prefer the smallest change that saves paper. At most four probes per direction.
            for (int step = 1; step <= 4; step++)
            {
                double gap = Math.Max(0, settings.GapMm - step * 0.5);
                var options = settings with { GapMm = gap };
                int count = best;
                foreach (SmartPrintPaper paper in candidates)
                {
                    var plans = TryPlan(paper, options, count - 1);
                    if (plans.IsEmpty) { continue; }
                    count = plans[0].Sheets.Length;
                    if (count == 1) { break; }
                }

                if (count < best) { return new SmartPrintSaving(gap, count); }
                if (gap == 0) { break; }
            }

            return null;
        }
    }

    private static bool CanChangePaper(PageModel page, IReadOnlyList<SmartPrintItem> items, CancellationToken ct)
    {
        // Leave invalid orders to the planner, without scanning an unbounded list first.
        if (items is null || items is ImmutableArray<SmartPrintItem> { IsDefault: true } ||
            items.Count is < 1 or > SmartPrintPlanner.MaxCopies || page.Nodes.IsDefaultOrEmpty)
        {
            return false;
        }

        var selected = new HashSet<NodeId>();
        foreach (SmartPrintItem item in items)
        {
            ct.ThrowIfCancellationRequested();
            if (item is null || item.Pinned) { return false; }
            selected.Add(item.SourceId);
        }

        foreach (SceneNode node in page.Nodes)
        {
            ct.ThrowIfCancellationRequested();
            if (node is ImageNode { IsLocked: true } && selected.Contains(node.Id)) { return false; }
        }

        return true;
    }

    private static double UsableArea(SmartPrintPaper paper, double margin)
    {
        RectMm rect = paper.PrintableArea;
        double width = Math.Min(rect.Right, paper.WidthMm - margin) - Math.Max(rect.X, margin);
        double height = Math.Min(rect.Bottom, paper.HeightMm - margin) - Math.Max(rect.Y, margin);
        return Math.Max(0, width) * Math.Max(0, height);
    }
}
