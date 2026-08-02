using System;
using System.Collections.Generic;

namespace ThoseDamnBartenders.Models;

public class OrderLine
{
    public Guid DrinkId { get; set; }

    /// <summary>Snapshot of the drink name, so archived tickets survive menu edits.</summary>
    public string DrinkName { get; set; } = string.Empty;

    /// <summary>Snapshot of the price at the time of ordering.</summary>
    public int UnitPrice { get; set; }

    public int Quantity { get; set; } = 1;

    public int LineTotal => UnitPrice * Quantity;
}

/// <summary>One customer's order, tracked from queued through to paid.</summary>
public class OrderTicket
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Customer { get; set; } = string.Empty;

    public List<OrderLine> Lines { get; set; } = new();

    public string Notes { get; set; } = string.Empty;

    public TicketStatus Status { get; set; } = TicketStatus.Queued;

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public DateTime? ClosedUtc { get; set; }

    /// <summary>Sum of the listed prices. The actual tip is logged separately.</summary>
    public long ExpectedGil
    {
        get
        {
            long total = 0;
            foreach (var line in Lines)
                total += line.LineTotal;
            return total;
        }
    }
}
