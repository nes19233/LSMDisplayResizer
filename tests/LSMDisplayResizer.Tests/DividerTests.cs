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

    [Fact]
    public void SplitMemory_SavesAndLoads()
    {
        string dir = Path.Combine(Path.GetTempPath(), "LSMDisplayResizer.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            string file = Path.Combine(dir, "splits.json");
            new SplitMemory(file).Set("S:DEL:BLS34Z3", 60.123);

            var loaded = new SplitMemory(file);
            loaded.Load();
            Assert.Equal(60.12, loaded.Get("s:del:bls34z3"));

            loaded.Clear();
            var cleared = new SplitMemory(file);
            cleared.Load();
            Assert.Null(cleared.Get("S:DEL:BLS34Z3"));

            File.WriteAllText(file, "{ kaputt");
            var broken = new SplitMemory(file);
            broken.Load(); // darf nicht werfen
            Assert.Null(broken.Get("S:DEL:BLS34Z3"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
