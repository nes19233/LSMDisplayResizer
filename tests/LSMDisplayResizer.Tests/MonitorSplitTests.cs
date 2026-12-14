using System.Drawing;
using System.Text.Json;
using LSMDisplayResizer.Monitors;
using LSMDisplayResizer.Settings;
using LSMDisplayResizer.Tracking;

namespace LSMDisplayResizer.Tests;

public class MonitorSplitTests
{
    /// <summary>Dell U3425WE ohne Bild-neben-Bild: 3440 × 1440, Taskleiste unten (Arbeitsbereich 3440 × 1392).</summary>
    private static MonitorDescriptor Wide(int width = 3440, int height = 1440, string key = "S:DEL:BLS34Z3") =>
        new(IntPtr.Zero, @"\\.\DISPLAY1", @"\\?\DISPLAY#DEL4300#1", "DEL4300", "DELL U3425WE",
            new Rectangle(0, 0, width, height), new Rectangle(0, 0, width, height - 48), true, StableKey: key);

    [Fact]
    public void Parts_HalvesOfWideMonitor_MatchPictureByPictureKeys()
    {
        var parts = MonitorSplit.Parts(Wide(), 50);

        Assert.Equal(2, parts.Count);
        Assert.Equal(new Rectangle(0, 0, 1720, 1392), parts[0].WorkArea);
        Assert.Equal(new Rectangle(1720, 0, 1720, 1392), parts[1].WorkArea);
        Assert.Equal(new Rectangle(1720, 0, 1720, 1440), parts[1].Bounds);

        // Dieselben Kennungen wie die beiden Bild-neben-Bild-Hälften desselben Monitors.
        var pbp = MonitorManager.ComputeStableKeys(
        [
            (@"\\.\DISPLAY1", 0, 0, "DEL:BLS34Z3", "DEL4300", "a"),
            (@"\\.\DISPLAY2", 1720, 0, "DEL:BLS34Z3", "DEL4300", "b"),
        ]);
        Assert.Equal(pbp[@"\\.\DISPLAY1"], parts[0].Key);
        Assert.Equal(pbp[@"\\.\DISPLAY2"], parts[1].Key);
        Assert.Equal("S:DEL:BLS34Z3", parts[0].Whole.Key);
        Assert.True(parts[0].IsPart);
    }

    [Theory]
    [InlineData(2880, 1800)] // Laptop 16:10
    [InlineData(1720, 1440)] // Bild-neben-Bild-Hälfte
    [InlineData(1920, 1080)] // 16:9
    public void Decide_NormalMonitorsAreNotSplitAutomatically(int width, int height)
    {
        Assert.Null(MonitorSplit.Decide(Wide(width, height), null, autoSplit: true, 50));
        Assert.False(MonitorSplit.NeedsDecision(Wide(width, height), null));
    }

    [Fact]
    public void Decide_OwnChoiceWins()
    {
        var wide = Wide();
        var profile = new MonitorProfile(wide.Key, "DELL", 3440, 1440, DateTime.UtcNow);
        Assert.Equal(50, MonitorSplit.Decide(wide, null, autoSplit: true, 50));                     // automatisch ab 2:1
        Assert.Null(MonitorSplit.Decide(wide, null, autoSplit: false, 50));                         // Automatik aus
        Assert.Null(MonitorSplit.Decide(wide, profile with { Split = false }, autoSplit: true, 50)); // ein Bildschirm
        Assert.Equal(60, MonitorSplit.Decide(wide, profile with { Split = true, LeftPercent = 60 }, autoSplit: false, 50));
        // Auch ein normaler Monitor lässt sich auf Wunsch teilen.
        Assert.Equal(50, MonitorSplit.Decide(Wide(1920, 1080), profile with { Split = true }, autoSplit: false, 50));
    }

    [Fact]
    public void NeedsDecision_OnlyWideAndUndecided()
    {
        var wide = Wide();
        var profile = new MonitorProfile(wide.Key, "DELL", 3440, 1440, DateTime.UtcNow);
        Assert.True(MonitorSplit.NeedsDecision(wide, null));
        Assert.True(MonitorSplit.NeedsDecision(wide, profile)); // nur gesehen, nicht gefragt
        Assert.False(MonitorSplit.NeedsDecision(wide, profile with { Asked = true }));
        Assert.False(MonitorSplit.NeedsDecision(wide, profile with { Split = false }));
    }

    [Fact]
    public void Parts_SplitOffOrPartGivesNothing()
    {
        Assert.Empty(MonitorSplit.Parts(Wide(), null));
        Assert.Empty(MonitorSplit.Parts(MonitorSplit.Parts(Wide(), 50)[0], 50));
    }

    [Fact]
    public void Parts_UnevenSplitAndClamping()
    {
        var parts = MonitorSplit.Parts(Wide(), 60);
        Assert.Equal(2064, parts[0].WorkArea.Width);
        Assert.Equal(1376, parts[1].WorkArea.Width);
        Assert.Equal(688, MonitorSplit.Parts(Wide(), 5)[0].WorkArea.Width); // höchstens 20 : 80
    }

    [Fact]
    public void ForFrame_UsesAreaUnlessWindowIsWider()
    {
        var wide = Wide();
        Assert.Equal("S:DEL:BLS34Z3#1", MonitorSplit.ForFrame(wide, new Rectangle(100, 100, 1400, 900), 50).Key);
        Assert.Equal("S:DEL:BLS34Z3#2", MonitorSplit.ForFrame(wide, new Rectangle(1600, 100, 1400, 900), 50).Key);
        Assert.Equal("S:DEL:BLS34Z3", MonitorSplit.ForFrame(wide, new Rectangle(100, 100, 2400, 900), 50).Key);
        Assert.Equal("S:DEL:BLS34Z3", MonitorSplit.ForFrame(wide, new Rectangle(100, 100, 1400, 900), null).Key);
    }

    [Fact]
    public void ForZone_AreaOnlyWhenZoneLiesInside()
    {
        var wide = Wide();
        Assert.Equal("S:DEL:BLS34Z3#1", MonitorSplit.ForZone(wide, new Rectangle(0, 0, 1720, 1392), 50).Key);
        Assert.Equal("S:DEL:BLS34Z3#2", MonitorSplit.ForZone(wide, new Rectangle(1720, 0, 860, 696), 50).Key);
        // Mittlere Hälfte (Andock-Layout) liegt über der Grenze → ganzer Monitor.
        Assert.Equal("S:DEL:BLS34Z3", MonitorSplit.ForZone(wide, new Rectangle(860, 0, 1720, 1392), 50).Key);
    }

    [Fact]
    public void PartAt_FindsAreaUnderPointer()
    {
        Assert.Equal(2, MonitorSplit.PartAt(Wide(), new Point(3000, 20), 50)!.Part);
        Assert.Null(MonitorSplit.PartAt(Wide(), new Point(5000, 20), 50));
    }

    [Theory]
    [InlineData("S:DEL:BLS34Z3#2", 2)]
    [InlineData("S:DEL:BLS34Z3#1", 1)]
    [InlineData("S:DEL:BLS34Z3", 0)]
    [InlineData("", 0)]
    public void PartIndex(string key, int expected) => Assert.Equal(expected, MonitorSplit.PartIndex(key));

    [Fact]
    public void IsSameScreen_WholeMonitorFromOlderVersionMatchesArea()
    {
        var left = MonitorSplit.Parts(Wide(), 50)[0];
        // Aus 1.0.15 gemerkt: ganzer Monitor mit 3440 × 1392 → jetzt linker Bereich desselben Monitors.
        Assert.True(MonitorSplit.IsSameScreen("S:DEL:BLS34Z3", new Rectangle(0, 0, 3440, 1392), left, 50));
        // Bild-neben-Bild-Hälfte → gleich großer Bereich.
        Assert.True(MonitorSplit.IsSameScreen("S:DEL:BLS34Z3#1", new Rectangle(0, 0, 1720, 1392), left, 50));
        // Teilung ausgeschaltet: Bereich gemerkt, jetzt ganzer Monitor.
        Assert.True(MonitorSplit.IsSameScreen("S:DEL:BLS34Z3#2", new Rectangle(1720, 0, 1720, 1392), Wide(), null));
    }

    [Fact]
    public void IsSameScreen_OtherMonitorOrResolution()
    {
        var left = MonitorSplit.Parts(Wide(), 50)[0];
        Assert.False(MonitorSplit.IsSameScreen("S:OTHER", new Rectangle(0, 0, 3440, 1392), left, 50));
        Assert.False(MonitorSplit.IsSameScreen("S:DEL:BLS34Z3", new Rectangle(0, 0, 2560, 1032), left, 50)); // andere Auflösung
    }

    [Fact]
    public void WithParts_AddsAreasAfterTheirMonitor()
    {
        var all = MonitorSplit.WithParts([Wide()], 50);
        Assert.Equal(["S:DEL:BLS34Z3", "S:DEL:BLS34Z3#1", "S:DEL:BLS34Z3#2"], all.Select(m => m.Key));
    }
}

public class DockZoneTests
{
    private static readonly Rectangle Work = new(0, 0, 1720, 1392);

    [Fact]
    public void Of_LeftHalfOfWideMonitor()
    {
        var zone = DockZone.Of(new Rectangle(0, 0, 1720, 1392), new Rectangle(0, 0, 3440, 1392));
        Assert.Equal(new DockZone(0, 0, 0.5, 1), zone);
        Assert.False(zone.IsFull);
    }

    [Fact]
    public void Full_FillsWorkArea()
    {
        Assert.True(DockZone.Full.IsFull);
        Assert.Equal(Work, DockZone.Full.On(Work));
        Assert.True(DockZone.Of(new Rectangle(2, 0, 1716, 1390), Work).IsFull); // kleine Abweichungen
    }

    [Fact]
    public void On_TransfersZoneToOtherMonitor()
    {
        var zone = DockZone.Of(new Rectangle(1720, 696, 1720, 696), new Rectangle(0, 0, 3440, 1392)); // rechts unten
        Assert.Equal(new Rectangle(1440, 858, 1440, 858), zone.On(new Rectangle(0, 0, 2880, 1716)));
    }

    [Fact]
    public void On_SnapsEdgesToWorkArea()
    {
        var zone = new DockZone(0.004, 0, 0.5, 0.995);
        Assert.Equal(new Rectangle(0, 0, 867, 1392), zone.On(Work));
    }
}

public class SplitSettingsTests
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [Fact]
    public void OldSettingsFile_GetsSplitOnByDefault()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("""{ "enabled": true, "percentHeightScaling": 67 }""", Options)!;
        Assert.True(settings.SplitWideMonitors);
        Assert.Equal(50, settings.SplitLeftPercent);
        Assert.False(settings.MaximizeToSplitArea);
    }

    [Fact]
    public void Normalize_ClampsSplitPercent()
    {
        var settings = new AppSettings { SplitLeftPercent = 95 };
        settings.Normalize();
        Assert.Equal(MonitorSplit.MaxPercent, settings.SplitLeftPercent);
    }

    [Fact]
    public void StoredLayout_OldFileWithoutDock_Loads()
    {
        string dir = Path.Combine(Path.GetTempPath(), "LSMDisplayResizer.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "windows.json");
            File.WriteAllText(file, """
                [{ "identity": "claude.exe|chrome_widgetwin_1", "monitorId": "S:DEL:BLS34Z3#1", "monitorName": "DELL",
                   "frame": { "x": 10, "y": 20, "width": 1200, "height": 800 },
                   "workArea": { "x": 0, "y": 0, "width": 1720, "height": 1392 }, "scale": 1, "aspect": null,
                   "layouts": { "S:DEL:BLS34Z3#1|S:DEL:BLS34Z3#2": { "monitorId": "S:DEL:BLS34Z3#2", "maximized": true } },
                   "lastUsedUtc": "2026-11-28T12:00:00Z" }]
                """);
            var store = new WindowMemoryStore(file);
            var layout = Assert.Single(store.Load(new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc))).Layouts!.Values.Single();
            Assert.True(layout.Maximized);
            Assert.Null(layout.Dock);

            // Mit Bereich speichern und wieder laden.
            var now = new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc);
            var entry = store.Load(now)[0] with
            {
                Layouts = new() { ["S:DEL:BLS34Z3"] = new StoredLayout("S:DEL:BLS34Z3#1", false, DockZone.Full) },
            };
            Assert.Null(entry.Last); // ältere Datei: Anordnung beim Schließen unbekannt
            entry = entry with { Last = new StoredLayout("S:DEL:BLS34Z3#2", false, DockZone.Full) };
            Assert.True(store.Save([entry], now));
            var reloaded = store.Load(now)[0];
            Assert.Equal(DockZone.Full, reloaded.Layouts!["S:DEL:BLS34Z3"].Dock);
            Assert.Equal("S:DEL:BLS34Z3#2", reloaded.Last!.MonitorId);
            Assert.Equal(DockZone.Full, reloaded.Last.Dock);
            Assert.False(reloaded.Layouts["S:DEL:BLS34Z3"].UserFree); // ältere Datei: nicht bewusst frei

            // „Vom Benutzer frei gestellt“ übersteht Speichern und Laden.
            entry = reloaded with { Layouts = new() { ["S:IVM:1|S:IVM:2"] = new StoredLayout("S:IVM:2", false, null, UserFree: true) } };
            Assert.True(store.Save([entry], now));
            Assert.True(store.Load(now)[0].Layouts!["S:IVM:1|S:IVM:2"].UserFree);

            // Seite des Monitors (rechter Station-Monitor) übersteht Speichern und Laden; ältere Einträge haben keine.
            Assert.Null(store.Load(now)[0].Layouts!["S:IVM:1|S:IVM:2"].Side);
            entry = reloaded with { Last = new StoredLayout("S:IVM:2", true, null, Side: 2) };
            Assert.True(store.Save([entry], now));
            Assert.Equal(2, store.Load(now)[0].Last!.Side);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
