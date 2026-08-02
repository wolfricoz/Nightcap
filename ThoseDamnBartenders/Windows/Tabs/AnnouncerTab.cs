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
/// The recurring advertisement rotations. Each one keeps its own timer, so a frequent
/// "we're open" line and an occasional menu post can run side by side.
/// </summary>
public sealed class AnnouncerTab
{
    private readonly AnnouncerService announcer;

    private Guid? selectedId;
    private string linesBuffer = string.Empty;
    private Guid? linesBufferFor;

    public AnnouncerTab(AnnouncerService announcer) => this.announcer = announcer;

    private static VenueProfile Profile => Plugin.Profile;

    private static Configuration Config => Plugin.Config;

    public void Draw()
    {
        DrawToolbar();
        ImGui.Separator();

        var listWidth = Math.Max(ImGui.GetContentRegionAvail().X * 0.36f, 190f);

        using (var list = ImRaii.Child("##annList", new Vector2(listWidth, 0), true))
        {
            if (list) DrawList();
        }

        ImGui.SameLine();

        using (var editor = ImRaii.Child("##annEditor", Vector2.Zero, true))
        {
            if (editor) DrawEditor();
        }
    }

    private void DrawToolbar()
    {
        var enabled = Config.AnnouncerEnabled;
        using (ImRaii.PushColor(ImGuiCol.Text, enabled ? UiHelpers.Good : UiHelpers.Muted))
        {
            if (ImGui.Checkbox("Announcer running", ref enabled))
            {
                Config.AnnouncerEnabled = enabled;
                announcer.ResetTimers();
                Config.Save();
            }
        }

        ImGui.SameLine();

        if (UiHelpers.IconButton(FontAwesomeIcon.Plus, "addAnn", "Add a new rotation."))
        {
            var announcement = new Announcement();
            Profile.Announcements.Add(announcement);
            selectedId = announcement.Id;
            linesBufferFor = null;
            Config.MarkDirty();
        }

        ImGui.SameLine();

        if (UiHelpers.IconButton(FontAwesomeIcon.Redo, "resetTimers", "Restart every timer from now."))
            announcer.ResetTimers();

        if (announcer.LastFired.Length > 0)
        {
            ImGui.SameLine();
            UiHelpers.TextColoured(UiHelpers.Muted, $"Last: {announcer.LastFired}");
        }

        // Be explicit about the safe default rather than letting it be a surprise.
        if (Config.DefaultDeliveryMode == DeliveryMode.Clipboard)
        {
            UiHelpers.TextColoured(UiHelpers.Warn,
                "Delivery is set to clipboard: each firing copies the line and notifies you, rather than posting it.");
        }
        else if (!Config.AcknowledgedAutoSendRisk)
        {
            UiHelpers.TextColoured(UiHelpers.Warn,
                "Direct sending is selected but not acknowledged in Settings, so lines are copied instead.");
        }
    }

    private void DrawList()
    {
        if (Profile.Announcements.Count == 0)
        {
            ImGui.TextDisabled("No rotations yet.");
            return;
        }

        foreach (var announcement in Profile.Announcements.ToList())
        {
            using var id = ImRaii.PushId(announcement.Id.GetHashCode());

            var on = announcement.Enabled;
            if (ImGui.Checkbox("##on", ref on))
            {
                announcement.Enabled = on;
                announcement.NextFireTick = 0;
                Config.MarkDirty();
            }

            ImGui.SameLine();

            if (UiHelpers.ReorderButtons(Profile.Announcements, announcement, announcement.Id.ToString()))
                Config.MarkDirty();

            ImGui.SameLine();

            using (ImRaii.PushColor(ImGuiCol.Text, on ? UiHelpers.Good : UiHelpers.Muted))
            {
                if (ImGui.Selectable($"{announcement.Name}##sel", selectedId == announcement.Id))
                {
                    selectedId = announcement.Id;
                    linesBufferFor = null;
                }
            }

            if (!on || announcement.NextFireTick <= 0) continue;

            var remaining = Math.Max(0, (announcement.NextFireTick - Environment.TickCount64) / 1000);
            using var indent = ImRaii.PushIndent();
            UiHelpers.TextColoured(UiHelpers.Muted, $"next in {remaining}s");
        }
    }

    private void DrawEditor()
    {
        var announcement = Profile.Announcements.FirstOrDefault(a => a.Id == selectedId);
        if (announcement is null)
        {
            ImGui.TextDisabled("Select a rotation to edit it.");
            ImGui.Spacing();
            ImGui.TextWrapped(
                "A rotation fires on its own timer. It can hold its own lines, or point at a macro from "
              + "the library so that editing the macro updates both.");
            return;
        }

        if (linesBufferFor != announcement.Id)
        {
            linesBuffer = string.Join("\n", announcement.Lines);
            linesBufferFor = announcement.Id;
        }

        UiHelpers.SectionHeader("Edit rotation");

        var name = announcement.Name;
        if (ImGui.InputText("Name", ref name, 128))
        {
            announcement.Name = name;
            Config.MarkDirty();
        }

        var interval = announcement.IntervalSeconds;
        if (ImGui.SliderInt("Interval (s)", ref interval, Config.MinAnnouncementIntervalSeconds, 3600))
        {
            announcement.IntervalSeconds = Math.Max(interval, Config.MinAnnouncementIntervalSeconds);
            announcement.NextFireTick = 0;
            Config.MarkDirty();
        }

        UiHelpers.HelpMarker($"The floor of {Config.MinAnnouncementIntervalSeconds}s is set in Settings.");

        var jitter = announcement.JitterSeconds;
        if (ImGui.SliderInt("Jitter (s)", ref jitter, 0, 120))
        {
            announcement.JitterSeconds = jitter;
            Config.MarkDirty();
        }

        UiHelpers.HelpMarker("A random extra delay of up to this many seconds, so the timing does not look mechanical.");

        var channel = announcement.Channel;
        var prefix = announcement.CustomPrefix;
        if (UiHelpers.ChannelCombo("Channel", ref channel, ref prefix))
        {
            announcement.Channel = channel;
            announcement.CustomPrefix = prefix;
            Config.MarkDirty();
        }

        var mode = announcement.Mode switch
        {
            DeliveryMode.Clipboard => 1,
            DeliveryMode.Auto => 2,
            _ => 0,
        };

        if (ImGui.Combo("Delivery", ref mode, "Use the default\0Clipboard + notification\0Send directly\0"))
        {
            announcement.Mode = mode switch
            {
                1 => DeliveryMode.Clipboard,
                2 => DeliveryMode.Auto,
                _ => DeliveryMode.Inherit,
            };
            Config.MarkDirty();
        }

        UiHelpers.SectionHeader("Content");

        var useMacro = announcement.MacroId is not null;
        if (ImGui.Checkbox("Play a macro instead of these lines", ref useMacro))
        {
            announcement.MacroId = useMacro ? Profile.Macros.FirstOrDefault()?.Id : null;
            Config.MarkDirty();
        }

        if (useMacro)
            DrawMacroPicker(announcement);
        else
            DrawLineEditor(announcement);

        DrawPreview(announcement);

        UiHelpers.SectionHeader("When to fire");

        var onlyNight = announcement.OnlyWhileNightActive;
        if (ImGui.Checkbox("Only while a night is in progress", ref onlyNight))
        {
            announcement.OnlyWhileNightActive = onlyNight;
            Config.MarkDirty();
        }

        UiHelpers.HelpMarker("Uses the Start Night / End Night bracket on the Tips tab.");

        var onlyHousing = announcement.OnlyInHousingZone;
        if (ImGui.Checkbox("Only inside housing zones", ref onlyHousing))
        {
            announcement.OnlyInHousingZone = onlyHousing;
            Config.MarkDirty();
        }

        UiHelpers.HelpMarker("Keeps a venue advert from firing while you are out in a city.");

        UiHelpers.SectionHeader("Actions");

        if (UiHelpers.IconButton(FontAwesomeIcon.Play, "test", "Fire this rotation once, right now."))
            announcer.FireNow(announcement);

        ImGui.SameLine();

        if (UiHelpers.DangerButton(FontAwesomeIcon.Trash, "del", $"\"{announcement.Name}\""))
        {
            Profile.Announcements.RemoveAll(a => a.Id == announcement.Id);
            selectedId = null;
            linesBufferFor = null;
            Config.MarkDirty();
        }
    }

    private void DrawMacroPicker(Announcement announcement)
    {
        if (Profile.Macros.Count == 0)
        {
            UiHelpers.TextColoured(UiHelpers.Warn, "The macro library is empty — add one on the Macros tab.");
            return;
        }

        var macros = Profile.Macros.OrderBy(m => m.Name).ToList();
        var current = Math.Max(0, macros.FindIndex(m => m.Id == announcement.MacroId));

        if (!ImGui.Combo("Macro", ref current, string.Join('\0', macros.Select(m => m.Name)) + '\0')) return;

        announcement.MacroId = macros[current].Id;
        Config.MarkDirty();
    }

    private void DrawLineEditor(Announcement announcement)
    {
        ImGui.TextDisabled("One line per firing. The rotation advances through them in turn.");

        if (ImGui.InputTextMultiline("##annLines", ref linesBuffer, 1 << 14, new Vector2(-1, 140)))
        {
            announcement.Lines = linesBuffer.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            Config.MarkDirty();
        }

        var random = announcement.RandomOrder;
        if (ImGui.Checkbox("Pick at random rather than in order", ref random))
        {
            announcement.RandomOrder = random;
            Config.MarkDirty();
        }
    }

    /// <summary>
    /// Shows exactly what the next firing will say. Without this a rotation is opaque until it
    /// goes off in public, which is a poor place to discover a typo.
    /// </summary>
    private void DrawPreview(Announcement announcement)
    {
        ImGui.Spacing();
        UiHelpers.TextColoured(UiHelpers.Muted, "Next firing will say:");

        var preview = announcer.PeekNext(announcement);

        using (ImRaii.PushColor(ImGuiCol.Text, UiHelpers.Gold))
        {
            ImGui.PushTextWrapPos(0f);
            ImGui.TextUnformatted(preview);
            ImGui.PopTextWrapPos();
        }

        // Warn about the length here rather than letting it fail silently at fire time.
        if (announcement.MacroId is not null) return;

        var prefix = announcement.Channel == ChatChannel.Custom
            ? announcement.CustomPrefix.Trim()
            : announcement.Channel.ToPrefix();

        var bytes = System.Text.Encoding.UTF8.GetByteCount($"{prefix} {preview}");
        if (bytes <= ChatSender.MaxMessageBytes) return;

        UiHelpers.TextColoured(
            Config.WrapLongLines ? UiHelpers.Muted : UiHelpers.Warn,
            Config.WrapLongLines
                ? $"That is {bytes} bytes, so it will be split across several messages."
                : $"That is {bytes} bytes and will be refused. Turn on line wrapping in Settings.");
    }
}
