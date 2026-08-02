using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using ThoseDamnBartenders.Models;
using ThoseDamnBartenders.Services;

namespace ThoseDamnBartenders.Windows;

/// <summary>
/// Appears when gil arrives through a trade, pre-filled with the amount and whoever you were
/// trading with. Confirming is one click; the fields are editable because the guess at the
/// partner's name is best-effort.
/// </summary>
public sealed class TipPromptWindow : Window
{
    private readonly TipCaptureService capture;

    private Guid boundTo = Guid.Empty;
    private int gil;
    private string customer = string.Empty;
    private string note = string.Empty;
    private EntryKind kind = EntryKind.Tip;

    public TipPromptWindow(TipCaptureService capture)
        : base("Log this tip?###TdbTipPrompt",
               ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse)
    {
        this.capture = capture;
        RespectCloseHotkey = false;
    }

    public override bool DrawConditions() => capture.Pending is not null;

    public override void Draw()
    {
        if (capture.Pending is not { } pending)
            return;

        // Re-seed the fields whenever a different detection arrives.
        var token = HashToken(pending);
        if (token != boundTo)
        {
            boundTo = token;
            gil = (int)Math.Clamp(pending.Gil, 0, int.MaxValue);
            customer = pending.Customer;
            note = string.Empty;
            kind = EntryKind.Tip;
        }

        UiHelpers.TextColoured(UiHelpers.Gold, $"{pending.Gil:N0} gil just arrived in a trade.");
        ImGui.Spacing();

        ImGui.SetNextItemWidth(160f);
        ImGui.InputInt("Gil", ref gil);
        if (gil < 0) gil = 0;

        ImGui.SetNextItemWidth(220f);
        ImGui.InputTextWithHint("##who", "From whom", ref customer, 128);

        ImGui.SetNextItemWidth(220f);
        ImGui.InputTextWithHint("##note", "Note (optional)", ref note, 256);

        var isTip = kind == EntryKind.Tip;
        if (ImGui.RadioButton("Tip", isTip)) kind = EntryKind.Tip;
        ImGui.SameLine();
        if (ImGui.RadioButton("Payout", !isTip)) kind = EntryKind.Payout;

        UiHelpers.HelpMarker("Payouts are recorded but excluded from every tip total.");

        ImGui.Spacing();

        using (ImRaii.PushColor(ImGuiCol.Button, new Vector4(0.20f, 0.45f, 0.25f, 1f)))
        {
            if (ImGui.Button("Log it"))
            {
                capture.Confirm(gil, customer, note, kind);
                boundTo = Guid.Empty;
            }
        }

        ImGui.SameLine();

        if (ImGui.Button("Not a tip"))
        {
            capture.Dismiss();
            boundTo = Guid.Empty;
        }

        ImGui.Spacing();
        UiHelpers.TextColoured(UiHelpers.Muted, "Turn this off, or make it automatic, in Settings.");
    }

    /// <summary>Identifies a detection so the form re-seeds only when a new one arrives.</summary>
    private static Guid HashToken(PendingTip pending)
    {
        var bytes = new byte[16];
        BitConverter.TryWriteBytes(bytes.AsSpan(0, 8), pending.Gil);
        BitConverter.TryWriteBytes(bytes.AsSpan(8, 8), pending.DetectedUtc.Ticks);
        return new Guid(bytes);
    }
}
