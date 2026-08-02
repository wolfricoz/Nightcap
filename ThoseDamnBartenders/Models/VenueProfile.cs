using System;
using System.Collections.Generic;

namespace ThoseDamnBartenders.Models;

/// <summary>
/// Everything specific to one venue: its menu, its macros, its adverts, its rota.
///
/// Working two venues used to mean editing all of that between shifts, so it is grouped into a
/// profile that can be switched in one click. Global preferences stay on <c>Configuration</c>.
/// </summary>
public class VenueProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "Default";

    // ---------------------------------------------------------------- content

    public List<Drink> Drinks { get; set; } = new();

    public List<MacroEntry> Macros { get; set; } = new();

    public List<Announcement> Announcements { get; set; } = new();

    public List<ShiftSlot> Shifts { get; set; } = new();

    /// <summary>The free-form order scratchpad.</summary>
    public string OrderScratchpad { get; set; } = string.Empty;

    // ---------------------------------------------------------------- venue link

    /// <summary>The ffxivvenues.com venue id this profile is synced to, if any.</summary>
    public string? VenueId { get; set; }

    public string? VenueName { get; set; }

    public DateTime? VenueLastSyncedUtc { get; set; }

    /// <summary>Name substituted for the {venue} placeholder.</summary>
    public string VenueDisplayName { get; set; } = string.Empty;

    // ---------------------------------------------------------------- targets

    /// <summary>Tip goal for a single night, in gil. Zero means no goal.</summary>
    public long NightlyTarget { get; set; }

    /// <summary>Tip goal for a reporting week, in gil. Zero means no goal.</summary>
    public long WeeklyTarget { get; set; }

    public VenueProfile Clone(string newName) => new()
    {
        Id = Guid.NewGuid(),
        Name = newName,
        Drinks = Drinks.ConvertAll(d => d.Clone()),
        Macros = Macros.ConvertAll(m => m.Clone()),
        Announcements = new List<Announcement>(Announcements),
        Shifts = new List<ShiftSlot>(Shifts),
        OrderScratchpad = OrderScratchpad,
        VenueId = VenueId,
        VenueName = VenueName,
        VenueDisplayName = VenueDisplayName,
        NightlyTarget = NightlyTarget,
        WeeklyTarget = WeeklyTarget,
    };
}
