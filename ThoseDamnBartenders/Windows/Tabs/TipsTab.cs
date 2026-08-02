using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ThoseDamnBartenders.Models;
using ThoseDamnBartenders.Services;

namespace ThoseDamnBartenders.Windows.Tabs;

/// <summary>
/// The tip ledger. A night is bracketed manually so a session that runs past midnight still
/// counts as one night, and payouts are tracked separately so they never inflate the totals.
/// </summary>
public sealed class TipsTab
{
    private readonly Ledger ledger;

    private int quickGil;
    private string quickCustomer = string.Empty;
    private string quickNote = string.Empty;
    private EntryKind quickKind = EntryKind.Tip;
    private bool showPayouts;

    // Inline editing of a logged entry.
    private Guid? editingId;
    private int editGil;
    private string editCustomer = string.Empty;
    private string editNote = string.Empty;
    private EntryKind editKind = EntryKind.Tip;

    private bool showInsights;

    public TipsTab(Ledger ledger) => this.ledger = ledger;

    private static VenueProfile Profile => Plugin.Profile;

    private static Configuration Config => Plugin.Config;

    private static DayOfWeek Week => Config.WeekStartsOn;

    public void Draw()
    {
        DrawSessionBar();
        ImGui.Separator();

        if (showInsights)
        {
            DrawInsights();
            return;
        }

        var leftWidth = Math.Max(ImGui.GetContentRegionAvail().X * 0.46f, 260f);

        using (var left = ImRaii.Child("##tipsLeft", new Vector2(leftWidth, 0), false))
        {
            if (left)
            {
                DrawQuickAdd();
                DrawTotals();
            }
        }

        ImGui.SameLine();

        using (var right = ImRaii.Child("##tipsRight", Vector2.Zero, false))
        {
            if (right)
            {
                DrawCharts();
                DrawEntryList();
            }
        }
    }

    // ------------------------------------------------------------------ session

    private void DrawSessionBar()
    {
        var session = ledger.ActiveSession;

        if (session is null)
        {
            using (ImRaii.PushColor(ImGuiCol.Button, new Vector4(0.20f, 0.45f, 0.25f, 1f)))
            {
                if (ImGui.Button("Start Night"))
                    Plugin.StartNight(ledger);
            }

            ImGui.SameLine();
            UiHelpers.TextColoured(UiHelpers.Muted, "No night in progress.");
        }
        else
        {
            using (ImRaii.PushColor(ImGuiCol.Button, new Vector4(0.48f, 0.22f, 0.22f, 1f)))
            {
                if (ImGui.Button("End Night"))
                    ledger.EndNight();
            }

            ImGui.SameLine();

            var elapsed = session.Duration;
            var total = ledger.SessionTotal(session.Id);
            var perHour = elapsed.TotalHours > 0.05 ? (long)(total / elapsed.TotalHours) : 0;

            UiHelpers.TextColoured(UiHelpers.Good,
                $"Open for {ServerTime.FormatDuration(elapsed)}  •  {total:N0}g  •  {perHour:N0}g/hr");

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Started {session.StartUtc.ToLocalTime():ddd HH:mm} local.");
        }

        ImGui.SameLine();
        UiHelpers.RightAlign(90f);

        if (ImGui.Button(showInsights ? "Back" : "Insights"))
            showInsights = !showInsights;
    }

    // ------------------------------------------------------------------ quick add

    private void DrawQuickAdd()
    {
        UiHelpers.SectionHeader("Log gil");

        ImGui.SetNextItemWidth(160f);
        ImGui.InputInt("##quickGil", ref quickGil, 100, 1000);

        // Enter commits, but only Enter — deactivation alone would fire when you merely clicked
        // across to the note field, silently logging a half-finished entry.
        var submitted = ImGui.IsItemFocused()
                     && (ImGui.IsKeyPressed(ImGuiKey.Enter) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter));

        if (quickGil < 0) quickGil = 0;

        ImGui.SameLine();
        ImGui.TextUnformatted("gil");

        UiHelpers.AutocompleteInput("##quickCustomer", "From whom (optional)", ref quickCustomer,
            ledger.KnownCustomers(Week));

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##quickNote", "Note (optional)", ref quickNote, 256);

        var isTip = quickKind == EntryKind.Tip;

        // The selected kind is coloured, because logging a tip as a payout silently keeps it out
        // of every total — it needs to be obvious which mode you are in.
        using (ImRaii.PushColor(ImGuiCol.Text, isTip ? UiHelpers.Good : UiHelpers.Muted))
        {
            if (ImGui.RadioButton("Tip", isTip))
                quickKind = EntryKind.Tip;
        }

        UiHelpers.HelpMarker("Counts toward tonight, this week, and all-time.");

        ImGui.SameLine();

        using (ImRaii.PushColor(ImGuiCol.Text, isTip ? UiHelpers.Muted : UiHelpers.Warn))
        {
            if (ImGui.RadioButton("Payout", !isTip))
                quickKind = EntryKind.Payout;
        }

        UiHelpers.HelpMarker(
            "Wages, bill settlements, float — tracked so you have a record, but deliberately "
          + "excluded from every tip total.");

        ImGui.Spacing();

        var canAdd = quickGil > 0;
        using (ImRaii.Disabled(!canAdd))
        {
            if (ImGui.Button(quickKind == EntryKind.Tip ? "Add tip" : "Add payout") || (submitted && canAdd))
                Commit();
        }

        if (quickKind == EntryKind.Payout)
        {
            ImGui.SameLine();
            UiHelpers.TextColoured(UiHelpers.Warn, "not counted in totals");
        }

        if (ledger.ActiveSession is null)
        {
            ImGui.Spacing();
            UiHelpers.TextColoured(UiHelpers.Warn, "No night open — this will not be attached to a session.");
        }
    }

    private void Commit()
    {
        ledger.AddEntry(quickGil, quickCustomer, quickNote, quickKind);

        quickGil = 0;
        quickCustomer = string.Empty;
        quickNote = string.Empty;

        // Reset the kind too. Leaving it on Payout meant every later entry was silently
        // excluded from the totals with nothing on screen to say so.
        quickKind = EntryKind.Tip;
    }

    // ------------------------------------------------------------------ totals

    private void DrawTotals()
    {
        UiHelpers.SectionHeader("Totals");

        Stat("Tonight", ledger.TonightTotal(Week), UiHelpers.Good);
        Stat("This week", ledger.WeekToDateTotal(Week), UiHelpers.Gold);
        Stat("All time", ledger.AllTimeTotal(Week), UiHelpers.Muted);

        var payouts = ledger.TonightPayouts(Week);
        if (payouts > 0)
        {
            ImGui.Spacing();
            UiHelpers.TextColoured(UiHelpers.Muted, $"Payouts tonight: {payouts:N0}g (not counted above)");
        }

        if (Profile.NightlyTarget > 0 || Profile.WeeklyTarget > 0)
        {
            UiHelpers.SectionHeader("Goals");

            UiHelpers.TargetBar("Tonight", ledger.TonightTotal(Week), Profile.NightlyTarget, UiHelpers.Good);
            UiHelpers.TargetBar("This week", ledger.WeekToDateTotal(Week), Profile.WeeklyTarget, UiHelpers.Gold);
        }

        ImGui.Spacing();
        UiHelpers.TextColoured(UiHelpers.Muted,
            $"Week runs {ServerTime.Abbrev(Week)}–{ServerTime.Abbrev((DayOfWeek)(((int)Week + 6) % 7))}, local time.");
    }

    private static void Stat(string label, long value, Vector4 colour)
    {
        ImGui.TextUnformatted(label);
        ImGui.SameLine(110f);
        UiHelpers.TextColoured(colour, $"{value:N0}g");
    }

    // ------------------------------------------------------------------ charts

    private void DrawCharts()
    {
        UiHelpers.SectionHeader("Last 8 weeks");

        var weeks = ledger.WeeklyHistory(Week);
        var weekMax = weeks.Count == 0 ? 0 : weeks.Max(w => w.Total);

        // Keep the goal line on-scale even when no week has reached it yet.
        if (Profile.WeeklyTarget > weekMax) weekMax = Profile.WeeklyTarget;

        if (weekMax == 0)
        {
            ImGui.TextDisabled("Nothing logged yet.");
        }
        else
        {
            foreach (var (start, total) in weeks)
                UiHelpers.BarRow(start.ToString("dd MMM"), total, weekMax, 70f, UiHelpers.Gold,
                    Profile.WeeklyTarget > 0 ? Profile.WeeklyTarget : null);
        }

        UiHelpers.SectionHeader("Last 10 nights");

        var nights = ledger.RecentNights(Week);
        var nightMax = nights.Count == 0 ? 0 : nights.Max(n => n.Total);
        if (Profile.NightlyTarget > nightMax) nightMax = Profile.NightlyTarget;

        if (nightMax == 0)
        {
            ImGui.TextDisabled("No sessions yet.");
        }
        else
        {
            foreach (var (session, total) in nights)
                UiHelpers.BarRow(session.StartUtc.ToLocalTime().ToString("dd MMM"), total, nightMax, 70f,
                    UiHelpers.Good, Profile.NightlyTarget > 0 ? Profile.NightlyTarget : null);
        }
    }

    // ------------------------------------------------------------------ entries

    private void DrawEntryList()
    {
        UiHelpers.SectionHeader("Recent entries");

        ImGui.Checkbox("Show payouts too", ref showPayouts);

        ImGui.SameLine();

        if (ImGui.Button("Export CSV"))
            ExportCsv();

        ImGui.SameLine();

        if (ImGui.Button("Open folder"))
            BackupService.OpenFolder();

        ImGui.Spacing();

        var entries = ledger.Entries
            .Where(e => showPayouts || e.Kind == EntryKind.Tip)
            .OrderByDescending(e => e.Utc)
            .Take(60)
            .ToList();

        if (entries.Count == 0)
        {
            ImGui.TextDisabled("Nothing logged yet.");
            return;
        }

        if (!ImGui.BeginTable("##entries", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;

        ImGui.TableSetupColumn("When", ImGuiTableColumnFlags.WidthFixed, 96f);
        ImGui.TableSetupColumn("Gil", ImGuiTableColumnFlags.WidthFixed, 76f);
        ImGui.TableSetupColumn("From");
        ImGui.TableSetupColumn("##act", ImGuiTableColumnFlags.WidthFixed, 60f);
        ImGui.TableHeadersRow();

        foreach (var entry in entries)
        {
            using var id = ImRaii.PushId(entry.Id.GetHashCode());

            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(entry.Utc.ToLocalTime().ToString("dd MMM HH:mm"));

            ImGui.TableNextColumn();
            UiHelpers.TextColoured(
                entry.Kind == EntryKind.Tip ? UiHelpers.Good : UiHelpers.Muted,
                $"{entry.Gil:N0}");

            if (entry.Kind == EntryKind.Payout && ImGui.IsItemHovered())
                ImGui.SetTooltip("Payout — excluded from every total.");

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(string.IsNullOrWhiteSpace(entry.Customer) ? "—" : entry.Customer);

            if (entry.Note.Length > 0 && ImGui.IsItemHovered())
                ImGui.SetTooltip(entry.Note);

            ImGui.TableNextColumn();

            if (UiHelpers.IconButton(FontAwesomeIcon.Pen, "edit", "Correct this entry."))
            {
                editingId = entry.Id;
                editGil = (int)Math.Clamp(entry.Gil, 0, int.MaxValue);
                editCustomer = entry.Customer;
                editNote = entry.Note;
                editKind = entry.Kind;
                ImGui.OpenPopup("editEntry");
            }

            ImGui.SameLine();

            if (UiHelpers.DangerButton(FontAwesomeIcon.Times, "rm", "this entry"))
                ledger.RemoveEntry(entry.Id);

            DrawEditPopup(entry.Id);
        }

        ImGui.EndTable();
    }

    private void DrawEditPopup(Guid entryId)
    {
        using var popup = ImRaii.Popup("editEntry");
        if (!popup) return;
        if (editingId != entryId) return;

        UiHelpers.TextColoured(UiHelpers.Gold, "Correct entry");
        ImGui.Separator();

        ImGui.SetNextItemWidth(160f);
        ImGui.InputInt("Gil", ref editGil, 100, 1000);
        if (editGil < 0) editGil = 0;

        ImGui.SetNextItemWidth(200f);
        ImGui.InputTextWithHint("##editWho", "From whom", ref editCustomer, 128);

        ImGui.SetNextItemWidth(200f);
        ImGui.InputTextWithHint("##editNote", "Note", ref editNote, 256);

        var isTip = editKind == EntryKind.Tip;
        if (ImGui.RadioButton("Tip##edit", isTip)) editKind = EntryKind.Tip;
        ImGui.SameLine();
        if (ImGui.RadioButton("Payout##edit", !isTip)) editKind = EntryKind.Payout;

        ImGui.Separator();

        if (ImGui.Button("Save"))
        {
            ledger.UpdateEntry(entryId, editGil, editCustomer, editNote, editKind);
            editingId = null;
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();

        if (ImGui.Button("Cancel"))
        {
            editingId = null;
            ImGui.CloseCurrentPopup();
        }
    }

    // ------------------------------------------------------------------ insights

    private void DrawInsights()
    {
        using var child = ImRaii.Child("##insights", Vector2.Zero, false);
        if (!child) return;

        var columnWidth = Math.Max(ImGui.GetContentRegionAvail().X * 0.5f, 240f);

        using (var left = ImRaii.Child("##insightLeft", new Vector2(columnWidth, 0), false))
        {
            if (left)
            {
                DrawTopCustomers();
                DrawTopDrinks();
            }
        }

        ImGui.SameLine();

        using (var right = ImRaii.Child("##insightRight", Vector2.Zero, false))
        {
            if (right) DrawHourlyProfile();
        }
    }

    private void DrawTopCustomers()
    {
        UiHelpers.SectionHeader("Best tippers");

        var customers = ledger.TopCustomers(Week);
        if (customers.Count == 0)
        {
            ImGui.TextDisabled("No named tips logged yet.");
            ImGui.Spacing();
            ImGui.TextWrapped("Fill in the customer field when logging a tip and regulars will show up here.");
            return;
        }

        var max = customers.Max(c => c.Total);

        foreach (var customer in customers)
        {
            UiHelpers.BarRow(Truncate(customer.Customer, 18), customer.Total, max, 130f, UiHelpers.Gold);

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"{customer.Count} tip{(customer.Count == 1 ? "" : "s")}, "
                               + $"{customer.Total / Math.Max(customer.Count, 1):N0}g average.");
        }
    }

    private void DrawTopDrinks()
    {
        UiHelpers.SectionHeader("What actually sells");

        var drinks = ledger.TopDrinks(Week);
        if (drinks.Count == 0)
        {
            ImGui.TextDisabled("No closed tickets yet.");
            ImGui.Spacing();
            ImGui.TextWrapped("Close order tickets rather than deleting them and this fills in.");
            return;
        }

        var max = drinks.Max(d => d.Quantity);

        foreach (var drink in drinks)
        {
            UiHelpers.BarRow(Truncate(drink.Drink, 18), drink.Quantity, max, 130f, UiHelpers.Good);

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"{drink.Quantity} served, {drink.Gil:N0}g listed value.");
        }
    }

    private void DrawHourlyProfile()
    {
        UiHelpers.SectionHeader("Busiest hours");
        ImGui.TextDisabled("Tips logged per hour of your local day.");
        ImGui.Spacing();

        var (counts, gil) = ledger.HourlyProfile(Week);
        var max = counts.Length == 0 ? 0 : counts.Max();

        if (max == 0)
        {
            ImGui.TextDisabled("Nothing logged yet.");
            return;
        }

        for (var hour = 0; hour < 24; hour++)
        {
            if (counts[hour] == 0) continue;

            UiHelpers.BarRow($"{hour:00}:00", counts[hour], max, 60f, UiHelpers.Gold);

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"{counts[hour]} tip{(counts[hour] == 1 ? "" : "s")}, {gil[hour]:N0}g total.");
        }
    }

    private static string Truncate(string value, int length)
        => value.Length <= length ? value : value[..(length - 1)] + "…";

    // ------------------------------------------------------------------ export

    private void ExportCsv()
    {
        try
        {
            var path = Path.Combine(Svc.PluginInterface.ConfigDirectory.FullName, "ledger.csv");
            File.WriteAllText(path, ledger.ToCsv());
            Svc.Chat.Print($"[TDB] Exported the ledger to {path}");
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "TDB: CSV export failed.");
            Svc.Chat.PrintError($"[TDB] Could not write the CSV: {ex.Message}");
        }
    }
}
