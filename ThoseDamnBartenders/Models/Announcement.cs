using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace ThoseDamnBartenders.Models;

/// <summary>
/// A recurring advertisement rotation. Each announcement runs its own independent timer,
/// and can either carry its own lines or defer to a macro from the library.
/// </summary>
public class Announcement
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "New Announcement";

    public bool Enabled { get; set; }

    /// <summary>Seconds between firings.</summary>
    public int IntervalSeconds { get; set; } = 300;

    /// <summary>Random extra delay of 0..Jitter seconds, so the timing is not robotic.</summary>
    public int JitterSeconds { get; set; } = 15;

    /// <summary>Used when <see cref="MacroId"/> is null. One entry is emitted per firing.</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> Lines { get; set; } = new();

    /// <summary>When set, the announcement plays this macro instead of its own lines.</summary>
    public Guid? MacroId { get; set; }

    public ChatChannel Channel { get; set; } = ChatChannel.Shout;

    public string CustomPrefix { get; set; } = string.Empty;

    public DeliveryMode Mode { get; set; } = DeliveryMode.Inherit;

    /// <summary>Pick a random line rather than cycling in order.</summary>
    public bool RandomOrder { get; set; }

    /// <summary>Only fire while a night session is open.</summary>
    public bool OnlyWhileNightActive { get; set; } = true;

    /// <summary>Only fire while inside a housing zone (where venues live).</summary>
    public bool OnlyInHousingZone { get; set; }

    // --- runtime state, not persisted meaningfully ---

    // Newtonsoft's attribute, not System.Text.Json's — Dalamud serialises plugin configs with
    // Newtonsoft, which ignores the System.Text.Json ones entirely.

    [JsonIgnore]
    public long NextFireTick { get; set; }

    [JsonIgnore]
    public int Cursor { get; set; }
}
