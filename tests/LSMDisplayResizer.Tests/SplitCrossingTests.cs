using LSMDisplayResizer.Tracking;

namespace LSMDisplayResizer.Tests;

/// <summary>
/// Neu geöffnetes Fenster über der Teilung eines breiten Monitors (z. B. Excel mit der in der Mappe gespeicherten
/// Fenstergröße vom Laptop).
/// </summary>
public class SplitCrossingTests
{
    // Dell U3824DW geteilt: zwei Bereiche 1920 × 1552.
    private static readonly IReadOnlyList<Rectangle> Areas = [new(0, 0, 1920, 1552), new(1920, 0, 1920, 1552)];

    [Theory]
    [InlineData(241, 234, 2866, 1129, true)]   // Excel mit 2866 × 1129 vom Laptop: liegt in beiden Bereichen
    [InlineData(1500, 200, 1000, 700, true)]   // mittig über der Teilung
    [InlineData(100, 100, 1500, 900, false)]   // ganz im linken Bereich
    [InlineData(1000, 100, 1000, 900, false)]  // ragt nur knapp (80 px) in den rechten Bereich
    [InlineData(2000, 100, 1500, 900, false)]  // ganz im rechten Bereich
    public void CrossesSplit(int x, int y, int w, int h, bool expected) =>
        Assert.Equal(expected, WindowTracker.CrossesSplit(new Rectangle(x, y, w, h), Areas));

    [Fact]
    public void NotSplit_NeverCrosses() =>
        Assert.False(WindowTracker.CrossesSplit(new Rectangle(0, 0, 3000, 1000), [new Rectangle(0, 0, 3840, 1552)]));
}
