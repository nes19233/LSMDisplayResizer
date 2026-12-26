using LSMDisplayResizer.Monitors;
using LSMDisplayResizer.Resizing;
using LSMDisplayResizer.Tracking;

namespace LSMDisplayResizer.Tests;

/// <summary>
/// Frei ist ein Fenster nur, wenn es deutlich von den Rändern entfernt liegt; alles andere zählt wie maximiert. Darum darf auch
/// die App selbst einem Fenster nie eine freie Größe geben, mit der es den Bildschirm fast füllt.
/// </summary>
public class ClearlyFreeTests
{
    private static readonly Rectangle Station = new(0, 0, 1920, 1032);
    private static readonly Rectangle Half = new(1720, 0, 1720, 1392);

    [Theory]
    // Größen aus dem Alltag, die frei bleiben müssen
    [InlineData(1644, 823, 1920, 1032, false)]  // VS Code: 86 % × 80 %
    [InlineData(1517, 898, 1920, 1032, false)]  // Edge: 79 % × 87 %
    [InlineData(1574, 846, 1920, 1032, false)]  // WinBox: 82 % × 82 %
    [InlineData(1538, 840, 1720, 1392, false)]  // Outlook: 89 % × 60 %
    // … und solche, die den Bildschirm füllen
    [InlineData(1720, 1392, 1720, 1392, true)]
    [InlineData(1632, 878, 1920, 1032, true)]   // je 85 %
    [InlineData(1922, 1041, 1920, 1032, true)]
    [InlineData(1920, 1552, 1720, 1392, true)]  // Bereich des anderen Dell: 112 %
    [InlineData(2100, 1392, 1720, 1392, false)] // deutlich breiter als der Bereich
    public void HasFillingSize(int w, int h, int workW, int workH, bool expected) =>
        Assert.Equal(expected, WindowTracker.HasFillingSize(new Size(w, h), new Size(workW, workH)));

    [Fact]
    public void IsFilling_NeedsTheWindowToLieOnTheArea()
    {
        Assert.True(WindowTracker.IsFilling(new Rectangle(1800, 50, 1550, 1250), Half));
        Assert.False(WindowTracker.IsFilling(new Rectangle(900, 50, 1550, 1250), Half));  // quer über der Mitte
        Assert.False(WindowTracker.IsFilling(new Rectangle(1800, 900, 1550, 1250), Half)); // ragt weit nach unten hinaus
    }

    [Fact]
    public void DockedWindow_ShrunkALittle_IsMisplaced_ClearlySmallerIsNot()
    {
        Assert.False(WindowTracker.IsMisplaced(Half, DockZone.Full, Half, 32));
        Assert.True(WindowTracker.IsMisplaced(new Rectangle(1720, 0, 1600, 1300), DockZone.Full, Half, 32));
        Assert.False(WindowTracker.IsMisplaced(new Rectangle(1800, 100, 1200, 900), DockZone.Full, Half, 32));
        // Viertel: dort zählen nur wenige Pixel
        var quarter = DockZone.Full with { H = 0.5 };
        Assert.False(WindowTracker.IsMisplaced(new Rectangle(1720, 0, 1600, 640), quarter, Half, 32));
        Assert.True(WindowTracker.IsMisplaced(new Rectangle(1720, 0, 1722, 696), quarter, Half, 32));
    }

    [Fact]
    public void Exceeds_IsMoreThanAnInaccuracy()
    {
        Assert.False(WindowTracker.Exceeds(new Rectangle(1720, 0, 1750, 1392), Half));
        Assert.True(WindowTracker.Exceeds(new Rectangle(1530, 0, 1910, 1392), Half)); // 55 : 45 gezogen
    }

    [Fact]
    public void KeepClear_ShrinksWithTheSameShape()
    {
        // Outlook vom Dell (1538 × 840 = 89 % × 60 %) auf den Stationsmonitor umgerechnet: 1717 × 938 = 89 % × 91 %
        var frame = SizeCalculator.KeepClear(new Rectangle(100, 40, 1717, 938), Station, 840.0 / 1392, 1538.0 / 840, keepPosition: false);
        Assert.False(WindowTracker.NearlyFills(frame, Station));
        Assert.InRange((double)frame.Width / frame.Height, 1538.0 / 840 - 0.01, 1538.0 / 840 + 0.01);
        Assert.True(Station.Contains(frame));
        Assert.True(frame.Width > 1500, $"unnötig klein: {frame}");
    }

    [Fact]
    public void KeepClear_LeavesClearlyFreeWindowsAlone()
    {
        var frame = new Rectangle(200, 100, 1200, 700);
        Assert.Equal(frame, SizeCalculator.KeepClear(frame, Station, 0.6, 1200.0 / 700, keepPosition: false));
        // Vom Benutzer selbst so hoch gewählt (94 %), aber schmal: bleibt so hoch.
        var tall = new Rectangle(200, 20, 900, 970);
        Assert.Equal(tall, SizeCalculator.KeepClear(tall, Station, 0.94, 900.0 / 970, keepPosition: false));
    }

    [Fact]
    public void KeepClear_HeightCutByTheApp_GetsItsShapeBack()
    {
        // 1300 × 1300 gewünscht, auf 1032 gekürzt: lieber im Ganzen kleiner als von oben bis unten.
        var frame = SizeCalculator.KeepClear(new Rectangle(300, 0, 1300, 1032), Station, 0.6, 1.0, keepPosition: false);
        Assert.InRange(frame.Height, 860, 878);
        Assert.InRange(frame.Width - frame.Height, -1, 1);
    }

    /// <summary>Egal welche Größe, Form und Monitore: Das Ergebnis steht nie fast bildschirmfüllend und ragt nie hinaus.</summary>
    [Fact]
    public void KeepClear_NeverFills_ForAnySize()
    {
        Rectangle[] screens = [Station, Half, new(0, 0, 1920, 1552), new(0, 0, 2880, 1716), new(0, 0, 3440, 1392)];
        foreach (var work in screens)
            for (int w = 10; w <= 100; w += 5)
                for (int h = 10; h <= 100; h += 5)
                    foreach (double oldShare in new[] { 0, 0.5, 0.9, 1.0 })
                    {
                        var frame = new Rectangle(work.Left, work.Top, work.Width * w / 100, work.Height * h / 100);
                        var clear = SizeCalculator.KeepClear(frame, work, oldShare, null, keepPosition: false);
                        Assert.False(WindowTracker.NearlyFills(clear, work), $"{w} % × {h} % auf {work}: {clear}");
                        Assert.True(work.Contains(clear), $"{w} % × {h} % auf {work}: {clear}");
                        Assert.Equal(clear, SizeCalculator.KeepClear(clear, work, oldShare, null, keepPosition: false));
                    }
    }

    private static MonitorDescriptor Screen(string key, Rectangle work) =>
        new(IntPtr.Zero, @"\\.\DISPLAY1", key, key, key, work with { Height = work.Height + 48 }, work, true, 1.0, key);

    [Fact]
    public void ShrunkWindow_KeepsItsRealSizeForTheWayBack()
    {
        var big = Screen("S:A", new Rectangle(0, 0, 1720, 1392));
        var small = Screen("S:B", Station);
        var own = new Rectangle(80, 100, 1538, 840);
        var tw = new WindowTracker.TrackedWindow { Identity = "outlook.exe|x", FirstSeen = DateTime.MinValue };
        tw.Record(big, own);
        var wanted = WindowTracker.MonitorChange.Of(tw);

        // auf dem kleineren Monitor verkleinert: gemerkt bleibt die eigentliche Größe
        var shrunk = new Rectangle(150, 80, 1605, 877);
        tw.Record(small, shrunk, free: true);
        tw.KeepWanted(wanted, shrunk.Size);
        Assert.Equal(own, WindowTracker.Basis(tw, tw.Free).OldFrame);
        Assert.Equal(own, tw.Free!.Value.OldFrame);

        // nur verschoben: gilt weiter
        tw.Record(small, shrunk with { X = 10 });
        Assert.Equal(own, WindowTracker.Basis(tw, tw.Free).OldFrame);

        // vom Benutzer anders gezogen: die neue Größe zählt
        var drawn = new Rectangle(10, 80, 1100, 700);
        tw.Record(small, drawn, free: true);
        Assert.Equal(drawn, WindowTracker.Basis(tw, tw.Free).OldFrame);
        Assert.Equal(drawn, tw.Free!.Value.OldFrame);
    }

    /// <summary>Wirkliche Größen: hin auf einen kleineren Monitor (dort deutlich frei) und zurück – genau die alte Größe.</summary>
    [Theory]
    [InlineData(1538, 840)]
    [InlineData(1400, 1100)]
    [InlineData(1099, 797)]
    [InlineData(1450, 700)]
    [InlineData(900, 1180)]
    public void RoundTripToSmallerMonitor_GivesBackTheOldSize(int w, int h)
    {
        var big = Screen("S:A", new Rectangle(0, 0, 1720, 1392));
        var small = Screen("S:B", Station);
        var tracker = new WindowTracker(new MonitorManager(), new LSMDisplayResizer.Settings.AppSettings());
        var own = new Rectangle(80, 100, w, h);
        var tw = new WindowTracker.TrackedWindow { Identity = "outlook.exe|x", FirstSeen = DateTime.MinValue };
        tw.Record(big, own);
        for (int i = 0; i < 5; i++)
        {
            foreach (var target in new[] { small, big })
            {
                var from = WindowTracker.Basis(tw, tw.Free);
                var (frame, wanted) = tracker.FreeFrame(from, target, tw.Frame, keepPosition: false, from.IntendedAspect);
                Assert.False(WindowTracker.NearlyFills(frame, target.WorkArea), $"{target.Key}: {frame}");
                Assert.InRange((double)frame.Width / frame.Height, (double)w / h * 0.99, (double)w / h * 1.01);
                tw.Record(target, frame, free: true);
                tw.KeepAspect(from.IntendedAspect, frame.Size);
                tw.KeepWanted(wanted, frame.Size);
            }
            Assert.InRange(tw.Frame.Width, w - 1, w + 1);
            Assert.InRange(tw.Frame.Height, h - 1, h + 1);
        }
    }

    [Fact]
    public void Dialog_WithoutMaximizeButton_MayBeLarge()
    {
        Assert.True(WindowTracker.IsQuasiMaximized(new Size(1700, 900), Station));
        Assert.False(WindowTracker.IsQuasiMaximized(new Size(1700, 900), Station, canMaximize: false));
        Assert.True(WindowTracker.IsQuasiMaximized(new Size(1915, 1000), Station, canMaximize: false));
    }
}
