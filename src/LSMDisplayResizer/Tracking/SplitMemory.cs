using System.Text.Json;
using LSMDisplayResizer.Logging;

namespace LSMDisplayResizer.Tracking;

/// <summary>
/// Teilung geteilter breiter Monitore, die vom Windows-Teiler übernommen wurde (Anteil des linken Bereichs in Prozent je
/// Monitor). Eigene kleine Datei (splits.json), damit settings.json und windows.json ihr Format behalten.
/// Ohne Dateipfad nur im Arbeitsspeicher.
/// </summary>
internal sealed class SplitMemory(string? filePath = null)
{
    private readonly Dictionary<string, double> _splits = new(StringComparer.OrdinalIgnoreCase);

    public double? Get(string monitorKey) => _splits.TryGetValue(monitorKey, out double p) ? p : null;

    public void Set(string monitorKey, double percent)
    {
        _splits[monitorKey] = Math.Round(percent, 2);
        Save();
    }

    /// <summary>Alle übernommenen Teilungen vergessen (der Wert aus den Einstellungen gilt wieder überall).</summary>
    public void Clear()
    {
        if (_splits.Count == 0) return;
        _splits.Clear();
        Save();
    }

    public void Load()
    {
        if (filePath == null) return;
        try
        {
            if (!File.Exists(filePath)) return;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(filePath)) ?? [];
            foreach (var (key, percent) in loaded)
                if (!string.IsNullOrEmpty(key) && percent is >= Monitors.MonitorSplit.MinPercent and <= Monitors.MonitorSplit.MaxPercent)
                    _splits[key] = percent;
        }
        catch (Exception ex)
        {
            Log.Warn($"Gemerkte Monitorteilung konnte nicht gelesen werden ({filePath}): {ex.Message}");
        }
    }

    private void Save()
    {
        if (filePath == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            string tmp = filePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_splits, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, filePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Warn($"Monitorteilung konnte nicht gespeichert werden: {ex.Message}");
        }
    }
}
