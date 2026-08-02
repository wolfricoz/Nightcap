using System.Numerics;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Services;

/// <summary>
/// A small starter set, added only on a genuinely fresh install.
///
/// The point is to show how the pieces connect — a drink carrying a price and a macro, an
/// announcement pointing at that macro — not to guess at anyone's actual menu. Everything
/// here is safe to delete.
/// </summary>
public static class DefaultContent
{
    public static void Seed(VenueProfile profile)
    {
        var pour = new MacroEntry
        {
            Name = "Pour a drink",
            Category = "Serving",
            DefaultChannel = ChatChannel.Emote,
            LineDelaySeconds = 2.0f,
            Lines =
            {
                "reaches for a chilled glass and sets it on the bar with a soft click.",
                "measures out the {drink}, pouring in one slow, steady ribbon.",
                "slides the {drink} across to {customer} with a small nod. \"That'll be {price} gil.\"",
            },
        };

        var flourish = new MacroEntry
        {
            Name = "Shaker flourish",
            Category = "Serving",
            DefaultChannel = ChatChannel.Emote,
            LineDelaySeconds = 2.0f,
            Lines =
            {
                "packs the shaker with ice and snaps the lid down.",
                "works the shaker in a quick rattling arc, frost blooming across the metal.",
                "strains the {drink} into a coupe, the surface settling glass-smooth.",
            },
        };

        profile.Macros.Add(pour);
        profile.Macros.Add(flourish);

        profile.Drinks.Add(new Drink
        {
            Name = "Bloody Mary",
            Category = "Cocktails",
            Price = 5000,
            Description = "Tomato, spice, and a stick of celery nobody ever eats.",
            Colour = new Vector4(0.78f, 0.22f, 0.22f, 1f),
            MacroIds = { flourish.Id },
            SortOrder = 0,
        });

        profile.Drinks.Add(new Drink
        {
            Name = "La Noscean Sunrise",
            Category = "Cocktails",
            Price = 6000,
            Description = "Citrus and grenadine, layered so it catches the light.",
            Colour = new Vector4(0.95f, 0.55f, 0.20f, 1f),
            MacroIds = { pour.Id },
            SortOrder = 1,
        });

        profile.Drinks.Add(new Drink
        {
            Name = "Ishgardian Tea",
            Category = "Non-alcoholic",
            Price = 2000,
            Description = "Served scalding, in the northern style.",
            Colour = new Vector4(0.72f, 0.62f, 0.40f, 1f),
            Tags = { "non-alcoholic", "warm" },
            MacroIds = { pour.Id },
            SortOrder = 2,
        });

        profile.Announcements.Add(new Announcement
        {
            Name = "We're open",
            Enabled = false,
            IntervalSeconds = 600,
            JitterSeconds = 30,
            Channel = ChatChannel.Shout,
            OnlyWhileNightActive = true,
            OnlyInHousingZone = true,
            Lines =
            {
                "The bar at {venue} is open — come in out of the cold, first round's poured.",
                "{venue} is serving tonight. Cocktails, tea, and somewhere warm to sit.",
            },
        });
    }
}
