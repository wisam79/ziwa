using Xunit;
using Ziwa.Application.Pages;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Tests;

public sealed class WorkspaceModeSeparationTests
{
    [Fact]
    public void AddCollagePageAndAddBlankPage_KeepIndependentModesPerPage()
    {
        var initialPage = new PageModel(
            Id: PageId.New(),
            Name: "صفحة 1",
            WidthMm: 210,
            HeightMm: 297,
            BleedMm: 3,
            SafeMarginMm: 5,
            Background: new SolidBackground(ColorRgba.White),
            Nodes: [],
            CollageLayout: null);
        var doc = new ZiwaDocument(
            DocumentId.New(),
            1,
            "مشروع مختلط",
            EditorWorkflow.Freeform,
            [initialPage],
            0,
            new PrintTicketSpec(),
            DateTimeOffset.UtcNow);

        ZiwaDocument withCollage = MultiPageOperations.AddCollagePage(doc, CollagePresets.IdOfficial40x60);
        Assert.Equal(2, withCollage.Pages.Length);
        Assert.Equal(1, withCollage.ActivePageIndex);
        Assert.Equal(EditorWorkflow.Collage, withCollage.Mode);
        Assert.Null(withCollage.Pages[0].CollageLayout);
        Assert.NotNull(withCollage.Pages[1].CollageLayout);
        Assert.Equal("كولاج 2", withCollage.Pages[1].Name);
        Assert.Equal(210, withCollage.Pages[1].WidthMm);
        Assert.Equal(297, withCollage.Pages[1].HeightMm);

        ZiwaDocument withThirdBlank = MultiPageOperations.AddBlankPage(withCollage);
        Assert.Equal(3, withThirdBlank.Pages.Length);
        Assert.Equal(2, withThirdBlank.ActivePageIndex);
        Assert.Null(withThirdBlank.Pages[0].CollageLayout);
        Assert.NotNull(withThirdBlank.Pages[1].CollageLayout);
        Assert.Null(withThirdBlank.Pages[2].CollageLayout);
    }

    [Fact]
    public void AddCollagePage_RespectsCustomName()
    {
        var initialPage = new PageModel(
            Id: PageId.New(),
            Name: "صفحة 1",
            WidthMm: 210,
            HeightMm: 297,
            BleedMm: 3,
            SafeMarginMm: 5,
            Background: new SolidBackground(ColorRgba.White),
            Nodes: [],
            CollageLayout: null);
        var doc = new ZiwaDocument(
            DocumentId.New(),
            1,
            "اختبار",
            EditorWorkflow.Freeform,
            [initialPage],
            0,
            new PrintTicketSpec(),
            DateTimeOffset.UtcNow);
        ZiwaDocument next = MultiPageOperations.AddCollagePage(doc, CollagePresets.IdOfficial40x60, "شيت هوية");

        Assert.Equal("شيت هوية", next.ActivePage.Name);
        Assert.NotNull(next.ActivePage.CollageLayout);
        Assert.Empty(next.ActivePage.Nodes);
    }
}
