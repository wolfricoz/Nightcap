using System;
using System.Text;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace ThoseDamnBartenders.Services;

/// <summary>
/// The server info bar entry. Shows whichever of the three things matters most right now: the
/// countdown to the next advert, progress toward tonight's goal, or the time until your next
/// shift. Clicking it toggles the announcer.
/// </summary>
public sealed class DtrService : IDisposable
{
    /// <summary>The text only changes in whole seconds, so rebuilding it every frame is waste.</summary>
    private const int RefreshMs = 250;

    private readonly Ledger ledger;
    private readonly AnnouncerService announcer;
    private readonly ShiftReminderService shifts;
    private readonly Action toggleAnnouncer;

    private IDtrBarEntry? entry;
    private long lastUpdate;
    private string lastText = string.Empty;

    public DtrService(Ledger ledger, AnnouncerService announcer, ShiftReminderService shifts, Action toggleAnnouncer)
    {
        this.ledger = ledger;
        this.announcer = announcer;
        this.shifts = shifts;
        this.toggleAnnouncer = toggleAnnouncer;

        try
        {
            entry = Svc.DtrBar.Get("Those Damn Bartenders");
            entry.OnClick = _ => this.toggleAnnouncer();
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "TDB: could not create the server info bar entry.");
        }
    }

    private static Configuration Config => Plugin.Config;

    public void Tick()
    {
        if (entry is null) return;

        if (!Config.ShowDtrEntry)
        {
            entry.Shown = false;
            return;
        }

        var now = Environment.TickCount64;
        if (now - lastUpdate < RefreshMs) return;
        lastUpdate = now;

        entry.Shown = true;

        var text = BuildText();
        if (text == lastText) return;

        lastText = text;
        entry.Text = new SeString(new TextPayload(text));
        entry.Tooltip = new SeString(new TextPayload(BuildTooltip()));
    }

    private string BuildText()
    {
        // A running night is the most relevant thing; show the take, and the goal if set.
        if (ledger.ActiveSession is { } session)
        {
            var tonight = ledger.TonightTotal(Config.WeekStartsOn);
            var target = Plugin.Profile.NightlyTarget;

            var head = target > 0
                ? $"TDB {tonight:N0}/{target:N0}g"
                : $"TDB {tonight:N0}g";

            var countdown = AnnouncerCountdown();
            return countdown is null ? head : $"{head} • {countdown}";
        }

        // Otherwise, the next shift is the thing worth knowing.
        if (shifts.Next is { InProgress: false } next && next.Until < TimeSpan.FromHours(12))
            return $"TDB shift in {ServerTime.FormatDuration(next.Until)}";

        return AnnouncerCountdown() is { } idle ? $"TDB {idle}" : "TDB";
    }

    private string? AnnouncerCountdown()
    {
        if (!Config.AnnouncerEnabled) return null;

        if (announcer.MillisecondsToNext is not { } ms) return "idle";

        var seconds = ms / 1000;
        return seconds >= 60 ? $"{seconds / 60}m{seconds % 60:00}s" : $"{seconds}s";
    }

    private string BuildTooltip()
    {
        var sb = new StringBuilder();

        sb.Append("Profile: ").AppendLine(Plugin.Profile.Name);

        if (ledger.ActiveSession is { } session)
        {
            sb.Append("Night open for ").Append(ServerTime.FormatDuration(session.Duration)).AppendLine(".");
            sb.Append("Week to date: ")
              .Append(ledger.WeekToDateTotal(Config.WeekStartsOn).ToString("N0"))
              .AppendLine("g.");
        }
        else
        {
            sb.AppendLine("No night in progress.");
        }

        if (shifts.Next is { } next)
        {
            sb.Append(next.InProgress
                ? $"{next.Slot.Role} shift is on now."
                : $"Next shift: {next.Slot.Role} in {ServerTime.FormatDuration(next.Until)}.").AppendLine();
        }

        sb.AppendLine(Config.AnnouncerEnabled ? "Announcer is on." : "Announcer is off.");

        if (announcer.LastFired.Length > 0)
            sb.Append("Last advert: ").AppendLine(announcer.LastFired);

        sb.Append("Click to turn the announcer ").Append(Config.AnnouncerEnabled ? "off." : "on.");

        return sb.ToString();
    }

    public void Dispose()
    {
        try
        {
            entry?.Remove();
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "TDB: could not remove the server info bar entry.");
        }

        entry = null;
    }
}
