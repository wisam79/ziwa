using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.InteropServices;
using HarfBuzzSharp;
using SkiaSharp;

namespace Ziwa.Rendering.Typography;

public sealed class FontRegistry : IDisposable
{
    public const string DefaultFontFamily = "Cairo";

    private const string ResourcePrefix = "Ziwa.Rendering.Resources.Fonts.";

    private static readonly IReadOnlyDictionary<(string Family, bool Bold), string> FontResourceMap =
        new Dictionary<(string Family, bool Bold), string>
        {
            [("Cairo", false)] = "Cairo.ttf",
            [("Cairo", true)] = "Cairo-Bold.ttf",
            [("Tajawal", false)] = "Tajawal-Regular.ttf",
            [("Tajawal", true)] = "Tajawal-Bold.ttf",
            [("IBM Plex Sans Arabic", false)] = "IBMPlexSansArabic-Regular.ttf",
            [("IBM Plex Sans Arabic", true)] = "IBMPlexSansArabic-Bold.ttf",
        };

    private static readonly Lazy<IReadOnlyList<string>> CachedAllFamilies = new(DiscoverAllFamilies);

    private readonly ConcurrentDictionary<(string Family, bool Bold), FontEntry> _cache = new();
    private bool _disposed;

    public IReadOnlyList<string> RegisteredFamilies { get; } =
    [
        "Cairo",
        "Tajawal",
        "IBM Plex Sans Arabic",
    ];

    public IReadOnlyList<string> GetAvailableFontFamilies() => CachedAllFamilies.Value;

    private static IReadOnlyList<string> DiscoverAllFamilies()
    {
        string[] bundled = ["Cairo", "Tajawal", "IBM Plex Sans Arabic"];
        var ordered = new List<string>(bundled);
        var seen = new HashSet<string>(bundled, StringComparer.OrdinalIgnoreCase);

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

    public bool IsBundledFamily(string? familyName)
    {
        if (string.IsNullOrWhiteSpace(familyName))
        {
            return false;
        }

        return familyName.Equals("Cairo", StringComparison.OrdinalIgnoreCase) ||
               familyName.Equals("Tajawal", StringComparison.OrdinalIgnoreCase) ||
               familyName.Equals("IBM Plex Sans Arabic", StringComparison.OrdinalIgnoreCase);
    }

    public FontEntry ResolveFont(string familyName, int fontWeight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        bool isBold = fontWeight >= 600;
        if (TryNormalizeBundledFamily(familyName, out string bundledFamily))
        {
            return _cache.GetOrAdd((bundledFamily, isBold), key => LoadFontEntry(key.Family, key.Bold));
        }

        string trimmed = string.IsNullOrWhiteSpace(familyName) ? DefaultFontFamily : familyName.Trim();
        return _cache.GetOrAdd((trimmed, isBold), key => LoadSystemOrFallbackFontEntry(key.Family, key.Bold));
    }

    private static bool TryNormalizeBundledFamily(string? familyName, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(familyName))
        {
            normalized = DefaultFontFamily;
            return true;
        }

        if (familyName.Equals("Cairo", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "Cairo";
            return true;
        }

        if (familyName.Equals("Tajawal", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "Tajawal";
            return true;
        }

        if (familyName.Equals("IBM Plex Sans Arabic", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "IBM Plex Sans Arabic";
            return true;
        }

        normalized = string.Empty;
        return false;
    }

    private static FontEntry LoadSystemOrFallbackFontEntry(string family, bool isBold)
    {
        try
        {
            var weight = isBold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
            var style = new SKFontStyle(weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
            SKTypeface? matched = SKFontManager.Default.MatchFamily(family, style);
            if (matched is not null && matched.FamilyName.Equals(family, StringComparison.OrdinalIgnoreCase))
            {
                using SKStreamAsset? stream = matched.OpenStream();
                if (stream is not null && stream.Length > 0 && stream.Length <= 32 * 1024 * 1024)
                {
                    byte[] fontBytes = new byte[stream.Length];
                    int read = stream.Read(fontBytes, fontBytes.Length);
                    if (read > 0)
                    {
                        if (read != fontBytes.Length)
                        {
                            Array.Resize(ref fontBytes, read);
                        }

                        var pinHandle = GCHandle.Alloc(fontBytes, GCHandleType.Pinned);
                        var blob = new Blob(pinHandle.AddrOfPinnedObject(), fontBytes.Length, MemoryMode.ReadOnly, () =>
                        {
                            if (pinHandle.IsAllocated)
                            {
                                pinHandle.Free();
                            }
                        });

                        var face = new Face(blob, 0);
                        int unitsPerEm = face.UnitsPerEm > 0 ? face.UnitsPerEm : 1000;
                        var hbFont = new Font(face);
                        hbFont.SetScale(unitsPerEm, unitsPerEm);
                        return new FontEntry(matched.FamilyName, isBold, matched, blob, face, hbFont, unitsPerEm);
                    }
                }

                matched.Dispose();
            }
            else
            {
                matched?.Dispose();
            }
        }
        catch
        {
            // Fallback cleanly to bundled Arabic font.
        }

        return LoadFontEntry(DefaultFontFamily, isBold);
    }

    private static FontEntry LoadFontEntry(string family, bool isBold)
    {
        string fileName = FontResourceMap[(family, isBold)];
        string resourceName = ResourcePrefix + fileName;
        Assembly assembly = typeof(FontRegistry).Assembly;

        using Stream? resourceStream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded font resource '{resourceName}' was not found.");

        using var bufferStream = new MemoryStream();
        resourceStream.CopyTo(bufferStream);
        byte[] fontBytes = bufferStream.ToArray();

        SKTypeface typeface = SKTypeface.FromData(SKData.CreateCopy(fontBytes))
            ?? throw new InvalidOperationException($"Failed to create SKTypeface from '{resourceName}'.");

        var pinHandle = GCHandle.Alloc(fontBytes, GCHandleType.Pinned);
        var blob = new Blob(pinHandle.AddrOfPinnedObject(), fontBytes.Length, MemoryMode.ReadOnly, () =>
        {
            if (pinHandle.IsAllocated)
            {
                pinHandle.Free();
            }
        });

        var face = new Face(blob, 0);
        int unitsPerEm = face.UnitsPerEm > 0 ? face.UnitsPerEm : 1000;
        var hbFont = new Font(face);
        hbFont.SetScale(unitsPerEm, unitsPerEm);

        return new FontEntry(family, isBold, typeface, blob, face, hbFont, unitsPerEm);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (FontEntry entry in _cache.Values)
        {
            entry.Dispose();
        }

        _cache.Clear();
    }

    public sealed class FontEntry : IDisposable
    {
        internal FontEntry(
            string family,
            bool isBold,
            SKTypeface typeface,
            Blob blob,
            Face face,
            Font hbFont,
            int unitsPerEm)
        {
            Family = family;
            IsBold = isBold;
            Typeface = typeface;
            Blob = blob;
            Face = face;
            HbFont = hbFont;
            UnitsPerEm = unitsPerEm;
        }

        public string Family { get; }
        public bool IsBold { get; }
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
