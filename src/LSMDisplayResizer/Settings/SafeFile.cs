namespace LSMDisplayResizer.Settings;

/// <summary>
/// Sicheres Lesen und Schreiben der kleinen JSON-Dateien der App:
/// <list type="bullet">
/// <item>Schreiben über eine temporäre Datei, auf den Datenträger geschrieben (Flush), dann ersetzt – die vorherige Fassung
/// bleibt als <c>.bak</c>. Ein Stromausfall mitten im Schreiben hinterlässt so nie eine leere Datei.</item>
/// <item>Lesen mit kurzen Wiederholungen, wenn die Datei gerade gesperrt ist (Virenscanner, OneDrive, servergespeichertes
/// Profil beim Anmelden). Eine gesperrte Datei ist nicht kaputt – sie darf nicht durch einen leeren Stand ersetzt werden.</item>
/// </list>
/// </summary>
internal static class SafeFile
{
    private const int ReadAttempts = 5;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(300);

    public static string BackupPath(string path) => path + ".bak";

    /// <summary>Liest die Datei; bei Sperren bis zu fünfmal nach kurzer Pause. Wirft die letzte IOException weiter.</summary>
    public static string ReadAllText(string path)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (IOException) when (attempt < ReadAttempts && File.Exists(path))
            {
                Thread.Sleep(RetryDelay);
            }
        }
    }

    /// <summary>Schreibt <paramref name="text"/> sicher (siehe Klasse). Wirft bei Fehlern.</summary>
    public static void WriteAllText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
        {
            writer.Write(text);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(path))
        {
            try
            {
                File.Replace(tmp, path, BackupPath(path), ignoreMetadataErrors: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // z. B. Netzlaufwerk ohne Replace-Unterstützung: dann ohne Sicherung ersetzen
            }
        }
        File.Move(tmp, path, overwrite: true);
    }
}
