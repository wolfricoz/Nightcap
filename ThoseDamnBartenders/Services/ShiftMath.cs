using System;
using System.Collections.Generic;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Services;

/// <summary>How a shift on the planner relates to a given moment.</summary>
public readonly record struct UpcomingShift(ShiftSlot Slot, TimeSpan Until, bool InProgress);

/// <summary>
/// Works out when a weekly shift next comes round.
///
/// Server Time is UTC, so a slot's stored hour/minute is compared directly against a UTC
/// instant with no conversion. Kept pure and Dalamud-free: the day wrapping, the shift already
/// under way, and the shift that runs past midnight are all worth pinning down in tests.
/// </summary>
public static class ShiftMath
{
    /// <summary>The UTC instant of a shift's occurrence, <paramref name="weekOffset"/> weeks out.</summary>
    public static DateTime OccurrenceUtc(DateTime nowUtc, ShiftSlot shift, int weekOffset)
    {
        var daysAhead = ((int)shift.Day - (int)nowUtc.DayOfWeek + 7) % 7;

        return nowUtc.Date
            .AddDays(daysAhead + (weekOffset * 7))
            .AddHours(shift.StartHourSt)
            .AddMinutes(shift.StartMinuteSt);
    }

    /// <summary>
    /// The soonest shift that has not finished yet. A shift currently under way always wins over
    /// one that merely starts sooner in the future.
    /// </summary>
    public static UpcomingShift? FindNext(IEnumerable<ShiftSlot> shifts, DateTime nowUtc)
    {
        UpcomingShift? best = null;

        foreach (var shift in shifts)
        {
            if (!shift.Available) continue;

            // Look back a week as well as forward: a shift that started yesterday and runs past
            // midnight is still in progress now.
            for (var week = -1; week <= 1; week++)
            {
                var start = OccurrenceUtc(nowUtc, shift, week);
                var end = start + shift.Duration;

                if (end <= nowUtc) continue;

                var inProgress = start <= nowUtc;
                var until = inProgress ? TimeSpan.Zero : start - nowUtc;

                var candidate = new UpcomingShift(shift, until, inProgress);

                if (best is not { } current)
                {
                    best = candidate;
                    break;
                }

                // In-progress beats upcoming; otherwise the sooner one wins.
                if (inProgress && !current.InProgress)
                    best = candidate;
                else if (inProgress == current.InProgress && until < current.Until)
                    best = candidate;

                break;
            }
        }

        return best;
    }
}
