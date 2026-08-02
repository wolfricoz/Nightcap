using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Services;

/// <summary>
/// Runs the recurring advertisement rotations.
///
/// Each announcement keeps its own timer, so several can run at different cadences at once.
/// Everything is gated: the master switch, the announcement's own flag, the interval floor,
/// and the login/duty/cutscene guards.
/// </summary>
public sealed class AnnouncerService
{
    /// <summary>Residential districts, plus the instanced interiors venues actually occupy.</summary>
    private static readonly HashSet<ushort> HousingTerritories = new()
    {
        // Residential wards
        339, 340, 341, 641, 979,
        // Private house interiors
        282, 283, 284, 384, 385, 386, 652, 653, 654, 983, 984, 985,
        // Free Company estate halls and workshops
        423, 425,
        // Apartment lobbies and rooms
        608, 609, 655, 999, 650,
    };

    private readonly ChatSender sender;
    private readonly MacroRunner runner;
    private readonly Ledger ledger;
    private readonly Random random = new();

    public AnnouncerService(ChatSender sender, MacroRunner runner, Ledger ledger)
    {
        this.sender = sender;
        this.runner = runner;
        this.ledger = ledger;
    }

    private static Configuration Config => Plugin.Config;

    public string LastFired { get; private set; } = string.Empty;

    /// <summary>Milliseconds until the soonest enabled rotation fires, or null when idle.</summary>
    public long? MillisecondsToNext
    {
        get
        {
            var next = Plugin.Profile.Announcements
                .Where(a => a.Enabled && a.NextFireTick > 0)
                .Select(a => a.NextFireTick)
                .DefaultIfEmpty(0)
                .Min();

            return next == 0 ? null : Math.Max(0, next - Environment.TickCount64);
        }
    }

    // ------------------------------------------------------------------ tick

    public void Tick()
    {
        if (!Config.AnnouncerEnabled) return;
        if (!Svc.ClientState.IsLoggedIn) return;

        // Never interleave with a macro that is mid-playback — that would interrupt an RP scene.
        if (runner.IsRunning) return;

        if (!PassesGlobalGuards()) return;

        var now = Environment.TickCount64;

        foreach (var announcement in Plugin.Profile.Announcements)
        {
            if (!announcement.Enabled) continue;
            if (announcement.OnlyWhileNightActive && ledger.ActiveSession is null) continue;
            if (announcement.OnlyInHousingZone && !InHousingZone()) continue;

            if (announcement.NextFireTick == 0)
            {
                // First sighting this session: schedule it rather than firing immediately, so
                // enabling the announcer does not instantly shout.
                announcement.NextFireTick = now + IntervalMs(announcement);
                continue;
            }

            if (now < announcement.NextFireTick) continue;

            Fire(announcement);
            announcement.NextFireTick = now + IntervalMs(announcement);

            // One announcement per tick keeps two rotations from firing back to back.
            break;
        }
    }

    private long IntervalMs(Announcement announcement)
    {
        var seconds = Math.Max(announcement.IntervalSeconds, Config.MinAnnouncementIntervalSeconds);
        var jitter = announcement.JitterSeconds > 0 ? random.Next(0, announcement.JitterSeconds + 1) : 0;
        return (seconds + jitter) * 1000L;
    }

    private bool PassesGlobalGuards()
    {
        try
        {
            if (Config.AnnouncerPauseInCutscene &&
                (Svc.Condition[ConditionFlag.OccupiedInCutSceneEvent] ||
                 Svc.Condition[ConditionFlag.WatchingCutscene] ||
                 Svc.Condition[ConditionFlag.WatchingCutscene78]))
                return false;

            if (Config.AnnouncerPauseInDuty && Svc.Condition[ConditionFlag.BoundByDuty])
                return false;

            if (Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51])
                return false;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "TDB: condition check failed; pausing the announcer this tick.");
            return false;
        }

        return true;
    }

    private static bool InHousingZone()
    {
        try
        {
            return HousingTerritories.Contains((ushort)Svc.ClientState.TerritoryType);
        }
        catch
        {
            // If we cannot tell, do not fire — a misplaced shout in a city is worse than a missed one.
            return false;
        }
    }

    // ------------------------------------------------------------------ firing

    /// <summary>The line a rotation will emit next, for the preview in the editor.</summary>
    public string PeekNext(Announcement announcement)
    {
        if (announcement.MacroId is { } macroId)
        {
            var macro = Plugin.Profile.Macros.FirstOrDefault(m => m.Id == macroId);
            return macro is null
                ? "(the linked macro no longer exists)"
                : $"macro \"{macro.Name}\" — {macro.Lines.Count} line{(macro.Lines.Count == 1 ? "" : "s")}";
        }

        var lines = announcement.Lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        if (lines.Count == 0) return "(nothing to say)";

        if (announcement.RandomOrder)
            return "(picked at random)";

        var index = announcement.Cursor >= lines.Count ? 0 : announcement.Cursor;
        return MacroContext.Current().Apply(lines[index]);
    }

    private void Fire(Announcement announcement)
    {
        var context = MacroContext.Current();

        // An announcement backed by a macro plays the whole macro, so one edit updates both.
        if (announcement.MacroId is { } macroId)
        {
            var macro = Plugin.Profile.Macros.FirstOrDefault(m => m.Id == macroId);
            if (macro is null)
            {
                Svc.Log.Warning($"TDB: announcement \"{announcement.Name}\" points at a macro that no longer exists.");
                return;
            }

            runner.Play(macro, context, announcement.Mode);
            LastFired = $"{announcement.Name} → macro \"{macro.Name}\" at {DateTime.Now:HH:mm:ss}";
            return;
        }

        var lines = announcement.Lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        if (lines.Count == 0) return;

        string line;
        if (announcement.RandomOrder)
        {
            line = lines[random.Next(lines.Count)];
        }
        else
        {
            if (announcement.Cursor >= lines.Count) announcement.Cursor = 0;
            line = lines[announcement.Cursor];
            announcement.Cursor = (announcement.Cursor + 1) % lines.Count;
        }

        var prefix = announcement.Channel == ChatChannel.Custom
            ? announcement.CustomPrefix.Trim()
            : announcement.Channel.ToPrefix();

        var body = context.Apply(line);

        // A long advert is split rather than refused, so it can be written naturally.
        if (Config.WrapLongLines)
        {
            var parts = ChatSender.WrapBody(prefix, body);
            if (parts.Count > 1)
            {
                runner.PlayLines(parts, prefix, Config.MacroLineDelaySeconds, announcement.Mode, announcement.Name);
                LastFired = $"{announcement.Name} ({parts.Count} parts) at {DateTime.Now:HH:mm:ss}";
                return;
            }
        }

        if (sender.Send(prefix, body, announcement.Mode, out var error))
            LastFired = $"{announcement.Name} at {DateTime.Now:HH:mm:ss}";
        else
            Svc.Log.Warning($"TDB: announcement \"{announcement.Name}\" was refused — {error}");
    }

    /// <summary>Fires an announcement immediately, for the Test button.</summary>
    public void FireNow(Announcement announcement) => Fire(announcement);

    /// <summary>Clears every timer so the next tick reschedules from now.</summary>
    public void ResetTimers()
    {
        foreach (var announcement in Plugin.Profile.Announcements)
            announcement.NextFireTick = 0;
    }
}
