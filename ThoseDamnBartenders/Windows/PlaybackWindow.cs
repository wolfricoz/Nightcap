using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using ThoseDamnBartenders.Services;

namespace ThoseDamnBartenders.Windows;

/// <summary>
/// A small floating panel that appears only while a macro is playing.
///
/// It matters most in clipboard mode: the runner stages one line at a time and waits, so this
/// is where you see what was copied and press Next once you have pasted it.
/// </summary>
public sealed class PlaybackWindow : Window
{
    private readonly MacroRunner runner;

    public PlaybackWindow(MacroRunner runner)
        : base("Those Damn Bartenders — performing###TdbPlayback",
               ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse)
    {
        this.runner = runner;
        RespectCloseHotkey = false;
    }

    /// <summary>Only drawn while something is actually playing.</summary>
    public override bool DrawConditions() => runner.IsRunning;

    public override void PreOpenCheck() => IsOpen = runner.IsRunning;

    public override void Draw()
    {
        UiHelpers.TextColoured(UiHelpers.Gold, runner.CurrentMacroName ?? "Macro");
        ImGui.SameLine();
        UiHelpers.TextColoured(UiHelpers.Muted, $"  line {runner.Position + 1} of {runner.Count}");

        ImGui.Separator();

        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 30f);
        ImGui.TextUnformatted(runner.CurrentLine);
        ImGui.PopTextWrapPos();

        ImGui.Spacing();

        if (runner.AwaitingAdvance)
        {
            UiHelpers.TextColoured(UiHelpers.Good, "Copied — paste it in game, then press Next.");
            ImGui.Spacing();

            if (ImGui.Button("Next"))
                runner.Advance();

            ImGui.SameLine();

            if (ImGui.Button("Skip"))
                runner.Skip();
        }
        else
        {
            UiHelpers.TextColoured(UiHelpers.Muted, "Sending…");
            ImGui.Spacing();

            if (ImGui.Button("Skip line"))
                runner.Skip();
        }

        ImGui.SameLine();

        using (ImRaii.PushColor(ImGuiCol.Text, UiHelpers.Bad))
        {
            if (ImGui.Button("Stop"))
                runner.Cancel();
        }

        if (runner.LastError.Length > 0)
        {
            ImGui.Separator();
            UiHelpers.TextColoured(UiHelpers.Bad, runner.LastError);
        }

        _ = FontAwesomeIcon.Play;
    }
}
