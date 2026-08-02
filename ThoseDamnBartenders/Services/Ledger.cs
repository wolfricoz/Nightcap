using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Services;

/// <summary>The live part of the ledger: entries, sessions and open tickets.</summary>
public class LedgerData
{
    public int Version { get; set; } = 1;
    public List<TipEntry> Entries { get; set; } = new();
    public List<NightSession> Sessions { get; set; } = new();
    public List<OrderTicket> OpenTickets { get; set; } = new();
}

/// <summary>
/// Closed tickets, kept in their own file. They are append-mostly and only read when the history
/// view is open, so bundling them with the live ledger meant rewriting the whole archive every
/// time a tip was logged.
/// </summary>
public class ArchiveData
{
    public int Version { get; set; } = 1;
    public List<OrderTicket> Tickets { get; set; } = new();
}

/// <summary>A per-customer roll-up.</summary>
public readonly record struct CustomerTotal(string Customer, long Total, int Count);

/// <summary>A per-drink roll-up, derived from archived tickets.</summary>
public readonly record struct DrinkTotal(string Drink, int Quantity, long Gil);

/// <summary>
/// Tips, sessions and order tickets.
///
/// Totals are cached rather than recomputed. The Tips tab asks for tonight, week-to-date,
/// all-time, eight weeks of history and ten nights of history on every frame; computed live that
/// was around twenty full passes over the ledger per frame, each converting every entry's
/// timestamp to local time. The data changes a handful of times a night, so it is computed once
/// per change instead — one pass produces every roll-up.
/// </summary>
public sealed class Ledger : IDisposable
{
    private const int DebounceMs = 2000;
    private const int MaxArchivedTickets = 5000;

    /// <summary>Only rotate the .bak this often; copying the file on every flush was wasteful.</summary>
    private static readonly TimeSpan BackupInterval = TimeSpan.FromMinutes(10);

    private readonly string path;
    private readonly string backupPath;
    private readonly string archivePath;
    private readonly JsonSerializerOptions jsonOptions = new() { WriteIndented = true };

    private LedgerData data = new();
    private ArchiveData archive = new();

    private long dirtyAtTick;
    private bool dirty;
    private bool archiveDirty;
    private DateTime lastBackupUtc = DateTime.MinValue;

    public Ledger()
    {
        var dir = Svc.PluginInterface.ConfigDirectory.FullName;
        Directory.CreateDirectory(dir);
        path = Path.Combine(dir, "ledger.json");
        backupPath = Path.Combine(dir, "ledger.bak.json");
        archivePath = Path.Combine(dir, "tickets.json");
        Load();
    }

    public IReadOnlyList<TipEntry> Entries => data.Entries;
    public IReadOnlyList<NightSession> Sessions => data.Sessions;
    public List<OrderTicket> OpenTickets => data.OpenTickets;
    public IReadOnlyList<OrderTicket> ArchivedTickets => archive.Tickets;

    /// <summary>The session currently in progress, or null when no night is open.</summary>
    public NightSession? ActiveSession => data.Sessions.FirstOrDefault(s => s.IsOpen);

    // ------------------------------------------------------------------ cache

    private sealed class Totals
    {
        public long Tonight;
        public long TonightPayouts;
        public long Week;
        public long AllTime;
        public List<(DateTime WeekStart, long Total)> Weekly = new();
        public List<(NightSession Session, long Total)> Nights = new();
        public List<CustomerTotal> TopCustomers = new();
        public List<DrinkTotal> TopDrinks = new();
        public int[] HourCounts = new int[24];
        public long[] HourGil = new long[24];
        public List<string> KnownCustomers = new();
    }

    private Totals? cache;
    private DayOfWeek cachedWeekStart = (DayOfWeek)(-1);

    /// <summary>Drops the cached roll-ups. Called whenever an entry, session or ticket changes.</summary>
    private void Invalidate() => cache = null;

    private Totals Cached(DayOfWeek weekStartsOn)
    {
        // A changed week-start setting invalidates the buckets just as much as new data does.
        if (cache is not null && cachedWeekStart == weekStartsOn)
            return cache;

        cachedWeekStart = weekStartsOn;
        cache = Recompute(weekStartsOn);
        return cache;
    }

    private Totals Recompute(DayOfWeek weekStartsOn)
    {
        var totals = new Totals();
        var now = DateTime.UtcNow;

        var currentWeek = ServerTime.WeekStartLocal(now, weekStartsOn);
        var activeId = ActiveSession?.Id
                    ?? data.Sessions.OrderByDescending(s => s.EndUtc ?? s.StartUtc).FirstOrDefault()?.Id;

        // Bucket boundaries for the eight-week chart, computed once instead of per entry.
        var weekStarts = new DateTime[8];
        for (var i = 0; i < 8; i++)
            weekStarts[i] = currentWeek.AddDays(-7 * (7 - i));

        var weeklyTotals = new long[8];
        var sessionTotals = new Dictionary<Guid, long>();
        var customers = new Dictionary<string, (long Total, int Count)>(StringComparer.OrdinalIgnoreCase);

        // One pass over the entries produces everything.
        foreach (var entry in data.Entries)
        {
            var isTip = entry.Kind == EntryKind.Tip;

            if (entry.SessionId is { } sid)
            {
                if (isTip)
                    sessionTotals[sid] = sessionTotals.GetValueOrDefault(sid) + entry.Gil;
                else if (sid == activeId)
                    totals.TonightPayouts += entry.Gil;
            }

            if (!string.IsNullOrWhiteSpace(entry.Customer))
            {
                var seen = customers.GetValueOrDefault(entry.Customer);
                customers[entry.Customer] = isTip
                    ? (seen.Total + entry.Gil, seen.Count + 1)
                    : (seen.Total, seen.Count);
            }

            if (!isTip) continue;

            totals.AllTime += entry.Gil;

            var entryWeek = ServerTime.WeekStartLocal(entry.Utc, weekStartsOn);
            if (entryWeek == currentWeek)
                totals.Week += entry.Gil;

            for (var i = 0; i < 8; i++)
            {
                if (entryWeek != weekStarts[i]) continue;
                weeklyTotals[i] += entry.Gil;
                break;
            }

            var hour = entry.Utc.ToLocalTime().Hour;
            totals.HourCounts[hour]++;
            totals.HourGil[hour] += entry.Gil;
        }

        totals.Tonight = activeId is { } id ? sessionTotals.GetValueOrDefault(id) : 0;

        for (var i = 0; i < 8; i++)
            totals.Weekly.Add((weekStarts[i], weeklyTotals[i]));

        totals.Nights = data.Sessions
            .OrderByDescending(s => s.StartUtc)
            .Take(10)
            .Reverse()
            .Select(s => (s, sessionTotals.GetValueOrDefault(s.Id)))
            .ToList();

        totals.TopCustomers = customers
            .Where(kv => kv.Value.Count > 0)
            .Select(kv => new CustomerTotal(kv.Key, kv.Value.Total, kv.Value.Count))
            .OrderByDescending(c => c.Total)
            .Take(15)
            .ToList();

        // Every name ever seen, for the customer field's autocomplete.
        totals.KnownCustomers = customers.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        // Drink popularity comes from the closed tickets rather than the entries.
        var drinks = new Dictionary<string, (int Qty, long Gil)>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in archive.Tickets.SelectMany(t => t.Lines))
        {
            if (string.IsNullOrWhiteSpace(line.DrinkName)) continue;
            var seen = drinks.GetValueOrDefault(line.DrinkName);
            drinks[line.DrinkName] = (seen.Qty + line.Quantity, seen.Gil + line.LineTotal);
        }

        totals.TopDrinks = drinks
            .Select(kv => new DrinkTotal(kv.Key, kv.Value.Qty, kv.Value.Gil))
            .OrderByDescending(d => d.Quantity)
            .Take(15)
            .ToList();

        return totals;
    }

    // ------------------------------------------------------------------ sessions

    public NightSession StartNight(string venue)
    {
        // Close anything left open by a crash or a forgotten End Night.
        foreach (var stale in data.Sessions.Where(s => s.IsOpen).ToList())
            stale.EndUtc = DateTime.UtcNow;

        var session = new NightSession { StartUtc = DateTime.UtcNow, Venue = venue };
        data.Sessions.Add(session);
        MarkDirty();
        return session;
    }

    public void EndNight()
    {
        var session = ActiveSession;
        if (session is null) return;
        session.EndUtc = DateTime.UtcNow;
        MarkDirty();
    }

    // ------------------------------------------------------------------ entries

    public TipEntry AddEntry(long gil, string customer, string note, EntryKind kind, Guid? ticketId = null)
    {
        var entry = new TipEntry
        {
            Utc = DateTime.UtcNow,
            Gil = gil,
            Customer = customer,
            Note = note,
            Kind = kind,
            TicketId = ticketId,
            SessionId = ActiveSession?.Id,
        };

        data.Entries.Add(entry);
        MarkDirty();
        return entry;
    }

    public void RemoveEntry(Guid id)
    {
        if (data.Entries.RemoveAll(e => e.Id == id) > 0)
            MarkDirty();
    }

    /// <summary>Corrects an entry in place, so a typo does not mean deleting and re-adding.</summary>
    public void UpdateEntry(Guid id, long gil, string customer, string note, EntryKind kind)
    {
        var entry = data.Entries.FirstOrDefault(e => e.Id == id);
        if (entry is null) return;

        entry.Gil = gil;
        entry.Customer = customer;
        entry.Note = note;
        entry.Kind = kind;
        MarkDirty();
    }

    // ------------------------------------------------------------------ tickets

    public void ArchiveTicket(OrderTicket ticket)
    {
        ticket.ClosedUtc = DateTime.UtcNow;
        data.OpenTickets.RemoveAll(t => t.Id == ticket.Id);
        archive.Tickets.Add(ticket);

        if (archive.Tickets.Count > MaxArchivedTickets)
            archive.Tickets.RemoveRange(0, archive.Tickets.Count - MaxArchivedTickets);

        archiveDirty = true;
        MarkDirty();
    }

    // ------------------------------------------------------------------ totals

    public long TonightTotal(DayOfWeek weekStartsOn) => Cached(weekStartsOn).Tonight;

    public long TonightPayouts(DayOfWeek weekStartsOn) => Cached(weekStartsOn).TonightPayouts;

    public long WeekToDateTotal(DayOfWeek weekStartsOn) => Cached(weekStartsOn).Week;

    public long AllTimeTotal(DayOfWeek weekStartsOn) => Cached(weekStartsOn).AllTime;

    public IReadOnlyList<(DateTime WeekStart, long Total)> WeeklyHistory(DayOfWeek weekStartsOn)
        => Cached(weekStartsOn).Weekly;

    public IReadOnlyList<(NightSession Session, long Total)> RecentNights(DayOfWeek weekStartsOn)
        => Cached(weekStartsOn).Nights;

    public IReadOnlyList<CustomerTotal> TopCustomers(DayOfWeek weekStartsOn) => Cached(weekStartsOn).TopCustomers;

    public IReadOnlyList<DrinkTotal> TopDrinks(DayOfWeek weekStartsOn) => Cached(weekStartsOn).TopDrinks;

    public IReadOnlyList<string> KnownCustomers(DayOfWeek weekStartsOn) => Cached(weekStartsOn).KnownCustomers;

    /// <summary>Tip count and gil per hour of the local day, for spotting the busy stretch.</summary>
    public (int[] Counts, long[] Gil) HourlyProfile(DayOfWeek weekStartsOn)
    {
        var totals = Cached(weekStartsOn);
        return (totals.HourCounts, totals.HourGil);
    }

    public long SessionTotal(Guid sessionId)
        => data.Entries.Where(e => e.SessionId == sessionId && e.Kind == EntryKind.Tip).Sum(e => e.Gil);

    // ------------------------------------------------------------------ export

    public string ToCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine("utc,local,kind,gil,customer,note,session_start_utc");

        foreach (var e in data.Entries.OrderBy(e => e.Utc))
        {
            var session = data.Sessions.FirstOrDefault(s => s.Id == e.SessionId);
            sb.Append(e.Utc.ToString("O")).Append(',')
              .Append(e.Utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm")).Append(',')
              .Append(e.Kind).Append(',')
              .Append(e.Gil).Append(',')
              .Append(Csv(e.Customer)).Append(',')
              .Append(Csv(e.Note)).Append(',')
              .Append(session?.StartUtc.ToString("O") ?? string.Empty)
              .AppendLine();
        }

        return sb.ToString();
    }

    private static string Csv(string value)
        => string.IsNullOrEmpty(value) ? string.Empty : $"\"{value.Replace("\"", "\"\"")}\"";

    // ------------------------------------------------------------------ persistence

    public void MarkDirty()
    {
        dirty = true;
        dirtyAtTick = Environment.TickCount64;
        Invalidate();
    }

    /// <summary>Called every frame. Flushes once the debounce window has elapsed.</summary>
    public void Tick()
    {
        if (!dirty && !archiveDirty) return;
        if (Environment.TickCount64 - dirtyAtTick < DebounceMs) return;
        Flush();
    }

    public void Flush()
    {
        if (dirty)
        {
            dirty = false;

            try
            {
                // Rotate the backup on a timer rather than on every write — during a busy night
                // the debounce fires every couple of seconds, and copying the file each time was
                // pure overhead.
                if (File.Exists(path) && DateTime.UtcNow - lastBackupUtc > BackupInterval)
                {
                    File.Copy(path, backupPath, true);
                    lastBackupUtc = DateTime.UtcNow;
                }

                WriteAtomic(path, JsonSerializer.Serialize(data, jsonOptions));
            }
            catch (Exception ex)
            {
                Svc.Log.Error(ex, "TDB: failed to save the ledger.");
                dirty = true; // retry next tick rather than dropping the data
            }
        }

        if (!archiveDirty) return;

        archiveDirty = false;

        try
        {
            WriteAtomic(archivePath, JsonSerializer.Serialize(archive, jsonOptions));
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "TDB: failed to save the ticket archive.");
            archiveDirty = true;
        }
    }

    /// <summary>Writes via a temp file so a crash mid-write cannot leave a truncated ledger.</summary>
    private static void WriteAtomic(string target, string contents)
    {
        var tmp = target + ".tmp";
        File.WriteAllText(tmp, contents);
        File.Move(tmp, target, true);
    }

    // ------------------------------------------------------------------ loading

    private void Load()
    {
        data = LoadOrRecover<LedgerData>(path, backupPath) ?? new LedgerData();
        archive = LoadOrRecover<ArchiveData>(archivePath, null) ?? new ArchiveData();

        MigrateLegacyArchive();
        Invalidate();
    }

    private T? LoadOrRecover<T>(string primary, string? fallback) where T : class
    {
        try
        {
            if (File.Exists(primary))
            {
                var loaded = JsonSerializer.Deserialize<T>(File.ReadAllText(primary));
                if (loaded is not null) return loaded;
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, $"TDB: {Path.GetFileName(primary)} was unreadable.");
        }

        if (fallback is null || !File.Exists(fallback))
            return null;

        try
        {
            var recovered = JsonSerializer.Deserialize<T>(File.ReadAllText(fallback));
            if (recovered is not null)
                Svc.Log.Warning($"TDB: recovered {Path.GetFileName(primary)} from backup.");
            return recovered;
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "TDB: the backup was unreadable too.");
            return null;
        }
    }

    /// <summary>Moves ArchivedTickets out of a pre-split ledger.json into tickets.json.</summary>
    private void MigrateLegacyArchive()
    {
        try
        {
            if (!File.Exists(path)) return;

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("ArchivedTickets", out var legacy)) return;
            if (legacy.ValueKind != JsonValueKind.Array || legacy.GetArrayLength() == 0) return;

            var tickets = JsonSerializer.Deserialize<List<OrderTicket>>(legacy.GetRawText());
            if (tickets is not { Count: > 0 }) return;

            var known = archive.Tickets.Select(t => t.Id).ToHashSet();
            archive.Tickets.AddRange(tickets.Where(t => !known.Contains(t.Id)));

            archiveDirty = true;
            MarkDirty();

            Svc.Log.Information($"TDB: moved {tickets.Count} archived tickets into their own file.");
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "TDB: could not migrate the legacy ticket archive.");
        }
    }

    public void Dispose() => Flush();
}
