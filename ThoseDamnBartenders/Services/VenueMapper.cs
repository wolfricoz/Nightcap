using System;
using System.Collections.Generic;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Services;

/// <summary>
/// Pure translation from the ffxivvenues.com schedule shape into planner slots.
///
/// Deliberately free of any Dalamud dependency so the mapping — the one piece of this
/// plugin with genuinely fiddly logic — can be exercised outside the game.
/// </summary>
public static class VenueMapper
{
    /// <summary>
    /// Turns a venue's schedule into planner slots.
    ///
    /// Only the API's pre-normalised <c>utc</c> block is read. Server Time is UTC, so those
    /// values drop onto the planner grid with no conversion — which is why a venue that
    /// publishes its hours in, say, Europe/Budapest still imports correctly.
    /// </summary>
    public static List<ShiftSlot> ToShiftSlots(VenueDto venue)
    {
        var slots = new List<ShiftSlot>();
        if (venue.Schedule is null) return slots;

        foreach (var entry in venue.Schedule)
        {
            var utc = entry.Utc;
            if (utc?.Start is null) continue;

            var day = (DayOfWeek)Math.Clamp(utc.Day ?? entry.Day ?? 0, 0, 6);

            var startHour = Math.Clamp(utc.Start.Hour ?? 0, 0, 23);
            var startMinute = Math.Clamp(utc.Start.Minute ?? 0, 0, 59);

            var endHour = Math.Clamp(utc.End?.Hour ?? startHour, 0, 23);
            var endMinute = Math.Clamp(utc.End?.Minute ?? startMinute, 0, 59);

            // The API sets nextDay itself, but an end time that has wrapped past midnight
            // implies it regardless — a venue closing at 01:00 must not become a -18h shift.
            var endsNextDay = utc.End?.NextDay == true
                           || endHour < startHour
                           || (endHour == startHour && endMinute <= startMinute);

            slots.Add(new ShiftSlot
            {
                Day = day,
                StartHourSt = startHour,
                StartMinuteSt = startMinute,
                EndHourSt = endHour,
                EndMinuteSt = endMinute,
                EndsNextDay = endsNextDay,
                Role = "Bartender",
                Available = false,
                Notes = DescribeInterval(entry.Interval),
                SourceVenueId = venue.Id,
            });
        }

        return slots;
    }

    public static string DescribeInterval(VenueIntervalDto? interval)
    {
        var every = interval?.IntervalArgument ?? 1;
        return every switch
        {
            <= 1 => string.Empty,
            2 => "Every other week",
            _ => $"Every {every} weeks",
        };
    }

    /// <summary>Accepts a bare id, a ffxivvenues.com URL, or a URL with a trailing path.</summary>
    public static string ExtractId(string input)
    {
        input = input.Trim();
        if (input.Length == 0) return string.Empty;

        if (!input.Contains('/'))
            return input;

        var parts = input.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = parts.Length - 1; i >= 0; i--)
        {
            var candidate = parts[i].Split('?')[0].Split('#')[0];
            if (candidate.Length > 0 && !candidate.Contains('.') && candidate != "venue")
                return candidate;
        }

        return string.Empty;
    }
}
