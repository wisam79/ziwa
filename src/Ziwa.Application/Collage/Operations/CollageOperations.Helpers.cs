using System.Collections.Immutable;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Collage;

public static partial class CollageOperations
{
    private static ZiwaDocument ApplyCustomCellsPreservingSlots(
        ZiwaDocument doc,
        CollageLayoutModel layout,
        CollageGridSpec nextSpec)
    {
        PageModel page = doc.ActivePage;
        ImmutableArray<RectMm> nextRects = PhysicalGridBuilder.BuildSlotRects(page.WidthMm, page.HeightMm, nextSpec);
        if (nextRects.Length != layout.Slots.Length)
        {
            return EnableOrUpdateCollageSpec(doc, nextSpec);
        }

        var nextSlots = ImmutableArray.CreateBuilder<CollageSlot>(layout.Slots.Length);
        for (int i = 0; i < layout.Slots.Length; i++)
        {
            nextSlots.Add(layout.Slots[i] with { Index = i, BoundsMm = nextRects[i] });
        }

        return ReplaceCollageLayout(doc, layout with { Spec = nextSpec, Slots = nextSlots.ToImmutable() });
    }

    private static int FindSlotIndex(ImmutableArray<CollageSlot> slots, SlotId slotId)
    {
        if (slots.IsDefaultOrEmpty)
        {
            return -1;
        }

        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].Id == slotId)
            {
                return i;
            }
        }

        return -1;
    }

    private static int ResolvePageIndex(ZiwaDocument doc, PageId? targetPageId)
    {
        if (targetPageId is not { IsEmpty: false } pid)
        {
            return doc.ActivePageIndex;
        }

        for (int i = 0; i < doc.Pages.Length; i++)
        {
            if (doc.Pages[i].Id == pid)
            {
                return i;
            }
        }

        return -1;
    }

    private static ZiwaDocument ReplaceCollageLayoutOnPage(ZiwaDocument doc, int pageIndex, CollageLayoutModel nextLayout)
    {
        PageModel nextPage = doc.Pages[pageIndex] with { CollageLayout = nextLayout };
        ImmutableArray<PageModel> nextPages = doc.Pages.SetItem(pageIndex, nextPage);
        return doc with { Pages = nextPages, UpdatedAtUtc = DateTimeOffset.UtcNow };
    }

    private static ZiwaDocument ReplaceCollageLayout(ZiwaDocument doc, CollageLayoutModel nextLayout)
    {
        PageModel nextPage = doc.ActivePage with { CollageLayout = nextLayout };
        return UpdateActivePage(doc, nextPage);
    }

    private static ZiwaDocument UpdateActivePage(ZiwaDocument doc, PageModel nextPage)
    {
        ImmutableArray<PageModel> nextPages = doc.Pages.SetItem(doc.ActivePageIndex, nextPage);
        return doc with { Pages = nextPages, UpdatedAtUtc = DateTimeOffset.UtcNow };
    }
}
