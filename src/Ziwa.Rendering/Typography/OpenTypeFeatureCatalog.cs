using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using HarfBuzzSharp;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Typography;

internal static class OpenTypeFeatureCatalog
{
    // Match the actual face (including TTC index and weight), without extending its lifetime.
    private static readonly ConditionalWeakTable<FontRegistry.FontEntry, IReadOnlyList<string>> Cache = new();

    public static IReadOnlyList<string> GetTags(FontRegistry.FontEntry entry) => Cache.GetValue(entry, Discover);

    public static Feature[] GetOverrides(FontRegistry.FontEntry entry, OpenTypeFeatures preferences)
    {
        if (preferences == default)
        {
            return [];
        }

        var overrides = new List<Feature>();
        foreach (string tag in GetTags(entry))
        {
            bool enabled = preferences.IsEnabled(tag);
            if (enabled != default(OpenTypeFeatures).IsEnabled(tag))
            {
                overrides.Add(new Feature(Tag.Parse(tag), enabled ? 1u : 0u, 0, uint.MaxValue));
            }
        }

        return overrides.ToArray();
    }

    private static IReadOnlyList<string> Discover(FontRegistry.FontEntry entry)
    {
        // GSUB 1.0 and 1.1 both store the FeatureList offset at byte 6. Its records
        // contain a four-byte tag followed by a Feature offset relative to that list.
        using Blob blob = entry.Face.ReferenceTable(new Tag('G', 'S', 'U', 'B'));
        if (blob.Length < 10)
        {
            return [];
        }

        ReadOnlySpan<byte> table = blob.AsSpan();
        int start = BinaryPrimitives.ReadUInt16BigEndian(table[6..]);
        if (start < 10 || start > table.Length - 2)
        {
            return [];
        }

        var list = table[start..];
        int count = BinaryPrimitives.ReadUInt16BigEndian(list);
        int recordsEnd = 2 + count * 6;
        if (recordsEnd > list.Length)
        {
            return [];
        }

        var found = new HashSet<uint>();
        for (int i = 2; i < recordsEnd; i += 6)
        {
            int offset = BinaryPrimitives.ReadUInt16BigEndian(list[(i + 4)..]);
            if (offset < recordsEnd || offset > list.Length - 4)
            {
                continue;
            }

            int lookupCount = BinaryPrimitives.ReadUInt16BigEndian(list[(offset + 2)..]);
            if (lookupCount > 0 && offset + 4 + lookupCount * 2 <= list.Length)
            {
                found.Add(BinaryPrimitives.ReadUInt32BigEndian(list[i..]));
            }
        }

        return OpenTypeFeatures.Tags.Where(tag => found.Contains(Tag.Parse(tag))).ToList().AsReadOnly();
    }
}
