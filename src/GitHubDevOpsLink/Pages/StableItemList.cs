using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitHubDevOpsLink.Pages;

// Keeps list items stable between rebuilds so the host only sees the differences, not a whole new list.
internal sealed class StableItemList
{
    private readonly object _gate = new();
    private readonly List<IListItem> _current = [];
    private readonly Dictionary<string, IListItem> _known = [];

    // Returns the same item for the same signature. The signature must contain everything that
    // the item shows or captures, so a changed item gets a new instance instead of a stale one.
    public T GetOrCreate<T>(string signature, Func<T> create)
        where T : class, IListItem
    {
        lock (_gate)
        {
            if (!_known.TryGetValue(signature, out var item))
            {
                item = create();
                _known[signature] = item;
            }

            return (T)item;
        }
    }

    // Merges the new items into the list that was returned last time, in place, and returns it.
    public IListItem[] Commit(IEnumerable<IListItem> newItems)
    {
        lock (_gate)
        {
            ListHelpers.InPlaceUpdateList(_current, newItems.Distinct().ToList());

            var kept = new HashSet<IListItem>(_current);
            foreach (string signature in _known.Where(kv => !kept.Contains(kv.Value)).Select(kv => kv.Key).ToList())
            {
                _known.Remove(signature);
            }

            return _current.ToArray();
        }
    }
}
