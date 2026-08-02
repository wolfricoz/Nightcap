using System;

namespace ThoseDamnBartenders.Services;

/// <summary>
/// Time helpers for the planner and the ledger.
///
/// FFXIV Server Time is UTC. That is the single fact this whole file rests on: it means a
/// venue's UTC schedule block from ffxivvenues.com *is* the Server Time grid, with no
/// conversion, and only the local-time display needs a timezone applied.
/// </summary>
public static class ServerTime
{
    /// <summary>Current Server Time.</summary>
    public static DateTime Now => DateTime.UtcNow;

    /// <summary>Formats a Server Time hour/minute as "20:00 ST".</summary>
    public static string FormatSt(int hour, int minute) => $"{hour:00}:{minute:00} ST";

    /// <summary>
    /// Converts a Server Time hour/minute on a given weekday into the viewer's local time,
    /// returning the local weekday alongside — a 23:00 ST Friday slot may be Saturday locally.
    /// </summary>
    public static (DayOfWeek Day, int Hour, int Minute) StToLocal(DayOfWeek day, int hour, int minute)
    {
        // Anchor on a known-good reference week so the arithmetic is stable regardless of
        // today's date. Any UTC Sunday works; DST is applied by the conversion itself.
        var reference = new DateTime(2024, 1, 7, 0, 0, 0, DateTimeKind.Utc); // a Sunday
        var utc = reference.AddDays((int)day).AddHours(hour).AddMinutes(minute);
        var local = utc.ToLocalTime();
        return (local.DayOfWeek, local.Hour, local.Minute);
    }

    /// <summary>Formats a Server Time slot's local equivalent as "Sat 00:00 local".</summary>
    public static string FormatLocalEquivalent(DayOfWeek day, int hour, int minute)
    {
        var (localDay, localHour, localMinute) = StToLocal(day, hour, minute);
        return $"{Abbrev(localDay)} {localHour:00}:{localMinute:00} local";
    }

    public static string Abbrev(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Mon",
        DayOfWeek.Tuesday => "Tue",
        DayOfWeek.Wednesday => "Wed",
        DayOfWeek.Thursday => "Thu",
        DayOfWeek.Friday => "Fri",
        DayOfWeek.Saturday => "Sat",
        _ => "Sun",
    };

    /// <summary>
    /// The local-time midnight that begins the reporting week containing <paramref name="utc"/>.
    /// Weeks are bucketed in local time because that is how a person experiences their week.
    /// </summary>
    public static DateTime WeekStartLocal(DateTime utc, DayOfWeek weekStartsOn)
    {
        var local = utc.Kind == DateTimeKind.Utc ? utc.ToLocalTime() : utc;
        var delta = ((int)local.DayOfWeek - (int)weekStartsOn + 7) % 7;
        return local.Date.AddDays(-delta);
    }

    /// <summary>True when <paramref name="utc"/> falls in the reporting week containing <paramref name="referenceUtc"/>.</summary>
    public static bool IsSameWeek(DateTime utc, DateTime referenceUtc, DayOfWeek weekStartsOn)
        => WeekStartLocal(utc, weekStartsOn) == WeekStartLocal(referenceUtc, weekStartsOn);

    /// <summary>Renders a duration as "3h 42m", or "42m" when under an hour.</summary>
    public static string FormatDuration(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        var hours = (int)span.TotalHours;
        return hours > 0 ? $"{hours}h {span.Minutes:00}m" : $"{span.Minutes}m";
    }

    /// <summary>Renders a gil amount with thousands separators.</summary>
    public static string Gil(long amount) => $"{amount:N0}";
}
