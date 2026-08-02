using System;
using System.Linq;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using ThoseDamnBartenders.Models;
using ThoseDamnBartenders.Services;
using ThoseDamnBartenders.Windows;

namespace ThoseDamnBartenders;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/tdb";
    private const string CommandAlias = "/bartender";

    public static Configuration Config { get; private set; } = null!;

    /// <summary>The venue profile currently being worked in. All content lives here.</summary>
    public static VenueProfile Profile => Config.Active;

    private readonly WindowSystem windows = new("ThoseDamnBartenders");

    private readonly Ledger ledger;
    private readonly ChatSender sender;
    private readonly MacroRunner runner;
    private readonly VenueClient venues;
    private readonly AnnouncerService announcer;
    private readonly ShiftReminderService shifts;
    private readonly TipCaptureService tipCapture;
    private readonly DtrService dtr;

    private readonly MainWindow mainWindow;
    private readonly PlaybackWindow playbackWindow;
    private readonly TipPromptWindow tipPromptWindow;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.Create<Svc>();

        var loaded = Svc.PluginInterface.GetPluginConfig() as Configuration;
        var fresh = loaded is null;

        Config = loaded ?? new Configuration();
        Config.Migrate();

        if (fresh)
        {
            // Genuinely fresh install: seed a couple of examples so the links between
            // drinks, macros and announcements are visible rather than abstract.
            DefaultContent.Seed(Config.Active);
            Config.Save();
        }

        ledger = new Ledger();
        sender = new ChatSender();
        runner = new MacroRunner(sender);
        venues = new VenueClient();
        announcer = new AnnouncerService(sender, runner, ledger);
        shifts = new ShiftReminderService(ledger);
        tipCapture = new TipCaptureService(ledger);
        dtr = new DtrService(ledger, announcer, shifts, ToggleAnnouncer);

        venues.PrimeFromCache();

        mainWindow = new MainWindow(ledger, runner, announcer, venues, shifts, SwitchProfile);
        playbackWindow = new PlaybackWindow(runner);
        tipPromptWindow = new TipPromptWindow(tipCapture);

        windows.AddWindow(mainWindow);
        windows.AddWindow(playbackWindow);
        windows.AddWindow(tipPromptWindow);

        Svc.PluginInterface.UiBuilder.Draw += DrawUi;
        Svc.PluginInterface.UiBuilder.OpenMainUi += ToggleMain;
        Svc.PluginInterface.UiBuilder.OpenConfigUi += OpenSettings;

        Svc.Framework.Update += OnFrameworkUpdate;
        Svc.ClientState.Login += OnLogin;

        Svc.Commands.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Those Damn Bartenders. Subcommands: menu, orders, tips, macros, schedule, "
                        + "announcer, settings, announce on|off, night start|end, profile <name>.",
        });

        Svc.Commands.AddHandler(CommandAlias, new CommandInfo(OnCommand)
        {
            HelpMessage = "Alias for /tdb.",
        });

        if (Config.OpenMainOnStartup)
            mainWindow.IsOpen = true;

        Svc.Log.Information("Those Damn Bartenders loaded.");
    }

    public void Dispose()
    {
        Svc.PluginInterface.UiBuilder.Draw -= DrawUi;
        Svc.PluginInterface.UiBuilder.OpenMainUi -= ToggleMain;
        Svc.PluginInterface.UiBuilder.OpenConfigUi -= OpenSettings;

        Svc.Framework.Update -= OnFrameworkUpdate;
        Svc.ClientState.Login -= OnLogin;

        Svc.Commands.RemoveHandler(CommandName);
        Svc.Commands.RemoveHandler(CommandAlias);

        windows.RemoveAllWindows();

        dtr.Dispose();
        tipCapture.Dispose();
        venues.Dispose();
        mainWindow.Dispose();

        // Last, so anything flushed during teardown still gets written.
        Config.Save();
        ledger.Dispose();
    }

    // ------------------------------------------------------------------ loop

    /// <summary>Applies the user's font scale around the whole UI, then draws it.</summary>
    private void DrawUi()
    {
        var scale = Config.FontScale;

        if (Math.Abs(scale - 1f) < 0.001f)
        {
            windows.Draw();
            return;
        }

        var io = Dalamud.Bindings.ImGui.ImGui.GetIO();
        var previous = io.FontGlobalScale;
        io.FontGlobalScale = previous * scale;

        try
        {
            windows.Draw();
        }
        finally
        {
            io.FontGlobalScale = previous;
        }
    }

    private void OnFrameworkUpdate(Dalamud.Plugin.Services.IFramework framework)
    {
        runner.Tick();
        announcer.Tick();
        shifts.Tick();
        tipCapture.Tick();
        dtr.Tick();
        ledger.Tick();
        Config.Tick();

        // Surface a detected tip the moment there is one.
        tipPromptWindow.IsOpen = tipCapture.Pending is not null;
    }

    private void OnLogin()
    {
        if (Config.OpenOnLogin)
            mainWindow.IsOpen = true;

        MaybeRefreshVenue();
    }

    /// <summary>Refreshes the linked venue's hours, respecting the configured minimum gap.</summary>
    private void MaybeRefreshVenue()
    {
        if (!Config.VenueAutoRefreshOnLogin) return;
        if (Profile.VenueId is not { Length: > 0 } venueId) return;

        if (Profile.VenueLastSyncedUtc is { } last &&
            DateTime.UtcNow - last < TimeSpan.FromMinutes(Config.VenueRefreshMinIntervalMinutes))
            return;

        venues.FetchAsync(venueId, venue =>
        {
            Profile.VenueName = venue.Name;
            Profile.VenueLastSyncedUtc = DateTime.UtcNow;
            Config.MarkDirty();
        });
    }

    // ------------------------------------------------------------------ ui entry points

    private void ToggleMain() => mainWindow.Toggle();

    private void OpenSettings()
    {
        mainWindow.IsOpen = true;
        mainWindow.SelectTab(BartenderTab.Settings);
    }

    private void Show(BartenderTab tab)
    {
        mainWindow.IsOpen = true;
        mainWindow.SelectTab(tab);
    }

    private void ToggleAnnouncer()
    {
        Config.AnnouncerEnabled = !Config.AnnouncerEnabled;
        announcer.ResetTimers();
        Config.Save();
    }

    /// <summary>Switches venue profile, saving immediately so a crash cannot lose the change.</summary>
    private void SwitchProfile(Guid profileId)
    {
        if (Config.Profiles.All(p => p.Id != profileId)) return;

        Config.ActiveProfileId = profileId;
        announcer.ResetTimers();
        Config.Save();
    }

    // ------------------------------------------------------------------ commands

    private void OnCommand(string command, string args)
    {
        var trimmed = args.Trim();

        if (trimmed.Length == 0)
        {
            mainWindow.Toggle();
            return;
        }

        var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        switch (parts[0].ToLowerInvariant())
        {
            case "menu": Show(BartenderTab.Menu); break;
            case "orders": Show(BartenderTab.Orders); break;
            case "tips": Show(BartenderTab.Tips); break;
            case "macros": Show(BartenderTab.Macros); break;
            case "schedule": Show(BartenderTab.Schedule); break;
            case "announcer": Show(BartenderTab.Announcer); break;

            case "settings":
            case "config":
                Show(BartenderTab.Settings);
                break;

            case "announce":
                HandleAnnounce(parts);
                break;

            case "night":
                HandleNight(parts);
                break;

            case "profile":
                HandleProfile(trimmed);
                break;

            default:
                Svc.Chat.PrintError($"[TDB] Unknown subcommand \"{parts[0]}\".");
                break;
        }
    }

    private void HandleAnnounce(string[] parts)
    {
        if (parts.Length < 2)
        {
            Svc.Chat.Print($"[TDB] The announcer is {(Config.AnnouncerEnabled ? "on" : "off")}.");
            return;
        }

        switch (parts[1].ToLowerInvariant())
        {
            case "on": Config.AnnouncerEnabled = true; break;
            case "off": Config.AnnouncerEnabled = false; break;
            case "toggle": Config.AnnouncerEnabled = !Config.AnnouncerEnabled; break;
            default:
                Svc.Chat.PrintError("[TDB] Usage: /tdb announce on|off|toggle");
                return;
        }

        announcer.ResetTimers();
        Config.Save();
        Svc.Chat.Print($"[TDB] Announcer {(Config.AnnouncerEnabled ? "on" : "off")}.");
    }

    private void HandleNight(string[] parts)
    {
        if (parts.Length < 2)
        {
            var active = ledger.ActiveSession;
            Svc.Chat.Print(active is null
                ? "[TDB] No night in progress."
                : $"[TDB] Night open for {ServerTime.FormatDuration(active.Duration)}, "
                + $"{ledger.SessionTotal(active.Id):N0}g in tips.");
            return;
        }

        switch (parts[1].ToLowerInvariant())
        {
            case "start":
                if (ledger.ActiveSession is not null)
                {
                    Svc.Chat.Print("[TDB] A night is already in progress.");
                    return;
                }

                StartNight();
                break;

            case "end":
                if (ledger.ActiveSession is not { } session)
                {
                    Svc.Chat.Print("[TDB] No night in progress.");
                    return;
                }

                var total = ledger.SessionTotal(session.Id);
                var duration = session.Duration;
                ledger.EndNight();
                Svc.Chat.Print($"[TDB] Night ended — {total:N0}g in tips over {ServerTime.FormatDuration(duration)}.");
                break;

            default:
                Svc.Chat.PrintError("[TDB] Usage: /tdb night start|end");
                break;
        }
    }

    /// <summary>
    /// Starts a night, optionally restocking the menu first — a bar does not open with last
    /// night's 86'd list still in force.
    /// </summary>
    public static void StartNight(Ledger ledger)
    {
        if (Config.RestoreAvailabilityOnNightStart)
        {
            var restored = 0;
            foreach (var drink in Profile.Drinks.Where(d => !d.Available))
            {
                drink.Available = true;
                restored++;
            }

            if (restored > 0)
            {
                Config.MarkDirty();
                Svc.Chat.Print($"[TDB] Put {restored} drink{(restored == 1 ? "" : "s")} back on the menu.");
            }
        }

        ledger.StartNight(Profile.VenueDisplayName);
    }

    private void StartNight()
    {
        StartNight(ledger);
        Svc.Chat.Print("[TDB] Night started.");
    }

    private void HandleProfile(string trimmed)
    {
        var name = trimmed.Length > "profile".Length ? trimmed["profile".Length..].Trim() : string.Empty;

        if (name.Length == 0)
        {
            Svc.Chat.Print($"[TDB] Active profile: {Profile.Name}. "
                         + $"Available: {string.Join(", ", Config.Profiles.Select(p => p.Name))}.");
            return;
        }

        var match = Config.Profiles.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            Svc.Chat.PrintError($"[TDB] No profile called \"{name}\".");
            return;
        }

        SwitchProfile(match.Id);
        Svc.Chat.Print($"[TDB] Switched to {match.Name}.");
    }
}
