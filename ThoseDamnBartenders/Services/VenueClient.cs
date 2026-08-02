using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Services;

/// <summary>
/// Reads venue opening hours from ffxivvenues.com.
///
/// The API is public and unauthenticated but not publicly versioned, so everything here is
/// written to fail soft: a network error, a timeout or an unexpected shape leaves the last
/// good cached copy in place and never blocks the UI thread.
/// </summary>
public sealed class VenueClient : IDisposable
{
    private const string BaseUrl = "https://api.ffxivvenues.com";
    private const int TimeoutSeconds = 15;

    private readonly HttpClient http;
    private readonly string cachePath;
    private readonly JsonSerializerOptions jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private CancellationTokenSource? inFlight;

    public VenueClient()
    {
        http = new HttpClient { Timeout = TimeSpan.FromSeconds(TimeoutSeconds) };
        http.DefaultRequestHeaders.Add("User-Agent", "TDB-Dalamud/0.1");

        var dir = Svc.PluginInterface.ConfigDirectory.FullName;
        Directory.CreateDirectory(dir);
        cachePath = Path.Combine(dir, "venue-cache.json");
    }

    // ------------------------------------------------------------------ state for the UI

    public bool IsBusy { get; private set; }

    public string Status { get; private set; } = string.Empty;

    public VenueDto? Venue { get; private set; }

    public List<VenueDto> SearchResults { get; } = new();

    // ------------------------------------------------------------------ requests

    /// <summary>Searches venues by name. Results land in <see cref="SearchResults"/>.</summary>
    public void SearchAsync(string query)
    {
        query = query.Trim();
        if (query.Length == 0)
        {
            Status = "Enter a venue name to search for.";
            return;
        }

        Begin($"Searching for \"{query}\"…");
        var token = inFlight!.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                var url = $"{BaseUrl}/venue?search={Uri.EscapeDataString(query)}";
                var json = await http.GetStringAsync(url, token).ConfigureAwait(false);
                var results = JsonSerializer.Deserialize<List<VenueDto>>(json, jsonOptions) ?? new List<VenueDto>();

                await Svc.Framework.RunOnFrameworkThread(() =>
                {
                    SearchResults.Clear();
                    SearchResults.AddRange(results);
                    Status = results.Count == 0
                        ? $"No venues matched \"{query}\"."
                        : $"Found {results.Count} venue{(results.Count == 1 ? "" : "s")}.";
                    IsBusy = false;
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await Svc.Framework.RunOnFrameworkThread(() => { IsBusy = false; }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Svc.Log.Warning(ex, "TDB: venue search failed.");
                await Svc.Framework.RunOnFrameworkThread(() =>
                {
                    Status = "Search failed. Check your connection and try again.";
                    IsBusy = false;
                }).ConfigureAwait(false);
            }
        }, token);
    }

    /// <summary>Fetches one venue by id and caches it. <paramref name="onLoaded"/> runs on the framework thread.</summary>
    public void FetchAsync(string venueId, Action<VenueDto>? onLoaded = null)
    {
        venueId = ExtractId(venueId);
        if (venueId.Length == 0)
        {
            Status = "That does not look like a venue id or ffxivvenues.com link.";
            return;
        }

        Begin("Fetching venue hours…");
        var token = inFlight!.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                var json = await http.GetStringAsync($"{BaseUrl}/venue/{Uri.EscapeDataString(venueId)}", token)
                                     .ConfigureAwait(false);
                var venue = JsonSerializer.Deserialize<VenueDto>(json, jsonOptions);

                if (venue is null)
                    throw new InvalidOperationException("The API returned an empty venue.");

                TryWriteCache(json);

                await Svc.Framework.RunOnFrameworkThread(() =>
                {
                    Venue = venue;
                    Status = $"Loaded {venue.Name} at {DateTime.Now:HH:mm}.";
                    IsBusy = false;
                    onLoaded?.Invoke(venue);
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await Svc.Framework.RunOnFrameworkThread(() => { IsBusy = false; }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Svc.Log.Warning(ex, "TDB: venue fetch failed.");
                await Svc.Framework.RunOnFrameworkThread(() =>
                {
                    // Fall back to the cache so the tab still shows something useful offline.
                    var cached = TryReadCache();
                    if (cached is not null)
                    {
                        Venue = cached;
                        Status = "Could not reach ffxivvenues.com — showing the last cached copy.";
                    }
                    else
                    {
                        Status = "Could not reach ffxivvenues.com, and there is no cached copy yet.";
                    }

                    IsBusy = false;
                }).ConfigureAwait(false);
            }
        }, token);
    }

    private void Begin(string status)
    {
        inFlight?.Cancel();
        inFlight?.Dispose();
        inFlight = new CancellationTokenSource();
        IsBusy = true;
        Status = status;
    }

    // ------------------------------------------------------------------ mapping

    /// <inheritdoc cref="VenueMapper.ToShiftSlots"/>
    public static List<ShiftSlot> ToShiftSlots(VenueDto venue) => VenueMapper.ToShiftSlots(venue);

    /// <inheritdoc cref="VenueMapper.ExtractId"/>
    public static string ExtractId(string input) => VenueMapper.ExtractId(input);

    // ------------------------------------------------------------------ cache

    private void TryWriteCache(string json)
    {
        try
        {
            File.WriteAllText(cachePath, json);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "TDB: could not write the venue cache.");
        }
    }

    public VenueDto? TryReadCache()
    {
        try
        {
            if (!File.Exists(cachePath)) return null;
            return JsonSerializer.Deserialize<VenueDto>(File.ReadAllText(cachePath), jsonOptions);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "TDB: could not read the venue cache.");
            return null;
        }
    }

    /// <summary>Loads the cached venue at startup so the tab is populated before any network call.</summary>
    public void PrimeFromCache()
    {
        Venue ??= TryReadCache();
    }

    public void Dispose()
    {
        inFlight?.Cancel();
        inFlight?.Dispose();
        http.Dispose();
    }
}
