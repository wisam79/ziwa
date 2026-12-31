using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Ziwa.Application.Workspace;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;

namespace Ziwa.Application.Stickers;

public static class StickerOperations
{
    private static readonly string[] PrimaryBrandFieldKeys =
        ["company", "org", "name", "brand", "headline", "title", "venue", "sender"];

    private static readonly string[] SecondaryBrandFieldKeys =
        ["subtitle", "role", "department", "note", "footer", "cta"];

    public static StickerNode CreateStickerFromTemplate(
        string templateId,
        double centerXMm,
        double centerYMm,
        int? randomPaletteSeed = null,
        string? fontFamily = null)
    {
        StickerTemplateDefinition def = ParametricStickerCatalog.ResolveTemplate(templateId);
        ImmutableDictionary<string, string> fields = def.Fields.ToImmutableDictionary(f => f.Key, f => f.DefaultValue);
        StickerPalette palette = randomPaletteSeed is int seed
            ? OklchPaletteGenerator.GenerateSmartRandomPalette(seed)
            : def.DefaultPalette;

        var bounds = new RectMm(
            centerXMm - (def.DefaultWidthMm * 0.5),
            centerYMm - (def.DefaultHeightMm * 0.5),
            def.DefaultWidthMm,
            def.DefaultHeightMm);

        string? normalizedFont = string.IsNullOrWhiteSpace(fontFamily) ? null : fontFamily.Trim();

        return new StickerNode(
            Id: NodeId.New(),
            Name: def.TitleAr,
            BoundsMm: bounds,
            TemplateId: def.Id,
            Fields: fields,
            Palette: palette,
            FontFamily: normalizedFont);
    }

    public static ZiwaDocument UpdateStickerInPlace(
        ZiwaDocument doc,
        NodeId stickerId,
        string templateId,
        ImmutableDictionary<string, string> fields,
        StickerPalette palette,
        string? fontFamily = null,
        double? targetWidthMm = null,
        double? targetHeightMm = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(palette);

        PageModel page = doc.ActivePage;
        int idx = -1;
        StickerNode? existing = null;

        for (int i = 0; i < page.Nodes.Length; i++)
        {
            if (page.Nodes[i].Id == stickerId && page.Nodes[i] is StickerNode s)
            {
                idx = i;
                existing = s;
                break;
            }
        }

        if (existing is null || existing.IsLocked)
        {
            return doc;
        }

        StickerTemplateDefinition def = ParametricStickerCatalog.ResolveTemplate(templateId);
        RectMm nextBounds = existing.BoundsMm;
        if (targetWidthMm is double w &&
            targetHeightMm is double h &&
            double.IsFinite(w) &&
            double.IsFinite(h) &&
            w >= 10.0 &&
            h >= 10.0)
        {
            nextBounds = new RectMm(
                existing.BoundsMm.CenterX - (w * 0.5),
                existing.BoundsMm.CenterY - (h * 0.5),
                w,
                h);
        }

        string? nextFont = fontFamily is null
            ? existing.FontFamily
            : string.IsNullOrWhiteSpace(fontFamily)
                ? null
                : fontFamily.Trim();

        StickerNode updated = existing with
        {
            Name = def.TitleAr,
            BoundsMm = nextBounds,
            TemplateId = def.Id,
            Fields = fields,
            Palette = palette,
            FontFamily = nextFont,
        };

        PageModel nextPage = page with { Nodes = page.Nodes.SetItem(idx, updated) };
        return doc with
        {
            Pages = doc.Pages.SetItem(doc.ActivePageIndex, nextPage),
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    public static int ComputeSheetTileCount(
        PageModel page,
        double stickerWidthMm,
        double stickerHeightMm,
        double gapMm = 4.0,
        double marginMm = 6.0)
    {
        ArgumentNullException.ThrowIfNull(page);
        return ComputeCenteredTileRects(page, stickerWidthMm, stickerHeightMm, gapMm, marginMm).Length;
    }

    public static int ComputeEan13CheckDigit(ReadOnlySpan<char> twelveDigits) =>
        StickerCodeMath.ComputeEan13CheckDigit(twelveDigits);

    public static string IncrementSerialValue(string rawValue, int step)
    {
        if (step == 0 || string.IsNullOrWhiteSpace(rawValue))
        {
            return rawValue;
        }

        string normalized = StickerCodeMath.NormalizeDigits(rawValue).Trim();

        if (StickerCodeMath.IsValidEan13(normalized))
        {
            BigInteger baseNum = BigInteger.Parse(normalized[..12], CultureInfo.InvariantCulture);
            BigInteger nextBase = (baseNum + step) % new BigInteger(1_000_000_000_000L);
            if (nextBase < 0)
            {
                nextBase += new BigInteger(1_000_000_000_000L);
            }

            string twelve = nextBase.ToString("D12", CultureInfo.InvariantCulture);
            int check = StickerCodeMath.ComputeEan13CheckDigit(twelve);
            return twelve + check.ToString(CultureInfo.InvariantCulture);
        }

        if (normalized.Length == 12 && StickerCodeMath.IsAllAsciiDigits(normalized))
        {
            BigInteger baseNum = BigInteger.Parse(normalized, CultureInfo.InvariantCulture);
            BigInteger nextBase = (baseNum + step) % new BigInteger(1_000_000_000_000L);
            if (nextBase < 0)
            {
                nextBase += new BigInteger(1_000_000_000_000L);
            }

            return nextBase.ToString("D12", CultureInfo.InvariantCulture);
        }

        int end = normalized.Length - 1;
        while (end >= 0 && (normalized[end] < '0' || normalized[end] > '9'))
        {
            end--;
        }

        if (end < 0)
        {
            return $"{normalized}-{step + 1:D2}";
        }

        int start = end;
        while (start > 0 && normalized[start - 1] is >= '0' and <= '9')
        {
            start--;
        }

        int digitLen = (end - start) + 1;
        BigInteger value = BigInteger.Parse(normalized.AsSpan(start, digitLen), CultureInfo.InvariantCulture) + step;
        if (value < 0)
        {
            value = 0;
        }

        string formatted = value.ToString($"D{digitLen}", CultureInfo.InvariantCulture);
        return string.Concat(normalized.AsSpan(0, start), formatted, normalized.AsSpan(end + 1));
    }

    public static ZiwaDocument FillPageWithStickerSheet(
        ZiwaDocument doc,
        StickerNode templateSticker,
        out ImmutableArray<NodeId> createdIds,
        double gapMm = 4.0,
        double marginMm = 6.0,
        bool autoIncrementSerial = false)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(templateSticker);

        PageModel page = doc.ActivePage;
        ImmutableArray<RectMm> rects = ComputeCenteredTileRects(
            page,
            templateSticker.BoundsMm.Width,
            templateSticker.BoundsMm.Height,
            gapMm,
            marginMm);

        if (rects.IsDefaultOrEmpty)
        {
            createdIds = [];
            return doc;
        }

        StickerTemplateDefinition def = ParametricStickerCatalog.ResolveTemplate(templateSticker.TemplateId);
        string? serialKey = autoIncrementSerial ? def.SerialFieldKey : null;
        string baseSerial = string.Empty;
        if (!string.IsNullOrWhiteSpace(serialKey))
        {
            baseSerial = templateSticker.Fields.TryGetValue(serialKey, out string? existingVal) && !string.IsNullOrWhiteSpace(existingVal)
                ? existingVal
                : def.Fields.FirstOrDefault(f => f.Key == serialKey)?.DefaultValue ?? "0001";
        }

        var idsBuilder = ImmutableArray.CreateBuilder<NodeId>(rects.Length);
        var nodesBuilder = ImmutableArray.CreateBuilder<SceneNode>(page.Nodes.Length + rects.Length);
        nodesBuilder.AddRange(page.Nodes);

        for (int i = 0; i < rects.Length; i++)
        {
            RectMm rect = rects[i];
            NodeId id = NodeId.New();
            idsBuilder.Add(id);

            ImmutableDictionary<string, string> fields = !string.IsNullOrWhiteSpace(serialKey) && i > 0
                ? templateSticker.Fields.SetItem(serialKey, IncrementSerialValue(baseSerial, i))
                : templateSticker.Fields;

            nodesBuilder.Add(templateSticker with
            {
                Id = id,
                BoundsMm = rect,
                Fields = fields,
                RotationDeg = 0.0,
                IsLocked = false,
            });
        }

        createdIds = idsBuilder.MoveToImmutable();
        PageModel nextPage = page with { Nodes = nodesBuilder.MoveToImmutable() };
        return doc with
        {
            Pages = doc.Pages.SetItem(doc.ActivePageIndex, nextPage),
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    public static (ImmutableDictionary<string, string> Fields, StickerPalette Palette) ApplyBrandKit(
        StickerTemplateDefinition template,
        IReadOnlyDictionary<string, string> currentFields,
        StudioBrandKit brandKit,
        StickerHarmonyMode harmony = StickerHarmonyMode.Complementary)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(currentFields);
        ArgumentNullException.ThrowIfNull(brandKit);

        ImmutableDictionary<string, string>.Builder next = ImmutableDictionary.CreateBuilder<string, string>();
        foreach (StickerFieldSpec spec in template.Fields)
        {
            string existing = currentFields.TryGetValue(spec.Key, out string? v) && v is not null
                ? v
                : spec.DefaultValue;
            next[spec.Key] = existing;
        }

        if (!string.IsNullOrWhiteSpace(brandKit.StudioNameAr))
        {
            string? primaryKey = PrimaryBrandFieldKeys.FirstOrDefault(
                k => template.Fields.Any(f => string.Equals(f.Key, k, StringComparison.OrdinalIgnoreCase)));
            if (primaryKey is not null)
            {
                next[primaryKey] = brandKit.StudioNameAr;
            }
        }

        string? phrase = brandKit.SavedPhrases.IsDefaultOrEmpty ? null : brandKit.SavedPhrases[0];
        if (!string.IsNullOrWhiteSpace(phrase))
        {
            string? secondaryKey = SecondaryBrandFieldKeys.FirstOrDefault(
                k => template.Fields.Any(f => string.Equals(f.Key, k, StringComparison.OrdinalIgnoreCase)));
            if (secondaryKey is not null)
            {
                next[secondaryKey] = phrase;
            }
        }

        StickerPalette palette = OklchPaletteGenerator.GeneratePaletteFromPrimaryColor(brandKit.PrimaryColor, harmony);
        return (next.ToImmutable(), palette);
    }

    private static ImmutableArray<RectMm> ComputeCenteredTileRects(
        PageModel page,
        double stickerWidthMm,
        double stickerHeightMm,
        double gapMm,
        double marginMm)
    {
        if (!double.IsFinite(page.WidthMm) || !double.IsFinite(page.HeightMm) ||
            page.WidthMm < 2.0 || page.HeightMm < 2.0 ||
            !double.IsFinite(stickerWidthMm) || !double.IsFinite(stickerHeightMm) ||
            stickerWidthMm <= 0.0 || stickerHeightMm <= 0.0)
        {
            return [];
        }

        double safeGap = double.IsFinite(gapMm) ? Math.Max(0.0, gapMm) : 4.0;
        double safeMargin = double.IsFinite(marginMm) ? Math.Max(0.0, marginMm) : 6.0;

        double tileW = stickerWidthMm;
        double tileH = stickerHeightMm;

        if (tileW > page.WidthMm || tileH > page.HeightMm)
        {
            double shrink = Math.Min((page.WidthMm - 2.0) / tileW, (page.HeightMm - 2.0) / tileH);
            shrink = Math.Max(0.01, shrink);
            tileW = Math.Max(1.0, tileW * shrink);
            tileH = Math.Max(1.0, tileH * shrink);
            safeMargin = 0.0;
        }

        double availW = page.WidthMm - (safeMargin * 2.0);
        double availH = page.HeightMm - (safeMargin * 2.0);
        if (availW < tileW || availH < tileH)
        {
            availW = page.WidthMm;
            availH = page.HeightMm;
        }

        int cols = Math.Max(1, (int)Math.Floor((availW + safeGap + 1e-6) / (tileW + safeGap)));
        int rows = Math.Max(1, (int)Math.Floor((availH + safeGap + 1e-6) / (tileH + safeGap)));

        double totalW = (cols * tileW) + ((cols - 1) * safeGap);
        double totalH = (rows * tileH) + ((rows - 1) * safeGap);
        double startX = Math.Max(0.0, (page.WidthMm - totalW) * 0.5);
        double startY = Math.Max(0.0, (page.HeightMm - totalH) * 0.5);

        var rects = ImmutableArray.CreateBuilder<RectMm>(rows * cols);
        for (int r = 0; r < rows; r++)
        {
            double y = startY + (r * (tileH + safeGap));
            for (int c = 0; c < cols; c++)
            {
                double x = startX + (c * (tileW + safeGap));
                rects.Add(new RectMm(x, y, tileW, tileH));
            }
        }

        return rects.MoveToImmutable();
    }
}
