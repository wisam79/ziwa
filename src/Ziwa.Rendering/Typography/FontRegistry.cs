using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using HarfBuzzSharp;
using SkiaSharp;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Typography;

public sealed class FontRegistry : IDisposable
{
    public const string DefaultFontFamily = "Cairo";

    private const string ResourcePrefix = "Ziwa.Rendering.Resources.Fonts.";

    private readonly record struct FontSource(int Weight, string? Resource = null,
        int Width = (int)SKFontStyleWidth.Normal, SKFontStyleSlant Slant = SKFontStyleSlant.Upright);

    // SkiaSharp 2.88 cannot select variation coordinates on both rendering backends.
    // Keep the original Bold. Other static Cairo faces come from Cairo.ttf's named fvar
    // instances (fontTools.varLib.instancer.instantiateVariableFont with the instance's
    // coordinates and updateFontNames=True). Skia and HarfBuzz thus see identical data.
    private static readonly Dictionary<string, FontSource[]> Bundled = new(StringComparer.OrdinalIgnoreCase)
    {
        [DefaultFontFamily] =
        [
            new(200, "Cairo-ExtraLight.ttf"),
            new(300, "Cairo-Light.ttf"),
            new(400, "Cairo-Regular.ttf"),
            new(500, "Cairo-Medium.ttf"),
            new(600, "Cairo-SemiBold.ttf"),
            new(700, "Cairo-Bold.ttf"),
            new(800, "Cairo-ExtraBold.ttf"),
            new(900, "Cairo-Black.ttf"),
        ],
        ["Tajawal"] = [new(400, "Tajawal-Regular.ttf"), new(700, "Tajawal-Bold.ttf")],
        ["IBM Plex Sans Arabic"] = [new(400, "IBMPlexSansArabic-Regular.ttf"), new(700, "IBMPlexSansArabic-Bold.ttf")],
    };

    private static readonly Lazy<IReadOnlyList<string>> CachedAllFamilies = new(DiscoverAllFamilies);
    private static readonly Lazy<HashSet<string>> FamilyIndex = new(() => new(CachedAllFamilies.Value, StringComparer.OrdinalIgnoreCase));
    private readonly ConcurrentDictionary<string, FontSource[]> _systemSources = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string Family, int Weight), Lazy<SystemFace?>> _systemFaces = new();
    private readonly ConcurrentDictionary<(string Family, int Weight), Lazy<FontEntry>> _bundledFaces = new();
    private bool _disposed;

    public IReadOnlyList<string> RegisteredFamilies { get; } = [.. Bundled.Keys];

    public IReadOnlyList<string> GetAvailableFontFamilies() => CachedAllFamilies.Value;

    private static IReadOnlyList<string> DiscoverAllFamilies()
    {
        var ordered = new List<string>(Bundled.Keys);
        var seen = new HashSet<string>(Bundled.Keys, StringComparer.OrdinalIgnoreCase);

        try
        {
            var systemFamilies = SKFontManager.Default.FontFamilies
                .Where(f => !string.IsNullOrWhiteSpace(f) && !f.StartsWith('@'))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

            foreach (string family in systemFamilies)
            {
                if (seen.Add(family))
                {
                    ordered.Add(family);
                }
            }
        }
        catch
        {
            // Keep bundled fonts only if system font enumeration fails on headless hosts.
        }

        return ordered;
    }

    public bool IsBundledFamily(string? familyName) =>
        familyName is not null && Bundled.ContainsKey(familyName.Trim());

    // Matching an unknown family may silently substitute a system default. Diagnostics need
    // the actual family catalogue, independent of a face's weight and stream size.
    public bool IsFontFamilyAvailable(string? familyName) =>
        !string.IsNullOrWhiteSpace(familyName) && (IsBundledFamily(familyName) || FamilyIndex.Value.Contains(familyName.Trim()));

    public IReadOnlyList<int> GetAvailableWeights(string familyName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        string family = string.IsNullOrWhiteSpace(familyName) ? DefaultFontFamily : familyName.Trim();
        FontSource[] sources = Bundled.TryGetValue(family, out var embedded)
            ? embedded : _systemSources.GetOrAdd(family, DiscoverSystemSources);
        if (sources.Length == 0) { sources = Bundled[DefaultFontFamily]; }
        return sources.Select(s => s.Weight).Where(w => w is >= TextFontWeight.Minimum and <= TextFontWeight.Maximum).Distinct().Order().ToArray();
    }

    public FontEntry ResolveFont(string familyName, int fontWeight)
    {
        int weight = TextFontWeight.Clamp(fontWeight);
        return ResolveSystemFace(familyName, weight)?.Entry ?? ResolveBundled(familyName, weight);
    }

    // RichTextKit shapes the native face itself. Do not copy/pin its entire TTC just to
    // obtain the typeface, or substitute Cairo when it exceeds the HarfBuzz copy limit.
    internal SKTypeface ResolveTypeface(string familyName, int fontWeight)
    {
        int weight = TextFontWeight.Clamp(fontWeight);
        return ResolveSystemFace(familyName, weight)?.Typeface ?? ResolveBundled(familyName, weight).Typeface;
    }

    private SystemFace? ResolveSystemFace(string familyName, int weight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(familyName) || IsBundledFamily(familyName) ||
            !FamilyIndex.Value.TryGetValue(familyName.Trim(), out string? family))
        {
            return null;
        }

        FontSource[] sources = _systemSources.GetOrAdd(family, DiscoverSystemSources);
        if (sources.Length == 0) { return null; }
        FontSource source = Nearest(sources, weight);
        return _systemFaces.GetOrAdd((family, source.Weight), static (key, face) =>
            new Lazy<SystemFace?>(() => MatchSystemFace(key.Family, face)), source).Value;
    }

    private FontEntry ResolveBundled(string familyName, int weight)
    {
        string? requested = familyName?.Trim();
        string family = DefaultFontFamily;
        foreach (string bundled in Bundled.Keys)
        {
            if (bundled.Equals(requested, StringComparison.OrdinalIgnoreCase))
            {
                family = bundled;
                break;
            }
        }
        FontSource source = Nearest(Bundled[family], weight);
        return _bundledFaces.GetOrAdd((family, source.Weight), static (key, resource) =>
            new Lazy<FontEntry>(() => LoadBundledFont(key.Family, resource)), source.Resource!).Value;
    }

    private static FontSource Nearest(FontSource[] sources, int weight)
    {
        FontSource best = sources[0];
        foreach (FontSource source in sources)
        {
            int distance = Math.Abs(source.Weight - weight);
            int bestDistance = Math.Abs(best.Weight - weight);
            if (distance < bestDistance || (distance == bestDistance && source.Weight < best.Weight))
            {
                best = source;
            }
        }

        return best;
    }

    private static FontSource[] DiscoverSystemSources(string family)
    {
        try
        {
            using SKFontStyleSet styles = SKFontManager.Default.GetFontStyles(family);
            var sources = new List<FontSource>();
            for (int i = 0; i < styles.Count; i++)
            {
                using SKFontStyle style = styles[i];
                sources.Add(new FontSource(style.Weight, Width: style.Width, Slant: style.Slant));
            }

            // Prefer upright, normal-width faces without losing condensed-only families.
            return sources.GroupBy(s => (Slanted: s.Slant != SKFontStyleSlant.Upright,
                    WidthDelta: Math.Abs(s.Width - (int)SKFontStyleWidth.Normal)))
                .OrderBy(g => g.Key.Slanted)
                .ThenBy(g => g.Key.WidthDelta)
                .FirstOrDefault()?.ToArray() ?? [];
        }
        catch
        {
            // A font manager may not be available on a headless host.
            return [];
        }
    }

    private sealed class SystemFace(SKTypeface typeface) : IDisposable
    {
        private readonly Lazy<FontEntry?> _entry = new(() => LoadSystemFont(typeface));
        public SKTypeface Typeface { get; } = typeface;
        public FontEntry? Entry => _entry.Value;

        public void Dispose()
        {
            // A successfully created HarfBuzz entry takes ownership of the native face.
            if (_entry.IsValueCreated && _entry.Value is { } entry) { entry.Dispose(); }
            else { Typeface.Dispose(); }
        }
    }

    private static SystemFace? MatchSystemFace(string family, FontSource source)
    {
        SKTypeface? matched = null;
        try
        {
            using var style = new SKFontStyle(source.Weight, source.Width, source.Slant);
            matched = SKFontManager.Default.MatchFamily(family, style);
            if (matched is null || !matched.FamilyName.Equals(family, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var face = new SystemFace(matched);
            matched = null;
            return face;
        }
        catch
        {
            return null;
        }
        finally
        {
            matched?.Dispose();
        }
    }

    private static FontEntry? LoadSystemFont(SKTypeface matched)
    {
        try
        {
            using SKStreamAsset? stream = matched.OpenStream(out int index);
            if (stream is null || stream.Length is <= 0 or > 32 * 1024 * 1024)
            {
                return null;
            }

            byte[] fontBytes = new byte[stream.Length];
            if (stream.Read(fontBytes, fontBytes.Length) != fontBytes.Length)
            {
                return null;
            }

            return CreateEntry(matched.FamilyName, matched, fontBytes, index);
        }
        catch
        {
            return null;
        }
    }

    private static FontEntry LoadBundledFont(string family, string fileName)
    {
        string resourceName = ResourcePrefix + fileName;
        using Stream resourceStream = typeof(FontRegistry).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded font resource '{resourceName}' was not found.");
        byte[] fontBytes = new byte[resourceStream.Length];
        resourceStream.ReadExactly(fontBytes);
        using SKData data = SKData.CreateCopy(fontBytes);
        SKTypeface typeface = SKTypeface.FromData(data)
            ?? throw new InvalidOperationException($"Failed to create SKTypeface from '{resourceName}'.");
        return CreateEntry(family, typeface, fontBytes, 0);
    }

    private static FontEntry CreateEntry(string family, SKTypeface typeface, byte[] fontBytes, int index)
    {
        // HarfBuzz retains the address while the face lives, including across managed GCs.
        var pin = GCHandle.Alloc(fontBytes, GCHandleType.Pinned);
        var blob = new Blob(pin.AddrOfPinnedObject(), fontBytes.Length, MemoryMode.ReadOnly, () => pin.Free());
        var face = new Face(blob, index);
        int unitsPerEm = face.UnitsPerEm > 0 ? face.UnitsPerEm : 1000;
        var hbFont = new Font(face);
        hbFont.SetScale(unitsPerEm, unitsPerEm);
        return new FontEntry(family, typeface, blob, face, hbFont, unitsPerEm);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (Lazy<FontEntry> entry in _bundledFaces.Values)
        {
            if (entry.IsValueCreated) { entry.Value.Dispose(); }
        }

        foreach (Lazy<SystemFace?> face in _systemFaces.Values)
        {
            if (face.IsValueCreated) { face.Value?.Dispose(); }
        }

        _bundledFaces.Clear();
        _systemFaces.Clear();
        _systemSources.Clear();
    }

    public sealed class FontEntry : IDisposable
    {
        internal FontEntry(
            string family,
            SKTypeface typeface,
            Blob blob,
            Face face,
            Font hbFont,
            int unitsPerEm)
        {
            Family = family;
            Weight = typeface.FontWeight;
            Typeface = typeface;
            Blob = blob;
            Face = face;
            HbFont = hbFont;
            UnitsPerEm = unitsPerEm;
        }

        public string Family { get; }
        public int Weight { get; }
        public bool IsBold => Weight >= 600;
        public SKTypeface Typeface { get; }
        public Blob Blob { get; }
        public Face Face { get; }
        public Font HbFont { get; }
        public int UnitsPerEm { get; }

        public void Dispose()
        {
            HbFont.Dispose();
            Face.Dispose();
            Blob.Dispose();
            Typeface.Dispose();
        }
    }
}
