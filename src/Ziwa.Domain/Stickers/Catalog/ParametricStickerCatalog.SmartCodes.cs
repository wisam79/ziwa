using System.Globalization;
using System.Xml.Linq;
using Ziwa.Domain.Models;

namespace Ziwa.Domain.Stickers;

public static partial class ParametricStickerCatalog
{
    private static bool TryBuildSmartStickerSvg(
        XNamespace svgNs,
        StickerTemplateDefinition def,
        StickerNode node,
        string fontFamily,
        string primary,
        string secondary,
        string accent,
        string onPrimary,
        string surface,
        string onSurface,
        out XElement? root)
    {
        string Field(string key, string fallback) =>
            node.Fields.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;

        switch (def.Id)
        {
            case "product-label":
                root = BuildProductLabelSvg(svgNs, fontFamily, primary, secondary, accent, onPrimary, surface, onSurface, Field);
                return true;

            case "qr-business-card":
                root = BuildQrBusinessCardSvg(svgNs, fontFamily, primary, secondary, accent, onPrimary, surface, onSurface, Field);
                return true;

            case "wifi-qr-card":
                root = BuildWifiQrCardSvg(svgNs, fontFamily, primary, secondary, accent, onPrimary, surface, onSurface, Field);
                return true;

            case "whatsapp-qr-sticker":
                root = BuildWhatsappQrStickerSvg(svgNs, fontFamily, primary, secondary, accent, onPrimary, surface, onSurface, Field);
                return true;

            case "barcode-price-tag":
                root = BuildBarcodePriceTagSvg(svgNs, fontFamily, primary, secondary, accent, onPrimary, surface, onSurface, Field);
                return true;

            case "shipping-qr-label":
                root = BuildShippingQrLabelSvg(svgNs, fontFamily, primary, secondary, accent, onPrimary, surface, onSurface, Field);
                return true;

            case "royal-curved-seal":
                root = BuildRoyalCurvedSealSvg(svgNs, fontFamily, primary, secondary, accent, onPrimary, surface, onSurface, Field);
                return true;

            default:
                root = null;
                return false;
        }
    }

    private static XElement BuildProductLabelSvg(
        XNamespace ns, string fontFamily, string primary, string secondary, string accent,
        string onPrimary, string surface, string onSurface, Func<string, string, string> field) =>
        new(
            ns + "svg",
            new XAttribute("xmlns", ns.NamespaceName),
            new XAttribute("viewBox", "0 0 320 200"),
            new XElement(ns + "rect", new XAttribute("x", "4"), new XAttribute("y", "4"), new XAttribute("width", "312"), new XAttribute("height", "192"), new XAttribute("rx", "16"), new XAttribute("fill", surface), new XAttribute("stroke", primary), new XAttribute("stroke-width", "4")),
            new XElement(ns + "rect", new XAttribute("x", "14"), new XAttribute("y", "14"), new XAttribute("width", "292"), new XAttribute("height", "36"), new XAttribute("rx", "10"), new XAttribute("fill", primary)),
            new XElement(ns + "rect", new XAttribute("x", "74"), new XAttribute("y", "94"), new XAttribute("width", "172"), new XAttribute("height", "34"), new XAttribute("rx", "17"), new XAttribute("fill", secondary), new XAttribute("stroke", accent), new XAttribute("stroke-width", "2")),
            CreateBarcodePlaceholder(ns, 22, 138, 152, 48, primary, field("sku", "6281000123454"), fontFamily, "auto", humanReadable: true),
            CreateText(ns, 160, 38, 16, onPrimary, field("brand", "استوديو زِيوا"), fontFamily, bold: true, maxWidth: 264),
            CreateText(ns, 160, 78, 19, onSurface, field("product", "ألبوم طباعة فاخرة"), fontFamily, bold: true, maxWidth: 272),
            CreateText(ns, 160, 117, 16, onPrimary, field("price", "25,000 د.ع"), fontFamily, bold: true, maxWidth: 152),
            CreateText(ns, 240, 166, 12, onSurface, field("note", "صُنع بعناية · 2026"), fontFamily, maxWidth: 120));

    private static XElement BuildQrBusinessCardSvg(
        XNamespace ns, string fontFamily, string primary, string secondary, string accent,
        string onPrimary, string surface, string onSurface, Func<string, string, string> field)
    {
        string name = field("name", "استوديو زِيوا");
        string role = field("role", "تصوير وطباعة احترافية");
        string phone = field("phone", "+9647700000000");
        string website = field("website", "https://ziwa.studio");

        return new XElement(
            ns + "svg",
            new XAttribute("xmlns", ns.NamespaceName),
            new XAttribute("viewBox", "0 0 360 220"),
            new XElement(ns + "rect", new XAttribute("x", "0"), new XAttribute("y", "0"), new XAttribute("width", "360"), new XAttribute("height", "220"), new XAttribute("rx", "14"), new XAttribute("fill", surface), new XAttribute("stroke", secondary), new XAttribute("stroke-width", "2.5")),
            new XElement(ns + "rect", new XAttribute("x", "0"), new XAttribute("y", "0"), new XAttribute("width", "360"), new XAttribute("height", "58"), new XAttribute("rx", "14"), new XAttribute("fill", primary)),
            new XElement(ns + "rect", new XAttribute("x", "0"), new XAttribute("y", "40"), new XAttribute("width", "360"), new XAttribute("height", "18"), new XAttribute("fill", primary)),
            new XElement(ns + "rect", new XAttribute("x", "0"), new XAttribute("y", "58"), new XAttribute("width", "360"), new XAttribute("height", "5"), new XAttribute("fill", accent)),
            new XElement(
                ns + "rect",
                new XAttribute("x", "18"),
                new XAttribute("y", "78"),
                new XAttribute("width", "124"),
                new XAttribute("height", "124"),
                new XAttribute("rx", "10"),
                new XAttribute("fill", "#FFFFFF"),
                new XAttribute("stroke", accent),
                new XAttribute("stroke-width", "2"),
                new XAttribute("data-ziwa-code", "qr"),
                new XAttribute("data-code-kind", "vcard"),
                new XAttribute("data-code-fg", primary),
                new XAttribute("data-vcard-name", name),
                new XAttribute("data-vcard-org", role),
                new XAttribute("data-vcard-phone", phone),
                new XAttribute("data-vcard-url", website)),
            new XElement(ns + "rect", new XAttribute("x", "160"), new XAttribute("y", "134"), new XAttribute("width", "180"), new XAttribute("height", "2"), new XAttribute("rx", "1"), new XAttribute("fill", accent)),
            CreateText(ns, 180, 38, 22, onPrimary, name, fontFamily, bold: true, maxWidth: 320),
            CreateText(ns, 250, 112, 16, onSurface, role, fontFamily, bold: true, maxWidth: 184),
            CreateText(ns, 250, 162, 15, onSurface, phone, fontFamily, bold: true, maxWidth: 182),
            CreateText(ns, 250, 188, 12.5, primary, website, fontFamily, maxWidth: 182));
    }

    private static XElement BuildWifiQrCardSvg(
        XNamespace ns, string fontFamily, string primary, string secondary, string accent,
        string onPrimary, string surface, string onSurface, Func<string, string, string> field)
    {
        string venue = field("venue", "استوديو زِيوا");
        string ssid = field("ssid", "Ziwa-Guest");
        string password = field("password", "Ziwa2026!");
        string note = field("note", "امسح الرمز للاتصال الفوري");

        return new XElement(
            ns + "svg",
            new XAttribute("xmlns", ns.NamespaceName),
            new XAttribute("viewBox", "0 0 360 240"),
            new XElement(ns + "rect", new XAttribute("x", "4"), new XAttribute("y", "4"), new XAttribute("width", "352"), new XAttribute("height", "232"), new XAttribute("rx", "18"), new XAttribute("fill", surface), new XAttribute("stroke", primary), new XAttribute("stroke-width", "4")),
            new XElement(ns + "rect", new XAttribute("x", "14"), new XAttribute("y", "14"), new XAttribute("width", "332"), new XAttribute("height", "44"), new XAttribute("rx", "12"), new XAttribute("fill", primary)),
            new XElement(
                ns + "rect",
                new XAttribute("x", "22"),
                new XAttribute("y", "74"),
                new XAttribute("width", "144"),
                new XAttribute("height", "144"),
                new XAttribute("rx", "12"),
                new XAttribute("fill", "#FFFFFF"),
                new XAttribute("stroke", secondary),
                new XAttribute("stroke-width", "2"),
                new XAttribute("data-ziwa-code", "qr"),
                new XAttribute("data-code-kind", "wifi"),
                new XAttribute("data-code-fg", primary),
                new XAttribute("data-wifi-ssid", ssid),
                new XAttribute("data-wifi-pass", password)),
            new XElement(ns + "rect", new XAttribute("x", "182"), new XAttribute("y", "82"), new XAttribute("width", "158"), new XAttribute("height", "44"), new XAttribute("rx", "10"), new XAttribute("fill", secondary)),
            new XElement(ns + "rect", new XAttribute("x", "182"), new XAttribute("y", "136"), new XAttribute("width", "158"), new XAttribute("height", "44"), new XAttribute("rx", "10"), new XAttribute("fill", surface), new XAttribute("stroke", accent), new XAttribute("stroke-width", "2")),
            CreateText(ns, 180, 42, 19, onPrimary, $"Wi-Fi · {venue}", fontFamily, bold: true, maxWidth: 304),
            CreateText(ns, 261, 99, 10.5, onPrimary, "الشبكة / SSID", fontFamily, maxWidth: 140),
            CreateText(ns, 261, 118, 14.5, onPrimary, ssid, fontFamily, bold: true, maxWidth: 144),
            CreateText(ns, 261, 153, 10.5, onSurface, "كلمة المرور", fontFamily, maxWidth: 140),
            CreateText(ns, 261, 172, 14.5, onSurface, password, fontFamily, bold: true, maxWidth: 144),
            CreateText(ns, 261, 206, 12, primary, note, fontFamily, bold: true, maxWidth: 158));
    }

    private static XElement BuildWhatsappQrStickerSvg(
        XNamespace ns, string fontFamily, string primary, string secondary, string accent,
        string onPrimary, string surface, string onSurface, Func<string, string, string> field)
    {
        string brand = field("brand", "استوديو زِيوا");
        string phone = field("phone", "9647700000000");
        string message = field("message", "مرحباً، أرغب بالاستفسار عن الطباعة");
        string cta = field("cta", "تواصل عبر واتساب");

        return new XElement(
            ns + "svg",
            new XAttribute("xmlns", ns.NamespaceName),
            new XAttribute("viewBox", "0 0 260 260"),
            new XElement(ns + "rect", new XAttribute("x", "5"), new XAttribute("y", "5"), new XAttribute("width", "250"), new XAttribute("height", "250"), new XAttribute("rx", "26"), new XAttribute("fill", primary), new XAttribute("stroke", secondary), new XAttribute("stroke-width", "4")),
            new XElement(ns + "rect", new XAttribute("x", "16"), new XAttribute("y", "16"), new XAttribute("width", "228"), new XAttribute("height", "228"), new XAttribute("rx", "18"), new XAttribute("fill", "none"), new XAttribute("stroke", accent), new XAttribute("stroke-width", "2")),
            new XElement(
                ns + "rect",
                new XAttribute("x", "55"),
                new XAttribute("y", "58"),
                new XAttribute("width", "150"),
                new XAttribute("height", "150"),
                new XAttribute("rx", "14"),
                new XAttribute("fill", "#FFFFFF"),
                new XAttribute("stroke", accent),
                new XAttribute("stroke-width", "2.5"),
                new XAttribute("data-ziwa-code", "qr"),
                new XAttribute("data-code-kind", "whatsapp"),
                new XAttribute("data-code-fg", primary),
                new XAttribute("data-wa-phone", phone),
                new XAttribute("data-wa-msg", message)),
            new XElement(ns + "rect", new XAttribute("x", "36"), new XAttribute("y", "216"), new XAttribute("width", "188"), new XAttribute("height", "26"), new XAttribute("rx", "13"), new XAttribute("fill", surface)),
            CreateText(ns, 130, 44, 18, onPrimary, brand, fontFamily, bold: true, maxWidth: 204),
            CreateText(ns, 130, 234, 13, onSurface, cta, fontFamily, bold: true, maxWidth: 168));
    }

    private static XElement BuildBarcodePriceTagSvg(
        XNamespace ns, string fontFamily, string primary, string secondary, string accent,
        string onPrimary, string surface, string onSurface, Func<string, string, string> field) =>
        new(
            ns + "svg",
            new XAttribute("xmlns", ns.NamespaceName),
            new XAttribute("viewBox", "0 0 280 160"),
            new XElement(ns + "rect", new XAttribute("x", "4"), new XAttribute("y", "4"), new XAttribute("width", "272"), new XAttribute("height", "152"), new XAttribute("rx", "12"), new XAttribute("fill", surface), new XAttribute("stroke", primary), new XAttribute("stroke-width", "3.5")),
            new XElement(ns + "rect", new XAttribute("x", "12"), new XAttribute("y", "12"), new XAttribute("width", "256"), new XAttribute("height", "32"), new XAttribute("rx", "8"), new XAttribute("fill", primary)),
            new XElement(ns + "rect", new XAttribute("x", "18"), new XAttribute("y", "52"), new XAttribute("width", "110"), new XAttribute("height", "34"), new XAttribute("rx", "10"), new XAttribute("fill", secondary), new XAttribute("stroke", accent), new XAttribute("stroke-width", "2")),
            CreateBarcodePlaceholder(ns, 18, 94, 244, 54, primary, field("sku", "6281000123454"), fontFamily, "auto", humanReadable: true),
            CreateText(ns, 140, 34, 14.5, onPrimary, field("brand", "استوديو زِيوا"), fontFamily, bold: true, maxWidth: 236),
            CreateText(ns, 200, 74, 15.5, onSurface, field("product", "إطار خشبي 20×30"), fontFamily, bold: true, maxWidth: 126),
            CreateText(ns, 73, 75, 16, onPrimary, field("price", "15,000 د.ع"), fontFamily, bold: true, maxWidth: 96));

    private static XElement BuildShippingQrLabelSvg(
        XNamespace ns, string fontFamily, string primary, string secondary, string accent,
        string onPrimary, string surface, string onSurface, Func<string, string, string> field)
    {
        string tracking = field("tracking", "ZIWA-2026-0001");
        string url = field("url", "https://ziwa.studio/track/0001");

        return new XElement(
            ns + "svg",
            new XAttribute("xmlns", ns.NamespaceName),
            new XAttribute("viewBox", "0 0 400 260"),
            new XElement(ns + "rect", new XAttribute("x", "4"), new XAttribute("y", "4"), new XAttribute("width", "392"), new XAttribute("height", "252"), new XAttribute("rx", "12"), new XAttribute("fill", surface), new XAttribute("stroke", primary), new XAttribute("stroke-width", "4")),
            new XElement(ns + "rect", new XAttribute("x", "4"), new XAttribute("y", "4"), new XAttribute("width", "392"), new XAttribute("height", "44"), new XAttribute("rx", "10"), new XAttribute("fill", primary)),
            new XElement(ns + "rect", new XAttribute("x", "4"), new XAttribute("y", "34"), new XAttribute("width", "392"), new XAttribute("height", "14"), new XAttribute("fill", primary)),
            new XElement(ns + "line", new XAttribute("x1", "16"), new XAttribute("y1", "170"), new XAttribute("x2", "384"), new XAttribute("y2", "170"), new XAttribute("stroke", secondary), new XAttribute("stroke-width", "2")),
            new XElement(
                ns + "rect",
                new XAttribute("x", "18"),
                new XAttribute("y", "60"),
                new XAttribute("width", "98"),
                new XAttribute("height", "98"),
                new XAttribute("rx", "8"),
                new XAttribute("fill", "#FFFFFF"),
                new XAttribute("stroke", accent),
                new XAttribute("stroke-width", "1.8"),
                new XAttribute("data-ziwa-code", "qr"),
                new XAttribute("data-code-kind", "url"),
                new XAttribute("data-code-fg", primary),
                new XAttribute("data-code-value", url)),
            new XElement(ns + "rect", new XAttribute("x", "130"), new XAttribute("y", "130"), new XAttribute("width", "252"), new XAttribute("height", "28"), new XAttribute("rx", "7"), new XAttribute("fill", secondary)),
            CreateBarcodePlaceholder(ns, 20, 180, 360, 66, primary, tracking, fontFamily, "code128", humanReadable: true),
            CreateText(ns, 200, 33, 17, onPrimary, field("sender", "استوديو زِيوا — بغداد"), fontFamily, bold: true, maxWidth: 360),
            CreateText(ns, 256, 86, 12, onSurface, "إلى / المُستلِم", fontFamily, maxWidth: 236),
            CreateText(ns, 256, 114, 18, onSurface, field("recipient", "عميل التوصيل السريع"), fontFamily, bold: true, maxWidth: 244),
            CreateText(ns, 256, 149, 13.5, onPrimary, field("cod", "الدفع عند الاستلام"), fontFamily, bold: true, maxWidth: 236));
    }

    private static XElement BuildRoyalCurvedSealSvg(
        XNamespace ns, string fontFamily, string primary, string secondary, string accent,
        string onPrimary, string surface, string onSurface, Func<string, string, string> field) =>
        new(
            ns + "svg",
            new XAttribute("xmlns", ns.NamespaceName),
            new XAttribute("viewBox", "0 0 200 200"),
            new XElement(ns + "circle", new XAttribute("cx", "100"), new XAttribute("cy", "100"), new XAttribute("r", "94"), new XAttribute("fill", surface), new XAttribute("stroke", primary), new XAttribute("stroke-width", "6")),
            new XElement(ns + "circle", new XAttribute("cx", "100"), new XAttribute("cy", "100"), new XAttribute("r", "86"), new XAttribute("fill", "none"), new XAttribute("stroke", accent), new XAttribute("stroke-width", "1.8")),
            new XElement(ns + "circle", new XAttribute("cx", "100"), new XAttribute("cy", "100"), new XAttribute("r", "56"), new XAttribute("fill", primary), new XAttribute("stroke", secondary), new XAttribute("stroke-width", "2.5")),
            new XElement(ns + "circle", new XAttribute("cx", "100"), new XAttribute("cy", "100"), new XAttribute("r", "49"), new XAttribute("fill", "none"), new XAttribute("stroke", accent), new XAttribute("stroke-width", "1.5"), new XAttribute("stroke-dasharray", "4 3")),
            new XElement(ns + "polygon", new XAttribute("points", BuildStarPolygonPoints(28, 100, 5.5, 2.5, 5)), new XAttribute("fill", accent)),
            new XElement(ns + "polygon", new XAttribute("points", BuildStarPolygonPoints(172, 100, 5.5, 2.5, 5)), new XAttribute("fill", accent)),
            CreateArcText(ns, 100, 100, 71, "top", 12.5, onSurface, field("topArc", "استوديو زِيوا للتصوير والطباعة"), fontFamily, bold: true, maxWidth: 210),
            CreateText(ns, 100, 106, 19, onPrimary, field("center", "معتمد"), fontFamily, bold: true, maxWidth: 82),
            CreateArcText(ns, 100, 100, 71, "bottom", 12, onSurface, field("bottomArc", "جودة أصلية · 2026"), fontFamily, bold: true, maxWidth: 190));

    private static XElement CreateBarcodePlaceholder(
        XNamespace ns, double x, double y, double w, double h,
        string fgHex, string value, string fontFamily, string format, bool humanReadable) =>
        new(
            ns + "rect",
            new XAttribute("x", x.ToString("0.##", CultureInfo.InvariantCulture)),
            new XAttribute("y", y.ToString("0.##", CultureInfo.InvariantCulture)),
            new XAttribute("width", w.ToString("0.##", CultureInfo.InvariantCulture)),
            new XAttribute("height", h.ToString("0.##", CultureInfo.InvariantCulture)),
            new XAttribute("rx", "4"),
            new XAttribute("fill", "#FFFFFF"),
            new XAttribute("data-ziwa-code", "barcode"),
            new XAttribute("data-code-format", format),
            new XAttribute("data-code-value", value),
            new XAttribute("data-code-fg", fgHex),
            new XAttribute("data-code-font", fontFamily),
            new XAttribute("data-code-human-readable", humanReadable ? "true" : "false"));

    private static XElement CreateArcText(
        XNamespace ns, double cx, double cy, double r, string side,
        double fontSize, string fillHex, string text, string fontFamily, bool bold, double maxWidth)
    {
        XElement el = CreateText(ns, cx, cy, fontSize, fillHex, text, fontFamily, bold, maxWidth);
        el.SetAttributeValue("data-arc-cx", cx.ToString("0.##", CultureInfo.InvariantCulture));
        el.SetAttributeValue("data-arc-cy", cy.ToString("0.##", CultureInfo.InvariantCulture));
        el.SetAttributeValue("data-arc-r", r.ToString("0.##", CultureInfo.InvariantCulture));
        el.SetAttributeValue("data-arc-side", side);
        return el;
    }
}
