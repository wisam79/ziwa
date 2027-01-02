namespace Ziwa.App.Services;

public sealed record TextStyleFavorite(string Name, TextStyleSnapshot Style)
{
    internal const int MaxFavorites = 32;
    public const int MaxNameLength = 48;

    internal static bool IsValidName(string? name) => SmartPrintRecipe.ValidLabel(name, MaxNameLength);

    internal static IReadOnlyList<TextStyleFavorite> Normalize(IReadOnlyList<TextStyleFavorite>? favorites) =>
        (favorites ?? []).Where(f => f is { Style.IsValid: true } && IsValidName(f.Name))
            .Select(f => f with { Name = f.Name.Trim() })
            .DistinctBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxFavorites).ToArray();
}
