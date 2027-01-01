using System.Text;
using SkiaSharp;
using Xunit;
using Ziwa.Application.Printing;
using Ziwa.Application.Services;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;
using Ziwa.Infrastructure.Export;
using Ziwa.Infrastructure.IO;
using Ziwa.Infrastructure.Persistence;
using Ziwa.Rendering;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;
using Ziwa.Rendering.Typography;

namespace Ziwa.Infrastructure.Tests;

public sealed class SmartPrintSheetsPersistenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MarkedBatch_ExportsOnlyProductionPages_AndPlacesInkAtPhysicalTrimEdges(bool landscape)
    {
        using var assets = new AssetStore();
        using var fonts = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fonts);
        using var renderer = new SceneRenderer(assets, shaper, new TextOnCurveRenderer(fonts, shaper));
        AssetId id = assets.RegisterAsset(ProceduralEmblemRenderer.BuildEmblemPngBytes());
        var photo = new ImageNode(NodeId.New(), "صورة", new RectMm(0, 0, 40, 60), id, id, CropSpec.Identity);
        var page = new PageModel(PageId.New(), "الأصل", 60, 80, 0, 0, new SolidBackground(ColorRgba.Black), [photo]);
        var doc = SampleVerticalSliceFactory.CreateShowcaseDocument(id) with { Pages = [page], ActivePageIndex = 0 };
        var portraitPaper = new SmartPrintPaper(60, 80, new RectMm(0, 0, 60, 80), PrintOrientationKind.Portrait);
        var landscapePaper = new SmartPrintPaper(80, 60, new RectMm(0, 0, 80, 60), PrintOrientationKind.Landscape);
        var item = new SmartPrintItem(photo.Id, landscape ? 60 : 40, landscape ? 40 : 60, 2);
        SmartPrintLayout layout = SmartPrintComparison.Plan(page, [item], portraitPaper, landscapePaper,
            new SmartPrintSettings(MarginMm: 5, AllowRotation: false, TrimMarks: true), 2).Layouts[0];
        Assert.Equal(2, layout.Sheets.Length);
        var batch = new WorkspaceDocumentService(SmartPrintSheets.Insert(doc, layout, true));
        var exports = new PageExportService(batch, new PngJpegExporter(renderer), new AtomicFileWriter(), new VectorPdfExporter(renderer));
        string directory = Directory.CreateTempSubdirectory("ziwa-smart-sheets-").FullName;
        try
        {
            var files = await exports.ExportPagesRasterAsync(Path.Combine(directory, "sheet.png"), 254,
                ExportPageRangeKind.SpecificPages, specificPageIndices: [1, 2]);
            Assert.Equal(2, files.Length);
            foreach (var file in files)
            {
                using var bitmap = SKBitmap.Decode(file.FilePath);
                Assert.Equal(landscape ? (800, 600) : (600, 800), (bitmap.Width, bitmap.Height));
                Assert.Equal(SKColors.White, bitmap.GetPixel(0, 0));
                // 10 px per mm. The image begins at 5 mm margin + 2 mm mark clearance.
                Assert.Contains(Enumerable.Range(68, 5), x => bitmap.GetPixel(x, 60).Red < 200);
                Assert.Contains(Enumerable.Range(68, 5), y => bitmap.GetPixel(60, y).Red < 200);
                Assert.Equal(SKColors.White, bitmap.GetPixel(60, 60));
            }

            var pdf = await exports.ExportVectorPdfAsync(Path.Combine(directory, "sheets.pdf"), 300,
                ExportPageRangeKind.SpecificPages, specificPageIndices: [1, 2]);
            string data = Encoding.ASCII.GetString(await File.ReadAllBytesAsync(pdf.FilePath));
            Assert.StartsWith("%PDF-", data);
            Assert.Contains("/Count 2", data);
            string mediaBox = data.Split("/MediaBox")[1].Split('[')[1].Split(']')[0];
            var points = mediaBox.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            Assert.Equal(4, points.Length);
            Assert.Equal(landscape, points[2] > points[3]);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task MarkedSheet_RoundTripsAsOrdinaryNodesWithSharedPhotoAssets()
    {
        using var assets = new AssetStore();
        AssetId original = assets.RegisterAsset(ProceduralEmblemRenderer.BuildEmblemPngBytes());
        ZiwaDocument sample = SampleVerticalSliceFactory.CreateShowcaseDocument(original);
        var photo = sample.ActivePage.Nodes.OfType<ImageNode>().First() with
        {
            Crop = new CropSpec(1.3, -0.1, 0.2),
            FlipVertical = true
        };
        PageModel source = sample.ActivePage with { Nodes = [photo], CollageLayout = null };
        var document = sample with { Pages = [source], ActivePageIndex = 0 };
        var placement = new SmartPrintPlacement(photo.Id, new RectMm(-8, 12, 50, 30), 90, true);
        var layout = new SmartPrintLayout("اختبار", [[placement]], 0, 0);
        ZiwaDocument result = SmartPrintSheets.Insert(document, layout, true);
        Assert.True(SchemaValidator.ValidateDocument(result).IsValid);

        var snapshot = new RenderingProjectAssetStore(assets).Capture(result);
        Assert.Single(snapshot.Assets);
        var store = new ZiwaProjectStore(new AtomicFileWriter());
        string path = Path.Combine(Path.GetTempPath(), $"smart-print-{Guid.NewGuid():N}.ziwa");
        try
        {
            await store.SaveAsync(path, snapshot);
            var loaded = await store.LoadAsync(path);

            Assert.Single(loaded.Assets);
            Assert.True(SchemaValidator.ValidateDocument(loaded.Document).IsValid);
            Assert.Equal(1, loaded.Document.ActivePageIndex);
            PageModel sheet = loaded.Document.ActivePage;
            Assert.Equal(result.ActivePage.Id, sheet.Id);
            Assert.Null(sheet.CollageLayout);
            Assert.Equal(result.ActivePage.Nodes.ToArray(), sheet.Nodes.ToArray());
            var clone = Assert.IsType<ImageNode>(sheet.Nodes[0]);
            Assert.Equal(original, clone.OriginalAssetId);
            Assert.Equal(placement.BoundsMm, clone.BoundsMm);
            Assert.True(clone.IsLocked);
            Assert.Equal(8, sheet.Nodes.OfType<ShapeNode>().Count());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
