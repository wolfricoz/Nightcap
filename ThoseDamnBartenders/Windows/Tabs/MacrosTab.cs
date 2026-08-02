using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ThoseDamnBartenders.Models;
using ThoseDamnBartenders.Services;

namespace ThoseDamnBartenders.Windows.Tabs;

/// <summary>
/// The roleplay macro library. These are plugin-side, so there is no 15-line cap and no
/// game macro slots are used.
/// </summary>
public sealed class MacrosTab
{
    private readonly MacroRunner runner;

    private Guid? selectedId;
    private string filter = string.Empty;
    private string linesBuffer = string.Empty;
    private Guid? linesBufferFor;

    private bool showImportExport;
    private string importExportBuffer = string.Empty;
    private List<MacroEntry>? undoSnapshot;

    public MacrosTab(MacroRunner runner) => this.runner = runner;

    private static VenueProfile Profile => Plugin.Profile;

    private static Configuration Config => Plugin.Config;

    public void Draw()
    {
        DrawToolbar();

        if (showImportExport)
        {
            DrawImportExport();
            return;
        }

        ImGui.Separator();

        var listWidth = Math.Max(ImGui.GetContentRegionAvail().X * 0.38f, 190f);

        using (var list = ImRaii.Child("##macroList", new Vector2(listWidth, 0), true))
        {
            if (list) DrawList();
        }

        ImGui.SameLine();

        using (var editor = ImRaii.Child("##macroEditor", Vector2.Zero, true))
        {
            if (editor) DrawEditor();
        }
    }

    private void DrawToolbar()
    {
        if (UiHelpers.IconButton(FontAwesomeIcon.Plus, "addMacro", "Add a new macro."))
        {
            var macro = new MacroEntry { LineDelaySeconds = Config.MacroLineDelaySeconds };
            Profile.Macros.Add(macro);
            selectedId = macro.Id;
            linesBufferFor = null;
            Config.MarkDirty();
        }

        ImGui.SameLine();

        if (UiHelpers.IconButton(FontAwesomeIcon.FileImport, "macroIo", "Import or export the macro library as JSON."))
        {
            showImportExport = !showImportExport;
            if (showImportExport)
                importExportBuffer = JsonSerializer.Serialize(Profile.Macros, new JsonSerializerOptions { WriteIndented = true });
        }

        ImGui.SameLine();

        var dryRun = Config.GlobalDryRun;
        using (ImRaii.PushColor(ImGuiCol.Text, dryRun ? UiHelpers.Warn : UiHelpers.Muted))
        {
            if (ImGui.Checkbox("Dry run", ref dryRun))
            {
                Config.GlobalDryRun = dryRun;
                Config.MarkDirty();
            }
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Rewrites every line to /echo, so you can rehearse without anything reaching public chat.");

        ImGui.SameLine();
        ImGui.SetNextItemWidth(Math.Max(ImGui.GetContentRegionAvail().X - 8f, 100f));
        ImGui.InputTextWithHint("##macroFilter", "Search macros…", ref filter, 128);
    }

    private void DrawList()
    {
        if (Profile.Macros.Count == 0)
        {
            ImGui.TextDisabled("No macros yet.");
            return;
        }

        var groups = Profile.Macros
            .Where(m => filter.Length == 0
                     || m.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                     || m.Category.Contains(filter, StringComparison.OrdinalIgnoreCase)
                     || m.Lines.Any(l => l.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(m => string.IsNullOrWhiteSpace(m.Category) ? "General" : m.Category)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            if (!ImGui.CollapsingHeader($"{group.Key} ({group.Count()})###mcat{group.Key}", ImGuiTreeNodeFlags.DefaultOpen))
                continue;

            using var indent = ImRaii.PushIndent();

            foreach (var macro in group)
            {
                using var id = ImRaii.PushId(macro.Id.GetHashCode());

                if (UiHelpers.ReorderButtons(Profile.Macros, macro, macro.Id.ToString()))
                    Config.MarkDirty();

                ImGui.SameLine();

                if (ImGui.Selectable($"{macro.Name}##sel", selectedId == macro.Id))
                {
                    selectedId = macro.Id;
                    linesBufferFor = null;
                }

                if (ImGui.IsItemHovered() && macro.Lines.Count > 0)
                    ImGui.SetTooltip(string.Join("\n", macro.Lines.Take(8)));
            }
        }
    }

    private void DrawEditor()
    {
        var macro = Profile.Macros.FirstOrDefault(m => m.Id == selectedId);
        if (macro is null)
        {
            ImGui.TextDisabled("Select a macro to edit it.");
            ImGui.Spacing();
            ImGui.TextWrapped(
                "Macros are performed line by line. Direct sending advances on a timer; clipboard mode "
              + "waits for you to paste each line, so nothing is ever overwritten before you use it.");
            return;
        }

        // The multiline editor works on a joined buffer, synced when the selection changes.
        if (linesBufferFor != macro.Id)
        {
            linesBuffer = string.Join("\n", macro.Lines);
            linesBufferFor = macro.Id;
        }

        UiHelpers.SectionHeader("Edit macro");

        var name = macro.Name;
        if (ImGui.InputText("Name", ref name, 128))
        {
            macro.Name = name;
            Config.MarkDirty();
        }

        var category = macro.Category;
        if (ImGui.InputText("Category", ref category, 64))
        {
            macro.Category = category;
            Config.MarkDirty();
        }

        var channel = macro.DefaultChannel;
        var prefix = macro.CustomPrefix;
        if (UiHelpers.ChannelCombo("Channel", ref channel, ref prefix))
        {
            macro.DefaultChannel = channel;
            macro.CustomPrefix = prefix;
            Config.MarkDirty();
        }

        var delay = macro.LineDelaySeconds;
        if (ImGui.SliderFloat("Delay between lines (s)", ref delay, Config.MacroMinLineDelaySeconds, 10f, "%.1f"))
        {
            macro.LineDelaySeconds = Math.Max(delay, Config.MacroMinLineDelaySeconds);
            Config.MarkDirty();
        }

        UiHelpers.SectionHeader("Lines");
        ImGui.TextDisabled("One message per line. The channel prefix is added automatically.");
        ImGui.Spacing();

        if (ImGui.InputTextMultiline("##lines", ref linesBuffer, 1 << 16, new Vector2(-1, 180)))
        {
            macro.Lines = linesBuffer.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            Config.MarkDirty();
        }

        DrawLengthWarning(macro);
        DrawPlaceholderHelp();

        UiHelpers.SectionHeader("Actions");

        if (UiHelpers.IconButton(FontAwesomeIcon.Play, "play", "Perform this macro now."))
            runner.Play(macro, MacroContext.Current());

        ImGui.SameLine();

        if (UiHelpers.IconButton(FontAwesomeIcon.Vial, "test", "Rehearse this macro as /echo, visible only to you."))
        {
            var context = MacroContext.Current();
            runner.PlayLines(
                macro.Lines.Select(context.Apply),
                "/echo",
                macro.LineDelaySeconds,
                DeliveryMode.Auto,
                $"{macro.Name} (rehearsal)");
        }

        ImGui.SameLine();

        if (UiHelpers.IconButton(FontAwesomeIcon.Clone, "dupe", "Duplicate this macro."))
        {
            var copy = macro.Clone();
            Profile.Macros.Add(copy);
            selectedId = copy.Id;
            linesBufferFor = null;
            Config.MarkDirty();
        }

        ImGui.SameLine();

        if (UiHelpers.DangerButton(FontAwesomeIcon.Trash, "del", $"\"{macro.Name}\""))
        {
            // Detach it from anything that referenced it, so nothing points at a ghost.
            foreach (var drink in Profile.Drinks)
                drink.MacroIds.Remove(macro.Id);

            foreach (var announcement in Profile.Announcements.Where(a => a.MacroId == macro.Id))
                announcement.MacroId = null;

            Profile.Macros.RemoveAll(m => m.Id == macro.Id);
            selectedId = null;
            linesBufferFor = null;
            Config.MarkDirty();
        }

        var usedBy = Profile.Drinks.Count(d => d.MacroIds.Contains(macro.Id));
        if (usedBy > 0)
        {
            ImGui.Spacing();
            UiHelpers.TextColoured(UiHelpers.Muted, $"Attached to {usedBy} drink{(usedBy == 1 ? "" : "s")}.");
        }
    }

    /// <summary>Flags lines the game would reject, and says what will happen to them.</summary>
    private static void DrawLengthWarning(MacroEntry macro)
    {
        var prefix = macro.DefaultChannel == ChatChannel.Custom
            ? macro.CustomPrefix.Trim()
            : macro.DefaultChannel.ToPrefix();

        var overlong = macro.Lines.Count(l =>
            System.Text.Encoding.UTF8.GetByteCount($"{prefix} {l}") > ChatSender.MaxMessageBytes);

        if (overlong == 0) return;

        ImGui.Spacing();
        UiHelpers.TextColoured(
            Config.WrapLongLines ? UiHelpers.Muted : UiHelpers.Warn,
            Config.WrapLongLines
                ? $"{overlong} line(s) exceed the game's {ChatSender.MaxMessageBytes}-byte limit and will be split."
                : $"{overlong} line(s) exceed the game's {ChatSender.MaxMessageBytes}-byte limit and will be refused. "
                + "Turn on line wrapping in Settings.");
    }

    private static void DrawPlaceholderHelp()
    {
        ImGui.Spacing();
        UiHelpers.TextColoured(UiHelpers.Muted, "Placeholders:");
        ImGui.SameLine();

        var placeholders = new[]
        {
            ("{drink}", "the drink being served"),
            ("{customer}", "the ticket's customer"),
            ("{price}", "the drink's listed price"),
            ("{qty}", "how many were ordered"),
            ("{me}", "your character's name"),
            ("{venue}", "the venue name for this profile"),
        };

        for (var i = 0; i < placeholders.Length; i++)
        {
            var (token, meaning) = placeholders[i];
            UiHelpers.TextColoured(UiHelpers.Gold, token);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(meaning);
            if (i < placeholders.Length - 1) ImGui.SameLine();
        }
    }

    // ------------------------------------------------------------------ import / export

    private void DrawImportExport()
    {
        ImGui.Separator();
        UiHelpers.SectionHeader("Macro import / export");
        ImGui.TextWrapped(
            "Share the library with the rest of the staff so everyone performs the same beats. "
          + "Importing replaces this profile's macros; drinks pointing at old macros keep their links "
          + "only if the ids match.");
        ImGui.Spacing();

        ImGui.InputTextMultiline("##macroJson", ref importExportBuffer, 1 << 20, new Vector2(-1, -76));

        if (ImGui.Button("Copy to clipboard"))
            ImGui.SetClipboardText(importExportBuffer);

        ImGui.SameLine();

        if (UiHelpers.DangerTextButton("Replace library with this JSON",
                "Replaces every macro in this profile. The previous library can be restored with Undo."))
        {
            TryImport();
        }

        ImGui.SameLine();

        using (ImRaii.Disabled(undoSnapshot is null))
        {
            if (ImGui.Button("Undo import") && undoSnapshot is not null)
            {
                Profile.Macros = undoSnapshot;
                undoSnapshot = null;
                Config.Save();
                Svc.Chat.Print("[TDB] Restored the previous macro library.");
            }
        }

        ImGui.SameLine();

        if (ImGui.Button("Close"))
            showImportExport = false;
    }

    private void TryImport()
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<List<MacroEntry>>(importExportBuffer);
            if (parsed is null)
            {
                Svc.Chat.PrintError("[TDB] That JSON did not contain a macro library.");
                return;
            }

            undoSnapshot = Profile.Macros;
            Profile.Macros = parsed;
            selectedId = null;
            linesBufferFor = null;
            Config.Save();

            Svc.Chat.Print($"[TDB] Imported {parsed.Count} macros.");
        }
        catch (Exception ex)
        {
            Svc.Chat.PrintError($"[TDB] Could not read that JSON: {ex.Message}");
        }
    }
}
