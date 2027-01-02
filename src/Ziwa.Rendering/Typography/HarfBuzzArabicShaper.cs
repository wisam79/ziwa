using System.Collections.Immutable;
using System.Globalization;
using HarfBuzzSharp;
using SkiaSharp;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Typography;

public readonly record struct ShapedGlyph(
    ushort GlyphId,
    float XMm,
    float YOffsetMm,
    float AdvanceMm,
    uint Cluster,
    int SourceIndex,
    bool IsRightToLeft)
{
    // The cursor advances across the gap; the curve tangent belongs to the glyph itself.
    internal float TrackingAfterMm { get; init; }
}

public sealed record ShapedLineResult(
    ImmutableArray<ShapedGlyph> Glyphs,
    float TotalAdvanceMm,
    float AscentMm,
    float DescentMm);

public sealed class HarfBuzzArabicShaper
{
    private const int MaxShapeCacheEntries = 512;

    private readonly record struct ShapeCacheKey(
        string Line,
        string FontFamily,
        int FontWeight,
        long FontSizeMmScaled,
        TextDirectionMode DirectionMode,
        double LetterSpacingEm,
        bool AreaText,
        OpenTypeFeatures Features);

    private sealed record ShapeCacheEntry(ShapeCacheKey Key, ShapedLineResult Value);

    private readonly FontRegistry _fontRegistry;
    public FontRegistry FontRegistry => _fontRegistry;
    private readonly Lock _shapeCacheLock = new();
    private readonly Dictionary<ShapeCacheKey, LinkedListNode<ShapeCacheEntry>> _shapeCache = new();
    private readonly LinkedList<ShapeCacheEntry> _shapeLru = new();

    public HarfBuzzArabicShaper(FontRegistry fontRegistry)
    {
        _fontRegistry = fontRegistry;
    }

    public ShapedLineResult ShapeLine(
        string line,
        string fontFamily,
        int fontWeight,
        double fontSizeMm,
        TextDirectionMode directionMode,
        double letterSpacingEm = 0.0,
        OpenTypeFeatures features = default) =>
        ShapeLine(line, fontFamily, fontWeight, fontSizeMm, directionMode, letterSpacingEm, areaText: false, features);

    internal ShapedLineResult ShapeLine(
        string line,
        string fontFamily,
        int fontWeight,
        double fontSizeMm,
        TextDirectionMode directionMode,
        double letterSpacingEm,
        bool areaText,
        OpenTypeFeatures features)
    {
        var cacheKey = new ShapeCacheKey(
            line,
            fontFamily,
            fontWeight,
            (long)Math.Round(fontSizeMm * 10000.0),
            directionMode,
            letterSpacingEm,
            areaText,
            features);

        if (TryGetCachedShape(cacheKey, out ShapedLineResult? cached))
        {
            return cached!;
        }

        ShapedLineResult computed = ShapeLineCore(
            line,
            fontFamily,
            fontWeight,
            fontSizeMm,
            directionMode,
            letterSpacingEm,
            areaText,
            features);

        // Cache lines up to 512 chars to avoid bloating memory with huge pasted paragraphs.
        if (line.Length <= 512)
        {
            return StoreCachedShape(cacheKey, computed);
        }

        return computed;
    }

    private bool TryGetCachedShape(ShapeCacheKey cacheKey, out ShapedLineResult? result)
    {
        lock (_shapeCacheLock)
        {
            if (_shapeCache.TryGetValue(cacheKey, out LinkedListNode<ShapeCacheEntry>? hit))
            {
                _shapeLru.Remove(hit);
                _shapeLru.AddFirst(hit);
                result = hit.Value.Value;
                return true;
            }
        }

        result = null;
        return false;
    }

    private ShapedLineResult StoreCachedShape(ShapeCacheKey cacheKey, ShapedLineResult computed)
    {
        lock (_shapeCacheLock)
        {
            if (_shapeCache.TryGetValue(cacheKey, out LinkedListNode<ShapeCacheEntry>? existing))
            {
                _shapeLru.Remove(existing);
                _shapeLru.AddFirst(existing);
                return existing.Value.Value;
            }

            LinkedListNode<ShapeCacheEntry> node = _shapeLru.AddFirst(new ShapeCacheEntry(cacheKey, computed));
            _shapeCache[cacheKey] = node;
            while (_shapeCache.Count > MaxShapeCacheEntries && _shapeLru.Last is { } tail)
            {
                _shapeCache.Remove(tail.Value.Key);
                _shapeLru.RemoveLast();
            }
        }

        return computed;
    }

    private ShapedLineResult ShapeLineCore(
        string line,
        string fontFamily,
        int fontWeight,
        double fontSizeMm,
        TextDirectionMode directionMode,
        double letterSpacingEm,
        bool areaText,
        OpenTypeFeatures features)
    {
        FontRegistry.FontEntry entry = _fontRegistry.ResolveFont(fontFamily, fontWeight);
        using SKFont skFont = CreateSkFont(entry.Typeface, fontSizeMm);
        SKFontMetrics metrics = skFont.Metrics;
        float ascent = -metrics.Ascent;
        float descent = metrics.Descent;

        if (string.IsNullOrEmpty(line))
        {
            return new ShapedLineResult([], 0f, ascent, descent);
        }

        bool baseIsRtl = ResolveBaseDirectionIsRtl(line, directionMode, areaText);
        List<TextRun> visualRuns = SplitAndOrderVisualRuns(line, baseIsRtl, areaText);

        var glyphs = ImmutableArray.CreateBuilder<ShapedGlyph>();
        float scale = (float)fontSizeMm / entry.UnitsPerEm;
        Feature[] overrides = OpenTypeFeatureCatalog.GetOverrides(entry, features);
        float cursorX = 0f;
        uint clusterBase = 0;

        foreach (TextRun run in visualRuns)
        {
            using var hbBuffer = new HarfBuzzSharp.Buffer();
            hbBuffer.Direction = run.IsRtl ? Direction.RightToLeft : Direction.LeftToRight;
            hbBuffer.Script = run.IsHebrew
                ? Script.Hebrew
                : run.IsArabic ? Script.Arabic : Script.Latin;
            hbBuffer.AddUtf16(run.Text);

            entry.HbFont.Shape(hbBuffer, overrides);

            ReadOnlySpan<GlyphInfo> infos = hbBuffer.GetGlyphInfoSpan();
            ReadOnlySpan<GlyphPosition> positions = hbBuffer.GetGlyphPositionSpan();

            for (int i = 0; i < infos.Length; i++)
            {
                float xOffsetMm = positions[i].XOffset * scale;
                float yOffsetMm = positions[i].YOffset * scale;
                float advanceMm = Math.Max(0f, positions[i].XAdvance * scale);

                glyphs.Add(new ShapedGlyph(
                    GlyphId: (ushort)infos[i].Codepoint,
                    XMm: cursorX + xOffsetMm,
                    YOffsetMm: yOffsetMm,
                    AdvanceMm: advanceMm,
                    Cluster: clusterBase + infos[i].Cluster,
                    SourceIndex: run.SourceStart + (int)infos[i].Cluster,
                    IsRightToLeft: run.IsRtl));

                cursorX += advanceMm;
            }

            // HarfBuzz restarts cluster numbers at 0 for each run. Offset them so adjacent runs
            // never share a cluster id when glyphs are grouped on a curve.
            clusterBase += (uint)run.Text.Length + 1;
        }

        if (letterSpacingEm != 0)
        {
            cursorX += TrackClusters(glyphs, line, (float)(letterSpacingEm * fontSizeMm));
        }

        return new ShapedLineResult(glyphs.ToImmutable(), cursorX, ascent, descent);
    }

    // Only add a gap once the next advancing cluster exists, even across a BiDi run
    // boundary. Zero-width controls and marks never create their own tracking stops.
    private static float TrackClusters(ImmutableArray<ShapedGlyph>.Builder glyphs, string line, float spacing)
    {
        float shift = 0;
        int previous = -1;
        for (int start = 0; start < glyphs.Count;)
        {
            int end = start;
            int advancing = -1;
            while (end < glyphs.Count && glyphs[end].Cluster == glyphs[start].Cluster)
            {
                if (glyphs[end].AdvanceMm > 0)
                {
                    advancing = end;
                }

                end++;
            }

            if (advancing >= 0)
            {
                if (previous >= 0)
                {
                    var left = glyphs[previous];
                    if (!IsArabicLetterOrMark(line[left.SourceIndex]) || !IsArabicLetterOrMark(line[glyphs[start].SourceIndex]))
                    {
                        float gap = Math.Max(spacing, -0.99f * left.AdvanceMm);
                        glyphs[previous] = left with { AdvanceMm = left.AdvanceMm + gap, TrackingAfterMm = gap };
                        shift += gap;
                    }
                }

                previous = advancing;
            }

            for (int i = start; i < end; i++)
            {
                glyphs[i] = glyphs[i] with { XMm = glyphs[i].XMm + shift };
            }

            start = end;
        }

        return shift;
    }

    public SKTextBlob? BuildTextBlob(
        ShapedLineResult shaped,
        string fontFamily,
        int fontWeight,
        double fontSizeMm,
        float originXMm,
        float baselineYMm,
        bool isItalic = false)
    {
        if (shaped.Glyphs.IsDefaultOrEmpty)
        {
            return null;
        }

        FontRegistry.FontEntry entry = _fontRegistry.ResolveFont(fontFamily, fontWeight);
        using SKFont skFont = CreateSkFont(entry.Typeface, fontSizeMm, isItalic);
        using var builder = new SKTextBlobBuilder();

        SKPositionedRunBuffer runBuffer = builder.AllocatePositionedRun(skFont, shaped.Glyphs.Length);
        Span<ushort> glyphIds = runBuffer.GetGlyphSpan();
        Span<SKPoint> positions = runBuffer.GetPositionSpan();

        for (int i = 0; i < shaped.Glyphs.Length; i++)
        {
            ShapedGlyph g = shaped.Glyphs[i];
            glyphIds[i] = g.GlyphId;
            // HarfBuzz +Y points upward; Skia +Y points downward.
            positions[i] = new SKPoint(originXMm + g.XMm, baselineYMm - g.YOffsetMm);
        }

        return builder.Build();
    }

    public static bool ResolveBaseDirectionIsRtl(string text, TextDirectionMode mode, bool areaText = false)
    {
        if (mode != TextDirectionMode.AutoRtl)
        {
            return mode == TextDirectionMode.Rtl;
        }

        foreach (char c in text)
        {
            // Digits participate in an LTR run, but do not choose a paragraph's base direction.
            if (areaText && !char.IsLetter(c))
            {
                continue;
            }

            if (IsArabicChar(c) || IsHebrewChar(c))
            {
                return true;
            }

            if (areaText || IsLatinLetter(c))
            {
                return false;
            }
        }

        return true;
    }

    public static List<TextRun> SplitAndOrderVisualRuns(string text, bool baseIsRtl) =>
        SplitAndOrderVisualRuns(text, baseIsRtl, areaText: false);

    private static List<TextRun> SplitAndOrderVisualRuns(string text, bool baseIsRtl, bool areaText)
    {
        var runs = new List<TextRun>();
        if (string.IsNullOrEmpty(text))
        {
            return runs;
        }

        bool currentRtl = baseIsRtl;
        CharBidiClass currentScript = CharBidiClass.Neutral;
        var previous = CharBidiClass.Neutral;
        int runStart = 0;
        for (int i = 0; i < text.Length;)
        {
            int start = i;
            CharBidiClass kind = Classify(text[i++], areaText);
            bool rtl;
            CharBidiClass script = CharBidiClass.Neutral;
            if (kind != CharBidiClass.Neutral)
            {
                rtl = IsRtlKind(kind);
                script = rtl ? kind : CharBidiClass.Neutral;
                previous = kind;
                // Keep combining marks and joining controls in their base character's shaping run.
                while (areaText && i < text.Length && IsMarkOrJoinControl(text[i]))
                {
                    i++;
                }
            }
            else
            {
                // Resolve the whole neutral span at once rather than scanning both ways per character.
                while (i < text.Length && Classify(text[i], areaText) == CharBidiClass.Neutral)
                {
                    i++;
                }

                var next = i < text.Length ? Classify(text[i], areaText) : CharBidiClass.Neutral;
                rtl = previous == next && next != CharBidiClass.Neutral
                    ? IsRtlKind(next)
                    : baseIsRtl && currentRtl;
            }

            if (rtl != currentRtl || (rtl && script != CharBidiClass.Neutral && currentScript != CharBidiClass.Neutral && script != currentScript))
            {
                if (start > runStart)
                {
                    runs.Add(new TextRun(text[runStart..start], currentRtl, currentScript == CharBidiClass.RtlArabic, currentScript == CharBidiClass.RtlHebrew, runStart));
                }

                currentRtl = rtl;
                currentScript = script;
                runStart = start;
            }
            else if (rtl && currentScript == CharBidiClass.Neutral)
            {
                currentScript = script;
            }
        }

        if (runStart < text.Length)
        {
            runs.Add(new TextRun(text[runStart..], currentRtl, currentScript == CharBidiClass.RtlArabic, currentScript == CharBidiClass.RtlHebrew, runStart));
        }

        if (baseIsRtl)
        {
            runs.Reverse();
        }

        return runs;
    }

    private static CharBidiClass Classify(char c, bool areaText)
    {
        // The old free/curved classifier treats the entire Arabic block (including digits) as RTL.
        // Keep its pixels; only opt-in area text gets directional number runs and inherited marks.
        if (areaText && !char.IsLetter(c))
        {
            return char.IsDigit(c) ? CharBidiClass.Ltr : CharBidiClass.Neutral;
        }

        if (IsArabicChar(c))
        {
            return CharBidiClass.RtlArabic;
        }

        if (IsHebrewChar(c))
        {
            return CharBidiClass.RtlHebrew;
        }

        return areaText || IsLatinLetter(c) || char.IsAsciiDigit(c) ? CharBidiClass.Ltr : CharBidiClass.Neutral;
    }

    private static bool IsRtlKind(CharBidiClass kind) =>
        kind is CharBidiClass.RtlArabic or CharBidiClass.RtlHebrew;

    private static bool IsMarkOrJoinControl(char c) =>
        c is '\u200C' or '\u200D' || char.GetUnicodeCategory(c) is
            UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    internal static bool IsArabicLetter(char c) => IsArabicChar(c) && char.IsLetter(c);

    internal static bool IsArabicLetterOrMark(char c) => IsArabicLetter(c) || IsMarkOrJoinControl(c);

    private static bool IsArabicChar(char c) =>
        (c >= '\u0600' && c <= '\u06FF') ||
        (c >= '\u0750' && c <= '\u077F') ||
        (c >= '\u08A0' && c <= '\u08FF') ||
        (c >= '\uFB50' && c <= '\uFDFF') ||
        (c >= '\uFE70' && c <= '\uFEFF');

    private static bool IsHebrewChar(char c) => c >= '\u0590' && c <= '\u05FF';

    private static bool IsLatinLetter(char c) =>
        (c >= 'A' && c <= 'Z') ||
        (c >= 'a' && c <= 'z') ||
        (c >= '\u00C0' && c <= '\u024F');

    private static SKFont CreateSkFont(SKTypeface typeface, double fontSizeMm, bool isItalic = false)
    {
        return new SKFont(typeface, (float)fontSizeMm)
        {
            LinearMetrics = true,
            Subpixel = true,
            Hinting = SKFontHinting.None,
            Edging = SKFontEdging.Antialias,
            SkewX = isItalic ? -0.20f : 0f,
        };
    }

    public readonly record struct TextRun(string Text, bool IsRtl, bool IsArabic, bool IsHebrew = false, int SourceStart = 0);

    private enum CharBidiClass
    {
        RtlArabic,
        RtlHebrew,
        Ltr,
        Neutral,
    }
}
