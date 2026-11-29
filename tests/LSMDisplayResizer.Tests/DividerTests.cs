using System.Drawing;
using LSMDisplayResizer.Monitors;
using LSMDisplayResizer.Tracking;

namespace LSMDisplayResizer.Tests;

public class DividerTests
{
    private static readonly Rectangle Work = new(0, 0, 3440, 1392);

    [Fact]
    public void DividerPercent_MovedDivider()
    {
        // Windows-Teiler zwischen zwei angedockten Fenstern auf 60 : 40 gezogen.
        double? p = MonitorSplit.DividerPercent(Work, new Rectangle(0, 0, 2064, 1392), new Rectangle(2064, 0, 1376, 1392));
        Assert.Equal(60, p!.Value, 1);
        // Reihenfolge egal, kleine Lücke zwischen den Fenstern toleriert.
        Assert.Equal(60, MonitorSplit.DividerPercent(Work, new Rectangle(2068, 0, 1372, 1392), new Rectangle(0, 0, 2060, 1392))!.Value, 1);
    }

    [Fact]
    public void DividerPercent_NoDivider()
    {
        // Nicht volle Höhe (Viertel), füllt nicht die Breite, Lücke, außerhalb 20–80 %.
        Assert.Null(MonitorSplit.DividerPercent(Work, new Rectangle(0, 0, 1720, 696), new Rectangle(1720, 0, 1720, 1392)));
        Assert.Null(MonitorSplit.DividerPercent(Work, new Rectangle(0, 0, 1000, 1392), new Rectangle(1000, 0, 1500, 1392)));
        Assert.Null(MonitorSplit.DividerPercent(Work, new Rectangle(0, 0, 1500, 1392), new Rectangle(1720, 0, 1720, 1392)));
        Assert.Null(MonitorSplit.DividerPercent(Work, new Rectangle(0, 0, 500, 1392), new Rectangle(500, 0, 2940, 1392)));
    }

    [Fact]
    public void Parts_FractionalSplit()
    {
        var wide = new MonitorDescriptor(IntPtr.Zero, @"\\.\DISPLAY1", "x", "DEL4300", "DELL", new Rectangle(0, 0, 3440, 1440), Work, true,
            StableKey: "S:X");
        Assert.Equal(2064, MonitorSplit.Parts(wide, 60.0)[0].WorkArea.Width);
        // Teilung je Monitor.
        var all = MonitorSplit.WithParts([wide], m => m.Key == "S:X" ? 40.0 : null);
        Assert.Equal(1376, all[1].WorkArea.Width);
    }

    [Fact]
    public void AreaFor_KeepsRelationOfRememberedSize()
    {
        var wide = new MonitorDescriptor(IntPtr.Zero, @"\\.\DISPLAY1", "x", "DEL4300", "DELL", new Rectangle(0, 0, 3440, 1440), Work, true,
            StableKey: "S:X");
        // Outlook: freie Größe auf dem rechten Bereich gemerkt, rechts herausgezogen → rechter Bereich,
        // nicht der ganze Monitor (sonst 1493 → 2986).
        Assert.Equal("S:X#2", MonitorSplit.AreaFor(wide, wholeWide: false, new Point(2500, 10), 50).Key);
        Assert.Equal("S:X#1", MonitorSplit.AreaFor(wide, wholeWide: false, new Point(900, 500), 50).Key);
        // Größe bezog sich auf den ganzen breiten Monitor (auch nach einem Umweg über den Laptop) → ganzer Monitor.
        Assert.Equal("S:X", MonitorSplit.AreaFor(wide, wholeWide: true, new Point(900, 500), 50).Key);
        // Nicht geteilt → der Monitor.
        Assert.Equal("S:X", MonitorSplit.AreaFor(wide, wholeWide: false, new Point(900, 500), null).Key);
    }

    [Fact]
    public void IsSameScreen_AnySplitOfTheSameMonitor()
    {
        var wide = new MonitorDescriptor(IntPtr.Zero, @"\\.\DISPLAY1", "x", "DEL4300", "DELL", new Rectangle(0, 0, 3440, 1440), Work, true,
            StableKey: "S:X");
        var left60 = MonitorSplit.Parts(wide, 60.0)[0];
        // Vor der Teiler-Änderung bei 50 % gemerkt (1720 breit), jetzt 60 % → dieselben Pixel, nichts umrechnen.
        Assert.True(MonitorSplit.IsSameScreen("S:X#1", new Rectangle(0, 0, 1720, 1392), left60, 60));
        // Teilung ausgeschaltet.
        Assert.True(MonitorSplit.IsSameScreen("S:X#2", new Rectangle(1720, 0, 1720, 1392), wide, null));
        // Andere Höhe (andere Auflösung) → umrechnen.
        Assert.False(MonitorSplit.IsSameScreen("S:X#1", new Rectangle(0, 0, 1280, 1032), left60, 60));
    }

    private static MonitorDescriptor Monitor(string key, int width, int height = 1440) =>
        new(IntPtr.Zero, @"\\.\DISPLAY1", "x", "DEL4300", "DELL", new Rectangle(0, 0, width, height),
            new Rectangle(0, 0, width, height - 48), true, StableKey: key);

    [Fact]
    public void MonitorProfiles_TouchChoiceRecentAndReload()
    {
        string dir = Path.Combine(Path.GetTempPath(), "LSMDisplayResizer.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            string file = Path.Combine(dir, "monitors.json");
            var store = new MonitorProfileStore(file);
            var now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

            // Zwei gleichzeitig angeschlossene Monitore: beide neu.
            Assert.Equal(["S:A", "S:B"], store.Touch([Monitor("S:A", 3440), Monitor("S:B", 1920, 1080)], now));
            Assert.Empty(store.Touch([Monitor("S:A", 3440)], now.AddDays(1)));
            Assert.Equal("S:A", store.Recent()[0].Key); // zuletzt gesehen zuerst

            store.SetChoice("S:A", false, null);
            store.SetLearnedPercent("S:B", 62.3);

            var reloaded = new MonitorProfileStore(file);
            reloaded.Load();
            Assert.Equal(false, reloaded.Get("s:a")!.Split);
            Assert.True(reloaded.Get("S:A")!.Asked);
            Assert.Equal(62.3, reloaded.Get("S:B")!.LeftPercent);
            Assert.Equal(3440, reloaded.Get("S:A")!.Width);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void MonitorProfiles_ImportsOldSplitsFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "LSMDisplayResizer.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "splits.json"), """{ "S:DEL:BLS34Z3": 60, "S:BAD": 99 }""");
            var store = new MonitorProfileStore(Path.Combine(dir, "monitors.json"), Path.Combine(dir, "splits.json"));
            store.Load();
            Assert.Equal(60, store.Get("S:DEL:BLS34Z3")!.LeftPercent);
            Assert.Null(store.Get("S:DEL:BLS34Z3")!.Split); // Teilung übernommen, Wahl offen → wird einmal gefragt
            Assert.Null(store.Get("S:BAD"));
            Assert.True(File.Exists(Path.Combine(dir, "monitors.json")));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
