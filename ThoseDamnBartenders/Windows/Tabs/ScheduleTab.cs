using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ThoseDamnBartenders.Models;
using ThoseDamnBartenders.Services;

namespace ThoseDamnBartenders.Windows.Tabs;

/// <summary>
/// The weekly shift planner. Times are Server Time, which is UTC — so venue hours pulled from
/// ffxivvenues.com land on this grid unchanged, and only the local-time hint needs converting.
/// </summary>
public sealed class ScheduleTab
{
    private readonly VenueClient venues;
    private readonly ShiftReminderService reminders;

    private string venueInput = string.Empty;
    private string searchInput = string.Empty;
    private bool showVenuePanel;

    public ScheduleTab(VenueClient venues, ShiftReminderService reminders)
    {
        this.venues = venues;
        this.reminders = reminders;
    }

    private static VenueProfile Profile => Plugin.Profile;

    private static Configuration Config => Plugin.Config;

    public void Draw()
    {
        DrawToolbar();

        if (showVenuePanel)
        {
            ImGui.Separator();
            DrawVenuePanel();
        }

        ImGui.Separator();
        DrawSummary();
        ImGui.Separator();

        using var grid = ImRaii.Child("##shiftGrid", Vector2.Zero, false);
        if (!grid) return;

        DrawGrid();
    }

    // ------------------------------------------------------------------ toolbar

    private void DrawToolbar()
    {
        if (UiHelpers.IconButton(FontAwesomeIcon.Plus, "addShift", "Add a shift by hand."))
        {
            Profile.Shifts.Add(new ShiftSlot());
            Config.MarkDirty();
        }

        ImGui.SameLine();

        if (UiHelpers.IconButton(FontAwesomeIcon.Cloud, "venuePanel", "Import opening hours from ffxivvenues.com."))
            showVenuePanel = !showVenuePanel;

        ImGui.SameLine();

        using (ImRaii.Disabled(string.IsNullOrWhiteSpace(Profile.VenueId) || venues.IsBusy))
        {
            if (UiHelpers.IconButton(FontAwesomeIcon.SyncAlt, "refreshVenue", "Refresh hours from the linked venue."))
                Refresh();
        }

        ImGui.SameLine();

        if (Profile.VenueId is { Length: > 0 })
        {
            var synced = Profile.VenueLastSyncedUtc is { } t
                ? $"synced {t.ToLocalTime():dd MMM HH:mm}"
                : "never synced";
            UiHelpers.TextColoured(UiHelpers.Muted, $"Linked to {Profile.VenueName ?? Profile.VenueId} ({synced})");
        }
        else
        {
            UiHelpers.TextColoured(UiHelpers.Muted, "Not linked to a venue.");
        }
    }

    // ------------------------------------------------------------------ venue panel

    private void DrawVenuePanel()
    {
        UiHelpers.SectionHeader("ffxivvenues.com");

        ImGui.SetNextItemWidth(280f);
        var searchSubmitted = ImGui.InputTextWithHint("##venueSearch", "Search by venue name…", ref searchInput, 128,
            ImGuiInputTextFlags.EnterReturnsTrue);

        ImGui.SameLine();

        using (ImRaii.Disabled(venues.IsBusy))
        {
            if (ImGui.Button("Search") || searchSubmitted)
                venues.SearchAsync(searchInput);
        }

        ImGui.Spacing();

        ImGui.SetNextItemWidth(280f);
        var idSubmitted = ImGui.InputTextWithHint("##venueId", "…or paste a venue link or id", ref venueInput, 256,
            ImGuiInputTextFlags.EnterReturnsTrue);

        ImGui.SameLine();

        using (ImRaii.Disabled(venues.IsBusy))
        {
            if (ImGui.Button("Link") || idSubmitted)
                Link(VenueMapper.ExtractId(venueInput));
        }

        if (venues.Status.Length > 0)
        {
            ImGui.Spacing();
            UiHelpers.TextColoured(venues.IsBusy ? UiHelpers.Warn : UiHelpers.Muted, venues.Status);
        }

        if (venues.SearchResults.Count > 0)
        {
            ImGui.Spacing();

            using var results = ImRaii.Child("##venueResults", new Vector2(0, 120), true);
            if (results)
            {
                foreach (var result in venues.SearchResults.ToList())
                {
                    using var id = ImRaii.PushId(result.Id ?? result.Name ?? "?");

                    var label = $"{result.Name} — {result.Location?.Describe() ?? "unknown location"}";
                    if (ImGui.Selectable(label))
                        Link(result.Id ?? string.Empty);
                }
            }
        }

        DrawVenueDetail();

        ImGui.Spacing();

        if (ImGui.Button("Close"))
            showVenuePanel = false;
    }

    /// <summary>
    /// Everything the API tells us about the linked venue. The notices in particular matter —
    /// they are how venues announce a closure, and finding out before a shift beats finding out
    /// on arrival.
    /// </summary>
    private void DrawVenueDetail()
    {
        var venue = venues.Venue;
        if (venue is null) return;

        ImGui.Spacing();
        UiHelpers.TextColoured(UiHelpers.Gold, venue.Name ?? "(unnamed)");

        if (venue.Resolution?.IsNow == true)
        {
            ImGui.SameLine();
            UiHelpers.TextColoured(UiHelpers.Good, "  ● open now");
        }

        if (venue.Sfw == false)
        {
            ImGui.SameLine();
            UiHelpers.TextColoured(UiHelpers.Warn, "  18+");
        }

        if (venue.Location is not null)
            UiHelpers.TextColoured(UiHelpers.Muted, venue.Location.Describe());

        if (venue.Tags is { Count: > 0 })
            UiHelpers.TextColoured(UiHelpers.Muted, string.Join(" · ", venue.Tags.Take(10)));

        if (venue.Hiring == true)
            UiHelpers.TextColoured(UiHelpers.Good, "This venue is hiring.");

        if (venue.Notices is { Count: > 0 })
        {
            ImGui.Spacing();
            UiHelpers.TextColoured(UiHelpers.Warn, "Notices");
            foreach (var notice in venue.Notices.Take(5))
            {
                ImGui.Bullet();
                ImGui.PushTextWrapPos(0f);
                UiHelpers.TextColoured(UiHelpers.Warn, notice);
                ImGui.PopTextWrapPos();
            }
        }

        if (venue.Description is { Count: > 0 })
        {
            ImGui.Spacing();
            ImGui.PushTextWrapPos(0f);
            ImGui.TextDisabled(string.Join("\n", venue.Description.Take(3)));
            ImGui.PopTextWrapPos();
        }

        if (!string.IsNullOrWhiteSpace(venue.Discord))
        {
            ImGui.Spacing();
            if (ImGui.Button("Copy Discord invite"))
            {
                ImGui.SetClipboardText(venue.Discord!);
                Svc.Chat.Print("[TDB] Discord invite copied to the clipboard.");
            }

            ImGui.SameLine();
            UiHelpers.TextColoured(UiHelpers.Muted, venue.Discord!);
        }

        ImGui.Spacing();

        if (ImGui.Button("Replace planner with these hours"))
            ImportHours(replace: true);

        ImGui.SameLine();

        if (ImGui.Button("Add these hours"))
            ImportHours(replace: false);

        UiHelpers.HelpMarker("Imported slots start unticked. Tick the ones you are actually available for.");
    }

    private void Link(string venueId)
    {
        if (venueId.Length == 0)
        {
            Svc.Chat.PrintError("[TDB] That does not look like a venue id or link.");
            return;
        }

        venues.FetchAsync(venueId, venue =>
        {
            Profile.VenueId = venue.Id ?? venueId;
            Profile.VenueName = venue.Name;
            Profile.VenueLastSyncedUtc = DateTime.UtcNow;

            if (string.IsNullOrWhiteSpace(Profile.VenueDisplayName) && venue.Name is { Length: > 0 })
                Profile.VenueDisplayName = venue.Name;

            Config.Save();
        });
    }

    private void Refresh()
    {
        if (Profile.VenueId is not { Length: > 0 } venueId) return;

        venues.FetchAsync(venueId, venue =>
        {
            Profile.VenueName = venue.Name;
            Profile.VenueLastSyncedUtc = DateTime.UtcNow;
            Config.Save();
        });
    }

    private void ImportHours(bool replace)
    {
        var venue = venues.Venue;
        if (venue is null) return;

        var slots = VenueMapper.ToShiftSlots(venue);
        if (slots.Count == 0)
        {
            Svc.Chat.Print("[TDB] That venue has no published opening hours.");
            return;
        }

        if (replace)
        {
            // Keep hand-made shifts; only replace what came from a venue import before.
            Profile.Shifts.RemoveAll(s => s.SourceVenueId is not null);
        }

        // Carry over availability ticks for slots that are unchanged.
        foreach (var slot in slots)
        {
            var existing = Profile.Shifts.FirstOrDefault(s =>
                s.Day == slot.Day && s.StartHourSt == slot.StartHourSt && s.StartMinuteSt == slot.StartMinuteSt);

            if (existing is not null)
                slot.Available = existing.Available;
        }

        if (!replace)
        {
            slots.RemoveAll(slot => Profile.Shifts.Any(s =>
                s.Day == slot.Day && s.StartHourSt == slot.StartHourSt && s.StartMinuteSt == slot.StartMinuteSt));
        }

        Profile.Shifts.AddRange(slots);
        Config.Save();

        Svc.Chat.Print($"[TDB] Imported {slots.Count} shift slot{(slots.Count == 1 ? "" : "s")} from {venue.Name}.");
    }

    // ------------------------------------------------------------------ summary

    private void DrawSummary()
    {
        var available = Profile.Shifts.Where(s => s.Available).ToList();

        if (available.Count == 0)
        {
            UiHelpers.TextColoured(UiHelpers.Muted, "No shifts ticked this week.");
            return;
        }

        var hours = available.Sum(s => s.Duration.TotalHours);

        UiHelpers.TextColoured(UiHelpers.Good,
            $"Available for {available.Count} shift{(available.Count == 1 ? "" : "s")} — {hours:0.#} hours this week.");

        // The planner is only useful if it tells you when to be somewhere.
        if (reminders.Next is not { } next) return;

        ImGui.SameLine();

        if (next.InProgress)
        {
            UiHelpers.TextColoured(UiHelpers.Gold, $"  •  {next.Slot.Role} shift is on now.");
        }
        else
        {
            UiHelpers.TextColoured(UiHelpers.Gold,
                $"  •  next: {next.Slot.Role} in {ServerTime.FormatDuration(next.Until)}");
        }
    }

    // ------------------------------------------------------------------ grid

    private void DrawGrid()
    {
        if (Profile.Shifts.Count == 0)
        {
            ImGui.TextDisabled("No shifts on the planner.");
            ImGui.Spacing();
            ImGui.TextWrapped(
                "Add one by hand with the + button, or press the cloud button to pull a venue's "
              + "published opening hours straight from ffxivvenues.com.");
            return;
        }

        var days = Enum.GetValues<DayOfWeek>()
            .OrderBy(d => ((int)d - (int)Config.WeekStartsOn + 7) % 7);

        foreach (var day in days)
        {
            var shifts = Profile.Shifts
                .Where(s => s.Day == day)
                .OrderBy(s => s.StartHourSt).ThenBy(s => s.StartMinuteSt)
                .ToList();

            if (shifts.Count == 0) continue;

            var ticked = shifts.Count(s => s.Available);
            var header = ticked > 0
                ? $"{day} ({ticked}/{shifts.Count} ticked)###day{day}"
                : $"{day} ({shifts.Count})###day{day}";

            if (!ImGui.CollapsingHeader(header, ImGuiTreeNodeFlags.DefaultOpen))
                continue;

            using var indent = ImRaii.PushIndent();

            foreach (var shift in shifts)
                DrawShiftRow(shift);
        }
    }

    private void DrawShiftRow(ShiftSlot shift)
    {
        using var id = ImRaii.PushId(shift.Id.GetHashCode());

        var available = shift.Available;
        if (ImGui.Checkbox("##avail", ref available))
        {
            shift.Available = available;
            Config.MarkDirty();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(available ? "You are signed up for this shift." : "Tick to mark yourself available.");

        ImGui.SameLine();

        var stLabel = $"{shift.StartHourSt:00}:{shift.StartMinuteSt:00}–{shift.EndHourSt:00}:{shift.EndMinuteSt:00} ST";
        if (shift.EndsNextDay) stLabel += " (+1d)";

        UiHelpers.TextColoured(available ? UiHelpers.Good : UiHelpers.Muted, stLabel);

        ImGui.SameLine();
        ImGui.SetNextItemWidth(120f);
        var role = shift.Role;
        if (ImGui.InputText("##role", ref role, 64))
        {
            shift.Role = role;
            Config.MarkDirty();
        }

        ImGui.SameLine();

        if (UiHelpers.IconButton(FontAwesomeIcon.Clock, "edit", "Adjust the times."))
            ImGui.OpenPopup("editShift");

        ImGui.SameLine();

        if (UiHelpers.DangerButton(FontAwesomeIcon.Trash, "del", "this shift"))
        {
            Profile.Shifts.RemoveAll(s => s.Id == shift.Id);
            Config.MarkDirty();
        }

        if (Config.ShowLocalTimeAlongsideSt)
        {
            using var indent = ImRaii.PushIndent();
            var start = ServerTime.FormatLocalEquivalent(shift.Day, shift.StartHourSt, shift.StartMinuteSt);
            var end = ServerTime.FormatLocalEquivalent(shift.Day, shift.EndHourSt, shift.EndMinuteSt);
            UiHelpers.TextColoured(UiHelpers.Muted, $"{start} → {end}");
        }

        if (shift.Notes.Length > 0)
        {
            using var indent = ImRaii.PushIndent();
            UiHelpers.TextColoured(UiHelpers.Warn, shift.Notes);
        }

        DrawEditPopup(shift);
    }

    private void DrawEditPopup(ShiftSlot shift)
    {
        using var popup = ImRaii.Popup("editShift");
        if (!popup) return;

        UiHelpers.TextColoured(UiHelpers.Gold, "Shift times (Server Time)");
        ImGui.Separator();

        var day = (int)shift.Day;
        if (ImGui.Combo("Day", ref day, "Sunday\0Monday\0Tuesday\0Wednesday\0Thursday\0Friday\0Saturday\0"))
        {
            shift.Day = (DayOfWeek)day;
            Config.MarkDirty();
        }

        var startHour = shift.StartHourSt;
        if (ImGui.SliderInt("Start hour", ref startHour, 0, 23))
        {
            shift.StartHourSt = startHour;
            Config.MarkDirty();
        }

        var startMinute = shift.StartMinuteSt;
        if (ImGui.SliderInt("Start minute", ref startMinute, 0, 59))
        {
            shift.StartMinuteSt = startMinute;
            Config.MarkDirty();
        }

        var endHour = shift.EndHourSt;
        if (ImGui.SliderInt("End hour", ref endHour, 0, 23))
        {
            shift.EndHourSt = endHour;
            Config.MarkDirty();
        }

        var endMinute = shift.EndMinuteSt;
        if (ImGui.SliderInt("End minute", ref endMinute, 0, 59))
        {
            shift.EndMinuteSt = endMinute;
            Config.MarkDirty();
        }

        var nextDay = shift.EndsNextDay;
        if (ImGui.Checkbox("Ends the next day", ref nextDay))
        {
            shift.EndsNextDay = nextDay;
            Config.MarkDirty();
        }

        var notes = shift.Notes;
        if (ImGui.InputTextWithHint("##shiftNotes", "Notes", ref notes, 256))
        {
            shift.Notes = notes;
            Config.MarkDirty();
        }

        ImGui.Separator();
        UiHelpers.TextColoured(UiHelpers.Muted,
            $"Local: {ServerTime.FormatLocalEquivalent(shift.Day, shift.StartHourSt, shift.StartMinuteSt)} → "
          + $"{ServerTime.FormatLocalEquivalent(shift.Day, shift.EndHourSt, shift.EndMinuteSt)}");

        UiHelpers.TextColoured(UiHelpers.Muted, $"Lasts {ServerTime.FormatDuration(shift.Duration)}.");
    }
}
