using System.Collections.Immutable;

namespace Ziwa.Domain.Stickers;

public static partial class ParametricStickerCatalog
{
    public static ImmutableArray<string> Categories { get; } =
    [
        "الكل",
        "أختام",
        "شارات",
        "عروض",
        "بطاقات",
        "منتجات",
        "رموز وQR",
    ];

    public static string GetCodeKindBadgeText(StickerCodeKind kind) => kind switch
    {
        StickerCodeKind.QrWifi => "QR · Wi-Fi",
        StickerCodeKind.QrVCard => "QR · vCard",
        StickerCodeKind.QrWhatsApp => "QR · WhatsApp",
        StickerCodeKind.QrUrl => "QR",
        StickerCodeKind.Barcode1D => "EAN-13 / Code-128",
        StickerCodeKind.DualQrAndBarcode => "QR + Code-128",
        _ => string.Empty,
    };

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
        ContourKind: StickerContourKind.RoundedRect,
        SerialFieldKey: "code");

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
            new("sku", "الباركود / SKU", "6281000123454"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(160.0, 0.13, StickerHarmonyMode.Analogous),
        ContourKind: StickerContourKind.RoundedRect,
        CodeKind: StickerCodeKind.Barcode1D,
        SerialFieldKey: "sku");

    public static readonly StickerTemplateDefinition QrBusinessCard = new(
        Id: "qr-business-card",
        TitleAr: "بطاقة أعمال ذكية QR",
        CategoryAr: "بطاقات",
        DefaultWidthMm: 90.0,
        DefaultHeightMm: 55.0,
        Fields:
        [
            new("name", "الاسم / الاستوديو", "استوديو زِيوا"),
            new("role", "التخصص", "تصوير وطباعة احترافية"),
            new("phone", "الهاتف", "+9647700000000"),
            new("website", "الموقع", "https://ziwa.studio"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(228.0, 0.14, StickerHarmonyMode.Complementary),
        ContourKind: StickerContourKind.RoundedRect,
        CodeKind: StickerCodeKind.QrVCard);

    public static readonly StickerTemplateDefinition WifiQrCard = new(
        Id: "wifi-qr-card",
        TitleAr: "بطاقة واي فاي QR",
        CategoryAr: "رموز وQR",
        DefaultWidthMm: 90.0,
        DefaultHeightMm: 60.0,
        Fields:
        [
            new("venue", "اسم المكان", "استوديو زِيوا"),
            new("ssid", "اسم الشبكة (SSID)", "Ziwa-Guest"),
            new("password", "كلمة المرور", "Ziwa2026!"),
            new("note", "تلميح", "امسح الرمز للاتصال الفوري"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(196.0, 0.14, StickerHarmonyMode.Analogous),
        ContourKind: StickerContourKind.RoundedRect,
        CodeKind: StickerCodeKind.QrWifi);

    public static readonly StickerTemplateDefinition WhatsappQrSticker = new(
        Id: "whatsapp-qr-sticker",
        TitleAr: "ملصق واتساب QR",
        CategoryAr: "رموز وQR",
        DefaultWidthMm: 65.0,
        DefaultHeightMm: 65.0,
        Fields:
        [
            new("brand", "النشاط التجاري", "استوديو زِيوا"),
            new("phone", "رقم واتساب (دولي)", "9647700000000"),
            new("message", "رسالة جاهزة", "مرحباً، أرغب بالاستفسار عن الطباعة"),
            new("cta", "نداء الإجراء", "تواصل عبر واتساب"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(150.0, 0.15, StickerHarmonyMode.Complementary),
        ContourKind: StickerContourKind.RoundedRect,
        CodeKind: StickerCodeKind.QrWhatsApp);

    public static readonly StickerTemplateDefinition BarcodePriceTag = new(
        Id: "barcode-price-tag",
        TitleAr: "ملصق سعر وباركود",
        CategoryAr: "منتجات",
        DefaultWidthMm: 70.0,
        DefaultHeightMm: 40.0,
        Fields:
        [
            new("brand", "المتجر / العلامة", "استوديو زِيوا"),
            new("product", "اسم الصنف", "إطار خشبي 20×30"),
            new("price", "السعر", "15,000 د.ع"),
            new("sku", "الباركود / SKU", "6281000123454"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(28.0, 0.16, StickerHarmonyMode.Analogous),
        ContourKind: StickerContourKind.RoundedRect,
        CodeKind: StickerCodeKind.Barcode1D,
        SerialFieldKey: "sku");

    public static readonly StickerTemplateDefinition ShippingQrLabel = new(
        Id: "shipping-qr-label",
        TitleAr: "ملصق شحن وتتبع",
        CategoryAr: "رموز وQR",
        DefaultWidthMm: 100.0,
        DefaultHeightMm: 65.0,
        Fields:
        [
            new("sender", "المُرسِل", "استوديو زِيوا — بغداد"),
            new("recipient", "المُستلِم", "عميل التوصيل السريع"),
            new("tracking", "رقم التتبع", "ZIWA-2026-0001"),
            new("url", "رابط التتبع", "https://ziwa.studio/track/0001"),
            new("cod", "المبلغ / ملاحظة", "الدفع عند الاستلام"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(248.0, 0.12, StickerHarmonyMode.Monochrome),
        ContourKind: StickerContourKind.RoundedRect,
        CodeKind: StickerCodeKind.DualQrAndBarcode,
        SerialFieldKey: "tracking");

    public static readonly StickerTemplateDefinition RoyalCurvedSeal = new(
        Id: "royal-curved-seal",
        TitleAr: "ختم دائري بنص مقوّس",
        CategoryAr: "أختام",
        DefaultWidthMm: 60.0,
        DefaultHeightMm: 60.0,
        Fields:
        [
            new("topArc", "النص العلوي المقوّس", "استوديو زِيوا للتصوير والطباعة"),
            new("center", "العلامة الوسطى", "معتمد"),
            new("bottomArc", "النص السفلي المقوّس", "جودة أصلية · 2026"),
        ],
        DefaultPalette: OklchPaletteGenerator.GenerateHarmoniousPalette(242.0, 0.15, StickerHarmonyMode.DarkLuxury),
        ContourKind: StickerContourKind.Circle);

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
        RoyalCurvedSeal,
        WarrantyBadge,
        QualityShield,
        DiscountTag,
        FlashSaleBurst,
        BusinessCard,
        QrBusinessCard,
        ProductLabel,
        BarcodePriceTag,
        WifiQrCard,
        WhatsappQrSticker,
        ShippingQrLabel,
    ];

    public static StickerTemplateDefinition ResolveTemplate(string? templateId) =>
        ExtendedAll.FirstOrDefault(t => string.Equals(t.Id, templateId, StringComparison.OrdinalIgnoreCase))
        ?? CommercialSeal;
}
