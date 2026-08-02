using System;

namespace ThoseDamnBartenders.Models;

/// <summary>
/// One shift on the weekly planner. Times are stored in Server Time, which is UTC —
/// so a venue's UTC schedule block maps across with no conversion.
/// </summary>
public class ShiftSlot
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public DayOfWeek Day { get; set; } = DayOfWeek.Friday;

    /// <summary>Start hour in Server Time (0-23).</summary>
    public int StartHourSt { get; set; } = 20;

    public int StartMinuteSt { get; set; }

    /// <summary>End hour in Server Time (0-23).</summary>
    public int EndHourSt { get; set; } = 23;

    public int EndMinuteSt { get; set; }

    /// <summary>True when the shift runs past midnight into the following day.</summary>
    public bool EndsNextDay { get; set; }

    public string Role { get; set; } = "Bartender";

    /// <summary>Ticked when you have signed up as available for this shift.</summary>
    public bool Available { get; set; }

    public string Notes { get; set; } = string.Empty;

    /// <summary>Set when this slot was imported from ffxivvenues.com rather than hand-added.</summary>
    public string? SourceVenueId { get; set; }

    public TimeSpan StartSt => new(StartHourSt, StartMinuteSt, 0);

    public TimeSpan EndSt => new(EndHourSt, EndMinuteSt, 0);

    public TimeSpan Duration
    {
        get
        {
            var span = EndSt - StartSt;
            if (EndsNextDay || span <= TimeSpan.Zero)
                span += TimeSpan.FromDays(1);
            return span;
        }
    }
}
