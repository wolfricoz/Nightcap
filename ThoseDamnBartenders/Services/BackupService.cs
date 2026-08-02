using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Services;

/// <summary>Everything the plugin owns, in one portable file.</summary>
public class BackupBundle
{
    public int FormatVersion { get; set; } = 1;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string PluginVersion { get; set; } = string.Empty;

    public List<VenueProfile> Profiles { get; set; } = new();
    public LedgerData? Ledger { get; set; }
    public ArchiveData? Tickets { get; set; }
}

/// <summary>
/// Export and import of the whole plugin state.
///
/// The ledger already rotates its own .bak, but that protects against a bad write, not against
/// a reinstall, a machine change or an accidental "replace menu". This is the user-facing copy.
/// </summary>
public static class BackupService
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private static string Dir => Svc.PluginInterface.ConfigDirectory.FullName;

    /// <summary>Writes a timestamped bundle and returns its path.</summary>
    public static string Export()
    {
        Directory.CreateDirectory(Dir);

        var bundle = new BackupBundle
        {
            PluginVersion = Svc.PluginInterface.Manifest.AssemblyVersion.ToString(),
            Profiles = Plugin.Config.Profiles,
            Ledger = ReadIfPresent<LedgerData>("ledger.json"),
            Tickets = ReadIfPresent<ArchiveData>("tickets.json"),
        };

        var path = Path.Combine(Dir, $"backup-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(bundle, Options));
        return path;
    }

    /// <summary>
    /// Restores profiles from a bundle. The ledger is deliberately left alone unless
    /// <paramref name="includeLedger"/> is set — overwriting a tip history is not something to
    /// do as a side effect of importing a menu.
    /// </summary>
    public static void Import(string path, bool includeLedger)
    {
        var bundle = JsonSerializer.Deserialize<BackupBundle>(File.ReadAllText(path))
                     ?? throw new InvalidOperationException("That file is not a Those Damn Bartenders backup.");

        if (bundle.Profiles is { Count: > 0 })
        {
            Plugin.Config.Profiles = bundle.Profiles;
            Plugin.Config.ActiveProfileId = bundle.Profiles[0].Id;
            Plugin.Config.Migrate();
            Plugin.Config.Save();
        }

        if (!includeLedger) return;

        if (bundle.Ledger is not null)
            WriteWithSafetyCopy("ledger.json", JsonSerializer.Serialize(bundle.Ledger, Options));

        if (bundle.Tickets is not null)
            WriteWithSafetyCopy("tickets.json", JsonSerializer.Serialize(bundle.Tickets, Options));
    }

    /// <summary>Backups found in the plugin's config directory, newest first.</summary>
    public static List<string> List()
    {
        try
        {
            return Directory.GetFiles(Dir, "backup-*.json")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ToList();
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "TDB: could not list backups.");
            return new List<string>();
        }
    }

    /// <summary>Opens the plugin's config directory in Explorer.</summary>
    public static void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            Process.Start(new ProcessStartInfo { FileName = Dir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "TDB: could not open the config folder.");
            Svc.Chat.PrintError($"[TDB] Could not open the folder: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------ helpers

    private static T? ReadIfPresent<T>(string name) where T : class
    {
        try
        {
            var path = Path.Combine(Dir, name);
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, $"TDB: could not read {name} for the backup.");
            return null;
        }
    }

    /// <summary>Keeps a copy of what is being replaced, so a bad restore is recoverable.</summary>
    private static void WriteWithSafetyCopy(string name, string contents)
    {
        var path = Path.Combine(Dir, name);

        if (File.Exists(path))
            File.Copy(path, Path.Combine(Dir, $"{Path.GetFileNameWithoutExtension(name)}.pre-restore.json"), true);

        File.WriteAllText(path, contents);
    }
}
