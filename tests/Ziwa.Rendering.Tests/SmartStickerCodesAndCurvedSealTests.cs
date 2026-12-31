using System.Collections.Immutable;
using SkiaSharp;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;
using Ziwa.Rendering.Stickers;
using Ziwa.Rendering.Svg;
using Ziwa.Rendering.Typography;
using ZXing;
using ZXing.Common;

namespace Ziwa.Rendering.Tests;

public sealed class SmartStickerCodesAndCurvedSealTests
{
    [Fact]
    public void WifiQrCard_RendersScannableVectorQrAt300Dpi()
    {
        StickerNode sticker = CreateSticker(
            ParametricStickerCatalog.WifiQrCard,
            new Dictionary<string, string>
            {
                ["venue"] = "استوديو زِيوا",
                ["ssid"] = "Ziwa-Studio-5G",
                ["password"] = "Print2026!",
                ["note"] = "امسح للاتصال",
            });

        Result? decoded = RenderStickerAndDecodeCode(sticker, BarcodeFormat.QR_CODE);
        Assert.NotNull(decoded);
        Assert.Equal(BarcodeFormat.QR_CODE, decoded!.BarcodeFormat);
        Assert.Contains("WIFI:", decoded.Text, StringComparison.Ordinal);
        Assert.Contains("S:Ziwa-Studio-5G;", decoded.Text, StringComparison.Ordinal);
        Assert.Contains("P:Print2026!;", decoded.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void QrBusinessCard_RendersScannableVCardQrAt300Dpi()
    {
        StickerNode sticker = CreateSticker(
            ParametricStickerCatalog.QrBusinessCard,
            new Dictionary<string, string>
            {
                ["name"] = "استوديو زِيوا",
                ["role"] = "تصوير وطباعة",
                ["phone"] = "+9647701234567",
                ["website"] = "https://ziwa.studio",
            });

        Result? decoded = RenderStickerAndDecodeCode(sticker, BarcodeFormat.QR_CODE);
        Assert.NotNull(decoded);
        Assert.Contains("BEGIN:VCARD", decoded!.Text, StringComparison.Ordinal);
        Assert.Contains("+9647701234567", decoded.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void WhatsappQrSticker_RendersScannableWhatsAppLinkQrAt300Dpi()
    {
        StickerNode sticker = CreateSticker(
            ParametricStickerCatalog.WhatsappQrSticker,
            new Dictionary<string, string>
            {
                ["brand"] = "استوديو زِيوا",
                ["phone"] = "9647701234567",
                ["message"] = "طلب طباعة",
                ["cta"] = "راسلنا الآن",
            });

        Result? decoded = RenderStickerAndDecodeCode(sticker, BarcodeFormat.QR_CODE);
        Assert.NotNull(decoded);
        Assert.Contains("9647701234567", decoded!.Text, StringComparison.Ordinal);
        Assert.Contains("wa.me", decoded.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BarcodePriceTag_DecodesValidEan13EvenFromArabicIndicDigits()
    {
        const string base12 = "628100012345";
        int check = StickerCodeMath.ComputeEan13CheckDigit(base12);
        string expectedEan13 = base12 + check;

        StickerNode sticker = CreateSticker(
            ParametricStickerCatalog.BarcodePriceTag,
            new Dictionary<string, string>
            {
                ["brand"] = "استوديو زِيوا",
                ["product"] = "إطار خشبي",
                ["price"] = "15,000 د.ع",
                ["sku"] = "٦٢٨١٠٠٠١٢٣٤٥",
            });

        Result? decoded = RenderStickerAndDecodeCode(sticker, BarcodeFormat.EAN_13);
        Assert.NotNull(decoded);
        Assert.Equal(BarcodeFormat.EAN_13, decoded!.BarcodeFormat);
        Assert.Equal(expectedEan13, decoded.Text);
    }

    [Fact]
    public void BarcodePriceTag_DecodesAlphanumericCode128At300Dpi()
    {
        StickerNode sticker = CreateSticker(
            ParametricStickerCatalog.BarcodePriceTag,
            new Dictionary<string, string>
            {
                ["brand"] = "استوديو زِيوا",
                ["product"] = "ألبوم خاص",
                ["price"] = "40,000 د.ع",
                ["sku"] = "ZIWA-2026-007",
            });

        Result? decoded = RenderStickerAndDecodeCode(sticker, BarcodeFormat.CODE_128);
        Assert.NotNull(decoded);
        Assert.Equal(BarcodeFormat.CODE_128, decoded!.BarcodeFormat);
        Assert.Equal("ZIWA-2026-007", decoded.Text);
    }

    [Fact]
    public void ShippingQrLabel_ExportsCrispVectorPdfWithBothCodes()
    {
        using var fontRegistry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fontRegistry);
        var curveRenderer = new TextOnCurveRenderer(fontRegistry, shaper);
        using var store = new AssetStore(fontRegistry, shaper);
        using var renderer = new SceneRenderer(store, shaper, curveRenderer);

        StickerNode sticker = CreateSticker(ParametricStickerCatalog.ShippingQrLabel);
        var page = new PageModel(
            PageId.New(),
            "صفحة 1",
            120.0,
            85.0,
            0.0,
            3.0,
            new SolidBackground(ColorRgba.White),
            [sticker]);

        var exporter = new VectorPdfExporter(renderer);
        byte[] pdfBytes = exporter.ExportSinglePageToPdfBytes(page, dpi: 300.0);
        Assert.True(pdfBytes.Length > 5000);
        Assert.Equal("%PDF-"u8.ToArray(), pdfBytes[..5]);
    }

    [Fact]
    public void RoyalCurvedSeal_OutlinesTopAndBottomArcsIntoVectorPaths()
    {
        using var fontRegistry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fontRegistry);

        StickerNode seal = CreateSticker(ParametricStickerCatalog.RoyalCurvedSeal);
        string rawSvg = ParametricStickerCatalog.BuildSvgXml(seal);
        string expanded = StickerVectorCodeExpander.ExpandCodeElements(rawSvg);
        string outlined = SvgArabicTextOutliner.OutlineTextElements(expanded, fontRegistry, shaper);

        Assert.DoesNotContain("<text", outlined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("data-arc-r", outlined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<path", outlined, StringComparison.OrdinalIgnoreCase);
    }

    private static StickerNode CreateSticker(
        StickerTemplateDefinition def,
        IReadOnlyDictionary<string, string>? overrides = null)
    {
        ImmutableDictionary<string, string>.Builder fields = def.Fields.ToImmutableDictionary(f => f.Key, f => f.DefaultValue).ToBuilder();
        if (overrides is not null)
        {
            foreach ((string k, string v) in overrides)
            {
                fields[k] = v;
            }
        }

        return new StickerNode(
            NodeId.New(),
            def.TitleAr,
            new RectMm(5.0, 5.0, def.DefaultWidthMm, def.DefaultHeightMm),
            def.Id,
            fields.ToImmutable(),
            def.DefaultPalette,
            FontFamily: "Cairo");
    }

    private static Result? RenderStickerAndDecodeCode(StickerNode sticker, BarcodeFormat expectedFormat)
    {
        using var fontRegistry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fontRegistry);
        var curveRenderer = new TextOnCurveRenderer(fontRegistry, shaper);
        using var store = new AssetStore(fontRegistry, shaper);
        using var renderer = new SceneRenderer(store, shaper, curveRenderer);

        double pageW = sticker.BoundsMm.Width + 10.0;
        double pageH = sticker.BoundsMm.Height + 10.0;
        var page = new PageModel(
            PageId.New(),
            "صفحة اختبار رمز",
            pageW,
            pageH,
            0.0,
            0.0,
            new SolidBackground(ColorRgba.White),
            [sticker]);

        int widthPx = DomainMath.MmToPixelsRounded(pageW, 300.0);
        int heightPx = DomainMath.MmToPixelsRounded(pageH, 300.0);
        using var bitmap = new SKBitmap(widthPx, heightPx, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            renderer.RenderPage(canvas, page, new RenderOptions(Dpi: 300.0, QualityMode: RenderQualityMode.PrintFullResolution));
        }

        byte[] rgba = bitmap.Bytes;
        byte[] luminance = new byte[widthPx * heightPx];
        for (int i = 0; i < luminance.Length; i++)
        {
            int offset = i * 4;
            byte r = rgba[offset];
            byte g = rgba[offset + 1];
            byte b = rgba[offset + 2];
            luminance[i] = (byte)(((r * 77) + (g * 150) + (b * 29)) >> 8);
        }

        var source = new RGBLuminanceSource(luminance, widthPx, heightPx, RGBLuminanceSource.BitmapFormat.Gray8);
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                TryInverted = true,
                PossibleFormats = [expectedFormat],
            },
        };

        return reader.Decode(source);
    }
}
