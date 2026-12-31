using System.Collections.Immutable;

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

public enum StickerCodeKind
{
    None,
    QrUrl,
    QrWifi,
    QrVCard,
    QrWhatsApp,
    Barcode1D,
    DualQrAndBarcode,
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
    StickerContourKind ContourKind = StickerContourKind.RoundedRect,
    StickerCodeKind CodeKind = StickerCodeKind.None,
    string? SerialFieldKey = null);
