using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Domain.Stickers;

public enum StickerContourKind
{
    Circle,
    Ellipse,
    ScallopedSeal,
    RoundedRect,
    Hexagon,
    Shield,
}

public sealed record StickerFieldSpec(string Key, string LabelAr, string DefaultValue);

public sealed record StickerTemplateDefinition(
    string Id,
    string TitleAr,
    string CategoryAr,
    double DefaultWidthMm,
    double DefaultHeightMm,
    ImmutableArray<StickerFieldSpec> Fields,
    StickerPalette DefaultPalette,
    StickerContourKind ContourKind = StickerContourKind.RoundedRect);

public static class ParametricStickerCatalog
{
    public static ImmutableArray<string> Categories { get; } =
    [
        "الكل",
        "أختام",
        "شارات",
        "عروض",
        "بطاقات",
        "منتجات",
    ];

    public static string GetContourLabelAr(StickerContourKind kind) => kind switch
    {
        StickerContourKind.Circle => "قص دائري",
        StickerContourKind.Ellipse => "قص بيضاوي",
        StickerContourKind.ScallopedSeal => "قص ختم مشرشر",
        StickerContourKind.Hexagon => "قص سداسي",
        StickerContourKind.Shield => "قص درع",
        _ => "قص بزوايا دائرية",
    };

    public static readonly StickerTemplateDefinition CommercialSeal = new(
        Id: "commercial-seal",
        TitleAr: "ختم تجاري معتمد",
        CategoryAr: "أختام",
        DefaultWidthMm: 55.0,
        DefaultHeightMm: 55.0,
        Fields:
        [
            new("company", "اسم المؤسسة", "استوديو زِيوا للتصوير"),
            new("subtitle", "الوصف", "معتمد للطباعة الرسمية"),
            new("badge", "الشارة", "أصلي"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(248.0, 0.15),
        ContourKind: StickerContourKind.Circle);

    public static readonly StickerTemplateDefinition WarrantyBadge = new(
        Id: "warranty-badge",
        TitleAr: "شارة ضمان ذهبية",
        CategoryAr: "شارات",
        DefaultWidthMm: 60.0,
        DefaultHeightMm: 60.0,
        Fields:
        [
            new("headline", "العنوان", "ضمان الجودة"),
            new("years", "المدة", "3 سنوات"),
            new("footer", "التذييل", "استبدال فوري"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(78.0, 0.14),
        ContourKind: StickerContourKind.ScallopedSeal);

    public static readonly StickerTemplateDefinition DiscountTag = new(
        Id: "discount-tag",
        TitleAr: "بطاقة عرض وخصم",
        CategoryAr: "عروض",
        DefaultWidthMm: 75.0,
        DefaultHeightMm: 45.0,
        Fields:
        [
            new("percent", "النسبة", "خصم 30%"),
            new("title", "عنوان العرض", "عرض الاستوديو الخاص"),
            new("code", "الكود", "ZIWA30"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(22.0, 0.17),
        ContourKind: StickerContourKind.RoundedRect);

    public static readonly StickerTemplateDefinition BusinessCard = new(
        Id: "business-card",
        TitleAr: "بطاقة أعمال تنفيذية",
        CategoryAr: "بطاقات",
        DefaultWidthMm: 90.0,
        DefaultHeightMm: 55.0,
        Fields:
        [
            new("name", "الاسم / الاستوديو", "استوديو زِيوا"),
            new("role", "التخصص", "طباعة وتصوير احترافي"),
            new("phone", "الهاتف", "0770 000 0000"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(210.0, 0.13),
        ContourKind: StickerContourKind.RoundedRect);

    public static readonly StickerTemplateDefinition OvalOfficialStamp = new(
        Id: "oval-official-stamp",
        TitleAr: "ختم رسمي بيضاوي",
        CategoryAr: "أختام",
        DefaultWidthMm: 70.0,
        DefaultHeightMm: 46.0,
        Fields:
        [
            new("org", "الجهة / الاستوديو", "استوديو زِيوا للتصوير"),
            new("department", "القسم", "قسم الوثائق والهويات"),
            new("year", "السنة / الرقم", "2026 · معتمد"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(160.0, 0.14),
        ContourKind: StickerContourKind.Ellipse);

    public static readonly StickerTemplateDefinition ScallopedNotarySeal = new(
        Id: "scalloped-notary-seal",
        TitleAr: "ختم مشرشر فاخر",
        CategoryAr: "أختام",
        DefaultWidthMm: 58.0,
        DefaultHeightMm: 58.0,
        Fields:
        [
            new("company", "اسم المؤسسة", "مختبر زِيوا للطباعة"),
            new("subtitle", "العبارة", "توثيق واعتماد أصلي"),
            new("year", "التاريخ / الرمز", "2026 · موثّق"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(248.0, 0.14, StickerHarmonyMode.Analogous),
        ContourKind: StickerContourKind.ScallopedSeal);

    public static readonly StickerTemplateDefinition QualityShield = new(
        Id: "quality-shield",
        TitleAr: "درع جودة معتمد",
        CategoryAr: "شارات",
        DefaultWidthMm: 54.0,
        DefaultHeightMm: 64.0,
        Fields:
        [
            new("title", "التصنيف", "جودة استثنائية"),
            new("grade", "الرتبة", "AAA+"),
            new("footer", "الاعتماد", "طباعة 300 DPI"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(76.0, 0.14, StickerHarmonyMode.DarkLuxury),
        ContourKind: StickerContourKind.Shield);

    public static readonly StickerTemplateDefinition FlashSaleBurst = new(
        Id: "flash-sale-burst",
        TitleAr: "شارة عرض سداسية",
        CategoryAr: "عروض",
        DefaultWidthMm: 62.0,
        DefaultHeightMm: 62.0,
        Fields:
        [
            new("tag", "الوسم", "عرض محدود"),
            new("percent", "القيمة", "50%"),
            new("subtitle", "التفاصيل", "باقة الصور الكاملة"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(302.0, 0.16, StickerHarmonyMode.Triadic),
        ContourKind: StickerContourKind.Hexagon);

    public static readonly StickerTemplateDefinition ProductLabel = new(
        Id: "product-label",
        TitleAr: "ملصق منتج وتغليف",
        CategoryAr: "منتجات",
        DefaultWidthMm: 80.0,
        DefaultHeightMm: 50.0,
        Fields:
        [
            new("brand", "العلامة", "استوديو زِيوا"),
            new("product", "اسم المنتج", "ألبوم طباعة فاخرة"),
            new("price", "السعر / المقاس", "25,000 د.ع"),
            new("note", "ملاحظة", "صُنع بعناية · 2026"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(160.0, 0.13, StickerHarmonyMode.Analogous),
        ContourKind: StickerContourKind.RoundedRect);

    // Preserved as the original 4 templates for Verify.Xunit visual baseline compatibility.
    public static ImmutableArray<StickerTemplateDefinition> All { get; } =
    [
        CommercialSeal,
        WarrantyBadge,
        DiscountTag,
        BusinessCard,
    ];

    public static ImmutableArray<StickerTemplateDefinition> ExtendedAll { get; } =
    [
        CommercialSeal,
        OvalOfficialStamp,
        ScallopedNotarySeal,
        WarrantyBadge,
        QualityShield,
        DiscountTag,
        FlashSaleBurst,
        BusinessCard,
        ProductLabel,
    ];

    public static StickerTemplateDefinition ResolveTemplate(string? templateId) =>
        ExtendedAll.FirstOrDefault(t => string.Equals(t.Id, templateId, StringComparison.OrdinalIgnoreCase))
        ?? CommercialSeal;

    public static string BuildSvgXml(StickerNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        XNamespace svgNs = "http://www.w3.org/2000/svg";
        StickerTemplateDefinition def = ResolveTemplate(node.TemplateId);
        StickerPalette p = node.Palette;
        string fontFamily = string.IsNullOrWhiteSpace(node.FontFamily) ? "Cairo" : node.FontFamily.Trim();

        string primary = ToHex(p.Primary);
        string secondary = ToHex(p.Secondary);
        string accent = ToHex(p.Accent);
        string onPrimary = ToHex(p.TextOnPrimary);
        string surface = ToHex(p.SurfaceBackground);
        string onSurface = ToHex(p.TextOnSurface);

        string Field(string key, string fallback) =>
            node.Fields.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;

        XElement root;
        switch (def.Id)
        {
            case "warranty-badge":
                root = new XElement(
                    svgNs + "svg",
                    new XAttribute("xmlns", svgNs.NamespaceName),
                    new XAttribute("viewBox", "0 0 200 200"),
                    new XElement(
                        svgNs + "polygon",
                        new XAttribute("points", BuildStarPolygonPoints(100, 100, 96, 86, 24)),
                        new XAttribute("fill", primary),
                        new XAttribute("stroke", secondary),
                        new XAttribute("stroke-width", "3")),
                    new XElement(
                        svgNs + "circle",
                        new XAttribute("cx", "100"),
                        new XAttribute("cy", "100"),
                        new XAttribute("r", "76"),
                        new XAttribute("fill", "none"),
                        new XAttribute("stroke", accent),
                        new XAttribute("stroke-width", "3.5")),
                    new XElement(
                        svgNs + "polygon",
                        new XAttribute("points", BuildStarPolygonPoints(100, 36, 7, 3.2, 5)),
                        new XAttribute("fill", accent)),
                    new XElement(
                        svgNs + "polygon",
                        new XAttribute("points", BuildStarPolygonPoints(80, 41, 5, 2.3, 5)),
                        new XAttribute("fill", accent)),
                    new XElement(
                        svgNs + "polygon",
                        new XAttribute("points", BuildStarPolygonPoints(120, 41, 5, 2.3, 5)),
                        new XAttribute("fill", accent)),
                    new XElement(
                        svgNs + "rect",
                        new XAttribute("x", "22"),
                        new XAttribute("y", "82"),
                        new XAttribute("width", "156"),
                        new XAttribute("height", "38"),
                        new XAttribute("rx", "19"),
                        new XAttribute("fill", surface),
                        new XAttribute("stroke", accent),
                        new XAttribute("stroke-width", "2")),
                    CreateText(svgNs, 100, 66, 17, onPrimary, Field("headline", "ضمان الجودة"), fontFamily, bold: true, maxWidth: 120),
                    CreateText(svgNs, 100, 108, 22, onSurface, Field("years", "3 سنوات"), fontFamily, bold: true, maxWidth: 138),
                    CreateText(svgNs, 100, 148, 13.5, onPrimary, Field("footer", "استبدال فوري"), fontFamily, bold: true, maxWidth: 118));
                break;

            case "discount-tag":
                root = new XElement(
                    svgNs + "svg",
                    new XAttribute("xmlns", svgNs.NamespaceName),
                    new XAttribute("viewBox", "0 0 300 180"),
                    new XElement(svgNs + "rect", new XAttribute("x", "4"), new XAttribute("y", "4"), new XAttribute("width", "292"), new XAttribute("height", "172"), new XAttribute("rx", "18"), new XAttribute("fill", primary)),
                    new XElement(svgNs + "rect", new XAttribute("x", "13"), new XAttribute("y", "13"), new XAttribute("width", "274"), new XAttribute("height", "154"), new XAttribute("rx", "12"), new XAttribute("fill", "none"), new XAttribute("stroke", accent), new XAttribute("stroke-width", "2.5"), new XAttribute("stroke-dasharray", "8 5")),
                    new XElement(svgNs + "circle", new XAttribute("cx", "26"), new XAttribute("cy", "26"), new XAttribute("r", "4"), new XAttribute("fill", accent)),
                    new XElement(svgNs + "circle", new XAttribute("cx", "274"), new XAttribute("cy", "26"), new XAttribute("r", "4"), new XAttribute("fill", accent)),
                    new XElement(svgNs + "rect", new XAttribute("x", "62"), new XAttribute("y", "116"), new XAttribute("width", "176"), new XAttribute("height", "36"), new XAttribute("rx", "10"), new XAttribute("fill", surface)),
                    CreateText(svgNs, 150, 64, 33, onPrimary, Field("percent", "خصم 30%"), fontFamily, bold: true, maxWidth: 244),
                    CreateText(svgNs, 150, 96, 16.5, onPrimary, Field("title", "عرض الاستوديو الخاص"), fontFamily, maxWidth: 244),
                    CreateText(svgNs, 150, 140, 16, onSurface, Field("code", "ZIWA30"), fontFamily, bold: true, maxWidth: 158));
                break;

            case "business-card":
                root = new XElement(
                    svgNs + "svg",
                    new XAttribute("xmlns", svgNs.NamespaceName),
                    new XAttribute("viewBox", "0 0 360 220"),
                    new XElement(svgNs + "rect", new XAttribute("x", "0"), new XAttribute("y", "0"), new XAttribute("width", "360"), new XAttribute("height", "220"), new XAttribute("rx", "14"), new XAttribute("fill", surface), new XAttribute("stroke", secondary), new XAttribute("stroke-width", "2")),
                    new XElement(svgNs + "rect", new XAttribute("x", "0"), new XAttribute("y", "0"), new XAttribute("width", "360"), new XAttribute("height", "70"), new XAttribute("rx", "14"), new XAttribute("fill", primary)),
                    new XElement(svgNs + "rect", new XAttribute("x", "0"), new XAttribute("y", "48"), new XAttribute("width", "360"), new XAttribute("height", "22"), new XAttribute("fill", primary)),
                    new XElement(svgNs + "rect", new XAttribute("x", "0"), new XAttribute("y", "70"), new XAttribute("width", "360"), new XAttribute("height", "5"), new XAttribute("fill", accent)),
                    new XElement(svgNs + "circle", new XAttribute("cx", "48"), new XAttribute("cy", "35"), new XAttribute("r", "18"), new XAttribute("fill", secondary), new XAttribute("stroke", accent), new XAttribute("stroke-width", "2")),
                    new XElement(svgNs + "polygon", new XAttribute("points", BuildStarPolygonPoints(48, 35, 9, 4.2, 5)), new XAttribute("fill", accent)),
                    new XElement(svgNs + "rect", new XAttribute("x", "96"), new XAttribute("y", "144"), new XAttribute("width", "168"), new XAttribute("height", "2"), new XAttribute("rx", "1"), new XAttribute("fill", accent)),
                    CreateText(svgNs, 212, 43, 21, onPrimary, Field("name", "استوديو زِيوا"), fontFamily, bold: true, maxWidth: 230),
                    CreateText(svgNs, 180, 122, 18, onSurface, Field("role", "طباعة وتصوير احترافي"), fontFamily, bold: true, maxWidth: 310),
                    CreateText(svgNs, 180, 178, 16, onSurface, Field("phone", "0770 000 0000"), fontFamily, maxWidth: 300));
                break;

            case "oval-official-stamp":
                root = new XElement(
                    svgNs + "svg",
                    new XAttribute("xmlns", svgNs.NamespaceName),
                    new XAttribute("viewBox", "0 0 280 184"),
                    new XElement(svgNs + "ellipse", new XAttribute("cx", "140"), new XAttribute("cy", "92"), new XAttribute("rx", "134"), new XAttribute("ry", "86"), new XAttribute("fill", surface), new XAttribute("stroke", primary), new XAttribute("stroke-width", "6")),
                    new XElement(svgNs + "ellipse", new XAttribute("cx", "140"), new XAttribute("cy", "92"), new XAttribute("rx", "122"), new XAttribute("ry", "74"), new XAttribute("fill", "none"), new XAttribute("stroke", accent), new XAttribute("stroke-width", "2.5"), new XAttribute("stroke-dasharray", "6 4")),
                    new XElement(svgNs + "rect", new XAttribute("x", "22"), new XAttribute("y", "70"), new XAttribute("width", "236"), new XAttribute("height", "44"), new XAttribute("rx", "22"), new XAttribute("fill", primary)),
                    new XElement(svgNs + "polygon", new XAttribute("points", BuildStarPolygonPoints(38, 92, 6.5, 3.0, 5)), new XAttribute("fill", accent)),
                    new XElement(svgNs + "polygon", new XAttribute("points", BuildStarPolygonPoints(242, 92, 6.5, 3.0, 5)), new XAttribute("fill", accent)),
                    CreateText(svgNs, 140, 50, 15, onSurface, Field("department", "قسم الوثائق والهويات"), fontFamily, bold: true, maxWidth: 190),
                    CreateText(svgNs, 140, 98, 18, onPrimary, Field("org", "استوديو زِيوا للتصوير"), fontFamily, bold: true, maxWidth: 184),
                    CreateText(svgNs, 140, 144, 14, onSurface, Field("year", "2026 · معتمد"), fontFamily, bold: true, maxWidth: 180));
                break;

            case "scalloped-notary-seal":
                root = new XElement(
                    svgNs + "svg",
                    new XAttribute("xmlns", svgNs.NamespaceName),
                    new XAttribute("viewBox", "0 0 200 200"),
                    new XElement(
                        svgNs + "polygon",
                        new XAttribute("points", BuildStarPolygonPoints(100, 100, 96, 86, 24)),
                        new XAttribute("fill", surface),
                        new XAttribute("stroke", primary),
                        new XAttribute("stroke-width", "5")),
                    new XElement(
                        svgNs + "circle",
                        new XAttribute("cx", "100"),
                        new XAttribute("cy", "100"),
                        new XAttribute("r", "76"),
                        new XAttribute("fill", "none"),
                        new XAttribute("stroke", secondary),
                        new XAttribute("stroke-width", "2.5"),
                        new XAttribute("stroke-dasharray", "5 4")),
                    new XElement(
                        svgNs + "circle",
                        new XAttribute("cx", "100"),
                        new XAttribute("cy", "100"),
                        new XAttribute("r", "68"),
                        new XAttribute("fill", "none"),
                        new XAttribute("stroke", accent),
                        new XAttribute("stroke-width", "1.8")),
                    new XElement(
                        svgNs + "rect",
                        new XAttribute("x", "18"),
                        new XAttribute("y", "78"),
                        new XAttribute("width", "164"),
                        new XAttribute("height", "44"),
                        new XAttribute("rx", "22"),
                        new XAttribute("fill", primary)),
                    new XElement(svgNs + "polygon", new XAttribute("points", BuildStarPolygonPoints(32, 100, 5.5, 2.5, 5)), new XAttribute("fill", accent)),
                    new XElement(svgNs + "polygon", new XAttribute("points", BuildStarPolygonPoints(168, 100, 5.5, 2.5, 5)), new XAttribute("fill", accent)),
                    CreateText(svgNs, 100, 58, 13.5, onSurface, Field("subtitle", "توثيق واعتماد أصلي"), fontFamily, bold: true, maxWidth: 112),
                    CreateText(svgNs, 100, 106, 16.5, onPrimary, Field("company", "مختبر زِيوا للطباعة"), fontFamily, bold: true, maxWidth: 120),
                    CreateText(svgNs, 100, 148, 13, onSurface, Field("year", "2026 · موثّق"), fontFamily, bold: true, maxWidth: 110));
                break;

            case "quality-shield":
                root = new XElement(
                    svgNs + "svg",
                    new XAttribute("xmlns", svgNs.NamespaceName),
                    new XAttribute("viewBox", "0 0 200 230"),
                    new XElement(
                        svgNs + "path",
                        new XAttribute("d", BuildShieldPathData(6, 6, 188, 218)),
                        new XAttribute("fill", surface),
                        new XAttribute("stroke", primary),
                        new XAttribute("stroke-width", "7")),
                    new XElement(
                        svgNs + "path",
                        new XAttribute("d", BuildShieldPathData(18, 18, 164, 192)),
                        new XAttribute("fill", "none"),
                        new XAttribute("stroke", accent),
                        new XAttribute("stroke-width", "2.5")),
                    new XElement(svgNs + "polygon", new XAttribute("points", BuildStarPolygonPoints(100, 42, 7.5, 3.4, 5)), new XAttribute("fill", accent)),
                    new XElement(svgNs + "polygon", new XAttribute("points", BuildStarPolygonPoints(78, 46, 5.2, 2.4, 5)), new XAttribute("fill", accent)),
                    new XElement(svgNs + "polygon", new XAttribute("points", BuildStarPolygonPoints(122, 46, 5.2, 2.4, 5)), new XAttribute("fill", accent)),
                    new XElement(svgNs + "rect", new XAttribute("x", "28"), new XAttribute("y", "92"), new XAttribute("width", "144"), new XAttribute("height", "44"), new XAttribute("rx", "10"), new XAttribute("fill", primary)),
                    CreateText(svgNs, 100, 76, 15, onSurface, Field("title", "جودة استثنائية"), fontFamily, bold: true, maxWidth: 136),
                    CreateText(svgNs, 100, 122, 24, onPrimary, Field("grade", "AAA+"), fontFamily, bold: true, maxWidth: 128),
                    CreateText(svgNs, 100, 166, 13.5, onSurface, Field("footer", "طباعة 300 DPI"), fontFamily, bold: true, maxWidth: 108));
                break;

            case "flash-sale-burst":
                root = new XElement(
                    svgNs + "svg",
                    new XAttribute("xmlns", svgNs.NamespaceName),
                    new XAttribute("viewBox", "0 0 200 200"),
                    new XElement(
                        svgNs + "polygon",
                        new XAttribute("points", BuildRegularPolygonPoints(100, 100, 94, 94, 6, -90.0)),
                        new XAttribute("fill", primary),
                        new XAttribute("stroke", secondary),
                        new XAttribute("stroke-width", "4")),
                    new XElement(
                        svgNs + "polygon",
                        new XAttribute("points", BuildRegularPolygonPoints(100, 100, 82, 82, 6, -90.0)),
                        new XAttribute("fill", "none"),
                        new XAttribute("stroke", accent),
                        new XAttribute("stroke-width", "2.5"),
                        new XAttribute("stroke-dasharray", "6 4")),
                    new XElement(svgNs + "rect", new XAttribute("x", "44"), new XAttribute("y", "44"), new XAttribute("width", "112"), new XAttribute("height", "28"), new XAttribute("rx", "14"), new XAttribute("fill", surface)),
                    CreateText(svgNs, 100, 63, 13.5, onSurface, Field("tag", "عرض محدود"), fontFamily, bold: true, maxWidth: 96),
                    CreateText(svgNs, 100, 118, 38, onPrimary, Field("percent", "50%"), fontFamily, bold: true, maxWidth: 136),
                    CreateText(svgNs, 100, 150, 14, onPrimary, Field("subtitle", "باقة الصور الكاملة"), fontFamily, bold: true, maxWidth: 124));
                break;

            case "product-label":
                root = new XElement(
                    svgNs + "svg",
                    new XAttribute("xmlns", svgNs.NamespaceName),
                    new XAttribute("viewBox", "0 0 320 200"),
                    new XElement(svgNs + "rect", new XAttribute("x", "4"), new XAttribute("y", "4"), new XAttribute("width", "312"), new XAttribute("height", "192"), new XAttribute("rx", "16"), new XAttribute("fill", surface), new XAttribute("stroke", primary), new XAttribute("stroke-width", "4")),
                    new XElement(svgNs + "rect", new XAttribute("x", "14"), new XAttribute("y", "14"), new XAttribute("width", "292"), new XAttribute("height", "38"), new XAttribute("rx", "10"), new XAttribute("fill", primary)),
                    new XElement(svgNs + "rect", new XAttribute("x", "74"), new XAttribute("y", "108"), new XAttribute("width", "172"), new XAttribute("height", "36"), new XAttribute("rx", "18"), new XAttribute("fill", secondary), new XAttribute("stroke", accent), new XAttribute("stroke-width", "2")),
                    new XElement(svgNs + "rect", new XAttribute("x", "28"), new XAttribute("y", "158"), new XAttribute("width", "3"), new XAttribute("height", "22"), new XAttribute("fill", primary)),
                    new XElement(svgNs + "rect", new XAttribute("x", "34"), new XAttribute("y", "158"), new XAttribute("width", "6"), new XAttribute("height", "22"), new XAttribute("fill", primary)),
                    new XElement(svgNs + "rect", new XAttribute("x", "43"), new XAttribute("y", "158"), new XAttribute("width", "2"), new XAttribute("height", "22"), new XAttribute("fill", primary)),
                    new XElement(svgNs + "rect", new XAttribute("x", "48"), new XAttribute("y", "158"), new XAttribute("width", "5"), new XAttribute("height", "22"), new XAttribute("fill", primary)),
                    new XElement(svgNs + "rect", new XAttribute("x", "56"), new XAttribute("y", "158"), new XAttribute("width", "3"), new XAttribute("height", "22"), new XAttribute("fill", primary)),
                    CreateText(svgNs, 160, 39, 16, onPrimary, Field("brand", "استوديو زِيوا"), fontFamily, bold: true, maxWidth: 264),
                    CreateText(svgNs, 160, 88, 20, onSurface, Field("product", "ألبوم طباعة فاخرة"), fontFamily, bold: true, maxWidth: 272),
                    CreateText(svgNs, 160, 132, 16.5, onPrimary, Field("price", "25,000 د.ع"), fontFamily, bold: true, maxWidth: 152),
                    CreateText(svgNs, 185, 174, 13, onSurface, Field("note", "صُنع بعناية · 2026"), fontFamily, maxWidth: 210));
                break;

            default: // commercial-seal
                root = new XElement(
                    svgNs + "svg",
                    new XAttribute("xmlns", svgNs.NamespaceName),
                    new XAttribute("viewBox", "0 0 200 200"),
                    new XElement(svgNs + "circle", new XAttribute("cx", "100"), new XAttribute("cy", "100"), new XAttribute("r", "94"), new XAttribute("fill", surface), new XAttribute("stroke", primary), new XAttribute("stroke-width", "6")),
                    new XElement(svgNs + "circle", new XAttribute("cx", "100"), new XAttribute("cy", "100"), new XAttribute("r", "80"), new XAttribute("fill", "none"), new XAttribute("stroke", secondary), new XAttribute("stroke-width", "2.5"), new XAttribute("stroke-dasharray", "6 4")),
                    new XElement(svgNs + "rect", new XAttribute("x", "18"), new XAttribute("y", "78"), new XAttribute("width", "164"), new XAttribute("height", "44"), new XAttribute("rx", "10"), new XAttribute("fill", primary)),
                    new XElement(svgNs + "polygon", new XAttribute("points", BuildStarPolygonPoints(31, 100, 5.5, 2.5, 5)), new XAttribute("fill", accent)),
                    new XElement(svgNs + "polygon", new XAttribute("points", BuildStarPolygonPoints(169, 100, 5.5, 2.5, 5)), new XAttribute("fill", accent)),
                    CreateText(svgNs, 100, 54, 15, onSurface, Field("badge", "أصلي"), fontFamily, bold: true, maxWidth: 112),
                    CreateText(svgNs, 100, 106, 17, onPrimary, Field("company", "استوديو زِيوا"), fontFamily, bold: true, maxWidth: 122),
                    CreateText(svgNs, 100, 154, 13, onSurface, Field("subtitle", "معتمد للطباعة الرسمية"), fontFamily, maxWidth: 120));
                break;
        }

        var doc = new XDocument(root);
        return doc.ToString(SaveOptions.DisableFormatting);
    }

    private static XElement CreateText(
        XNamespace ns,
        double x,
        double y,
        double fontSize,
        string fillHex,
        string text,
        string fontFamily,
        bool bold = false,
        double maxWidth = 0.0)
    {
        var el = new XElement(
            ns + "text",
            new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("y", y.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("fill", fillHex),
            new XAttribute("font-family", $"{fontFamily}, sans-serif"),
            new XAttribute("font-size", fontSize.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("text-anchor", "middle"),
            text);
        if (bold)
        {
            el.SetAttributeValue("font-weight", "bold");
        }

        if (maxWidth > 0.0)
        {
            el.SetAttributeValue("data-max-width", maxWidth.ToString("0.##", CultureInfo.InvariantCulture));
        }

        return el;
    }

    private static string BuildStarPolygonPoints(double cx, double cy, double outerR, double innerR, int points)
    {
        var sb = new StringBuilder();
        int totalVertices = points * 2;
        for (int i = 0; i < totalVertices; i++)
        {
            double angle = (-90.0 + ((360.0 / totalVertices) * i)) * System.Math.PI / 180.0;
            double r = (i % 2 == 0) ? outerR : innerR;
            double x = cx + (r * System.Math.Cos(angle));
            double y = cy + (r * System.Math.Sin(angle));
            if (i > 0)
            {
                sb.Append(' ');
            }

            sb.AppendFormat(CultureInfo.InvariantCulture, "{0:0.##},{1:0.##}", x, y);
        }

        return sb.ToString();
    }

    private static string BuildRegularPolygonPoints(
        double cx,
        double cy,
        double rx,
        double ry,
        int sides,
        double startAngleDeg)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < sides; i++)
        {
            double angle = (startAngleDeg + ((360.0 / sides) * i)) * System.Math.PI / 180.0;
            double x = cx + (rx * System.Math.Cos(angle));
            double y = cy + (ry * System.Math.Sin(angle));
            if (i > 0)
            {
                sb.Append(' ');
            }

            sb.AppendFormat(CultureInfo.InvariantCulture, "{0:0.##},{1:0.##}", x, y);
        }

        return sb.ToString();
    }

    private static string BuildShieldPathData(double x, double y, double w, double h)
    {
        string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"M {F(x + (w * 0.50))} {F(y)} " +
            $"L {F(x + w)} {F(y + (h * 0.10))} " +
            $"L {F(x + w)} {F(y + (h * 0.44))} " +
            $"C {F(x + w)} {F(y + (h * 0.72))} {F(x + (w * 0.76))} {F(y + (h * 0.89))} {F(x + (w * 0.50))} {F(y + h)} " +
            $"C {F(x + (w * 0.24))} {F(y + (h * 0.89))} {F(x)} {F(y + (h * 0.72))} {F(x)} {F(y + (h * 0.44))} " +
            $"L {F(x)} {F(y + (h * 0.10))} Z");
    }

    private static string ToHex(ColorRgba c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
