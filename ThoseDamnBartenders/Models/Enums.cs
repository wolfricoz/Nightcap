namespace ThoseDamnBartenders.Models;

/// <summary>Where a line of text is delivered in game chat.</summary>
public enum ChatChannel
{
    Say,
    Emote,
    Yell,
    Shout,
    Party,
    Alliance,
    FreeCompany,
    Echo,
    Custom,
}

/// <summary>How generated text reaches the game.</summary>
public enum DeliveryMode
{
    /// <summary>Use whatever the global default is.</summary>
    Inherit,

    /// <summary>Copy to clipboard and notify. The user pastes and presses Enter.</summary>
    Clipboard,

    /// <summary>Write straight into the chat box. Opt-in, ToS-adjacent.</summary>
    Auto,
}

/// <summary>Lifecycle of an order ticket.</summary>
public enum TicketStatus
{
    Queued,
    Making,
    Served,
    Paid,
}

/// <summary>
/// Distinguishes gil that counts as a tip from gil that does not.
/// Only <see cref="Tip"/> feeds any headline total.
/// </summary>
public enum EntryKind
{
    Tip,
    Payout,
}

public static class ChatChannelExtensions
{
    /// <summary>The slash command prefix for a channel, without a trailing space.</summary>
    public static string ToPrefix(this ChatChannel channel) => channel switch
    {
        ChatChannel.Say => "/say",
        ChatChannel.Emote => "/em",
        ChatChannel.Yell => "/yell",
        ChatChannel.Shout => "/shout",
        ChatChannel.Party => "/p",
        ChatChannel.Alliance => "/a",
        ChatChannel.FreeCompany => "/fc",
        ChatChannel.Echo => "/echo",
        _ => string.Empty,
    };

    public static string Label(this ChatChannel channel) => channel switch
    {
        ChatChannel.Emote => "Emote (/em)",
        ChatChannel.FreeCompany => "Free Company (/fc)",
        ChatChannel.Echo => "Echo (/echo, local only)",
        ChatChannel.Custom => "Custom prefix",
        _ => $"{channel} ({channel.ToPrefix()})",
    };
}
