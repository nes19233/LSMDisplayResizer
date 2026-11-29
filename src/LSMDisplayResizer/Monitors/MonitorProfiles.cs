using System.Text.Json;
using LSMDisplayResizer.Logging;
using LSMDisplayResizer.Settings;

namespace LSMDisplayResizer.Monitors;

/// <summary>
/// Was die App über einen Monitor weiß und wie er behandelt werden soll.
/// </summary>
/// <param name="Key">Stabile Kennung (siehe <see cref="MonitorDescriptor.Key"/>).</param>
/// <param name="Name">Lesbarer Name, z. B. "DELL U3425WE".</param>
/// <param name="Width">Auflösung in Pixeln (zuletzt gesehen).</param>
/// <param name="LastSeenUtc">Zuletzt angeschlossen.</param>
/// <param name="Split">Eigene Wahl: true = zwei Bereiche, false = ein Bildschirm, null = automatisch (ab 2:1 teilen).</param>
/// <param name="LeftPercent">Anteil des linken Bereichs; null = Wert aus den Einstellungen. Folgt dem Windows-Teiler.</param>
/// <param name="Asked">Der Benutzer wurde schon gefragt (bzw. hat selbst gewählt) – nicht erneut fragen.</param>
internal sealed record MonitorProfile(
    string Key,
    string Name,
    int Width,
    int Height,
    DateTime LastSeenUtc,
    bool? Split = null,
    double? LeftPercent = null,
    bool Asked = false)
{
    public string Resolution => $"{Width} × {Height}";
}

/// <summary>
/// Monitorprofile (monitors.json): zuletzt angeschlossene Monitore und je Monitor die Wahl „ein Bildschirm“ oder „zwei
/// Bereiche“ samt Teilung. Übernimmt beim ersten Laden die Teilung aus der früheren splits.json.
/// Ohne Dateipfad nur im Arbeitsspeicher.
/// </summary>
internal sealed class MonitorProfileStore(string? filePath = null, string? legacySplitsPath = null)
{
    public const int MaxProfiles = 30;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly Dictionary<string, MonitorProfile> _profiles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Profile haben sich geändert (z. B. Wahl im Einstellungsfenster, neuer Monitor).</summary>
    public event Action? Changed;

    public MonitorProfile? Get(string key) => _profiles.TryGetValue(key, out var p) ? p : null;

    /// <summary>Die zuletzt angeschlossenen Monitore, jüngster zuerst.</summary>
    public IReadOnlyList<MonitorProfile> Recent(int count = 5) =>
        _profiles.Values.OrderByDescending(p => p.LastSeenUtc).Take(count).ToList();

    /// <summary>
    /// Angeschlossene Monitore vermerken (Name, Auflösung, zuletzt gesehen). Rückgabe: Kennungen, die neu waren.
    /// Ersatzanzeigen und Bereiche zählen nicht.
    /// </summary>
    public IReadOnlyList<string> Touch(IEnumerable<MonitorDescriptor> monitors, DateTime nowUtc)
    {
        var added = new List<string>();
        bool changed = false;
        foreach (var m in monitors.Where(m => !m.IsPlaceholder && !m.IsPart && m.Key.Length > 0))
        {
            if (_profiles.TryGetValue(m.Key, out var p))
            {
                var updated = p with { Name = m.FriendlyName, Width = m.Bounds.Width, Height = m.Bounds.Height, LastSeenUtc = nowUtc };
                // Nur das Datum zählt – nicht bei jedem Entsperren neu schreiben.
                if (updated with { LastSeenUtc = p.LastSeenUtc } != p || p.LastSeenUtc.Date != nowUtc.Date) changed = true;
                _profiles[m.Key] = updated;
            }
            else
            {
                _profiles[m.Key] = new MonitorProfile(m.Key, m.FriendlyName, m.Bounds.Width, m.Bounds.Height, nowUtc);
                added.Add(m.Key);
                changed = true;
            }
        }
        if (changed)
        {
            Prune();
            Save();
            Changed?.Invoke();
        }
        return added;
    }

    /// <summary>Wahl des Benutzers für einen Monitor (auch „automatisch“) – danach wird nicht mehr gefragt.</summary>
    public void SetChoice(string key, bool? split, double? leftPercent)
    {
        if (!_profiles.TryGetValue(key, out var p)) return;
        double? percent = leftPercent is { } lp ? Math.Clamp(lp, MonitorSplit.MinPercent, MonitorSplit.MaxPercent) : null;
        var updated = p with { Split = split, LeftPercent = percent, Asked = true };
        if (updated == p) return;
        _profiles[key] = updated;
        Save();
        Changed?.Invoke();
    }

    /// <summary>Teilung vom verschobenen Windows-Teiler übernehmen.</summary>
    public void SetLearnedPercent(string key, double percent)
    {
        if (!_profiles.TryGetValue(key, out var p)) return;
        _profiles[key] = p with { LeftPercent = Math.Round(Math.Clamp(percent, MonitorSplit.MinPercent, MonitorSplit.MaxPercent), 2) };
        Save();
        Changed?.Invoke();
    }

    public void Load()
    {
        if (filePath == null) return;
        try
        {
            if (File.Exists(filePath))
            {
                var list = JsonSerializer.Deserialize<List<MonitorProfile?>>(SafeFile.ReadAllText(filePath), JsonOptions) ?? [];
                foreach (var p in list)
                    if (p is { Key.Length: > 0 }) _profiles[p.Key] = p with { Name = p.Name ?? string.Empty };
                return;
            }
            ImportLegacySplits();
        }
        catch (Exception ex)
        {
            Log.Warn($"Monitorprofile konnten nicht gelesen werden ({filePath}): {ex.Message}");
        }
    }

    /// <summary>splits.json der Versionen 1.0.17/1.0.18: nur die Teilung je Monitor.</summary>
    private void ImportLegacySplits()
    {
        if (legacySplitsPath == null || !File.Exists(legacySplitsPath)) return;
        var splits = JsonSerializer.Deserialize<Dictionary<string, double>>(SafeFile.ReadAllText(legacySplitsPath)) ?? [];
        foreach (var (key, percent) in splits)
        {
            if (string.IsNullOrEmpty(key) || percent is < MonitorSplit.MinPercent or > MonitorSplit.MaxPercent) continue;
            _profiles[key] = new MonitorProfile(key, string.Empty, 0, 0, DateTime.UtcNow, LeftPercent: percent);
        }
        if (_profiles.Count > 0)
        {
            Log.Info($"Monitorteilung aus splits.json übernommen ({_profiles.Count} Monitor(e))");
            Save();
        }
    }

    private void Prune()
    {
        foreach (var old in _profiles.Values.OrderByDescending(p => p.LastSeenUtc).Skip(MaxProfiles).ToList())
            _profiles.Remove(old.Key);
    }

    private void Save()
    {
        if (filePath == null) return;
        try
        {
            SafeFile.WriteAllText(filePath,
                JsonSerializer.Serialize(_profiles.Values.OrderByDescending(p => p.LastSeenUtc).ToList(), JsonOptions));
        }
        catch (Exception ex)
        {
            Log.Warn($"Monitorprofile konnten nicht gespeichert werden: {ex.Message}");
        }
    }
}
