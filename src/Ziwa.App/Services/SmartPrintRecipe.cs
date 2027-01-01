using System.Globalization;
using Ziwa.Application.Printing;
using Ziwa.Domain.Validation;

namespace Ziwa.App.Services;

// A reusable order, never a snapshot of the project, image rows or printer.
public sealed record SmartPrintRecipe(string Name, SmartPrintSettings Settings, double WidthMm, double HeightMm, double Copies)
{
    internal const int MaxRecipes = 32;
    internal const int MaxNameLength = 48;

    internal static bool ValidLabel(string? value, int limit) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= limit &&
        value.All(c => char.IsLetterOrDigit(c) || c is ' ' or '.' or '-' or '_' or '(' or ')' or '×' or '+' ||
            char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.CurrencySymbol);

    internal static bool ValidCopies(double copies) =>
        copies is >= 1 and <= SmartPrintPlanner.MaxCopies && copies == Math.Truncate(copies);

    internal static bool ValidOrder(double width, double height, double copies) =>
        width is >= 0.01 and <= SchemaValidator.MaxPageDimensionMm &&
        height is >= 0.01 and <= SchemaValidator.MaxPageDimensionMm && ValidCopies(copies);

    internal bool IsValid => ValidLabel(Name, MaxNameLength) && ValidOrder(WidthMm, HeightMm, Copies) &&
        Settings is { MarginMm: >= 0 and <= SchemaValidator.MaxPageDimensionMm, GapMm: >= 0 and <= SchemaValidator.MaxPageDimensionMm };

    internal static IReadOnlyList<SmartPrintRecipe> Normalize(IReadOnlyList<SmartPrintRecipe>? recipes) =>
        (recipes ?? []).Where(r => r is { IsValid: true })
            .Select(r => r with { Name = r.Name.Trim() })
            .DistinctBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxRecipes).ToArray();
}
