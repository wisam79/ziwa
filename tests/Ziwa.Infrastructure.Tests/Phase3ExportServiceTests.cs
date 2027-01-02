using System.Collections.Immutable;
using System.Text;
using ImageMagick;
using Xunit;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Pages;
using Ziwa.Application.Printing;
using Ziwa.Application.Services;
using Ziwa.Application.Workspace;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;
using Ziwa.Infrastructure.Export;
using Ziwa.Infrastructure.IO;
using Ziwa.Infrastructure.Printing;
using Ziwa.Rendering;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;
using Ziwa.Rendering.Typography;

namespace Ziwa.Infrastructure.Tests;

public sealed class Phase3ExportServiceTests
{
    [Theory]
    [InlineData(0.0, true)]
    [InlineData(2.5, true)]
    [InlineData(2.5, false)]
    public async Task CutContourOffsetMm_MovesOnlyEnabledContoursInPngJpegAndCmykTiff(double offsetMm, bool enabled)
    {
        using var assets = new AssetStore();
        using var fonts = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fonts);
        using var renderer = new SceneRenderer(assets, shaper, new TextOnCurveRenderer(fonts, shaper));
        var workspace = new WorkspaceDocumentService(CreateContourDocument(offsetMm));
        var service = new PageExportService(workspace, new PngJpegExporter(renderer), new AtomicFileWriter(),
            cmykTiffExporter: new CmykTiffExporter(renderer));

        const double dpi = 254.0; // 10 px/mm
        string directory = Directory.CreateTempSubdirectory("ziwa-contour-").FullName;
        try
        {
            foreach (string extension in new[] { "png", "jpg", "tiff" })
            {
                string path = Path.Combine(directory, $"sheet.{extension}");
                bool cmyk = extension == "tiff";
                if (cmyk)
                {
                    await service.ExportActivePageCmykTiffAsync(path, dpi, includeCutContour: enabled);
                }
                else
                {
                    await service.ExportPagesRasterAsync(path, dpi, asJpeg: extension == "jpg", includeCutContour: enabled);
                }

                using var image = new MagickImage(path);
                Assert.Equal(300u, image.Width);
                Assert.Equal(200u, image.Height);
                using var pixels = image.GetPixels();
                bool HasContour(int x) => Enumerable.Range(x - 2, 5).Any(column =>
                {
                    // The magenta hairline raises M in CMYK and lowers G in RGB on white.
                    byte channel = pixels.GetPixel(column, 100).GetChannel(1);
                    return cmyk ? channel > 50 : channel < 205;
                });

                Assert.Equal(enabled && offsetMm == 0.0, HasContour(100));
                Assert.Equal(enabled && offsetMm == 2.5, HasContour(75));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(0.0, true)]
    [InlineData(2.5, true)]
    [InlineData(2.5, false)]
    public async Task CutContourOffsetMm_VirtualSpoolerRendersDocumentOffsetInGdiBuffer(double offsetMm, bool enabled)
    {
        using var assets = new AssetStore();
        using var fonts = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fonts);
        using var renderer = new SceneRenderer(assets, shaper, new TextOnCurveRenderer(fonts, shaper));
        var capture = new CapturingRasterizer(new SkiaPrintPageRasterizer(renderer));
        var spooler = new FallbackPrintSpooler(capture);
        var ticket = new DirectPrintJobTicket(FallbackPrintSpooler.VirtualPrinterName, "Sheet", IncludeCutContour: enabled);
        await spooler.PrintDocumentAsync(CreateContourDocument(offsetMm), ticket);

        PrintRasterBuffer buffer = Assert.IsType<PrintRasterBuffer>(capture.Buffer);
        int dpi = spooler.QueryCapabilities(ticket.PrinterName).DpiX;
        bool HasContour(double xMm) => Enumerable.Range(DomainMath.MmToPixelsRounded(xMm, dpi) - 2, 5)
            .Any(x => buffer.BgraTopDownBytes[(((buffer.HeightPx / 2) * buffer.WidthPx + x) * 4) + 1] < 205);
        Assert.Equal(enabled && offsetMm == 0.0, HasContour(10.0));
        Assert.Equal(enabled && offsetMm == 2.5, HasContour(7.5));
    }

    private static ZiwaDocument CreateContourDocument(double offsetMm)
    {
        var shape = new ShapeNode(NodeId.New(), "Square", new RectMm(10, 5, 10, 10),
            ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.White));
        var page = new PageModel(PageId.New(), "Sheet", 30, 20, 0, 0, new SolidBackground(ColorRgba.White), [shape]);
        return QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.BusinessCardFront) with
        {
            Pages = [page],
            PrintSettings = new PrintTicketSpec(CutContourOffsetMm: offsetMm),
        };
    }

    private sealed class CapturingRasterizer(IPrintPageRasterizer inner) : IPrintPageRasterizer
    {
        public PrintRasterBuffer? Buffer { get; private set; }

        public PrintRasterBuffer RasterizePageForGdi(PageModel page, double dpiX, double dpiY, bool includeBleed,
            bool includeCropMarks, bool includeRegistrationMarks = false, bool includeCutContour = false,
            double cutContourOffsetMm = 0.0) =>
            Buffer = inner.RasterizePageForGdi(page, dpiX, dpiY, includeBleed, includeCropMarks,
                includeRegistrationMarks, includeCutContour, cutContourOffsetMm);
    }

    [Theory]
    [InlineData("conflict")]
    [InlineData("late-conflict")]
    [InlineData("cancel")]
    [InlineData("failure")]
    public async Task RasterBatch_LeavesNoPartialOutputAndNeverReplacesExistingFiles(string scenario)
    {
        using var assets = new AssetStore();
        using var fonts = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fonts);
        using var renderer = new SceneRenderer(assets, shaper, new TextOnCurveRenderer(fonts, shaper));
        var doc = MultiPageOperations.EnsureFrontAndBackPages(
            QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.BusinessCardFront));
        using var cancellation = new CancellationTokenSource();
        var root = Directory.CreateTempSubdirectory("ziwa-batch-");
        try
        {
            string pattern = Path.Combine(root.FullName, "order.jpg");
            string second = Path.Combine(root.FullName, "order-p2.jpg");
            if (scenario == "conflict") { File.WriteAllText(second, "previous"); }
            var writer = new InterceptingWriter(count =>
            {
                if (count != 2) { return; }
                if (scenario == "cancel") { cancellation.Cancel(); }
                if (scenario == "failure") { throw new IOException("Disk full"); }
                if (scenario == "late-conflict") { File.WriteAllText(second, "previous"); }
            });
            var service = new PageExportService(new WorkspaceDocumentService(doc), new PngJpegExporter(renderer), writer);
            Task Export() => service.ExportPagesRasterAsync(pattern, 150, asJpeg: true, cancellationToken: cancellation.Token);
            if (scenario == "cancel") { await Assert.ThrowsAnyAsync<OperationCanceledException>(Export); }
            else
            {
                var error = await Assert.ThrowsAnyAsync<IOException>(Export);
                if (scenario == "conflict")
                {
                    Assert.Contains("order-p2.jpg", error.Message);
                    Assert.Equal(0, writer.Count);
                }
            }

            if (scenario is "conflict" or "late-conflict")
            {
                Assert.Equal(second, Assert.Single(Directory.GetFileSystemEntries(root.FullName)));
                Assert.Equal("previous", File.ReadAllText(second));
            }
            else { Assert.Empty(Directory.GetFileSystemEntries(root.FullName)); }
        }
        finally { root.Delete(true); }
    }

    private sealed class InterceptingWriter(Action<int> beforeWrite) : IAtomicFileWriter
    {
        public int Count { get; private set; }
        public Task WriteBytesAtomicallyAsync(string destinationPath, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
        {
            beforeWrite(++Count);
            return new AtomicFileWriter().WriteBytesAtomicallyAsync(destinationPath, content, cancellationToken);
        }
    }

    [Fact]
    public async Task PageExportService_ExportsMultiPageRasterVectorPdfAndCmykTiffAtomically()
    {
        using var assetStore = new AssetStore();
        using var fontRegistry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fontRegistry);
        var curveRenderer = new TextOnCurveRenderer(fontRegistry, shaper);
        var renderer = new SceneRenderer(assetStore, shaper, curveRenderer);

        ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.BusinessCardFront);
        doc = MultiPageOperations.EnsureFrontAndBackPages(doc);

        var workspace = new WorkspaceDocumentService(doc);
        var atomicWriter = new AtomicFileWriter();
        var service = new PageExportService(
            workspace,
            new PngJpegExporter(renderer),
            atomicWriter,
            new VectorPdfExporter(renderer),
            new CmykTiffExporter(renderer));

        string tempDir = Path.Combine(Path.GetTempPath(), $"ziwa-p3-export-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // Multi-page numbered PNG export
            string rasterPattern = Path.Combine(tempDir, "card.png");
            ImmutableArray<ExportArtifactResult> rasterResults = await service.ExportPagesRasterAsync(
                rasterPattern,
                dpi: 300.0,
                pageRange: ExportPageRangeKind.AllPages,
                includeBleed: true,
                includeCropMarks: true);

            Assert.Equal(2, rasterResults.Length);
            Assert.All(rasterResults, r => Assert.True(File.Exists(r.FilePath)));
            Assert.Contains(rasterResults, r => r.FilePath.EndsWith("card-p1.png", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(rasterResults, r => r.FilePath.EndsWith("card-p2.png", StringComparison.OrdinalIgnoreCase));

            // Single-page output still uses the exact path confirmed by the picker.
            File.WriteAllText(rasterPattern, "old");
            var single = Assert.Single(await service.ExportPagesRasterAsync(rasterPattern, 150, ExportPageRangeKind.ActivePageOnly));
            Assert.Equal(rasterPattern, single.FilePath);
            Assert.Equal((byte)0x89, File.ReadAllBytes(rasterPattern)[0]);

            // Multi-page Vector PDF export
            string pdfPath = Path.Combine(tempDir, "card.pdf");
            ExportArtifactResult pdfResult = await service.ExportVectorPdfAsync(
                pdfPath,
                dpi: 300.0,
                pageRange: ExportPageRangeKind.AllPages,
                includeBleed: true,
                includeCropMarks: true,
                includeRegistrationMarks: true,
                includeCutContour: true);

            Assert.True(File.Exists(pdfResult.FilePath));
            byte[] pdfBytes = await File.ReadAllBytesAsync(pdfResult.FilePath);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdfBytes, 0, 5));

            // Active page CMYK TIFF export
            string tiffPath = Path.Combine(tempDir, "card-cmyk.tiff");
            ExportArtifactResult tiffResult = await service.ExportActivePageCmykTiffAsync(
                tiffPath,
                dpi: 300.0,
                profileKind: CmykProfileKind.CoatedFogra39,
                includeBleed: true,
                includeCropMarks: true);

            Assert.True(File.Exists(tiffResult.FilePath));
            byte[] tiffBytes = await File.ReadAllBytesAsync(tiffResult.FilePath);
            Assert.True(CmykTiffExporter.IsValidTiffHeader(tiffBytes));
            using var magick = new MagickImage(tiffBytes);
            Assert.Equal(ColorSpace.CMYK, magick.ColorSpace);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
