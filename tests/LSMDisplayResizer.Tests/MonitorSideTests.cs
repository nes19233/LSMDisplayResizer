using LSMDisplayResizer.Tracking;

namespace LSMDisplayResizer.Tests;

/// <summary>
/// Vom geteilten breiten Monitor an die Zwei-Monitor-Station: der linke Bereich wird zum linken, der rechte zum rechten
/// Monitor – egal, auf welchen Monitor Windows das Fenster gelegt hat.
/// </summary>
public class MonitorSideTests
{
    // Zwei PLX2783H nebeneinander, Hauptmonitor links.
    private static readonly IReadOnlyList<Rectangle> Station = [new(0, 0, 1920, 1080), new(1920, 0, 1920, 1080)];

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public void Station_SameSide(int part, int expected) => Assert.Equal(expected, WindowTracker.SideOf(Station, part));

    [Fact]
    public void HauptmonitorRechts_SameSide()
    {
        IReadOnlyList<Rectangle> screens = [new(0, 0, 1920, 1080), new(-1920, 0, 1920, 1080)];
        Assert.Equal(1, WindowTracker.SideOf(screens, 1));
        Assert.Equal(0, WindowTracker.SideOf(screens, 2));
    }

    [Fact]
    public void Uebereinander_KeineSeite() =>
        Assert.Null(WindowTracker.SideOf([new Rectangle(0, 0, 1920, 1080), new Rectangle(0, -1080, 1920, 1080)], 2));

    [Fact]
    public void EinMonitor_KeineSeite() => Assert.Null(WindowTracker.SideOf([new Rectangle(0, 0, 2880, 1800)], 1));
}
