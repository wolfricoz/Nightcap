using System;

namespace ThoseDamnBartenders.Models;

/// <summary>A single gil movement in the ledger.</summary>
public class TipEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Always stored in UTC. Bucketed into nights and weeks on read.</summary>
    public DateTime Utc { get; set; } = DateTime.UtcNow;

    public long Gil { get; set; }

    public string Customer { get; set; } = string.Empty;

    /// <summary>Set when this entry was logged by closing an order ticket.</summary>
    public Guid? TicketId { get; set; }

    public string Note { get; set; } = string.Empty;

    /// <summary>Only <see cref="EntryKind.Tip"/> counts toward any headline total.</summary>
    public EntryKind Kind { get; set; } = EntryKind.Tip;

    /// <summary>The night session this was logged during, if any.</summary>
    public Guid? SessionId { get; set; }
}

/// <summary>A bracketed shift, started and ended manually so it survives crossing midnight.</summary>
public class NightSession
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public DateTime StartUtc { get; set; } = DateTime.UtcNow;

    public DateTime? EndUtc { get; set; }

    public string Venue { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    public bool IsOpen => EndUtc is null;

    public TimeSpan Duration => (EndUtc ?? DateTime.UtcNow) - StartUtc;
}
