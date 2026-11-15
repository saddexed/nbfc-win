namespace FanControl.Presentation;

/// <summary>Type-to-filter for long lists (the config picker): every word of the query must appear, in any order.</summary>
public static class ListFilter
{
    public static bool Matches(string item, string? query) =>
        string.IsNullOrWhiteSpace(query)
        || query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(term => item.Contains(term, StringComparison.OrdinalIgnoreCase));

    public static List<string> Apply(IEnumerable<string> items, string? query) => items.Where(i => Matches(i, query)).ToList();
}
