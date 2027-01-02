using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ziwa.App.ViewModels;

public sealed record FontPickerItem(string Family, string? Heading, bool IsCurrent)
{
    public bool HasHeading => Heading is not null;
}

/// <summary>A draft menu. Only an explicit choice updates the session's recent families.</summary>
public sealed partial class FontPickerViewModel : ObservableObject
{
    // Both pickers use the same session-owned AvailableFontFamilies collection. Neither a
    // recreated inspector section nor a second workspace should reset or inherit its history.
    private static readonly ConditionalWeakTable<IEnumerable<string>, List<string>> Recents = new();
    private static readonly Dictionary<string, string> BundledAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Cairo"] = "كايرو",
        ["Tajawal"] = "تجوال",
        ["IBM Plex Sans Arabic"] = "آي بي إم بلكس عربي",
    };

    private readonly List<string> _recent;
    private readonly List<(string Family, string Group, string SearchKey)> _families = [];
    private readonly string? _current;

    [ObservableProperty] private string? _query;

    public IReadOnlyList<FontPickerItem> Results { get; private set; }
    public bool IsEmpty => Results.Count == 0;

    public FontPickerViewModel(IEnumerable<string> available, string? current)
    {
        _current = current;
        _recent = Recents.GetOrCreateValue(available);
        var remaining = new HashSet<string>(available.Where(name => !string.IsNullOrWhiteSpace(name)), StringComparer.OrdinalIgnoreCase);

        void Add(string name, string group)
        {
            if (remaining.TryGetValue(name, out string? family))
            {
                remaining.Remove(family);
                string key = BundledAliases.TryGetValue(family, out string? alias) ? $"{family} {alias}" : family;
                _families.Add((family, group, ArabicSearch.Key(key)));
            }
        }

        foreach (string family in _recent) { Add(family, "الأخيرة"); }
        foreach (string family in BundledAliases.Keys) { Add(family, "المضمّنة"); }
        foreach (string family in remaining.Order(StringComparer.OrdinalIgnoreCase))
        {
            _families.Add((family, "النظام", ArabicSearch.Key(family)));
        }
        Results = Filter();
    }

    partial void OnQueryChanged(string? value)
    {
        Results = Filter();
        OnPropertyChanged(nameof(Results));
        OnPropertyChanged(nameof(IsEmpty));
    }

    internal void Remember(string family)
    {
        _recent.RemoveAll(name => StringComparer.OrdinalIgnoreCase.Equals(name, family));
        _recent.Insert(0, family);
        if (_recent.Count > 5) { _recent.RemoveAt(_recent.Count - 1); }
    }

    private List<FontPickerItem> Filter()
    {
        string key = ArabicSearch.Key(Query ?? string.Empty).Trim();
        List<FontPickerItem> matches = [];
        string? previous = null;
        foreach (var (family, group, searchKey) in _families)
        {
            if (!searchKey.Contains(key, StringComparison.OrdinalIgnoreCase)) { continue; }
            matches.Add(new(family, group == previous ? null : group, StringComparer.OrdinalIgnoreCase.Equals(_current, family)));
            previous = group;
        }
        return matches;
    }
}
