using System;
using System.Collections.Generic;
using System.Linq;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Services;

/// <summary>Values substituted into macro placeholders at playback time.</summary>
public sealed class MacroContext
{
    public string Drink { get; set; } = string.Empty;
    public string Customer { get; set; } = string.Empty;
    public string Venue { get; set; } = string.Empty;
    public string Me { get; set; } = string.Empty;
    public int Price { get; set; }
    public int Qty { get; set; } = 1;

    public static MacroContext Empty => new();

    /// <summary>Builds a context from the plugin's current state, filling in {me} and {venue}.</summary>
    public static MacroContext Current() => new()
    {
        Me = Svc.Objects.LocalPlayer?.Name.TextValue ?? string.Empty,
        Venue = Plugin.Profile.VenueDisplayName,
    };

    public string Apply(string line) =>
        line.Replace("{drink}", Drink, StringComparison.OrdinalIgnoreCase)
            .Replace("{customer}", Customer, StringComparison.OrdinalIgnoreCase)
            .Replace("{venue}", Venue, StringComparison.OrdinalIgnoreCase)
            .Replace("{me}", Me, StringComparison.OrdinalIgnoreCase)
            .Replace("{price}", Price.ToString("N0"), StringComparison.OrdinalIgnoreCase)
            .Replace("{qty}", Qty.ToString(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Plays a macro's lines out one at a time.
///
/// The two delivery modes behave differently on purpose. Direct sending advances on a timer.
/// Clipboard mode does not: it copies one line and then waits for you to paste it and press
/// Next, because a timer would overwrite the clipboard before you could use it.
/// </summary>
public sealed class MacroRunner
{
    private sealed class QueuedLine
    {
        public string Prefix = string.Empty;
        public string Body = string.Empty;
    }

    private readonly ChatSender sender;
    private readonly List<QueuedLine> queue = new();

    private int cursor;
    private long nextTick;
    private float delaySeconds;
    private DeliveryMode mode;
    private bool awaitingManualAdvance;

    public MacroRunner(ChatSender sender) => this.sender = sender;

    public string? CurrentMacroName { get; private set; }

    public bool IsRunning => cursor < queue.Count;

    public int Position => cursor;

    public int Count => queue.Count;

    /// <summary>True when clipboard playback is parked, waiting for the user to press Next.</summary>
    public bool AwaitingAdvance => awaitingManualAdvance && IsRunning;

    /// <summary>The line staged right now, for display in the playback panel.</summary>
    public string CurrentLine => IsRunning
        ? ChatSender.Compose(queue[cursor].Prefix, queue[cursor].Body)
        : string.Empty;

    /// <summary>The line after the current one, so the panel can show what is coming.</summary>
    public string NextLine => cursor + 1 < queue.Count
        ? ChatSender.Compose(queue[cursor + 1].Prefix, queue[cursor + 1].Body)
        : string.Empty;

    public string LastError { get; private set; } = string.Empty;

    // ------------------------------------------------------------------ queueing

    /// <summary>
    /// Adds a body to the queue, splitting it first if it would exceed the game's chat limit.
    /// </summary>
    private void Enqueue(string prefix, string body)
    {
        body = body.Trim();
        if (body.Length == 0) return;

        if (!Plugin.Config.WrapLongLines)
        {
            queue.Add(new QueuedLine { Prefix = prefix, Body = body });
            return;
        }

        foreach (var part in ChatSender.WrapBody(prefix, body))
            queue.Add(new QueuedLine { Prefix = prefix, Body = part });
    }

    private static string PrefixFor(MacroEntry macro) => macro.DefaultChannel == ChatChannel.Custom
        ? macro.CustomPrefix.Trim()
        : macro.DefaultChannel.ToPrefix();

    private void Begin(string label, float delay, DeliveryMode requestedMode)
    {
        CurrentMacroName = label;
        delaySeconds = Math.Max(delay, Plugin.Config.MacroMinLineDelaySeconds);

        mode = requestedMode == DeliveryMode.Inherit ? Plugin.Config.DefaultDeliveryMode : requestedMode;
        if (mode == DeliveryMode.Auto && !Plugin.Config.AcknowledgedAutoSendRisk)
            mode = DeliveryMode.Clipboard;

        cursor = 0;
        nextTick = Environment.TickCount64;
        awaitingManualAdvance = false;
        LastError = string.Empty;
    }

    // ------------------------------------------------------------------ control

    /// <summary>Queues a macro for playback, replacing anything already in progress.</summary>
    public void Play(MacroEntry macro, MacroContext context, DeliveryMode requestedMode = DeliveryMode.Inherit)
    {
        Cancel();

        var prefix = PrefixFor(macro);
        foreach (var raw in macro.Lines)
            Enqueue(prefix, context.Apply(raw));

        if (queue.Count == 0) return;

        Begin(macro.Name, macro.LineDelaySeconds, requestedMode);
    }

    /// <summary>Queues a set of ad-hoc lines that are not backed by a saved macro.</summary>
    public void PlayLines(IEnumerable<string> lines, string prefix, float delay, DeliveryMode requestedMode, string label)
    {
        Cancel();

        foreach (var raw in lines)
            Enqueue(prefix, raw);

        if (queue.Count == 0) return;

        Begin(label, delay, requestedMode);
    }

    /// <summary>Plays every macro attached to a drink, back to back.</summary>
    public void PlayForDrink(Drink drink, MacroContext context)
    {
        var macros = drink.MacroIds
            .Select(id => Plugin.Profile.Macros.FirstOrDefault(m => m.Id == id))
            .OfType<MacroEntry>()
            .ToList();

        if (macros.Count == 0) return;

        context.Drink = drink.Name;
        context.Price = drink.Price;

        Cancel();

        foreach (var macro in macros)
        {
            var prefix = PrefixFor(macro);
            foreach (var raw in macro.Lines)
                Enqueue(prefix, context.Apply(raw));
        }

        if (queue.Count == 0) return;

        Begin(
            $"{drink.Name} ({macros.Count} macro{(macros.Count == 1 ? "" : "s")})",
            macros.Max(m => m.LineDelaySeconds),
            DeliveryMode.Inherit);
    }

    public void Cancel()
    {
        queue.Clear();
        cursor = 0;
        awaitingManualAdvance = false;
        CurrentMacroName = null;
    }

    /// <summary>Confirms the staged clipboard line was used and moves to the next one.</summary>
    public void Advance()
    {
        if (!IsRunning) return;
        awaitingManualAdvance = false;
        cursor++;
        if (!IsRunning) Cancel();
    }

    /// <summary>Drops the staged line without sending it.</summary>
    public void Skip() => Advance();

    // ------------------------------------------------------------------ tick

    public void Tick()
    {
        if (!IsRunning) return;

        // Clipboard playback is user-paced: stage a line, then wait for Advance().
        if (awaitingManualAdvance) return;

        if (Environment.TickCount64 < nextTick) return;

        var line = queue[cursor];

        if (!sender.Send(line.Prefix, line.Body, mode, out var error))
        {
            LastError = error;
            Svc.Log.Warning($"TDB: macro line refused — {error}");

            // A refused line must not wedge playback; drop it and carry on.
            cursor++;
            nextTick = Environment.TickCount64 + (long)(delaySeconds * 1000);
            if (!IsRunning) Cancel();
            return;
        }

        if (mode == DeliveryMode.Clipboard)
        {
            // Park here until the user has pasted it.
            awaitingManualAdvance = true;
            return;
        }

        cursor++;
        nextTick = Environment.TickCount64 + (long)(delaySeconds * 1000);
        if (!IsRunning) Cancel();
    }
}
