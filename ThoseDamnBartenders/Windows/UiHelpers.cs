using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Windows;

public static class UiHelpers
{
    /// <summary>Fixed neutral. The three below are user-configurable on the Settings tab.</summary>
    public static readonly Vector4 Muted = new(0.60f, 0.60f, 0.62f, 1f);

    public static readonly Vector4 Bad = new(0.92f, 0.42f, 0.42f, 1f);

    public static Vector4 Gold => Plugin.Config.AccentColour;

    public static Vector4 Good => Plugin.Config.PositiveColour;

    public static Vector4 Warn => Plugin.Config.WarningColour;

    // ------------------------------------------------------------------ buttons

    /// <summary>A small icon button with a tooltip. Returns true when clicked.</summary>
    public static bool IconButton(FontAwesomeIcon icon, string id, string tooltip)
    {
        bool clicked;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            clicked = ImGui.Button($"{icon.ToIconString()}##{id}");

        if (tooltip.Length > 0 && ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);

        return clicked;
    }

    /// <summary>
    /// A destructive button that only fires while Ctrl is held, so a stray click cannot
    /// throw away a night's work.
    /// </summary>
    public static bool DangerButton(FontAwesomeIcon icon, string id, string what)
    {
        var held = ImGui.GetIO().KeyCtrl;

        using var colour = ImRaii.PushColor(ImGuiCol.Text, held ? Bad : Muted);
        var clicked = IconButton(icon, id, held ? $"Delete {what}." : $"Hold Ctrl and click to delete {what}.");

        return clicked && held;
    }

    /// <summary>The same Ctrl guard, on a normal labelled button.</summary>
    public static bool DangerTextButton(string label, string what)
    {
        var held = ImGui.GetIO().KeyCtrl;

        using var colour = ImRaii.PushColor(ImGuiCol.Text, held ? Bad : Muted);
        var clicked = ImGui.Button(label);

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(held ? what : $"Hold Ctrl and click. {what}");

        return clicked && held;
    }

    // ------------------------------------------------------------------ text

    public static void TextColoured(Vector4 colour, string text)
    {
        using var c = ImRaii.PushColor(ImGuiCol.Text, colour);
        ImGui.TextUnformatted(text);
    }

    /// <summary>Renders text with a line through it, for 86'd menu items.</summary>
    public static void StrikethroughText(Vector4 colour, string text)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, colour))
            ImGui.TextUnformatted(text);

        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var y = min.Y + ((max.Y - min.Y) * 0.55f);

        ImGui.GetWindowDrawList().AddLine(
            new Vector2(min.X, y),
            new Vector2(max.X, y),
            ImGui.ColorConvertFloat4ToU32(colour),
            1.2f);
    }

    /// <summary>A dimmed "(?)" that shows <paramref name="text"/> on hover.</summary>
    public static void HelpMarker(string text)
    {
        ImGui.SameLine();
        TextColoured(Muted, "(?)");
        if (!ImGui.IsItemHovered()) return;

        using var tooltip = ImRaii.Tooltip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 28f);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }

    /// <summary>A labelled heading with a separator beneath it.</summary>
    public static void SectionHeader(string label)
    {
        ImGui.Spacing();
        TextColoured(Gold, label);
        ImGui.Separator();
        ImGui.Spacing();
    }

    // ------------------------------------------------------------------ inputs

    /// <summary>Draws a combo for picking a chat channel. Returns true when it changed.</summary>
    public static bool ChannelCombo(string label, ref ChatChannel channel, ref string customPrefix)
    {
        var changed = false;
        var current = (int)channel;

        if (ImGui.Combo(label, ref current,
                "Say (/say)\0Emote (/em)\0Yell (/yell)\0Shout (/shout)\0Party (/p)\0Alliance (/a)\0"
              + "Free Company (/fc)\0Echo (/echo, local only)\0Custom prefix\0"))
        {
            channel = (ChatChannel)current;
            changed = true;
        }

        if (channel != ChatChannel.Custom) return changed;

        var prefix = customPrefix;
        if (ImGui.InputText($"Prefix##{label}", ref prefix, 64))
        {
            customPrefix = prefix;
            changed = true;
        }

        HelpMarker("The literal command that precedes each line, for example \"/tell Alice Smith@Odin\".");
        return changed;
    }

    /// <summary>
    /// A text field that suggests previously-seen values. Regulars come back, and retyping a
    /// name every time is exactly the sort of friction that gets in the way mid-scene.
    /// </summary>
    public static bool AutocompleteInput(
        string id,
        string hint,
        ref string value,
        IReadOnlyList<string> candidates,
        float width = -1)
    {
        ImGui.SetNextItemWidth(width);
        var changed = ImGui.InputTextWithHint(id, hint, ref value, 128);

        if (!ImGui.IsItemActive() || value.Length == 0)
            return changed;

        var needle = value;
        var matches = candidates
            .Where(c => c.Contains(needle, StringComparison.OrdinalIgnoreCase)
                     && !c.Equals(needle, StringComparison.OrdinalIgnoreCase))
            .Take(6)
            .ToList();

        if (matches.Count == 0) return changed;

        // A tooltip rather than a popup: a popup would steal focus from the field being typed in.
        using var tooltip = ImRaii.Tooltip();
        TextColoured(Muted, "Seen before:");
        foreach (var match in matches)
            ImGui.TextUnformatted(match);

        return changed;
    }

    /// <summary>Up/down buttons that move an item within a list. Returns true when it moved.</summary>
    public static bool ReorderButtons<T>(List<T> list, T item, string id)
    {
        var index = list.IndexOf(item);
        var moved = false;

        using (ImRaii.Disabled(index <= 0))
        {
            if (ImGui.ArrowButton($"##up{id}", ImGuiDir.Up) && index > 0)
            {
                (list[index - 1], list[index]) = (list[index], list[index - 1]);
                moved = true;
            }
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Move up.");

        ImGui.SameLine(0, 2);

        using (ImRaii.Disabled(index < 0 || index >= list.Count - 1))
        {
            if (ImGui.ArrowButton($"##down{id}", ImGuiDir.Down) && index >= 0 && index < list.Count - 1)
            {
                (list[index + 1], list[index]) = (list[index], list[index + 1]);
                moved = true;
            }
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Move down.");

        return moved;
    }

    // ------------------------------------------------------------------ charts

    /// <summary>A horizontal bar chart row: label, filled bar, and value.</summary>
    public static void BarRow(string label, long value, long max, float labelWidth, Vector4 colour, long? target = null)
    {
        ImGui.TextUnformatted(label);
        ImGui.SameLine(labelWidth);

        var fraction = max <= 0 ? 0f : Math.Clamp((float)value / max, 0f, 1f);
        var full = Math.Max(ImGui.GetContentRegionAvail().X - 110f, 1f);
        var height = ImGui.GetTextLineHeight();

        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();

        draw.AddRectFilled(
            start,
            new Vector2(start.X + full, start.Y + height),
            ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.06f)),
            2f);

        if (fraction > 0f)
        {
            draw.AddRectFilled(
                start,
                new Vector2(start.X + (full * fraction), start.Y + height),
                ImGui.ColorConvertFloat4ToU32(colour),
                2f);
        }

        // A goal line, so the bars mean something rather than just being relative to each other.
        if (target is > 0 && max > 0)
        {
            var targetFraction = Math.Clamp((float)target.Value / max, 0f, 1f);
            var x = start.X + (full * targetFraction);
            draw.AddLine(
                new Vector2(x, start.Y - 1),
                new Vector2(x, start.Y + height + 1),
                ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.55f)),
                1.5f);
        }

        ImGui.Dummy(new Vector2(full, height));
        ImGui.SameLine();
        TextColoured(Muted, $"{value:N0}");
    }

    /// <summary>Progress toward a gil goal, with the numbers spelled out.</summary>
    public static void TargetBar(string label, long value, long target, Vector4 colour)
    {
        if (target <= 0) return;

        var fraction = Math.Clamp((float)value / target, 0f, 1f);

        ImGui.TextUnformatted(label);
        ImGui.SameLine(110f);

        using (ImRaii.PushColor(ImGuiCol.PlotHistogram, colour))
            ImGui.ProgressBar(fraction, new Vector2(-1, 0), $"{value:N0} / {target:N0}g");

        if (value >= target)
        {
            ImGui.SameLine();
            TextColoured(Good, "met");
        }
    }

    /// <summary>Right-aligns the cursor for a control of the given width.</summary>
    public static void RightAlign(float width)
    {
        var avail = ImGui.GetContentRegionAvail().X;
        if (avail > width)
            ImGui.SameLine(ImGui.GetCursorPosX() + avail - width);
    }
}
