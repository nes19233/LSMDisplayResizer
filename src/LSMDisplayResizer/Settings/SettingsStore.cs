using System.Text.Json;
using System.Text.Json.Serialization;
using LSMDisplayResizer.Logging;

namespace LSMDisplayResizer.Settings;

/// <summary>
/// Lädt und speichert <see cref="AppSettings"/> als JSON. Vorsichtig mit der Datei: Ist sie beim Start nur gesperrt, wird sie
/// nicht mit Standardwerten überschrieben; ist sie kaputt, wird die Sicherung der vorherigen Fassung geladen.
/// </summary>
internal sealed class SettingsStore(string filePath)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new TolerantEnumConverterFactory() },
    };

    public string FilePath { get; } = filePath;

    public bool FileExists => File.Exists(FilePath);

    /// <summary>
    /// Die Datei war beim Laden gesperrt: Es laufen Standardwerte, die vorhandene Datei bleibt aber unangetastet, bis der
    /// Benutzer selbst Einstellungen speichert.
    /// </summary>
    public bool AutoSaveBlocked { get; private set; }

    public AppSettings Load()
    {
        if (!File.Exists(FilePath)) return new AppSettings();

        string json;
        try
        {
            json = SafeFile.ReadAllText(FilePath);
        }
        catch (Exception ex)
        {
            AutoSaveBlocked = true;
            Log.Error($"Einstellungen konnten nicht gelesen werden ({FilePath}) – vorübergehend Standardwerte, die Datei bleibt erhalten", ex);
            return new AppSettings();
        }

        if (TryParse(json, out var settings, out var error)) return settings;

        Log.Error($"Einstellungen sind beschädigt ({FilePath}): {error}");
        TryCopy(FilePath, FilePath + ".defekt");
        try
        {
            string backup = SafeFile.BackupPath(FilePath);
            if (File.Exists(backup) && TryParse(SafeFile.ReadAllText(backup), out var fromBackup, out _))
            {
                Log.Info("Einstellungen aus der Sicherung der vorherigen Fassung geladen");
                return fromBackup;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Sicherung der Einstellungen nicht lesbar: {ex.Message}");
        }
        Log.Warn("Standardwerte werden verwendet (die beschädigte Datei liegt als settings.json.defekt daneben)");
        return new AppSettings();
    }

    internal static bool TryParse(string json, out AppSettings settings, out string? error)
    {
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            settings.Normalize();
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            settings = new AppSettings();
            error = ex.Message;
            return false;
        }
    }

    /// <param name="userInitiated">Vom Benutzer im Einstellungsfenster gespeichert – gilt auch, wenn die Datei beim Start
    /// gesperrt war (siehe <see cref="AutoSaveBlocked"/>).</param>
    public bool Save(AppSettings settings, bool userInitiated = false)
    {
        if (AutoSaveBlocked && !userInitiated)
        {
            Log.Warn("Einstellungen nicht gespeichert: Die Datei war beim Start gesperrt und wird nicht mit Standardwerten überschrieben");
            return false;
        }
        try
        {
            SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
            AutoSaveBlocked = false;
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Einstellungen konnten nicht gespeichert werden", ex);
            return false;
        }
    }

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

/// <summary>
/// Aufzählungen als Text wie <see cref="JsonStringEnumConverter"/> – ein unbekannter Wert (neuere Version, Tippfehler) ergibt
/// aber den Standardwert der Aufzählung, statt die ganze Einstellungsdatei unlesbar zu machen. Zahlen werden ebenfalls
/// angenommen (<see cref="AppSettings.Normalize"/> prüft sie).
/// </summary>
internal sealed class TolerantEnumConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(TolerantEnumConverter<>).MakeGenericType(typeToConvert))!;

    private sealed class TolerantEnumConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int number))
                return (T)Enum.ToObject(typeof(T), number);
            if (reader.TokenType == JsonTokenType.String && Enum.TryParse(reader.GetString(), ignoreCase: true, out T value) &&
                (Enum.IsDefined(value) || typeof(T).IsDefined(typeof(FlagsAttribute), false)))
            {
                return value;
            }
            reader.Skip();
            return default;
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}
