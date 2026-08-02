using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Interface.ImGuiNotification;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Services;

/// <summary>
/// Turns the planner from a static table into something that actually tells you when to be
/// somewhere: a countdown to your next ticked shift, a reminder before it starts, and
/// optionally starting the night for you when it does.
/// </summary>
public sealed class ShiftReminderService
{
    private readonly Ledger ledger;

    /// <summary>Shifts already reminded about, so a reminder fires once rather than every frame.</summary>
    private readonly HashSet<Guid> remindedFor = new();

    private readonly HashSet<Guid> autoStartedFor = new();

    private long lastCheckTick;
    private DateTime lastResetLocalDate = DateTime.MinValue;

    public ShiftReminderService(Ledger ledger) => this.ledger = ledger;

    private static Configuration Config => Plugin.Config;

    /// <summary>The next shift you are signed up for, or null if none is ticked.</summary>
    public UpcomingShift? Next { get; private set; }

    // ------------------------------------------------------------------ tick

    public void Tick()
    {
        // Once a second is plenty for something measured in minutes.
        var now = Environment.TickCount64;
        if (now - lastCheckTick < 1000) return;
        lastCheckTick = now;

        ClearStateOnNewDay();

        Next = FindNext();
        if (Next is not { } next) return;

        if (next.InProgress)
        {
            MaybeAutoStart(next.Slot);
            return;
        }

        MaybeRemind(next);
    }

    /// <summary>Lets a shift remind and auto-start again when it next comes round.</summary>
    private void ClearStateOnNewDay()
    {
        var today = DateTime.Now.Date;
        if (today == lastResetLocalDate) return;

        lastResetLocalDate = today;
        remindedFor.Clear();
        autoStartedFor.Clear();
    }

    // ------------------------------------------------------------------ lookup

    /// <inheritdoc cref="ShiftMath.FindNext"/>
    public UpcomingShift? FindNext() => ShiftMath.FindNext(Plugin.Profile.Shifts, DateTime.UtcNow);

    // ------------------------------------------------------------------ actions

    private void MaybeRemind(UpcomingShift next)
    {
        if (!Config.ShiftRemindersEnabled) return;
        if (!Svc.ClientState.IsLoggedIn) return;
        if (remindedFor.Contains(next.Slot.Id)) return;

        if (next.Until > TimeSpan.FromMinutes(Config.ShiftReminderLeadMinutes)) return;

        remindedFor.Add(next.Slot.Id);

        var minutes = Math.Max(1, (int)Math.Round(next.Until.TotalMinutes));

        Svc.Notifications.AddNotification(new Notification
        {
            Title = "Those Damn Bartenders — shift soon",
            Content = $"{next.Slot.Role} in {minutes} minute{(minutes == 1 ? "" : "s")} "
                    + $"({next.Slot.StartHourSt:00}:{next.Slot.StartMinuteSt:00} ST).",
            Type = NotificationType.Info,
            InitialDuration = TimeSpan.FromSeconds(15),
        });

        Svc.Chat.Print($"[TDB] {next.Slot.Role} shift starts in {minutes} minute{(minutes == 1 ? "" : "s")}.");
    }

    private void MaybeAutoStart(ShiftSlot slot)
    {
        if (!Config.AutoStartNightOnShift) return;
        if (!Svc.ClientState.IsLoggedIn) return;
        if (ledger.ActiveSession is not null) return;
        if (autoStartedFor.Contains(slot.Id)) return;

        autoStartedFor.Add(slot.Id);

        ledger.StartNight(Plugin.Profile.VenueDisplayName);
        Svc.Chat.Print($"[TDB] Night started automatically for your {slot.Role} shift.");
    }
}
