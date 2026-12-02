using System;
using System.Linq;

namespace GitHubDevOpsLink.Pages;

internal static class ListSearch
{
    // Every word of the search has to appear in at least one of the fields (case-insensitive).
    public static bool Matches(string search, params string?[] fields)
    {
        string haystack = string.Join(' ', fields.Where(f => !string.IsNullOrEmpty(f)));

        return search
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(word => haystack.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}
