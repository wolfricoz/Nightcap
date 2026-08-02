using System;
using System.Collections.Generic;
using System.Numerics;

namespace ThoseDamnBartenders.Models;

/// <summary>A single item on the venue's menu.</summary>
public class Drink
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "New Drink";

    public string Category { get; set; } = "Cocktails";

    /// <summary>Listed price in gil. Used to pre-fill the expected take on a ticket.</summary>
    public int Price { get; set; }

    public string Description { get; set; } = string.Empty;

    /// <summary>False means 86'd — still listed, but struck through.</summary>
    public bool Available { get; set; } = true;

    public List<string> Tags { get; set; } = new();

    /// <summary>RP macros performed when this drink is served.</summary>
    public List<Guid> MacroIds { get; set; } = new();

    /// <summary>Accent colour for the menu row.</summary>
    public Vector4 Colour { get; set; } = new(0.85f, 0.75f, 0.45f, 1f);

    public int SortOrder { get; set; }

    public Drink Clone() => new()
    {
        Id = Guid.NewGuid(),
        Name = $"{Name} (copy)",
        Category = Category,
        Price = Price,
        Description = Description,
        Available = Available,
        Tags = new List<string>(Tags),
        MacroIds = new List<Guid>(MacroIds),
        Colour = Colour,
        SortOrder = SortOrder,
    };
}
