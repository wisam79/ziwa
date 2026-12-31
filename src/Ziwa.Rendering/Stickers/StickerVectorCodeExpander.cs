using System.Globalization;
using System.Text;
using System.Xml.Linq;
using QRCoder;
using Ziwa.Domain.Stickers;
using ZXing;
using ZXing.Common;
using ZXing.OneD;

namespace Ziwa.Rendering.Stickers;

/// <summary>
/// Expands declarative <c>data-ziwa-code</c> SVG placeholders into crisp, print-ready
/// pure-vector QR codes (QRCoder ECC-Q) and 1D barcodes (ZXing.Net EAN-13 / Code-128).
/// </summary>
public static class StickerVectorCodeExpander
{
    private const string SafeDarkHex = "#111827";
    private const string DefaultQrFallback = "https://ziwa.studio";
    private const string DefaultBarcodeFallback = "ZIWA-001";

    public static string ExpandCodeElements(string sanitizedSvgXml)
    {
        if (string.IsNullOrWhiteSpace(sanitizedSvgXml) ||
            !sanitizedSvgXml.Contains("data-ziwa-code", StringComparison.OrdinalIgnoreCase))
        {
            return sanitizedSvgXml;
        }

        XDocument doc = XDocument.Parse(sanitizedSvgXml, LoadOptions.None);
        if (doc.Root is null)
        {
            return sanitizedSvgXml;
        }

        List<XElement> placeholders = doc.Descendants()
            .Where(static e => e.Attribute("data-ziwa-code") is not null)
            .ToList();
        if (placeholders.Count == 0)
        {
            return sanitizedSvgXml;
        }

        bool modified = false;
        foreach (XElement placeholder in placeholders)
        {
            string codeType = (placeholder.Attribute("data-ziwa-code")?.Value ?? string.Empty).Trim().ToLowerInvariant();
            XElement? replacement = codeType switch
            {
                "qr" => BuildQrGroup(placeholder),
                "barcode" => BuildBarcodeGroup(placeholder),
                _ => null,
            };

            if (replacement is not null)
            {
                placeholder.ReplaceWith(replacement);
                modified = true;
            }
        }

        return modified ? doc.ToString(SaveOptions.DisableFormatting) : sanitizedSvgXml;
    }

    private static XElement BuildQrGroup(XElement el)
    {
        XNamespace ns = el.Name.Namespace;
        double x = ParseDouble(el.Attribute("x")?.Value, 0.0);
        double y = ParseDouble(el.Attribute("y")?.Value, 0.0);
        double w = Math.Max(8.0, ParseDouble(el.Attribute("width")?.Value, 100.0));
        double h = Math.Max(8.0, ParseDouble(el.Attribute("height")?.Value, 100.0));
        double rx = Math.Max(0.0, ParseDouble(el.Attribute("rx")?.Value, 0.0));
        string fgHex = EnsureScannableDarkHex(el.Attribute("data-code-fg")?.Value);
        string? stroke = el.Attribute("stroke")?.Value;
        string? strokeWidth = el.Attribute("stroke-width")?.Value;

        string payload = BuildQrPayload(el);
        using var generator = new QRCodeGenerator();
        using QRCodeData qrData = CreateSafeQrData(generator, payload);
        List<System.Collections.BitArray> matrix = qrData.ModuleMatrix;

        // QRCoder includes a 4-module quiet zone around the raw matrix.
        const int qrCoderMargin = 4;
        int rawSize = matrix.Count - (qrCoderMargin * 2);
        if (rawSize <= 0)
        {
            rawSize = matrix.Count;
        }

        int quietModules = 2;
        double totalModules = rawSize + (quietModules * 2);
        double side = Math.Min(w, h);
        double moduleSize = side / totalModules;
        double offsetX = x + ((w - side) * 0.5) + (quietModules * moduleSize);
        double offsetY = y + ((h - side) * 0.5) + (quietModules * moduleSize);

        var pathData = new StringBuilder(rawSize * 24);
        int startRow = matrix.Count > rawSize ? qrCoderMargin : 0;
        for (int row = 0; row < rawSize; row++)
        {
            System.Collections.BitArray bits = matrix[startRow + row];
            int col = 0;
            while (col < rawSize)
            {
                if (!bits[startRow + col])
                {
                    col++;
                    continue;
                }

                int runStart = col;
                while (col < rawSize && bits[startRow + col])
                {
                    col++;
                }

                double rxPos = offsetX + (runStart * moduleSize);
                double ryPos = offsetY + (row * moduleSize);
                double rw = (col - runStart) * moduleSize;
                // Tiny overlap (0.015) prevents hairline anti-aliasing seams between stacked vector rows.
                double rh = moduleSize + 0.015;
                AppendRectPath(pathData, rxPos, ryPos, rw, rh);
            }
        }

        var group = new XElement(ns + "g");
        var bgRect = new XElement(
            ns + "rect",
            new XAttribute("x", F(x)),
            new XAttribute("y", F(y)),
            new XAttribute("width", F(w)),
            new XAttribute("height", F(h)),
            new XAttribute("rx", F(rx)),
            new XAttribute("fill", "#FFFFFF"));
        if (!string.IsNullOrWhiteSpace(stroke))
        {
            bgRect.SetAttributeValue("stroke", stroke);
            bgRect.SetAttributeValue("stroke-width", strokeWidth ?? "1.5");
        }

        group.Add(bgRect);
        group.Add(new XElement(
            ns + "path",
            new XAttribute("d", pathData.ToString()),
            new XAttribute("fill", fgHex),
            new XAttribute("shape-rendering", "crispEdges")));
        return group;
    }

    private static QRCodeData CreateSafeQrData(QRCodeGenerator generator, string payload)
    {
        try
        {
            return generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.Q);
        }
        catch (Exception)
        {
            return generator.CreateQrCode(DefaultQrFallback, QRCodeGenerator.ECCLevel.Q);
        }
    }

    private static string BuildQrPayload(XElement el)
    {
        string kind = (el.Attribute("data-code-kind")?.Value ?? "url").Trim().ToLowerInvariant();
        switch (kind)
        {
            case "wifi":
                {
                    string ssid = (el.Attribute("data-wifi-ssid")?.Value ?? string.Empty).Trim();
                    string password = el.Attribute("data-wifi-pass")?.Value ?? string.Empty;
                    if (string.IsNullOrEmpty(ssid))
                    {
                        return DefaultQrFallback;
                    }

                    var auth = string.IsNullOrEmpty(password)
                        ? PayloadGenerator.WiFi.Authentication.nopass
                        : PayloadGenerator.WiFi.Authentication.WPA;
                    return new PayloadGenerator.WiFi(ssid, password, auth).ToString();
                }

            case "vcard":
                {
                    string name = (el.Attribute("data-vcard-name")?.Value ?? string.Empty).Trim();
                    string org = (el.Attribute("data-vcard-org")?.Value ?? string.Empty).Trim();
                    string phone = StickerCodeMath.NormalizeDigits(el.Attribute("data-vcard-phone")?.Value).Trim();
                    string website = NormalizeUrl(el.Attribute("data-vcard-url")?.Value);
                    if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(phone))
                    {
                        return DefaultQrFallback;
                    }

                    var contact = new PayloadGenerator.ContactData(
                        PayloadGenerator.ContactData.ContactOutputType.VCard3,
                        firstname: name,
                        lastname: string.Empty,
                        org: org,
                        mobilePhone: phone,
                        website: website);
                    return contact.ToString();
                }

            case "whatsapp":
                {
                    string rawPhone = StickerCodeMath.NormalizeDigits(el.Attribute("data-wa-phone")?.Value);
                    var digitsBuilder = new StringBuilder(rawPhone.Length);
                    foreach (char c in rawPhone)
                    {
                        if (c is >= '0' and <= '9')
                        {
                            digitsBuilder.Append(c);
                        }
                    }

                    string digits = digitsBuilder.ToString();
                    string message = (el.Attribute("data-wa-msg")?.Value ?? string.Empty).Trim();
                    if (digits.Length < 6)
                    {
                        return DefaultQrFallback;
                    }

                    return new PayloadGenerator.WhatsAppMessage(digits, message).ToString();
                }

            case "url":
                return NormalizeUrl(el.Attribute("data-code-value")?.Value) is { Length: > 0 } url
                    ? url
                    : DefaultQrFallback;

            default:
                {
                    string raw = (el.Attribute("data-code-value")?.Value ?? string.Empty).Trim();
                    return string.IsNullOrEmpty(raw) ? DefaultQrFallback : raw;
                }
        }
    }

    private static XElement BuildBarcodeGroup(XElement el)
    {
        XNamespace ns = el.Name.Namespace;
        double x = ParseDouble(el.Attribute("x")?.Value, 0.0);
        double y = ParseDouble(el.Attribute("y")?.Value, 0.0);
        double w = Math.Max(20.0, ParseDouble(el.Attribute("width")?.Value, 160.0));
        double h = Math.Max(12.0, ParseDouble(el.Attribute("height")?.Value, 48.0));
        double rx = Math.Max(0.0, ParseDouble(el.Attribute("rx")?.Value, 0.0));
        string fgHex = EnsureScannableDarkHex(el.Attribute("data-code-fg")?.Value);
        string requestedFormat = (el.Attribute("data-code-format")?.Value ?? "auto").Trim().ToLowerInvariant();
        string fontFamily = el.Attribute("data-code-font")?.Value ?? "Cairo";
        bool humanReadable = string.Equals(el.Attribute("data-code-human-readable")?.Value, "true", StringComparison.OrdinalIgnoreCase);

        string rawValue = el.Attribute("data-code-value")?.Value ?? string.Empty;
        (BitMatrix matrix, string displayText) = EncodeBarcodeMatrix(rawValue, requestedFormat);

        int moduleCount = matrix.Width;
        const int quietModules = 10;
        double totalModules = moduleCount + (quietModules * 2);
        double moduleWidth = w / totalModules;
        double startX = x + (quietModules * moduleWidth);
        double topPad = Math.Max(2.0, h * 0.08);
        double labelReserve = humanReadable ? Math.Clamp(h * 0.27, 9.0, 16.0) : topPad;
        double barHeight = Math.Max(6.0, h - topPad - labelReserve);
        double barTop = y + topPad;

        var pathData = new StringBuilder(moduleCount * 14);
        int col = 0;
        while (col < moduleCount)
        {
            if (!matrix[col, 0])
            {
                col++;
                continue;
            }

            int runStart = col;
            while (col < moduleCount && matrix[col, 0])
            {
                col++;
            }

            AppendRectPath(
                pathData,
                startX + (runStart * moduleWidth),
                barTop,
                (col - runStart) * moduleWidth,
                barHeight);
        }

        var group = new XElement(ns + "g");
        group.Add(new XElement(
            ns + "rect",
            new XAttribute("x", F(x)),
            new XAttribute("y", F(y)),
            new XAttribute("width", F(w)),
            new XAttribute("height", F(h)),
            new XAttribute("rx", F(rx)),
            new XAttribute("fill", "#FFFFFF")));
        group.Add(new XElement(
            ns + "path",
            new XAttribute("d", pathData.ToString()),
            new XAttribute("fill", fgHex),
            new XAttribute("shape-rendering", "crispEdges")));

        if (humanReadable)
        {
            double labelFontSize = Math.Clamp(labelReserve * 0.80, 7.0, 12.0);
            double baselineY = y + h - Math.Max(2.0, labelReserve * 0.22);
            group.Add(new XElement(
                ns + "text",
                new XAttribute("x", F(x + (w * 0.5))),
                new XAttribute("y", F(baselineY)),
                new XAttribute("fill", fgHex),
                new XAttribute("font-family", $"{fontFamily}, sans-serif"),
                new XAttribute("font-size", F(labelFontSize)),
                new XAttribute("font-weight", "bold"),
                new XAttribute("text-anchor", "middle"),
                new XAttribute("direction", "ltr"),
                new XAttribute("data-max-width", F(w * 0.86)),
                displayText));
        }

        return group;
    }

    private static (BitMatrix Matrix, string DisplayText) EncodeBarcodeMatrix(string rawValue, string requestedFormat)
    {
        string normalized = StickerCodeMath.NormalizeDigits(rawValue).Trim();
        string compactDigits = normalized.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal);

        var hints = new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = 0 };

        if (requestedFormat is "auto" or "ean13")
        {
            if (compactDigits.Length == 12 && StickerCodeMath.IsAllAsciiDigits(compactDigits))
            {
                int check = StickerCodeMath.ComputeEan13CheckDigit(compactDigits);
                string ean13 = compactDigits + check.ToString(CultureInfo.InvariantCulture);
                try
                {
                    return (new EAN13Writer().encode(ean13, BarcodeFormat.EAN_13, 1, 1, hints), ean13);
                }
                catch (Exception)
                {
                }
            }
            else if (StickerCodeMath.IsValidEan13(compactDigits))
            {
                try
                {
                    return (new EAN13Writer().encode(compactDigits, BarcodeFormat.EAN_13, 1, 1, hints), compactDigits);
                }
                catch (Exception)
                {
                }
            }
        }

        var asciiBuilder = new StringBuilder(normalized.Length);
        foreach (char c in normalized)
        {
            if (c is >= ' ' and <= '~')
            {
                asciiBuilder.Append(c);
            }
        }

        string safeAscii = asciiBuilder.ToString().Trim();
        if (string.IsNullOrEmpty(safeAscii))
        {
            safeAscii = DefaultBarcodeFallback;
        }

        if (safeAscii.Length > 48)
        {
            safeAscii = safeAscii[..48];
        }

        try
        {
            return (new Code128Writer().encode(safeAscii, BarcodeFormat.CODE_128, 1, 1, hints), safeAscii);
        }
        catch (Exception)
        {
            return (new Code128Writer().encode(DefaultBarcodeFallback, BarcodeFormat.CODE_128, 1, 1, hints), DefaultBarcodeFallback);
        }
    }

    private static string NormalizeUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string trimmed = raw.Trim();
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return $"https://{trimmed}";
    }

    private static string EnsureScannableDarkHex(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || !candidate.StartsWith('#') || candidate.Length != 7)
        {
            return SafeDarkHex;
        }

        if (!byte.TryParse(candidate.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) ||
            !byte.TryParse(candidate.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) ||
            !byte.TryParse(candidate.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return SafeDarkHex;
        }

        // Relative luminance check against pure white (#FFFFFF); keep contrast >= 4.5:1 for reliable scans.
        double lum = ((0.2126 * Linear(r)) + (0.7152 * Linear(g)) + (0.0722 * Linear(b)));
        double contrast = 1.05 / (lum + 0.05);
        return contrast >= 4.5 ? candidate : SafeDarkHex;
    }

    private static double Linear(byte channel)
    {
        double s = channel / 255.0;
        return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    private static void AppendRectPath(StringBuilder sb, double x, double y, double w, double h) =>
        sb.AppendFormat(
            CultureInfo.InvariantCulture,
            "M{0:0.##} {1:0.##}h{2:0.##}v{3:0.##}h-{2:0.##}z",
            x,
            y,
            w,
            h);

    private static double ParseDouble(string? raw, double fallback) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? value
            : fallback;

    private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
