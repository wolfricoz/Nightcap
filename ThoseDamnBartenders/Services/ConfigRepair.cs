using System;
using System.Collections.Generic;

namespace ThoseDamnBartenders.Services;

/// <summary>
/// Repairs configs damaged by the duplicate-on-load bug present before 0.1.1.
///
/// Dalamud serialises plugin configs with Newtonsoft.Json, but <c>Configuration</c> was annotated
/// with <c>System.Text.Json</c> attributes, which Newtonsoft ignores completely. The computed
/// <c>Active</c> property was therefore written out as a second full copy of the active profile,
/// and on load Newtonsoft populated that get-only property by *reusing* the already-deserialised
/// profile and appending to its collections. Every load doubled every list.
///
/// The attributes are fixed, but configs already on disk carry the accumulated duplicates, so
/// they are pruned here at load. Duplicates are exact copies sharing an id, which makes removing
/// by id both safe and unambiguous.
/// </summary>
public static class ConfigRepair
{
    /// <summary>
    /// Removes later entries whose id has already been seen, preserving order.
    /// Returns how many were dropped.
    /// </summary>
    public static int DeduplicateById<T>(List<T> items, Func<T, Guid> idOf)
    {
        if (items.Count < 2) return 0;

        var seen = new HashSet<Guid>();
        var kept = new List<T>(items.Count);

        foreach (var item in items)
        {
            if (!seen.Add(idOf(item))) continue;
            kept.Add(item);
        }

        var removed = items.Count - kept.Count;
        if (removed == 0) return 0;

        items.Clear();
        items.AddRange(kept);
        return removed;
    }
}
