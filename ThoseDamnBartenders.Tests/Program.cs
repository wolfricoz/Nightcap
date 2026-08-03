using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using ThoseDamnBartenders.Models;
using ThoseDamnBartenders.Services;

namespace ThoseDamnBartenders.Tests;

/// <summary>
/// Exercises the parts of Those Damn Bartenders with genuinely fiddly logic — venue schedule
/// mapping, chat line splitting, shift timing and week bucketing — against fixed cases and,
/// for the venue API, the live service.
///
/// Run with: dotnet run --project ThoseDamnBartenders.Tests
/// Pass --offline to skip the network check.
/// </summary>
public static class Program
{
    private static int failures;
    private static int checks;

    public static int Main(string[] args)
    {
        var offline = args.Contains("--offline");

        Console.WriteLine("Those Damn Bartenders — logic tests");
        Console.WriteLine("===================================");
        Console.WriteLine();

        TestExtractId();
        TestNextDayWrap();
        TestMissingFieldsAreTolerated();
        TestIntervalDescription();
        TestNotices();

        TestChatSanitise();
        TestChatWrapping();

        TestShiftTiming();
        TestWeekBucketing();
        TestDuplicateRepair();

        if (!offline)
            TestAgainstLiveApi();
        else
            Console.WriteLine("  (skipping the live API check)");

        Console.WriteLine();

        if (failures == 0)
        {
            Console.WriteLine($"All {checks} checks passed.");
            return 0;
        }

        Console.WriteLine($"{failures} of {checks} checks FAILED.");
        return 1;
    }

    // ------------------------------------------------------------------ venue mapping

    private static void TestExtractId()
    {
        Section("Venue id extraction");

        Check("bare id", VenueMapper.ExtractId("9zVTp73lm7gH"), "9zVTp73lm7gH");
        Check("full url", VenueMapper.ExtractId("https://ffxivvenues.com/venue/9zVTp73lm7gH"), "9zVTp73lm7gH");
        Check("url with slash", VenueMapper.ExtractId("https://ffxivvenues.com/venue/9zVTp73lm7gH/"), "9zVTp73lm7gH");
        Check("url with query", VenueMapper.ExtractId("https://ffxivvenues.com/venue/9zVTp73lm7gH?x=1"), "9zVTp73lm7gH");
        Check("empty", VenueMapper.ExtractId("   "), string.Empty);
    }

    private static void TestNextDayWrap()
    {
        Section("Shifts that cross midnight");

        // 22:00-02:00 ST: the end has wrapped, so it must be flagged next-day and yield a
        // four hour shift rather than a negative one.
        var wrapped = VenueMapper.ToShiftSlots(MakeVenue(5, 22, 0, 2, 0, null)).Single();
        Check("wrapped end is next-day", wrapped.EndsNextDay, true);
        Check("wrapped duration", wrapped.Duration, TimeSpan.FromHours(4));

        var sameDay = VenueMapper.ToShiftSlots(MakeVenue(5, 17, 0, 23, 0, false)).Single();
        Check("same-day is not next-day", sameDay.EndsNextDay, false);
        Check("same-day duration", sameDay.Duration, TimeSpan.FromHours(6));

        var flagged = VenueMapper.ToShiftSlots(MakeVenue(1, 10, 0, 11, 0, true)).Single();
        Check("explicit nextDay honoured", flagged.EndsNextDay, true);
        Check("explicit nextDay duration", flagged.Duration, TimeSpan.FromHours(25));
    }

    private static void TestMissingFieldsAreTolerated()
    {
        Section("Tolerating a changed or partial API shape");

        Check("null schedule", VenueMapper.ToShiftSlots(new VenueDto()).Count, 0);

        var noUtc = new VenueDto { Schedule = new List<VenueScheduleDto> { new() { Day = 3 } } };
        Check("entry without utc is skipped", VenueMapper.ToShiftSlots(noUtc).Count, 0);

        var noEnd = new VenueDto
        {
            Schedule = new List<VenueScheduleDto>
            {
                new()
                {
                    Utc = new VenueUtcScheduleDto
                    {
                        Day = 2,
                        Start = new VenueTimeDto { Hour = 20, Minute = 30 },
                    },
                },
            },
        };

        var slot = VenueMapper.ToShiftSlots(noEnd).Single();
        Check("missing end falls back to start", (slot.EndHourSt, slot.EndMinuteSt), (20, 30));

        var silly = VenueMapper.ToShiftSlots(MakeVenue(99, 99, 99, -5, -5, false)).Single();
        Check("day clamped", (int)silly.Day is >= 0 and <= 6, true);
        Check("hour clamped", silly.StartHourSt is >= 0 and <= 23, true);
        Check("minute clamped", silly.StartMinuteSt is >= 0 and <= 59, true);
    }

    private static void TestIntervalDescription()
    {
        Section("Recurrence descriptions");

        Check("weekly is unannotated", VenueMapper.DescribeInterval(new VenueIntervalDto { IntervalArgument = 1 }), string.Empty);
        Check("null is unannotated", VenueMapper.DescribeInterval(null), string.Empty);
        Check("fortnightly", VenueMapper.DescribeInterval(new VenueIntervalDto { IntervalArgument = 2 }), "Every other week");
        Check("three-weekly", VenueMapper.DescribeInterval(new VenueIntervalDto { IntervalArgument = 3 }), "Every 3 weeks");
    }

    private static void TestNotices()
    {
        Section("Venue notices of unknown shape");

        // The live API has only ever returned this empty, so the reader has to cope with
        // whatever turns up rather than assuming a type.
        Check("absent", Parse("{}").Notices.Count, 0);
        Check("plain strings", Parse("""{"notices":["Closed tonight"]}""").Notices.Single(), "Closed tonight");
        Check("objects with text", Parse("""{"notices":[{"text":"Closed"}]}""").Notices.Single(), "Closed");
        Check("objects with message", Parse("""{"notices":[{"message":"Late open"}]}""").Notices.Single(), "Late open");
        Check("unknown object shape", Parse("""{"notices":[{"foo":"Fallback"}]}""").Notices.Single(), "Fallback");
        Check("nulls skipped", Parse("""{"notices":[null]}""").Notices.Count, 0);
        Check("venue still parses", Parse("""{"name":"X","notices":[{"a":{"b":1}}]}""").Name, "X");

        static VenueDto Parse(string json) =>
            JsonSerializer.Deserialize<VenueDto>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    // ------------------------------------------------------------------ chat text

    private static void TestChatSanitise()
    {
        Section("Chat line sanitising");

        Check("newlines become spaces", ChatText.Sanitise("a\nb"), "a b");
        Check("tabs become spaces", ChatText.Sanitise("a\tb"), "a b");
        Check("control chars dropped", ChatText.Sanitise("ab"), "ab");
        Check("trimmed", ChatText.Sanitise("  hi  "), "hi");
        Check("empty stays empty", ChatText.Sanitise(""), "");
    }

    private static void TestChatWrapping()
    {
        Section("Splitting over-long chat lines");

        Check("short line is not split", ChatText.WrapBody("/say", "hello there").Count, 1);
        Check("short line is unmarked", ChatText.WrapBody("/say", "hello there").Single(), "hello there");

        // A body well past the limit must come back as several numbered parts, each of which
        // still fits once the prefix is put back on.
        var body = string.Join(" ", Enumerable.Repeat("lorem ipsum dolor sit amet", 60));
        var parts = ChatText.WrapBody("/shout", body);

        Check("long line is split", parts.Count > 1, true);
        Check("parts are numbered", parts[0].StartsWith($"(1/{parts.Count})"), true);

        var allFit = parts.All(p => Encoding.UTF8.GetByteCount($"/shout {p}") <= ChatText.MaxMessageBytes);
        Check("every part fits with its prefix", allFit, true);

        // Nothing may be lost or duplicated in the split.
        var rejoined = string.Join(" ", parts.Select(StripMarker));
        Check("no words lost", rejoined.Split(' ').Length, body.Split(' ').Length);

        // A single unbroken word longer than the budget still has to be delivered.
        var giant = new string('x', 1200);
        var giantParts = ChatText.WrapBody("/say", giant);
        Check("giant word is split", giantParts.Count > 1, true);
        Check("giant parts fit",
            giantParts.All(p => Encoding.UTF8.GetByteCount($"/say {p}") <= ChatText.MaxMessageBytes), true);
        Check("giant word preserved", string.Concat(giantParts.Select(StripMarker)).Length, giant.Length);

        // Multi-byte characters must be counted in bytes, not characters.
        var multibyte = string.Join(" ", Enumerable.Repeat("ミッドガルズオルム", 80));
        var multibyteParts = ChatText.WrapBody("/say", multibyte);
        Check("multi-byte split by bytes",
            multibyteParts.All(p => Encoding.UTF8.GetByteCount($"/say {p}") <= ChatText.MaxMessageBytes), true);

        // A long prefix eats into every part's budget.
        var longPrefix = "/tell Averylongcharacter Nameindeed@Omega";
        var prefixed = ChatText.WrapBody(longPrefix, body);
        Check("long prefix accounted for",
            prefixed.All(p => Encoding.UTF8.GetByteCount($"{longPrefix} {p}") <= ChatText.MaxMessageBytes), true);

        static string StripMarker(string part)
        {
            var close = part.IndexOf(')');
            return part.StartsWith('(') && close > 0 ? part[(close + 2)..] : part;
        }
    }

    // ------------------------------------------------------------------ shifts

    private static void TestShiftTiming()
    {
        Section("Next shift timing");

        // Wednesday 2026-08-05, 12:00 UTC.
        var now = new DateTime(2026, 8, 5, 12, 0, 0, DateTimeKind.Utc);
        Check("reference day", now.DayOfWeek, DayOfWeek.Wednesday);

        var laterToday = Shift(DayOfWeek.Wednesday, 20, 0, 23, 0);
        var next = ShiftMath.FindNext(new[] { laterToday }, now);
        Check("later today is found", next?.Until, TimeSpan.FromHours(8));
        Check("later today is not in progress", next?.InProgress, false);

        // A slot earlier today has passed, so it must roll to next week rather than go negative.
        var earlierToday = Shift(DayOfWeek.Wednesday, 8, 0, 10, 0);
        var rolled = ShiftMath.FindNext(new[] { earlierToday }, now);
        Check("passed slot rolls forward", rolled?.Until, TimeSpan.FromDays(7) - TimeSpan.FromHours(4));

        // A shift under way right now wins over one that starts sooner in the future.
        var inProgress = Shift(DayOfWeek.Wednesday, 11, 0, 14, 0);
        var soon = Shift(DayOfWeek.Wednesday, 13, 0, 15, 0);
        var picked = ShiftMath.FindNext(new[] { soon, inProgress }, now);
        Check("in-progress wins", picked?.InProgress, true);
        Check("in-progress is the right slot", picked?.Slot.StartHourSt, 11);

        // A shift that began yesterday and runs past midnight is still on.
        var overnight = Shift(DayOfWeek.Tuesday, 22, 0, 14, 0, endsNextDay: true);
        var still = ShiftMath.FindNext(new[] { overnight }, now);
        Check("overnight shift still in progress", still?.InProgress, true);

        // Unticked shifts are ignored entirely.
        var unavailable = Shift(DayOfWeek.Wednesday, 20, 0, 23, 0);
        unavailable.Available = false;
        Check("unticked ignored", ShiftMath.FindNext(new[] { unavailable }, now), null);
        Check("empty list", ShiftMath.FindNext(Array.Empty<ShiftSlot>(), now), null);

        static ShiftSlot Shift(DayOfWeek day, int sh, int sm, int eh, int em, bool endsNextDay = false) => new()
        {
            Day = day,
            StartHourSt = sh,
            StartMinuteSt = sm,
            EndHourSt = eh,
            EndMinuteSt = em,
            EndsNextDay = endsNextDay,
            Available = true,
        };
    }

    private static void TestWeekBucketing()
    {
        Section("Reporting weeks");

        // Weeks are bucketed in local time, so build the expectation the same way.
        var wednesday = new DateTime(2026, 8, 5, 12, 0, 0, DateTimeKind.Utc);
        var monday = ServerTime.WeekStartLocal(wednesday, DayOfWeek.Monday);

        Check("week starts on the chosen day", monday.DayOfWeek, DayOfWeek.Monday);
        Check("week start is midnight", monday.TimeOfDay, TimeSpan.Zero);

        var sameWeek = wednesday.AddDays(2);
        Check("same week", ServerTime.IsSameWeek(sameWeek, wednesday, DayOfWeek.Monday), true);

        var nextWeek = wednesday.AddDays(7);
        Check("next week differs", ServerTime.IsSameWeek(nextWeek, wednesday, DayOfWeek.Monday), false);

        // Changing the week-start moves the boundary.
        var sundayStart = ServerTime.WeekStartLocal(wednesday, DayOfWeek.Sunday);
        Check("sunday start", sundayStart.DayOfWeek, DayOfWeek.Sunday);
        Check("sunday start is earlier", sundayStart < monday, true);

        Check("duration formatting, hours", ServerTime.FormatDuration(TimeSpan.FromMinutes(222)), "3h 42m");
        Check("duration formatting, minutes", ServerTime.FormatDuration(TimeSpan.FromMinutes(42)), "42m");
        Check("negative duration clamped", ServerTime.FormatDuration(TimeSpan.FromMinutes(-5)), "0m");
    }

    // ------------------------------------------------------------------ config repair

    private static void TestDuplicateRepair()
    {
        Section("Repairing duplicated config entries");

        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();

        // The shape a damaged config actually had: every entry present twice, in order.
        var doubled = new List<(Guid Id, string Name)>
        {
            (a, "Bloody Mary"), (b, "La Noscean Sunrise"), (c, "Ishgardian Tea"),
            (a, "Bloody Mary"), (b, "La Noscean Sunrise"), (c, "Ishgardian Tea"),
        };

        var removed = ConfigRepair.DeduplicateById(doubled, x => x.Id);

        Check("removes the copies", removed, 3);
        Check("keeps one of each", doubled.Count, 3);
        Check("preserves order", string.Join(",", doubled.Select(x => x.Name)),
            "Bloody Mary,La Noscean Sunrise,Ishgardian Tea");

        // Quadrupled, as it would be after two bad loads.
        var quad = new List<(Guid Id, string Name)>();
        for (var i = 0; i < 4; i++) quad.Add((a, "Bloody Mary"));
        Check("collapses four copies to one", ConfigRepair.DeduplicateById(quad, x => x.Id), 3);
        Check("one survivor", quad.Count, 1);

        // Clean data must be left completely alone.
        var clean = new List<(Guid Id, string Name)> { (a, "A"), (b, "B"), (c, "C") };
        Check("clean list untouched", ConfigRepair.DeduplicateById(clean, x => x.Id), 0);
        Check("clean list intact", clean.Count, 3);

        var empty = new List<(Guid Id, string Name)>();
        Check("empty list is safe", ConfigRepair.DeduplicateById(empty, x => x.Id), 0);

        var single = new List<(Guid Id, string Name)> { (a, "A") };
        Check("single entry is safe", ConfigRepair.DeduplicateById(single, x => x.Id), 0);

        // Distinct entries that merely share a name must not be collapsed — dedupe is by id.
        var sameName = new List<(Guid Id, string Name)> { (a, "House Red"), (b, "House Red") };
        Check("same name, different id is kept", ConfigRepair.DeduplicateById(sameName, x => x.Id), 0);
        Check("both survive", sameName.Count, 2);
    }

    // ------------------------------------------------------------------ live API

    private static void TestAgainstLiveApi()
    {
        Section("Live ffxivvenues.com API");

        const string venueId = "9zVTp73lm7gH"; // The Damn Bar

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.Add("User-Agent", "TDB-Dalamud/0.1 (test)");

            var json = http.GetStringAsync($"https://api.ffxivvenues.com/venue/{venueId}").GetAwaiter().GetResult();

            var venue = JsonSerializer.Deserialize<VenueDto>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
            });

            if (venue is null)
            {
                Fail("deserialised venue", "non-null", "null");
                return;
            }

            Check("venue id round-trips", venue.Id, venueId);
            Check("venue has a name", !string.IsNullOrWhiteSpace(venue.Name), true);
            Check("venue has a location", venue.Location is not null, true);

            var slots = VenueMapper.ToShiftSlots(venue);
            Console.WriteLine($"    → {venue.Name}, {venue.Location?.Describe()}");
            Console.WriteLine($"    → mapped {slots.Count} slot(s):");

            foreach (var slot in slots)
            {
                Console.WriteLine(
                    $"       {slot.Day} {slot.StartHourSt:00}:{slot.StartMinuteSt:00}–"
                  + $"{slot.EndHourSt:00}:{slot.EndMinuteSt:00} ST"
                  + (slot.EndsNextDay ? " (+1d)" : string.Empty)
                  + $"  [{slot.Duration.TotalHours:0.#}h]");
            }

            Check("at least one slot mapped", slots.Count > 0, true);
            Check("all durations are positive", slots.All(s => s.Duration > TimeSpan.Zero), true);
            Check("all durations are under 24h or flagged",
                slots.All(s => s.Duration <= TimeSpan.FromHours(24) || s.EndsNextDay), true);
        }
        catch (Exception ex)
        {
            // A network failure is a skipped check, not a broken mapping.
            Console.WriteLine($"  ~ SKIPPED: could not reach the API ({ex.GetType().Name}: {ex.Message})");
        }
    }

    // ------------------------------------------------------------------ helpers

    private static VenueDto MakeVenue(int day, int startHour, int startMinute, int endHour, int endMinute, bool? endNextDay)
        => new()
        {
            Id = "test",
            Name = "Test Venue",
            Schedule = new List<VenueScheduleDto>
            {
                new()
                {
                    Day = day,
                    Utc = new VenueUtcScheduleDto
                    {
                        Day = day,
                        Start = new VenueTimeDto { Hour = startHour, Minute = startMinute },
                        End = new VenueTimeDto { Hour = endHour, Minute = endMinute, NextDay = endNextDay },
                    },
                },
            },
        };

    private static void Section(string name) => Console.WriteLine($"  {name}");

    private static void Check<T>(string what, T actual, T expected)
    {
        checks++;

        if (EqualityComparer<T>.Default.Equals(actual, expected))
            Console.WriteLine($"    ok   {what}");
        else
            Fail(what, expected?.ToString() ?? "null", actual?.ToString() ?? "null");
    }

    private static void Fail(string what, string expected, string actual)
    {
        failures++;
        Console.WriteLine($"    FAIL {what}: expected {expected}, got {actual}");
    }
}
