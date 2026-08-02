using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ThoseDamnBartenders.Models;
using ThoseDamnBartenders.Services;

namespace ThoseDamnBartenders.Windows.Tabs;

public sealed class SettingsTab : IDisposable
{
    private readonly Action<Guid> switchProfile;

    private string newProfileName = string.Empty;
    private string restorePath = string.Empty;
    private bool restoreIncludesLedger;

    public SettingsTab(Action<Guid> switchProfile) => this.switchProfile = switchProfile;

    private static Configuration Config => Plugin.Config;

    private static VenueProfile Profile => Plugin.Profile;

    public void Dispose() { }

    public void Draw()
    {
        DrawProfiles();
        DrawDelivery();
        DrawMacroSettings();
        DrawAnnouncerSettings();
        DrawScheduleSettings();
        DrawLedgerSettings();
        DrawTipCaptureSettings();
        DrawInterfaceSettings();
        DrawBackupSettings();
    }

    // ------------------------------------------------------------------ profiles

    private void DrawProfiles()
    {
        if (!ImGui.CollapsingHeader("Venue profiles", ImGuiTreeNodeFlags.DefaultOpen))
            return;

        using var indent = ImRaii.PushIndent();

        ImGui.TextWrapped(
            "Each profile keeps its own menu, macros, adverts and rota. Switch profiles when you "
          + "change venue instead of editing everything.");
        ImGui.Spacing();

        var profiles = Config.Profiles;
        var current = Math.Max(0, profiles.FindIndex(p => p.Id == Config.ActiveProfileId));

        ImGui.SetNextItemWidth(240f);
        if (ImGui.Combo("Active profile", ref current, string.Join('\0', profiles.Select(p => p.Name)) + '\0'))
            switchProfile(profiles[current].Id);

        var profileName = Profile.Name;
        ImGui.SetNextItemWidth(240f);
        if (ImGui.InputText("Profile name", ref profileName, 64))
        {
            Profile.Name = profileName;
            Config.MarkDirty();
        }

        var venueName = Profile.VenueDisplayName;
        ImGui.SetNextItemWidth(240f);
        if (ImGui.InputText("Venue name", ref venueName, 128))
        {
            Profile.VenueDisplayName = venueName;
            Config.MarkDirty();
        }

        UiHelpers.HelpMarker("Substituted for the {venue} placeholder in macros and announcements.");

        ImGui.Spacing();

        ImGui.SetNextItemWidth(180f);
        ImGui.InputTextWithHint("##newProfile", "New profile name", ref newProfileName, 64);

        ImGui.SameLine();

        using (ImRaii.Disabled(string.IsNullOrWhiteSpace(newProfileName)))
        {
            if (ImGui.Button("Add"))
            {
                var profile = new VenueProfile { Name = newProfileName.Trim() };
                Config.Profiles.Add(profile);
                newProfileName = string.Empty;
                switchProfile(profile.Id);
            }
        }

        ImGui.SameLine();

        if (ImGui.Button("Duplicate current"))
        {
            var copy = Profile.Clone($"{Profile.Name} (copy)");
            Config.Profiles.Add(copy);
            switchProfile(copy.Id);
        }

        ImGui.SameLine();

        using (ImRaii.Disabled(Config.Profiles.Count <= 1))
        {
            if (UiHelpers.DangerTextButton("Delete current profile",
                    $"Deletes \"{Profile.Name}\" and everything in it. The tip ledger is not affected."))
            {
                var doomed = Profile.Id;
                var fallback = Config.Profiles.First(p => p.Id != doomed);
                Config.Profiles.RemoveAll(p => p.Id == doomed);
                switchProfile(fallback.Id);
            }
        }

        ImGui.Spacing();
    }

    // ------------------------------------------------------------------ delivery

    private void DrawDelivery()
    {
        if (!ImGui.CollapsingHeader("Chat delivery"))
            return;

        using var indent = ImRaii.PushIndent();

        ImGui.TextWrapped(
            "How generated text reaches the game. Clipboard is the safe default: the line is copied "
          + "and announced, and you paste it yourself.");
        ImGui.Spacing();

        var modeIndex = Config.DefaultDeliveryMode == DeliveryMode.Auto ? 1 : 0;
        if (ImGui.Combo("Default delivery", ref modeIndex, "Clipboard + notification\0Send directly to chat\0"))
        {
            Config.DefaultDeliveryMode = modeIndex == 1 ? DeliveryMode.Auto : DeliveryMode.Clipboard;
            Config.MarkDirty();
        }

        if (Config.DefaultDeliveryMode == DeliveryMode.Auto && !Config.AcknowledgedAutoSendRisk)
        {
            using var warn = ImRaii.PushColor(ImGuiCol.Text, UiHelpers.Warn);
            ImGui.TextWrapped("Direct sending stays disabled until you tick the acknowledgement below.");
        }

        ImGui.Spacing();

        var ack = Config.AcknowledgedAutoSendRisk;
        if (ImGui.Checkbox("I understand direct sending automates chat input", ref ack))
        {
            Config.AcknowledgedAutoSendRisk = ack;
            Config.MarkDirty();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                "Automating chat input is against the FFXIV terms of service.\n"
              + "Clipboard mode has no such problem.\n"
              + "Nothing is ever sent directly while this is unticked.");
        }

        ImGui.Spacing();

        var sound = Config.ClipboardSound;
        if (ImGui.Checkbox("Play a sound when a line is copied", ref sound))
        {
            Config.ClipboardSound = sound;
            Config.MarkDirty();
        }

        var echo = Config.ClipboardEchoToChat;
        if (ImGui.Checkbox("Echo the staged line into local chat", ref echo))
        {
            Config.ClipboardEchoToChat = echo;
            Config.MarkDirty();
        }

        var wrap = Config.WrapLongLines;
        if (ImGui.Checkbox("Split lines that are too long for chat", ref wrap))
        {
            Config.WrapLongLines = wrap;
            Config.MarkDirty();
        }

        UiHelpers.HelpMarker(
            $"The game refuses anything over {ChatSender.MaxMessageBytes} bytes. With this on, a long line "
          + "is broken on word boundaries and numbered (1/2, 2/2) instead of being rejected.");

        var minSend = Config.MinSendIntervalMs;
        if (ImGui.SliderInt("Minimum gap between sends (ms)", ref minSend, 200, 5000))
        {
            Config.MinSendIntervalMs = minSend;
            Config.MarkDirty();
        }

        ImGui.Spacing();
    }

    // ------------------------------------------------------------------ macros

    private void DrawMacroSettings()
    {
        if (!ImGui.CollapsingHeader("Macros"))
            return;

        using var indent = ImRaii.PushIndent();

        var dryRun = Config.GlobalDryRun;
        if (ImGui.Checkbox("Global dry run", ref dryRun))
        {
            Config.GlobalDryRun = dryRun;
            Config.MarkDirty();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Rewrites every macro and announcement line to /echo.\nNothing reaches public chat while this is on.");

        var delay = Config.MacroLineDelaySeconds;
        if (ImGui.SliderFloat("Default delay between lines (s)", ref delay, Config.MacroMinLineDelaySeconds, 10f, "%.1f"))
        {
            Config.MacroLineDelaySeconds = delay;
            Config.MarkDirty();
        }

        var floor = Config.MacroMinLineDelaySeconds;
        if (ImGui.SliderFloat("Minimum enforced delay (s)", ref floor, 0.1f, 5f, "%.1f"))
        {
            Config.MacroMinLineDelaySeconds = floor;
            if (Config.MacroLineDelaySeconds < floor)
                Config.MacroLineDelaySeconds = floor;
            Config.MarkDirty();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A floor applied to every macro regardless of its own setting.\nGuards against accidentally spamming chat.");

        ImGui.Spacing();
    }

    // ------------------------------------------------------------------ announcer

    private void DrawAnnouncerSettings()
    {
        if (!ImGui.CollapsingHeader("Announcer"))
            return;

        using var indent = ImRaii.PushIndent();

        var enabled = Config.AnnouncerEnabled;
        if (ImGui.Checkbox("Announcer master switch", ref enabled))
        {
            Config.AnnouncerEnabled = enabled;
            Config.MarkDirty();
        }

        var minInterval = Config.MinAnnouncementIntervalSeconds;
        if (ImGui.SliderInt("Minimum interval (s)", ref minInterval, 5, 600))
        {
            Config.MinAnnouncementIntervalSeconds = minInterval;
            Config.MarkDirty();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A hard floor applied to every announcement, no matter what its own interval says.");

        var pauseDuty = Config.AnnouncerPauseInDuty;
        if (ImGui.Checkbox("Pause inside duties", ref pauseDuty))
        {
            Config.AnnouncerPauseInDuty = pauseDuty;
            Config.MarkDirty();
        }

        var pauseCutscene = Config.AnnouncerPauseInCutscene;
        if (ImGui.Checkbox("Pause during cutscenes", ref pauseCutscene))
        {
            Config.AnnouncerPauseInCutscene = pauseCutscene;
            Config.MarkDirty();
        }

        var dtr = Config.ShowDtrEntry;
        if (ImGui.Checkbox("Show the server info bar entry", ref dtr))
        {
            Config.ShowDtrEntry = dtr;
            Config.MarkDirty();
        }

        UiHelpers.HelpMarker("Shows tonight's take, the countdown to the next advert, or the time until your next shift.");

        ImGui.Spacing();
    }

    // ------------------------------------------------------------------ schedule

    private void DrawScheduleSettings()
    {
        if (!ImGui.CollapsingHeader("Schedule and shifts"))
            return;

        using var indent = ImRaii.PushIndent();

        var showLocal = Config.ShowLocalTimeAlongsideSt;
        if (ImGui.Checkbox("Show local time under each Server Time slot", ref showLocal))
        {
            Config.ShowLocalTimeAlongsideSt = showLocal;
            Config.MarkDirty();
        }

        var reminders = Config.ShiftRemindersEnabled;
        if (ImGui.Checkbox("Remind me before a shift I have ticked", ref reminders))
        {
            Config.ShiftRemindersEnabled = reminders;
            Config.MarkDirty();
        }

        var lead = Config.ShiftReminderLeadMinutes;
        if (ImGui.SliderInt("Remind me this many minutes ahead", ref lead, 1, 120))
        {
            Config.ShiftReminderLeadMinutes = lead;
            Config.MarkDirty();
        }

        var autoStart = Config.AutoStartNightOnShift;
        if (ImGui.Checkbox("Start the night automatically when a shift begins", ref autoStart))
        {
            Config.AutoStartNightOnShift = autoStart;
            Config.MarkDirty();
        }

        UiHelpers.HelpMarker("Only fires for shifts you have ticked, and only when no night is already open.");

        ImGui.Spacing();

        var autoRefresh = Config.VenueAutoRefreshOnLogin;
        if (ImGui.Checkbox("Refresh venue hours on login", ref autoRefresh))
        {
            Config.VenueAutoRefreshOnLogin = autoRefresh;
            Config.MarkDirty();
        }

        var refreshGap = Config.VenueRefreshMinIntervalMinutes;
        if (ImGui.SliderInt("Minimum gap between refreshes (min)", ref refreshGap, 5, 720))
        {
            Config.VenueRefreshMinIntervalMinutes = refreshGap;
            Config.MarkDirty();
        }

        ImGui.Spacing();
        ImGui.TextDisabled("Server Time is UTC, so venue hours import onto the planner unchanged.");
        ImGui.Spacing();
    }

    // ------------------------------------------------------------------ ledger

    private void DrawLedgerSettings()
    {
        if (!ImGui.CollapsingHeader("Tips and goals"))
            return;

        using var indent = ImRaii.PushIndent();

        var weekStart = (int)Config.WeekStartsOn;
        if (ImGui.Combo("Week starts on", ref weekStart,
                "Sunday\0Monday\0Tuesday\0Wednesday\0Thursday\0Friday\0Saturday\0"))
        {
            Config.WeekStartsOn = (DayOfWeek)weekStart;
            Config.MarkDirty();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Weeks are bucketed in your local time, from midnight on this day.");

        var nightly = (int)Math.Clamp(Profile.NightlyTarget, 0, int.MaxValue);
        if (ImGui.InputInt("Nightly tip goal (gil)", ref nightly, 1000, 10000))
        {
            Profile.NightlyTarget = Math.Max(0, nightly);
            Config.MarkDirty();
        }

        var weekly = (int)Math.Clamp(Profile.WeeklyTarget, 0, int.MaxValue);
        if (ImGui.InputInt("Weekly tip goal (gil)", ref weekly, 5000, 50000))
        {
            Profile.WeeklyTarget = Math.Max(0, weekly);
            Config.MarkDirty();
        }

        UiHelpers.HelpMarker("Zero means no goal. Goals show as a line on the charts and in the info bar.");

        var restore = Config.RestoreAvailabilityOnNightStart;
        if (ImGui.Checkbox("Put 86'd drinks back on the menu at Start Night", ref restore))
        {
            Config.RestoreAvailabilityOnNightStart = restore;
            Config.MarkDirty();
        }

        UiHelpers.HelpMarker("A bar restocks between nights; without this, yesterday's sold-out list carries over.");

        ImGui.Spacing();
    }

    // ------------------------------------------------------------------ tip capture

    private void DrawTipCaptureSettings()
    {
        if (!ImGui.CollapsingHeader("Automatic tip capture"))
            return;

        using var indent = ImRaii.PushIndent();

        ImGui.TextWrapped(
            "Watches for gil arriving through a trade and offers to log it, so you do not have to "
          + "retype an amount you were just handed.");
        ImGui.Spacing();

        var enabled = Config.TipCaptureEnabled;
        if (ImGui.Checkbox("Notice tips handed over in trades", ref enabled))
        {
            Config.TipCaptureEnabled = enabled;
            Config.MarkDirty();
        }

        using (ImRaii.Disabled(!Config.TipCaptureEnabled))
        {
            var auto = Config.TipCaptureAutoLog;
            if (ImGui.Checkbox("Log it straight away without asking", ref auto))
            {
                Config.TipCaptureAutoLog = auto;
                Config.MarkDirty();
            }

            UiHelpers.HelpMarker(
                "Off by default. With it off you get a small prompt with the amount and the trade "
              + "partner filled in, which you can correct before logging.");

            var window = Config.TipCaptureWindowMs;
            if (ImGui.SliderInt("Trade window (ms)", ref window, 1000, 30000))
            {
                Config.TipCaptureWindowMs = window;
                Config.MarkDirty();
            }

            UiHelpers.HelpMarker(
                "How long after the trade window closes a gil increase still counts as that trade. "
              + "Keeping this short is what stops vendor sales and retainer withdrawals being mistaken for tips.");
        }

        ImGui.Spacing();
        UiHelpers.TextColoured(UiHelpers.Muted,
            "Gil only counts when the trade window was open moments earlier, so ordinary income is ignored.");
        ImGui.Spacing();
    }

    // ------------------------------------------------------------------ interface

    private void DrawInterfaceSettings()
    {
        if (!ImGui.CollapsingHeader("Interface"))
            return;

        using var indent = ImRaii.PushIndent();

        var scale = Config.FontScale;
        if (ImGui.SliderFloat("Font scale", ref scale, 0.6f, 2.5f, "%.2fx"))
        {
            Config.FontScale = scale;
            Config.MarkDirty();
        }

        UiHelpers.HelpMarker("Applies only to this plugin's windows, not the rest of Dalamud.");

        var accent = Config.AccentColour;
        if (ImGui.ColorEdit4("Accent", ref accent, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar))
        {
            Config.AccentColour = accent;
            Config.MarkDirty();
        }

        var positive = Config.PositiveColour;
        if (ImGui.ColorEdit4("Positive", ref positive, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar))
        {
            Config.PositiveColour = positive;
            Config.MarkDirty();
        }

        var warning = Config.WarningColour;
        if (ImGui.ColorEdit4("Warning", ref warning, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar))
        {
            Config.WarningColour = warning;
            Config.MarkDirty();
        }

        if (ImGui.Button("Reset colours"))
        {
            Config.AccentColour = new Vector4(0.90f, 0.78f, 0.42f, 1f);
            Config.PositiveColour = new Vector4(0.45f, 0.82f, 0.48f, 1f);
            Config.WarningColour = new Vector4(1.00f, 0.72f, 0.25f, 1f);
            Config.FontScale = 1.0f;
            Config.MarkDirty();
        }

        ImGui.Spacing();

        var openStartup = Config.OpenMainOnStartup;
        if (ImGui.Checkbox("Open when the plugin loads", ref openStartup))
        {
            Config.OpenMainOnStartup = openStartup;
            Config.MarkDirty();
        }

        var openLogin = Config.OpenOnLogin;
        if (ImGui.Checkbox("Open on login", ref openLogin))
        {
            Config.OpenOnLogin = openLogin;
            Config.MarkDirty();
        }

        ImGui.Spacing();
        UiHelpers.TextColoured(UiHelpers.Muted,
            "For a keyboard shortcut, bind /tdb to a game macro and place it on a hotbar.");
        ImGui.Spacing();
    }

    // ------------------------------------------------------------------ backup

    private void DrawBackupSettings()
    {
        if (!ImGui.CollapsingHeader("Backup and restore"))
            return;

        using var indent = ImRaii.PushIndent();

        ImGui.TextWrapped(
            "Writes every profile and the whole ledger into one file. Worth doing before a big "
          + "menu change, or before moving to another machine.");
        ImGui.Spacing();

        if (ImGui.Button("Create backup"))
        {
            try
            {
                var path = BackupService.Export();
                Svc.Chat.Print($"[TDB] Backup written to {path}");
                restorePath = path;
            }
            catch (Exception ex)
            {
                Svc.Log.Error(ex, "TDB: backup failed.");
                Svc.Chat.PrintError($"[TDB] Backup failed: {ex.Message}");
            }
        }

        ImGui.SameLine();

        if (ImGui.Button("Open config folder"))
            BackupService.OpenFolder();

        ImGui.Spacing();

        var backups = BackupService.List();
        if (backups.Count > 0)
        {
            UiHelpers.TextColoured(UiHelpers.Muted, "Existing backups:");

            using var list = ImRaii.Child("##backupList", new Vector2(0, 90), true);
            if (list)
            {
                foreach (var backup in backups.Take(20))
                {
                    if (ImGui.Selectable(Path.GetFileName(backup), restorePath == backup))
                        restorePath = backup;
                }
            }
        }

        ImGui.Spacing();

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##restorePath", "Path to a backup file", ref restorePath, 512);

        if (ImGui.Checkbox("Also restore the tip ledger", ref restoreIncludesLedger)) { }

        UiHelpers.HelpMarker(
            "Off by default. Profiles and the ledger are separate, and overwriting a tip history is "
          + "not something to do as a side effect of importing a menu. The current files are copied "
          + "to .pre-restore.json first either way.");

        using (ImRaii.Disabled(string.IsNullOrWhiteSpace(restorePath)))
        {
            if (UiHelpers.DangerTextButton("Restore from this backup",
                    "Replaces every profile" + (restoreIncludesLedger ? " and the tip ledger" : string.Empty) + "."))
            {
                try
                {
                    BackupService.Import(restorePath, restoreIncludesLedger);
                    Svc.Chat.Print("[TDB] Restored. Reload the plugin if the ledger was included.");
                }
                catch (Exception ex)
                {
                    Svc.Log.Error(ex, "TDB: restore failed.");
                    Svc.Chat.PrintError($"[TDB] Restore failed: {ex.Message}");
                }
            }
        }

        ImGui.Spacing();
    }
}
