using System;
using Dalamud.Game.Inventory;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Services;

/// <summary>A gil increase that looks like it came from a trade, awaiting confirmation.</summary>
public sealed class PendingTip
{
    public long Gil { get; init; }
    public string Customer { get; init; } = string.Empty;
    public DateTime DetectedUtc { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Notices gil arriving through a trade and offers to log it as a tip.
///
/// Tips are handed over in the trade window, and retyping the number you were just given —
/// mid-scene, while the next customer waits — is the single most tedious part of the job.
///
/// The detection is deliberately conservative. A gil increase on its own means nothing (vendors,
/// retainers, quest rewards all do that), so an increase only counts when the trade window was
/// open moments earlier. Nothing is written without confirmation unless auto-log is switched on.
/// </summary>
public sealed class TipCaptureService : IDisposable
{
    /// <summary>Gil is item id 1.</summary>
    private const uint GilItemId = 1;

    private readonly Ledger ledger;

    // Quantity comes back signed, and the gil cap (999,999,999) fits comfortably in an int.
    private int lastGil;
    private bool haveBaseline;

    private long tradeOpenTick;
    private bool tradeWasOpen;
    private string lastTradePartner = string.Empty;

    public TipCaptureService(Ledger ledger)
    {
        this.ledger = ledger;

        Svc.Inventory.ItemChanged += OnItemChanged;
        Svc.Inventory.ItemAdded += OnItemChanged;
    }

    private static Configuration Config => Plugin.Config;

    /// <summary>Set when a tip has been detected and is waiting for the user to confirm it.</summary>
    public PendingTip? Pending { get; private set; }

    // ------------------------------------------------------------------ tick

    /// <summary>
    /// Watches the trade window. Its partner is captured while it is open, because by the time
    /// the gil lands the window — and usually the target — is gone.
    /// </summary>
    public void Tick()
    {
        if (!Config.TipCaptureEnabled) return;

        bool tradeOpen;
        try
        {
            tradeOpen = Svc.GameGui.GetAddonByName("Trade") != nint.Zero;
        }
        catch
        {
            return;
        }

        if (tradeOpen)
        {
            tradeOpenTick = Environment.TickCount64;

            // The trade partner is almost always the current target; grab it while we can.
            var target = Svc.Targets.Target?.Name.TextValue;
            if (!string.IsNullOrWhiteSpace(target))
                lastTradePartner = target!;
        }
        else if (tradeWasOpen)
        {
            // Keep the window "recently open" for a moment so the gil change can still match it.
            tradeOpenTick = Environment.TickCount64;
        }

        tradeWasOpen = tradeOpen;

        // A pending tip that is never answered should not linger forever.
        if (Pending is { } pending && DateTime.UtcNow - pending.DetectedUtc > TimeSpan.FromMinutes(5))
            Pending = null;
    }

    // ------------------------------------------------------------------ detection

    private void OnItemChanged(GameInventoryEvent type, InventoryEventArgs args)
    {
        try
        {
            if (args.Item.ItemId != GilItemId) return;
            if (args.Item.ContainerType != GameInventoryType.Currency) return;

            var current = args.Item.Quantity;

            // The first sighting only establishes the baseline; it is not a gain.
            if (!haveBaseline)
            {
                lastGil = current;
                haveBaseline = true;
                return;
            }

            var previous = lastGil;
            lastGil = current;

            if (!Config.TipCaptureEnabled) return;
            if (current <= previous) return;

            var delta = (long)(current - previous);

            // Only count it if a trade was open in the last few seconds. Without this the
            // detector would fire on every vendor sale and retainer withdrawal.
            var sinceTrade = Environment.TickCount64 - tradeOpenTick;
            if (tradeOpenTick == 0 || sinceTrade > Config.TipCaptureWindowMs) return;

            OnTipDetected(delta);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "TDB: tip detection failed.");
        }
    }

    private void OnTipDetected(long gil)
    {
        var customer = lastTradePartner;

        if (Config.TipCaptureAutoLog)
        {
            ledger.AddEntry(gil, customer, "Auto-logged from trade", EntryKind.Tip);
            Svc.Chat.Print($"[TDB] Logged {gil:N0}g"
                         + (customer.Length > 0 ? $" from {customer}" : string.Empty) + " as a tip.");
            return;
        }

        Pending = new PendingTip { Gil = gil, Customer = customer };
    }

    // ------------------------------------------------------------------ resolution

    /// <summary>Logs the pending tip, with values the user may have corrected.</summary>
    public void Confirm(long gil, string customer, string note, EntryKind kind)
    {
        ledger.AddEntry(gil, customer, note, kind);
        Pending = null;
    }

    /// <summary>Discards the pending tip without logging anything.</summary>
    public void Dismiss() => Pending = null;

    public void Dispose()
    {
        Svc.Inventory.ItemChanged -= OnItemChanged;
        Svc.Inventory.ItemAdded -= OnItemChanged;
    }
}
