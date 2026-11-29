using LSMDisplayResizer.Monitors;
using LSMDisplayResizer.Settings;
using LSMDisplayResizer.Tracking;

namespace LSMDisplayResizer.Tests;

public sealed class RobustStorageTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "LSMDisplayResizer.Tests", Guid.NewGuid().ToString("N"));

    public RobustStorageTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private const string GoodEntry = """
        { "identity": "claude.exe|w", "monitorId": "S:X#1", "monitorName": "X",
          "frame": { "x": 0, "y": 0, "width": 1200, "height": 800 }, "workArea": { "x": 0, "y": 0, "width": 1720, "height": 1392 },
          "scale": 1, "layouts": { "S:X": { "monitorId": "S:X#1", "maximized": false } }, "lastUsedUtc": "2026-11-29T10:00:00Z" }
        """;

    [Fact]
    public void WindowMemory_BadEntriesAreSkipped_NotTheWholeFile()
    {
        string json = "[" + GoodEntry + """
            , { "identity": "bad.exe|w", "monitorId": "S:X", "frame": "kaputt" }
            , { "identity": "null.exe|w", "monitorId": "S:X", "monitorName": "X",
                "frame": { "x": 0, "y": 0, "width": 10, "height": 10 }, "workArea": { "x": 0, "y": 0, "width": 10, "height": 10 },
                "scale": 1, "layouts": { "S:X": null }, "lastUsedUtc": "2026-11-29T10:00:00Z" }
            , { "identity": "scale.exe|w", "monitorId": "S:X", "monitorName": "X",
                "frame": { "x": 0, "y": 0, "width": 10, "height": 10 }, "workArea": { "x": 0, "y": 0, "width": 10, "height": 10 },
                "scale": 0, "lastUsedUtc": "2026-11-29T10:00:00Z" }
            , null ]
            """;
        Assert.True(WindowMemoryStore.TryParse(json, Now, out var entries, out _));
        Assert.Equal("claude.exe|w", Assert.Single(entries).Identity);
    }

    [Fact]
    public void WindowMemory_BrokenFile_FallsBackToBackupAndKeepsCopy()
    {
        string file = Path.Combine(_dir, "windows.json");
        var store = new WindowMemoryStore(file);
        Assert.True(WindowMemoryStore.TryParse("[" + GoodEntry + "]", Now, out var entries, out _));
        Assert.True(store.Save(entries, Now));
        Assert.True(store.Save(entries, Now)); // zweites Speichern legt die Sicherung .bak an

        File.WriteAllText(file, "{ kaputt");
        var loaded = new WindowMemoryStore(file).Load(Now);

        Assert.Equal("claude.exe|w", Assert.Single(loaded).Identity);
        Assert.True(File.Exists(file + ".defekt"));
    }

    [Fact]
    public void WindowMemory_LockedFile_IsMergedInsteadOfOverwritten()
    {
        string file = Path.Combine(_dir, "windows.json");
        Assert.True(WindowMemoryStore.TryParse("[" + GoodEntry + "]", Now, out var entries, out _));
        Assert.True(new WindowMemoryStore(file).Save(entries, Now));

        var store = new WindowMemoryStore(file);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) // gesperrt (Virenscanner, OneDrive)
            Assert.Empty(store.Load(Now));

        // Nach dem Entsperren speichert die App nur die gerade offenen Fenster – die Datei behält trotzdem die übrigen.
        Assert.True(store.Save([], Now));
        Assert.Equal("claude.exe|w", Assert.Single(new WindowMemoryStore(file).Load(Now)).Identity);
    }

    [Fact]
    public void Settings_UnknownEnumValue_KeepsOtherSettings()
    {
        Assert.True(SettingsStore.TryParse("""{ "mode": "GibtEsNicht", "percentHeightScaling": 40, "splitLeftPercent": 60, "hotkey": "R, Control, Alt" }""",
            out var settings, out _));
        Assert.Equal(ResizeMode.Percent, settings.Mode);
        Assert.Equal(40, settings.PercentHeightScaling);
        Assert.Equal(60, settings.SplitLeftPercent);
        Assert.Equal(Keys.R | Keys.Control | Keys.Alt, settings.Hotkey);
    }

    [Fact]
    public void Settings_LockedFile_IsNotOverwrittenAutomatically()
    {
        string file = Path.Combine(_dir, "settings.json");
        Assert.True(new SettingsStore(file).Save(new AppSettings { PercentHeightScaling = 40 }));

        var store = new SettingsStore(file);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(67, store.Load().PercentHeightScaling); // gesperrt → vorübergehend Standardwerte

        Assert.False(store.Save(new AppSettings())); // automatisches Speichern (z. B. Pause) überschreibt nicht
        Assert.True(SettingsStore.TryParse(File.ReadAllText(file), out var onDisk, out _));
        Assert.Equal(40, onDisk.PercentHeightScaling);

        Assert.True(store.Save(new AppSettings { PercentHeightScaling = 50 }, userInitiated: true)); // im Fenster gespeichert
    }

    [Fact]
    public void Settings_BrokenFile_FallsBackToBackup()
    {
        string file = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(file);
        Assert.True(store.Save(new AppSettings { PercentHeightScaling = 40 }));
        Assert.True(store.Save(new AppSettings { PercentHeightScaling = 45 }));
        File.WriteAllText(file, "{ kaputt");

        Assert.Equal(40, new SettingsStore(file).Load().PercentHeightScaling);
    }

    [Theory]
    [InlineData("S:DEL:#1", 0)]       // numerische Seriennummer 1, kein Bereich
    [InlineData("S:DEL:#12345#2", 2)] // rechte Hälfte eines Monitors mit numerischer Seriennummer
    public void PartIndex_NumericSerial(string key, int expected) => Assert.Equal(expected, MonitorSplit.PartIndex(key));
}
