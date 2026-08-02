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
/// Two ways of tracking work in progress: a completely free-form scratchpad, and a structured
/// ticket queue that feeds the tip ledger. Closed tickets stay browsable in the history view.
/// </summary>
public sealed class OrdersTab
{
    private readonly Ledger ledger;
    private readonly MacroRunner runner;

    private Guid? selectedTicketId;
    private string scratchpad = string.Empty;
    private Guid scratchpadFor = Guid.Empty;
    private long scratchpadDirtyAt;
    private bool scratchpadDirty;

    // Close-and-log form state
    private Guid? closingTicketId;
    private int closingGil;
    private string closingNote = string.Empty;

    private bool showHistory;
    private string historyFilter = string.Empty;

    public OrdersTab(Ledger ledger, MacroRunner runner)
    {
        this.ledger = ledger;
        this.runner = runner;
    }

    private static VenueProfile Profile => Plugin.Profile;

    private static Configuration Config => Plugin.Config;

    /// <summary>The ticket the Menu tab adds drinks to. Creates one if nothing is selected.</summary>
    public bool AddToOrder(Drink drink, int quantity)
    {
        var ticket = ledger.OpenTickets.FirstOrDefault(t => t.Id == selectedTicketId);

        if (ticket is null)
        {
            ticket = new OrderTicket();
            ledger.OpenTickets.Add(ticket);
            selectedTicketId = ticket.Id;
        }

        var existing = ticket.Lines.FirstOrDefault(l => l.DrinkId == drink.Id);
        if (existing is not null)
        {
            existing.Quantity += quantity;
        }
        else
        {
            ticket.Lines.Add(new OrderLine
            {
                DrinkId = drink.Id,
                DrinkName = drink.Name,
                UnitPrice = drink.Price,
                Quantity = quantity,
            });
        }

        ledger.MarkDirty();
        return true;
    }

    public void Draw()
    {
        // The scratchpad is per profile, so reload it when the profile changes.
        if (scratchpadFor != Profile.Id)
        {
            FlushScratchpad();
            scratchpad = Profile.OrderScratchpad;
            scratchpadFor = Profile.Id;
            scratchpadDirty = false;
        }

        DrawToolbar();

        if (showHistory)
        {
            ImGui.Separator();
            DrawHistory();
            TickScratchpadSave();
            return;
        }

        ImGui.Separator();

        var listWidth = Math.Max(ImGui.GetContentRegionAvail().X * 0.36f, 200f);

        using (var list = ImRaii.Child("##ticketList", new Vector2(listWidth, 0), true))
        {
            if (list) DrawTicketList();
        }

        ImGui.SameLine();

        using (var right = ImRaii.Child("##ticketRight", Vector2.Zero, false))
        {
            if (right)
            {
                var detailHeight = ImGui.GetContentRegionAvail().Y * 0.58f;

                using (var detail = ImRaii.Child("##ticketDetail", new Vector2(0, detailHeight), true))
                {
                    if (detail) DrawTicketDetail();
                }

                using (var pad = ImRaii.Child("##scratch", Vector2.Zero, true))
                {
                    if (pad) DrawScratchpad();
                }
            }
        }

        TickScratchpadSave();
    }

    // ------------------------------------------------------------------ toolbar

    private void DrawToolbar()
    {
        if (UiHelpers.IconButton(FontAwesomeIcon.Plus, "newTicket", "Start a new order ticket."))
        {
            var ticket = new OrderTicket();
            ledger.OpenTickets.Add(ticket);
            selectedTicketId = ticket.Id;
            showHistory = false;
            ledger.MarkDirty();
        }

        ImGui.SameLine();

        if (UiHelpers.IconButton(FontAwesomeIcon.History, "history",
                showHistory ? "Back to the live queue." : "Browse closed tickets."))
        {
            showHistory = !showHistory;
        }

        ImGui.SameLine();

        var open = ledger.OpenTickets.Count;
        UiHelpers.TextColoured(UiHelpers.Muted,
            open == 0 ? "No open tickets." : $"{open} open ticket{(open == 1 ? "" : "s")}.");

        if (ledger.ActiveSession is null)
        {
            ImGui.SameLine();
            UiHelpers.TextColoured(UiHelpers.Warn, "  No night in progress — start one on the Tips tab.");
        }
    }

    // ------------------------------------------------------------------ list

    private void DrawTicketList()
    {
        if (ledger.OpenTickets.Count == 0)
        {
            ImGui.TextDisabled("Nothing in the queue.");
            ImGui.Spacing();
            ImGui.TextWrapped("Add a drink from the Menu tab, or press + above to open a blank ticket.");
            return;
        }

        foreach (var ticket in ledger.OpenTickets.OrderBy(t => t.CreatedUtc).ToList())
        {
            using var id = ImRaii.PushId(ticket.Id.GetHashCode());

            var name = string.IsNullOrWhiteSpace(ticket.Customer) ? "(no name)" : ticket.Customer;
            var label = $"{StatusGlyph(ticket.Status)} {name} — {ticket.ExpectedGil:N0}g";

            using (ImRaii.PushColor(ImGuiCol.Text, StatusColour(ticket.Status)))
            {
                if (ImGui.Selectable($"{label}##sel", selectedTicketId == ticket.Id))
                    selectedTicketId = ticket.Id;
            }

            if (ImGui.IsItemHovered() && ticket.Lines.Count > 0)
                ImGui.SetTooltip(string.Join("\n", ticket.Lines.Select(l => $"{l.Quantity}x {l.DrinkName}")));
        }
    }

    private static string StatusGlyph(TicketStatus status) => status switch
    {
        TicketStatus.Queued => "○",
        TicketStatus.Making => "◐",
        TicketStatus.Served => "●",
        _ => "✓",
    };

    private static Vector4 StatusColour(TicketStatus status) => status switch
    {
        TicketStatus.Queued => UiHelpers.Muted,
        TicketStatus.Making => UiHelpers.Warn,
        TicketStatus.Served => UiHelpers.Gold,
        _ => UiHelpers.Good,
    };

    // ------------------------------------------------------------------ detail

    private void DrawTicketDetail()
    {
        var ticket = ledger.OpenTickets.FirstOrDefault(t => t.Id == selectedTicketId);
        if (ticket is null)
        {
            ImGui.TextDisabled("Select a ticket to work on it.");
            return;
        }

        if (closingTicketId == ticket.Id)
        {
            DrawCloseForm(ticket);
            return;
        }

        var customer = ticket.Customer;
        if (UiHelpers.AutocompleteInput("##customer", "Customer name", ref customer,
                ledger.KnownCustomers(Config.WeekStartsOn)))
        {
            ticket.Customer = customer;
            ledger.MarkDirty();
        }

        ImGui.Spacing();

        if (ticket.Lines.Count == 0)
        {
            ImGui.TextDisabled("No drinks on this ticket yet.");
        }
        else if (ImGui.BeginTable("##lines", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Drink");
            ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, 108f);
            ImGui.TableSetupColumn("Total", ImGuiTableColumnFlags.WidthFixed, 70f);
            ImGui.TableSetupColumn("##act", ImGuiTableColumnFlags.WidthFixed, 56f);

            foreach (var line in ticket.Lines.ToList())
            {
                using var id = ImRaii.PushId(line.DrinkId.GetHashCode() ^ line.DrinkName.GetHashCode());

                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(line.DrinkName);

                ImGui.TableNextColumn();
                var qty = line.Quantity;
                ImGui.SetNextItemWidth(-1);
                // Steppers, so a second round is one click rather than select-and-retype.
                if (ImGui.InputInt("##qty", ref qty, 1))
                {
                    line.Quantity = Math.Max(1, qty);
                    ledger.MarkDirty();
                }

                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{line.LineTotal:N0}g");

                ImGui.TableNextColumn();

                var drink = Profile.Drinks.FirstOrDefault(d => d.Id == line.DrinkId);
                using (ImRaii.Disabled(drink is null || drink.MacroIds.Count == 0))
                {
                    if (UiHelpers.IconButton(FontAwesomeIcon.Play, "playline",
                            drink is null ? "This drink is no longer on the menu." : $"Perform {line.DrinkName}."))
                    {
                        var context = MacroContext.Current();
                        context.Customer = ticket.Customer;
                        context.Qty = line.Quantity;
                        runner.PlayForDrink(drink!, context);
                    }
                }

                ImGui.SameLine();

                if (UiHelpers.IconButton(FontAwesomeIcon.Times, "rmline", "Remove this line."))
                {
                    ticket.Lines.Remove(line);
                    ledger.MarkDirty();
                }
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        UiHelpers.TextColoured(UiHelpers.Gold, $"Listed total: {ticket.ExpectedGil:N0}g");

        ImGui.Spacing();

        var notes = ticket.Notes;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##notes", "Notes (allergies, RP beats, who it's for…)", ref notes, 512))
        {
            ticket.Notes = notes;
            ledger.MarkDirty();
        }

        UiHelpers.SectionHeader("Status");

        foreach (var status in Enum.GetValues<TicketStatus>())
        {
            var active = ticket.Status == status;
            using (ImRaii.PushColor(ImGuiCol.Text, active ? StatusColour(status) : UiHelpers.Muted))
            {
                if (ImGui.RadioButton(status.ToString(), active))
                {
                    ticket.Status = status;
                    ledger.MarkDirty();
                }
            }

            if (status != TicketStatus.Paid) ImGui.SameLine();
        }

        ImGui.Spacing();

        using (ImRaii.Disabled(ticket.Lines.Count == 0))
        {
            if (ImGui.Button("Serve — perform every macro"))
                Serve(ticket);
        }

        ImGui.SameLine();

        if (ImGui.Button("Close & log tip"))
        {
            closingTicketId = ticket.Id;
            closingGil = (int)ticket.ExpectedGil;
            closingNote = string.Empty;
        }

        ImGui.SameLine();

        if (UiHelpers.DangerButton(FontAwesomeIcon.Trash, "delTicket", "this ticket"))
        {
            ledger.OpenTickets.RemoveAll(t => t.Id == ticket.Id);
            selectedTicketId = null;
            ledger.MarkDirty();
        }
    }

    private void Serve(OrderTicket ticket)
    {
        var context = MacroContext.Current();
        context.Customer = ticket.Customer;

        var first = ticket.Lines
            .Select(l => Profile.Drinks.FirstOrDefault(d => d.Id == l.DrinkId))
            .FirstOrDefault(d => d is not null && d.MacroIds.Count > 0);

        if (first is not null)
        {
            context.Qty = ticket.Lines.First(l => l.DrinkId == first.Id).Quantity;
            runner.PlayForDrink(first, context);
        }
        else
        {
            Svc.Chat.Print("[TDB] Nothing on this ticket has a macro attached.");
        }

        ticket.Status = TicketStatus.Served;
        ledger.MarkDirty();
    }

    private void DrawCloseForm(OrderTicket ticket)
    {
        var who = string.IsNullOrWhiteSpace(ticket.Customer) ? "(no name)" : ticket.Customer;
        UiHelpers.SectionHeader($"Close ticket — {who}");

        ImGui.TextWrapped($"Listed total was {ticket.ExpectedGil:N0}g. Enter what you were actually given.");
        ImGui.Spacing();

        ImGui.SetNextItemWidth(180f);
        ImGui.InputInt("Gil received", ref closingGil, 100, 1000);
        if (closingGil < 0) closingGil = 0;

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##closeNote", "Note (optional)", ref closingNote, 256);

        ImGui.Spacing();
        UiHelpers.TextColoured(UiHelpers.Muted, "Logged as a tip, so it counts toward tonight's and this week's totals.");
        ImGui.Spacing();

        if (ImGui.Button("Log as tip and close"))
        {
            ledger.AddEntry(closingGil, ticket.Customer, closingNote, EntryKind.Tip, ticket.Id);
            ticket.Status = TicketStatus.Paid;
            ledger.ArchiveTicket(ticket);
            selectedTicketId = null;
            closingTicketId = null;
        }

        ImGui.SameLine();

        if (ImGui.Button("Close without logging"))
        {
            ticket.Status = TicketStatus.Paid;
            ledger.ArchiveTicket(ticket);
            selectedTicketId = null;
            closingTicketId = null;
        }

        ImGui.SameLine();

        if (ImGui.Button("Cancel"))
            closingTicketId = null;
    }

    // ------------------------------------------------------------------ history

    private void DrawHistory()
    {
        UiHelpers.SectionHeader("Closed tickets");

        ImGui.SetNextItemWidth(240f);
        ImGui.InputTextWithHint("##historyFilter", "Search by customer or drink…", ref historyFilter, 128);

        ImGui.SameLine();
        UiHelpers.TextColoured(UiHelpers.Muted, $"{ledger.ArchivedTickets.Count} kept");

        ImGui.Spacing();

        var tickets = ledger.ArchivedTickets
            .Where(t => historyFilter.Length == 0
                     || t.Customer.Contains(historyFilter, StringComparison.OrdinalIgnoreCase)
                     || t.Lines.Any(l => l.DrinkName.Contains(historyFilter, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(t => t.ClosedUtc ?? t.CreatedUtc)
            .Take(200)
            .ToList();

        if (tickets.Count == 0)
        {
            ImGui.TextDisabled(ledger.ArchivedTickets.Count == 0
                ? "No tickets have been closed yet."
                : $"Nothing matches \"{historyFilter}\".");
            return;
        }

        using var child = ImRaii.Child("##historyList", Vector2.Zero, true);
        if (!child) return;

        if (!ImGui.BeginTable("##history", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;

        ImGui.TableSetupColumn("Closed", ImGuiTableColumnFlags.WidthFixed, 110f);
        ImGui.TableSetupColumn("Customer", ImGuiTableColumnFlags.WidthFixed, 150f);
        ImGui.TableSetupColumn("Drinks");
        ImGui.TableSetupColumn("Listed", ImGuiTableColumnFlags.WidthFixed, 80f);
        ImGui.TableHeadersRow();

        foreach (var ticket in tickets)
        {
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            var closed = ticket.ClosedUtc ?? ticket.CreatedUtc;
            ImGui.TextUnformatted(closed.ToLocalTime().ToString("dd MMM HH:mm"));

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(string.IsNullOrWhiteSpace(ticket.Customer) ? "—" : ticket.Customer);

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(string.Join(", ", ticket.Lines.Select(l => $"{l.Quantity}x {l.DrinkName}")));

            if (ticket.Notes.Length > 0 && ImGui.IsItemHovered())
                ImGui.SetTooltip(ticket.Notes);

            ImGui.TableNextColumn();
            UiHelpers.TextColoured(UiHelpers.Muted, $"{ticket.ExpectedGil:N0}g");
        }

        ImGui.EndTable();
    }

    // ------------------------------------------------------------------ scratchpad

    private void DrawScratchpad()
    {
        UiHelpers.TextColoured(UiHelpers.Gold, "Scratchpad");
        ImGui.SameLine();
        UiHelpers.TextColoured(UiHelpers.Muted, scratchpadDirty ? "  saving…" : "  saved");
        UiHelpers.HelpMarker("Completely free-form. Write orders however you like — nothing here is parsed.");

        ImGui.Separator();

        if (ImGui.InputTextMultiline("##scratchpadText", ref scratchpad, 1 << 16, new Vector2(-1, -1)))
        {
            scratchpadDirty = true;
            scratchpadDirtyAt = Environment.TickCount64;
        }
    }

    /// <summary>Debounced so that typing does not write the config on every keystroke.</summary>
    private void TickScratchpadSave()
    {
        if (!scratchpadDirty) return;
        if (Environment.TickCount64 - scratchpadDirtyAt < 1000) return;
        FlushScratchpad();
    }

    private void FlushScratchpad()
    {
        if (!scratchpadDirty) return;

        Profile.OrderScratchpad = scratchpad;
        Config.MarkDirty();
        scratchpadDirty = false;
    }
}
