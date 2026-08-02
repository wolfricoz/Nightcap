using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ThoseDamnBartenders.Models;

// Deliberately tolerant DTOs for api.ffxivvenues.com. Every field is nullable and every
// list defaults to empty: the API is not publicly versioned, so a shape change must
// degrade to a partial import rather than throwing.

public class VenueDto
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("description")] public List<string>? Description { get; set; }
    [JsonPropertyName("website")] public string? Website { get; set; }
    [JsonPropertyName("discord")] public string? Discord { get; set; }
    [JsonPropertyName("hiring")] public bool? Hiring { get; set; }
    [JsonPropertyName("sfw")] public bool? Sfw { get; set; }
    [JsonPropertyName("tags")] public List<string>? Tags { get; set; }
    [JsonPropertyName("location")] public VenueLocationDto? Location { get; set; }
    [JsonPropertyName("schedule")] public List<VenueScheduleDto>? Schedule { get; set; }
    [JsonPropertyName("resolution")] public VenueResolutionDto? Resolution { get; set; }

    /// <summary>
    /// Venue notices — how a venue announces a closure or a one-off change.
    ///
    /// Held as raw JSON because every observed response so far has had this empty, so the
    /// element shape is unconfirmed. Guessing wrong on a typed list would throw and lose the
    /// entire venue; this way an unexpected shape costs at most this one field.
    /// </summary>
    [JsonPropertyName("notices")] public List<JsonElement>? NoticeElements { get; set; }

    /// <summary>The notices rendered as display text, whatever shape they arrived in.</summary>
    [JsonIgnore]
    public List<string> Notices
    {
        get
        {
            var result = new List<string>();
            if (NoticeElements is null) return result;

            foreach (var element in NoticeElements)
            {
                var text = element.ValueKind switch
                {
                    JsonValueKind.String => element.GetString(),
                    JsonValueKind.Object => FirstStringProperty(element),
                    JsonValueKind.Null or JsonValueKind.Undefined => null,
                    _ => element.ToString(),
                };

                if (!string.IsNullOrWhiteSpace(text))
                    result.Add(text!);
            }

            return result;
        }
    }

    /// <summary>Pulls the likeliest human-readable field out of a notice object.</summary>
    private static string? FirstStringProperty(JsonElement element)
    {
        foreach (var name in new[] { "text", "message", "content", "notice", "body", "title" })
        {
            if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                return value.GetString();
        }

        // Fall back to the first string on the object rather than showing raw JSON.
        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
                return property.Value.GetString();
        }

        return null;
    }
}

public class VenueLocationDto
{
    [JsonPropertyName("dataCenter")] public string? DataCenter { get; set; }
    [JsonPropertyName("world")] public string? World { get; set; }
    [JsonPropertyName("district")] public string? District { get; set; }
    [JsonPropertyName("ward")] public int? Ward { get; set; }
    [JsonPropertyName("plot")] public int? Plot { get; set; }
    [JsonPropertyName("apartment")] public int? Apartment { get; set; }
    [JsonPropertyName("room")] public int? Room { get; set; }
    [JsonPropertyName("subdivision")] public bool? Subdivision { get; set; }

    public string Describe()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(World)) parts.Add(World!);
        if (!string.IsNullOrWhiteSpace(District)) parts.Add(District!);
        if (Ward is > 0) parts.Add($"Ward {Ward}");
        if (Plot is > 0) parts.Add($"Plot {Plot}");
        if (Apartment is > 0) parts.Add($"Apt {Apartment}");
        if (Room is > 0) parts.Add($"Room {Room}");
        if (Subdivision == true) parts.Add("(subdivision)");
        return parts.Count == 0 ? "Unknown location" : string.Join(", ", parts);
    }
}

public class VenueScheduleDto
{
    /// <summary>0 = Sunday, matching <see cref="DayOfWeek"/>.</summary>
    [JsonPropertyName("day")] public int? Day { get; set; }

    [JsonPropertyName("interval")] public VenueIntervalDto? Interval { get; set; }

    /// <summary>The UTC-normalised block. Server Time is UTC, so this is the one we import.</summary>
    [JsonPropertyName("utc")] public VenueUtcScheduleDto? Utc { get; set; }

    [JsonPropertyName("resolution")] public VenueResolutionDto? Resolution { get; set; }
}

public class VenueUtcScheduleDto
{
    [JsonPropertyName("day")] public int? Day { get; set; }
    [JsonPropertyName("start")] public VenueTimeDto? Start { get; set; }
    [JsonPropertyName("end")] public VenueTimeDto? End { get; set; }
}

public class VenueTimeDto
{
    [JsonPropertyName("hour")] public int? Hour { get; set; }
    [JsonPropertyName("minute")] public int? Minute { get; set; }
    [JsonPropertyName("nextDay")] public bool? NextDay { get; set; }
}

public class VenueIntervalDto
{
    /// <summary>0 appears to mean a plain weekly recurrence.</summary>
    [JsonPropertyName("intervalType")] public int? IntervalType { get; set; }

    /// <summary>1 = every week, 2 = fortnightly, and so on.</summary>
    [JsonPropertyName("intervalArgument")] public int? IntervalArgument { get; set; }
}

public class VenueResolutionDto
{
    [JsonPropertyName("start")] public DateTimeOffset? Start { get; set; }
    [JsonPropertyName("end")] public DateTimeOffset? End { get; set; }
    [JsonPropertyName("isNow")] public bool? IsNow { get; set; }
    [JsonPropertyName("isWithinWeek")] public bool? IsWithinWeek { get; set; }
}
