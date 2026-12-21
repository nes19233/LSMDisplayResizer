using System.Drawing;
using System.Text.Json;
using LSMDisplayResizer.Logging;
using LSMDisplayResizer.Settings;

namespace LSMDisplayResizer.Tracking;

/// <summary>Gespeicherter Rahmen (eigener Typ, damit die JSON-Datei schlank und stabil bleibt).</summary>
internal sealed record StoredRect(int X, int Y, int Width, int Height)
{
    public static StoredRect From(Rectangle r) => new(r.X, r.Y, r.Width, r.Height);

    public Rectangle ToRectangle() => new(X, Y, Width, Height);
}

/// <summary>
/// Gemerkter Monitor eines Fensters in einer Monitorkonstellation, bei angedockten Fenstern samt Bereich
/// (fehlt in Dateien älterer Versionen → null). <c>UserFree</c>: frei, weil der Benutzer es so wollte; <c>Filled</c>: füllte
/// den Bildschirm bzw. Bereich aus, ohne maximiert oder angedockt zu sein (fehlen in älteren Dateien → false).
/// </summary>
internal sealed record StoredLayout(string MonitorId, bool Maximized, DockZone? Dock = null, bool UserFree = false,
    int? Side = null, bool Filled = false);

/// <summary>
/// Letzter normaler Zustand der Fenster eines Programms (Schlüssel: Programm und Fensterklasse, z. B.
/// "claude.exe|chrome_widgetwin_1"), dazu der gemerkte Monitor je Monitorkonstellation und die Anordnung beim Schließen
/// (<c>Last</c>: frei, maximiert oder angedockt; fehlt in Dateien älterer Versionen → null). <c>FreeSizes</c>: letzte wirklich
/// freie Größe je Art von Fenster (fehlt in Dateien älterer Versionen → null).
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
    StoredLayout? Last = null,
    bool? WholeWide = null,
    List<StoredFreeSize>? FreeSizes = null);

/// <summary>
/// Letzte wirklich freie Größe (nicht maximiert, nicht angedockt, nicht bildschirmfüllend) einer Art von Fenster eines
/// Programms. <c>Kind</c>: Art laut Fenstertitel ("Outlook", "Nachricht (HTML)", "" = ohne); null = unbekannt.
/// </summary>
internal sealed record StoredFreeSize(string? Kind, StoredRect Frame, StoredRect WorkArea, double Scale, double? Aspect,
    bool WholeWide, DateTime AtUtc)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => Frame is { Width: > 0, Height: > 0 } && WorkArea is { Width: > 0, Height: > 0 } &&
                           Scale is >= 0.25 and <= 8 && Aspect is null or (> 0.05 and < 20);
}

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

    /// <summary>
    /// Die Datei war beim Laden gesperrt (nicht kaputt): Beim nächsten Speichern wird ihr Inhalt erst eingelesen und mit dem
    /// aktuellen Stand zusammengeführt, statt sie durch einen leeren Stand zu ersetzen.
    /// </summary>
    private bool _mergeOnSave;

    public List<StoredWindow> Load(DateTime nowUtc)
    {
        if (!File.Exists(FilePath)) return [];
        string json;
        try
        {
            json = SafeFile.ReadAllText(FilePath);
        }
        catch (Exception ex)
        {
            _mergeOnSave = true;
            Log.Warn($"Gemerkte Fenster konnten nicht gelesen werden ({FilePath}, {ex.Message}) – die Datei bleibt erhalten " +
                     "und wird beim nächsten Speichern übernommen");
            return [];
        }

        if (TryParse(json, nowUtc, out var entries, out string? error)) return entries;

        // Kaputt: aus der Sicherung der vorherigen Fassung laden, die kaputte Datei zur Untersuchung aufheben.
        Log.Warn($"Gemerkte Fenster sind beschädigt ({FilePath}): {error}");
        TryCopy(FilePath, FilePath + ".defekt");
        string backup = SafeFile.BackupPath(FilePath);
        try
        {
            if (File.Exists(backup) && TryParse(SafeFile.ReadAllText(backup), nowUtc, out var fromBackup, out _))
            {
                Log.Info($"Gemerkte Fenster aus der Sicherung geladen ({fromBackup.Count})");
                return fromBackup;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Sicherung der gemerkten Fenster nicht lesbar: {ex.Message}");
        }
        return [];
    }

    /// <summary>
    /// Liest die Einträge einzeln: Ein unbrauchbarer Eintrag (von Hand bearbeitet, andere Version) wird übersprungen, statt
    /// die ganze Datei zu verwerfen. false nur, wenn die Datei als Ganzes kein JSON-Array ist.
    /// </summary>
    internal static bool TryParse(string json, DateTime nowUtc, out List<StoredWindow> entries, out string? error)
    {
        entries = [];
        error = null;
        List<JsonElement>? elements;
        try
        {
            elements = JsonSerializer.Deserialize<List<JsonElement>>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }

        var valid = new List<StoredWindow>();
        int skipped = 0;
        foreach (var element in elements ?? [])
        {
            try
            {
                if (element.Deserialize<StoredWindow>(JsonOptions) is { } e && IsValid(e)) valid.Add(e);
                else skipped++;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
            {
                skipped++;
            }
        }
        if (skipped > 0) Log.Warn($"{skipped} unbrauchbare(r) Eintrag/Einträge in den gemerkten Fenstern übersprungen");
        entries = Prune(valid, nowUtc);
        return true;
    }

    public bool Save(IEnumerable<StoredWindow> entries, DateTime nowUtc)
    {
        try
        {
            var list = entries.ToList();
            if (_mergeOnSave && File.Exists(FilePath))
            {
                // Beim Start gesperrt: Einträge aus der Datei, die es im aktuellen Stand nicht gibt, behalten.
                if (TryParse(SafeFile.ReadAllText(FilePath), nowUtc, out var onDisk, out _))
                {
                    var known = list.Select(e => e.Identity).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    list.AddRange(onDisk.Where(e => !known.Contains(e.Identity)));
                }
                _mergeOnSave = false;
            }
            SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(Prune(list, nowUtc), JsonOptions));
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
        e.WorkArea is { Width: > 0, Height: > 0 } && double.IsFinite(e.Scale) && e.Scale is >= 0.25 and <= 8 &&
        (e.Layouts == null || e.Layouts.All(p => !string.IsNullOrEmpty(p.Key) && p.Value is { MonitorId.Length: > 0 }));

    private static void TryCopy(string from, string to)
    {
        try
        {
            File.Copy(from, to, overwrite: true);
        }
        catch
        {
            // egal – nur zur Untersuchung
        }
    }
}
