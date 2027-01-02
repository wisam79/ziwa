using System.Collections.Immutable;
using System.Globalization;

namespace Ziwa.Domain.Primitives;

// Zero is the HarfBuzz default: calt on, dlig and ss01..ss20 off. Never expose
// mandatory shaping features (e.g. Arabic rlig, init, medi, fina) as switches.
public readonly record struct OpenTypeFeatures(
    bool DiscretionaryLigatures = false,
    bool DisableContextualAlternates = false,
    int StylisticSets = 0)
{
    public const int StylisticSetCount = 20;

    public static ImmutableArray<string> Tags { get; } =
    [
        "dlig", "calt",
        .. Enumerable.Range(1, StylisticSetCount).Select(i => "ss" + i.ToString("00", CultureInfo.InvariantCulture)),
    ];

    public bool IsEnabled(string tag) => tag switch
    {
        "dlig" => DiscretionaryLigatures,
        "calt" => !DisableContextualAlternates,
        _ => (StylisticSets & SetBit(tag)) != 0,
    };

    public OpenTypeFeatures WithEnabled(string tag, bool enabled) => tag switch
    {
        "dlig" => this with { DiscretionaryLigatures = enabled },
        "calt" => this with { DisableContextualAlternates = !enabled },
        _ => this with { StylisticSets = enabled ? StylisticSets | SetBit(tag) : StylisticSets & ~SetBit(tag) },
    };

    private static int SetBit(string tag) => Tags.IndexOf(tag) is >= 2 and var index ? 1 << (index - 2) : 0;
}
