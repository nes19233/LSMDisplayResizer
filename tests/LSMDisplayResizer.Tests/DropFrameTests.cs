using System.Drawing;
using LSMDisplayResizer.Tracking;

namespace LSMDisplayResizer.Tests;

/// <summary>
/// Mit der Maus losgelassene Fenster bleiben, wo der Benutzer sie losgelassen hat – auch über den Teiler eines geteilten
/// breiten Monitors hinweg. Nur die Größe ändert sich.
/// </summary>
public class DropFrameTests
{
    private static readonly Rectangle Whole = new(0, 0, 3440, 1392);

    [Fact]
    public void OverDivider_StaysWhereDropped()
    {
        // Fenster ragt über den Teiler (1720); Mauszeiger rechts vom Teiler auf der Titelleiste, größter Teil links.
        var dropped = new Rectangle(900, 200, 1000, 800);
        var frame = WindowTracker.DropFrame(dropped, new Size(1000, 800), new Point(1800, 210), Whole);
        Assert.Equal(dropped, frame); // früher in die rechte Hälfte geschoben
    }

    [Fact]
    public void NewSize_CursorKeepsRelativePositionOnTitleBar()
    {
        var dropped = new Rectangle(1000, 100, 2000, 1000);
        // Mauszeiger bei 25 % der Breite → bleibt bei 25 % der neuen Breite.
        var frame = WindowTracker.DropFrame(dropped, new Size(1000, 700), new Point(1500, 110), Whole);
        Assert.Equal(new Rectangle(1250, 100, 1000, 700), frame);
    }

    [Fact]
    public void CursorOutsideWindow_KeepsLeftEdge()
    {
        var frame = WindowTracker.DropFrame(new Rectangle(400, 100, 1200, 900), new Size(800, 600), new Point(3000, 50), Whole);
        Assert.Equal(new Rectangle(400, 100, 800, 600), frame);
    }

    [Fact]
    public void BeyondScreenEdge_PulledBackOntoMonitorOnly()
    {
        var frame = WindowTracker.DropFrame(new Rectangle(3000, 900, 1000, 800), new Size(1000, 800), null, Whole);
        Assert.Equal(new Rectangle(2440, 592, 1000, 800), frame);
    }
}
