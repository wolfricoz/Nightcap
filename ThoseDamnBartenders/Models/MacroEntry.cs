using System;
using System.Collections.Generic;

namespace ThoseDamnBartenders.Models;

/// <summary>
/// A plugin-side roleplay macro. Not a game macro — no 15-line cap and no macro slots consumed.
/// </summary>
public class MacroEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "New Macro";

    public string Category { get; set; } = "General";

    /// <summary>
    /// Message bodies, one per line. Lines may contain placeholders such as
    /// <c>{drink}</c>, <c>{customer}</c>, <c>{price}</c>, <c>{qty}</c>, <c>{me}</c>, <c>{venue}</c>.
    /// </summary>
    public List<string> Lines { get; set; } = new();

    /// <summary>Seconds between lines during playback.</summary>
    public float LineDelaySeconds { get; set; } = 1.5f;

    public ChatChannel DefaultChannel { get; set; } = ChatChannel.Emote;

    /// <summary>Used when <see cref="DefaultChannel"/> is <see cref="ChatChannel.Custom"/>, e.g. "/tell Foo Bar@World".</summary>
    public string CustomPrefix { get; set; } = string.Empty;

    public int SortOrder { get; set; }

    public MacroEntry Clone() => new()
    {
        Id = Guid.NewGuid(),
        Name = $"{Name} (copy)",
        Category = Category,
        Lines = new List<string>(Lines),
        LineDelaySeconds = LineDelaySeconds,
        DefaultChannel = DefaultChannel,
        CustomPrefix = CustomPrefix,
        SortOrder = SortOrder,
    };
}
