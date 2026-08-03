using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Configuration;
using Newtonsoft.Json;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Services;

/// <summary>
/// Global preferences plus the set of venue profiles. Per-venue content lives on
/// <see cref="VenueProfile"/>; everything here applies across all of them.
///
/// Saving is debounced. Sliders and text fields report a change on every frame or keystroke, so
/// calling <see cref="Save"/> directly from the UI meant serialising the whole config hundreds of
/// times during a single slider drag. UI code calls <see cref="MarkDirty"/> instead, and
/// <see cref="Tick"/> flushes once things settle.
/// </summary>
[Serializable]
public class Configuration : IPluginConfiguration
{
    public const int CurrentVersion = 2;

    /// <summary>How long the config must be untouched before it is written, in milliseconds.</summary>
    private const int DebounceMs = 800;

    public int Version { get; set; } = CurrentVersion;

    // ---------------------------------------------------------------- profiles

    /// <summary>
    /// Replace rather than append on load. Newtonsoft's default is to reuse a non-null collection
    /// and add to it, which silently doubles the contents every time a config is read.
    /// </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<VenueProfile> Profiles { get; set; } = new();

    public Guid ActiveProfileId { get; set; }

    /// <summary>
    /// The profile currently being worked in. Never null once <see cref="Migrate"/> has run.
    ///
    /// Must never be serialised: it returns an object that already lives in <see cref="Profiles"/>,
    /// so writing it produces a second copy, and reading it back makes Newtonsoft populate the
    /// original all over again.
    /// </summary>
    [JsonIgnore]
    public VenueProfile Active
    {
        get
        {
            var active = Profiles.FirstOrDefault(p => p.Id == ActiveProfileId);
            if (active is not null) return active;

            // Self-heal rather than throw: a deleted or corrupted id falls back to the first profile.
            if (Profiles.Count == 0)
                Profiles.Add(new VenueProfile());

            ActiveProfileId = Profiles[0].Id;
            return Profiles[0];
        }
    }

    // ---------------------------------------------------------------- delivery

    /// <summary>
    /// The default for anything that does not override it. Clipboard is the safe default:
    /// text is copied and announced, and you paste it yourself.
    /// </summary>
    public DeliveryMode DefaultDeliveryMode { get; set; } = DeliveryMode.Clipboard;

    /// <summary>
    /// Must be explicitly ticked before <see cref="DeliveryMode.Auto"/> will ever send.
    /// Automating chat input is against the game's terms of service.
    /// </summary>
    public bool AcknowledgedAutoSendRisk { get; set; }

    public ChatChannel DefaultMenuChannel { get; set; } = ChatChannel.Say;

    /// <summary>Floor on the gap between two auto-sent lines, in milliseconds.</summary>
    public int MinSendIntervalMs { get; set; } = 1000;

    public bool ClipboardSound { get; set; } = true;

    public bool ClipboardEchoToChat { get; set; } = true;

    /// <summary>
    /// Split lines that exceed the game's 500-byte chat limit across several messages instead of
    /// refusing them.
    /// </summary>
    public bool WrapLongLines { get; set; } = true;

    // ---------------------------------------------------------------- macros

    public float MacroLineDelaySeconds { get; set; } = 1.5f;

    public float MacroMinLineDelaySeconds { get; set; } = 1.0f;

    /// <summary>Rewrite every line to /echo. Nothing reaches public chat while on.</summary>
    public bool GlobalDryRun { get; set; }

    // ---------------------------------------------------------------- announcer

    public bool AnnouncerEnabled { get; set; }

    public int MinAnnouncementIntervalSeconds { get; set; } = 30;

    public bool AnnouncerPauseInDuty { get; set; } = true;

    public bool AnnouncerPauseInCutscene { get; set; } = true;

    public bool ShowDtrEntry { get; set; } = true;

    // ---------------------------------------------------------------- schedule

    public bool VenueAutoRefreshOnLogin { get; set; } = true;

    public int VenueRefreshMinIntervalMinutes { get; set; } = 60;

    public bool ShowLocalTimeAlongsideSt { get; set; } = true;

    /// <summary>Warn ahead of a shift you have ticked.</summary>
    public bool ShiftRemindersEnabled { get; set; } = true;

    /// <summary>How long before a shift the reminder fires, in minutes.</summary>
    public int ShiftReminderLeadMinutes { get; set; } = 30;

    /// <summary>Start a night automatically when a ticked shift begins.</summary>
    public bool AutoStartNightOnShift { get; set; }

    // ---------------------------------------------------------------- ledger

    public DayOfWeek WeekStartsOn { get; set; } = DayOfWeek.Monday;

    /// <summary>Put every 86'd drink back on the menu when a night starts.</summary>
    public bool RestoreAvailabilityOnNightStart { get; set; } = true;

    // ---------------------------------------------------------------- tip capture

    /// <summary>Watch for gil arriving through a trade and offer to log it.</summary>
    public bool TipCaptureEnabled { get; set; } = true;

    /// <summary>Log a detected tip straight away instead of asking first.</summary>
    public bool TipCaptureAutoLog { get; set; }

    /// <summary>
    /// How long after the trade window closes a gil increase still counts as that trade,
    /// in milliseconds.
    /// </summary>
    public int TipCaptureWindowMs { get; set; } = 8000;

    // ---------------------------------------------------------------- ui

    public bool OpenOnLogin { get; set; }

    public bool OpenMainOnStartup { get; set; }

    /// <summary>Scales the plugin's own windows without touching Dalamud's global setting.</summary>
    public float FontScale { get; set; } = 1.0f;

    public Vector4 AccentColour { get; set; } = new(0.90f, 0.78f, 0.42f, 1f);

    public Vector4 PositiveColour { get; set; } = new(0.45f, 0.82f, 0.48f, 1f);

    public Vector4 WarningColour { get; set; } = new(1.00f, 0.72f, 0.25f, 1f);

    // ---------------------------------------------------------------- legacy (v1)

    // Kept so a version 1 config still deserialises; Migrate() folds them into a profile and
    // clears them. Never read anywhere else.

    // NullValueHandling.Ignore keeps them out of the file once migration has cleared them.

    [JsonProperty("Drinks", NullValueHandling = NullValueHandling.Ignore)]
    public List<Drink>? LegacyDrinks { get; set; }

    [JsonProperty("Macros", NullValueHandling = NullValueHandling.Ignore)]
    public List<MacroEntry>? LegacyMacros { get; set; }

    [JsonProperty("Announcements", NullValueHandling = NullValueHandling.Ignore)]
    public List<Announcement>? LegacyAnnouncements { get; set; }

    [JsonProperty("Shifts", NullValueHandling = NullValueHandling.Ignore)]
    public List<ShiftSlot>? LegacyShifts { get; set; }

    [JsonProperty("OrderScratchpad", NullValueHandling = NullValueHandling.Ignore)]
    public string? LegacyScratchpad { get; set; }

    [JsonProperty("VenueId", NullValueHandling = NullValueHandling.Ignore)]
    public string? LegacyVenueId { get; set; }

    [JsonProperty("VenueName", NullValueHandling = NullValueHandling.Ignore)]
    public string? LegacyVenueName { get; set; }

    [JsonProperty("VenueLastSyncedUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTime? LegacyVenueLastSynced { get; set; }

    [JsonProperty("VenueDisplayName", NullValueHandling = NullValueHandling.Ignore)]
    public string? LegacyVenueDisplayName { get; set; }

    // ---------------------------------------------------------------- migration

    /// <summary>Applies the versioned migration chain. Called once at load, before anything reads it.</summary>
    public void Migrate()
    {
        Profiles ??= new List<VenueProfile>();

        if (Version < 2)
            MigrateV1ToV2();

        if (Profiles.Count == 0)
            Profiles.Add(new VenueProfile());

        if (Profiles.All(p => p.Id != ActiveProfileId))
            ActiveProfileId = Profiles[0].Id;

        foreach (var profile in Profiles)
        {
            profile.Drinks ??= new List<Drink>();
            profile.Macros ??= new List<MacroEntry>();
            profile.Announcements ??= new List<Announcement>();
            profile.Shifts ??= new List<ShiftSlot>();
            profile.Name = string.IsNullOrWhiteSpace(profile.Name) ? "Default" : profile.Name;
        }

        RepairDuplicates();
        Clamp();

        Version = CurrentVersion;
    }

    /// <summary>Folds the flat version 1 layout into a single profile.</summary>
    private void MigrateV1ToV2()
    {
        var hadContent = LegacyDrinks is { Count: > 0 }
                      || LegacyMacros is { Count: > 0 }
                      || LegacyAnnouncements is { Count: > 0 }
                      || LegacyShifts is { Count: > 0 };

        if (hadContent || !string.IsNullOrWhiteSpace(LegacyScratchpad))
        {
            Profiles.Add(new VenueProfile
            {
                Name = string.IsNullOrWhiteSpace(LegacyVenueDisplayName) ? "Default" : LegacyVenueDisplayName!,
                Drinks = LegacyDrinks ?? new List<Drink>(),
                Macros = LegacyMacros ?? new List<MacroEntry>(),
                Announcements = LegacyAnnouncements ?? new List<Announcement>(),
                Shifts = LegacyShifts ?? new List<ShiftSlot>(),
                OrderScratchpad = LegacyScratchpad ?? string.Empty,
                VenueId = LegacyVenueId,
                VenueName = LegacyVenueName,
                VenueLastSyncedUtc = LegacyVenueLastSynced,
                VenueDisplayName = LegacyVenueDisplayName ?? string.Empty,
            });

            ActiveProfileId = Profiles[0].Id;
        }

        LegacyDrinks = null;
        LegacyMacros = null;
        LegacyAnnouncements = null;
        LegacyShifts = null;
        LegacyScratchpad = null;
        LegacyVenueId = null;
        LegacyVenueName = null;
        LegacyVenueLastSynced = null;
        LegacyVenueDisplayName = null;
    }

    /// <summary>
    /// Prunes duplicates left behind by the pre-0.1.1 serialisation bug, where every load
    /// appended another copy of every list. Duplicates share an id, so removing by id is exact.
    /// </summary>
    private void RepairDuplicates()
    {
        var removed = ConfigRepair.DeduplicateById(Profiles, p => p.Id);

        foreach (var profile in Profiles)
        {
            removed += ConfigRepair.DeduplicateById(profile.Drinks, d => d.Id);
            removed += ConfigRepair.DeduplicateById(profile.Macros, m => m.Id);
            removed += ConfigRepair.DeduplicateById(profile.Announcements, a => a.Id);
            removed += ConfigRepair.DeduplicateById(profile.Shifts, s => s.Id);
        }

        if (removed == 0) return;

        Svc.Log.Information($"TDB: removed {removed} duplicated entries left by an earlier version.");

        // Write the cleaned config straight away so the repair is not lost if the game closes
        // before anything else marks it dirty.
        MarkDirty();
    }

    /// <summary>Defensive bounds, in case a config was hand-edited despite everything being in the UI.</summary>
    private void Clamp()
    {
        if (MacroMinLineDelaySeconds < 0.1f) MacroMinLineDelaySeconds = 0.1f;
        if (MacroLineDelaySeconds < MacroMinLineDelaySeconds) MacroLineDelaySeconds = MacroMinLineDelaySeconds;
        if (MinAnnouncementIntervalSeconds < 5) MinAnnouncementIntervalSeconds = 5;
        if (MinSendIntervalMs < 200) MinSendIntervalMs = 200;
        if (VenueRefreshMinIntervalMinutes < 5) VenueRefreshMinIntervalMinutes = 5;
        if (ShiftReminderLeadMinutes < 1) ShiftReminderLeadMinutes = 1;
        if (TipCaptureWindowMs < 1000) TipCaptureWindowMs = 1000;
        FontScale = Math.Clamp(FontScale, 0.6f, 2.5f);
    }

    // ---------------------------------------------------------------- persistence

    private bool dirty;
    private long dirtyAtTick;

    /// <summary>
    /// Queues a save. Safe to call from a slider or a per-keystroke text field — the write is
    /// coalesced until the value stops changing.
    /// </summary>
    public void MarkDirty()
    {
        dirty = true;
        dirtyAtTick = Environment.TickCount64;
    }

    /// <summary>Called every frame. Writes once the debounce window has elapsed.</summary>
    public void Tick()
    {
        if (!dirty) return;
        if (Environment.TickCount64 - dirtyAtTick < DebounceMs) return;
        Save();
    }

    /// <summary>Writes immediately. Use for profile switches, imports and shutdown.</summary>
    public void Save()
    {
        dirty = false;

        try
        {
            Svc.PluginInterface.SavePluginConfig(this);
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "TDB: failed to save the configuration.");
            dirty = true; // retry on the next tick rather than losing the change
        }
    }
}
