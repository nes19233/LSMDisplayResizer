using System.Drawing;
using System.Text.Json;
using LSMDisplayResizer.Logging;

namespace LSMDisplayResizer.Tracking;

/// <summary>Gespeicherter Rahmen (eigener Typ, damit die JSON-Datei schlank und stabil bleibt).</summary>
internal sealed record StoredRect(int X, int Y, int Width, int Height)
{
    public static StoredRect From(Rectangle r) => new(r.X, r.Y, r.Width, r.Height);

    public Rectangle ToRectangle() => new(X, Y, Width, Height);
}

/// <summary>
/// Gemerkter Monitor eines Fensters in einer Monitorkonstellation, bei angedockten Fenstern samt Bereich
/// (fehlt in Dateien älterer Versionen → null).
/// </summary>
internal sealed record StoredLayout(string MonitorId, bool Maximized, DockZone? Dock = null);

/// <summary>
/// Letzter normaler Zustand der Fenster eines Programms (Schlüssel: Programm und Fensterklasse, z. B.
/// "claude.exe|chrome_widgetwin_1"), dazu der gemerkte Monitor je Monitorkonstellation und die Anordnung beim Schließen
/// (<c>Last</c>: frei, maximiert oder angedockt; fehlt in Dateien älterer Versionen → null).
/// </summary>
internal sealed record StoredWindow(
    string Identity,
    string MonitorId,
    string MonitorName,
    StoredRect Frame,
    StoredRect WorkArea,
    double Scale,
    double? Aspect,
    Dictionary<string, StoredLayout>? Layouts,
    DateTime LastUsedUtc,
    StoredLayout? Last = null);

/// <summary>
/// Speichert die Fensterzustände dauerhaft (windows.json im Datenordner), damit sie einen Neustart der App oder des
/// Rechners überstehen. Aufgeräumt wird beim Laden und Speichern: Einträge, die <see cref="MaxAge"/> nicht benutzt
/// wurden, fallen heraus, und es bleiben höchstens <see cref="MaxEntries"/> (die zuletzt benutzten).
/// </summary>
internal sealed class WindowMemoryStore(string filePath)
{
    public const int MaxEntries = 200;
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(90);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public string FilePath { get; } = filePath;

    public List<StoredWindow> Load(DateTime nowUtc)
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            var entries = JsonSerializer.Deserialize<List<StoredWindow>>(File.ReadAllText(FilePath), JsonOptions) ?? [];
            return Prune(entries.Where(IsValid), nowUtc);
        }
        catch (Exception ex)
        {
            Log.Warn($"Gemerkte Fenster konnten nicht gelesen werden ({FilePath}) – es wird ohne begonnen: {ex.Message}");
            return [];
        }
    }

    public bool Save(IEnumerable<StoredWindow> entries, DateTime nowUtc)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Prune(entries, nowUtc), JsonOptions));
            File.Move(tmp, FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Gemerkte Fenster konnten nicht gespeichert werden: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Je Programm/Fensterklasse nur der jüngste Eintrag; ältere als <see cref="MaxAge"/> entfernt; höchstens
    /// <see cref="MaxEntries"/>. Ergebnis sortiert vom ältesten zum jüngsten.
    /// </summary>
    internal static List<StoredWindow> Prune(IEnumerable<StoredWindow> entries, DateTime nowUtc)
    {
        var cutoff = nowUtc - MaxAge;
        return entries
            .Where(e => e.LastUsedUtc >= cutoff)
            .GroupBy(e => e.Identity, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.MaxBy(e => e.LastUsedUtc)!)
            .OrderByDescending(e => e.LastUsedUtc)
            .Take(MaxEntries)
            .OrderBy(e => e.LastUsedUtc)
            .ToList();
    }

    private static bool IsValid(StoredWindow e) =>
        !string.IsNullOrEmpty(e.Identity) && !string.IsNullOrEmpty(e.MonitorId) && e.Frame is { Width: > 0, Height: > 0 } &&
        e.WorkArea is { Width: > 0, Height: > 0 };
}
