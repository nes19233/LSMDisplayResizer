using LSMDisplayResizer.Tracking;

namespace LSMDisplayResizer.Tests;

/// <summary>
/// Programme, die angedockt oder maximiert geschlossen wurden, gehen oft als normales Fenster in genau dieser Größe wieder
/// auf (Outlook, Acrobat). Für den Benutzer sind sie angedockt – beim Herausziehen und beim Wiederöffnen muss die App sie
/// auch so behandeln.
/// </summary>
public class QuasiDockTests
{
    // Dell U3425WE geteilt: rechter Bereich 1720 × 1392.
    private static readonly Rectangle RightArea = new(1720, 0, 1720, 1392);

    [Theory]
    [InlineData(1720, 0, 1720, 1385, true)]   // Outlook/Acrobat: mit der Bereichsgröße aufgegangen
    [InlineData(1713, 0, 1734, 1399, true)]   // mit unsichtbarem Rahmen etwas größer
    [InlineData(1800, 50, 1500, 1200, false)] // großes, aber freies Fenster (87 % × 86 %)
    [InlineData(1720, 0, 1720, 1100, false)]  // volle Breite, aber nicht die Höhe
    [InlineData(0, 0, 3440, 1392, false)]     // über beide Bereiche: füllt den Bereich nicht, sondern ist viel breiter
    public void FillsArea(int x, int y, int w, int h, bool expected) =>
        Assert.Equal(expected, WindowTracker.FillsArea(new Rectangle(x, y, w, h), RightArea));

    [Theory]
    [InlineData(1914, 1549, 1920, 1600, true)]  // Notepad++: auf dem U3824DW angedockt, so auf dem Laptop aufgegangen
    [InlineData(1920, 1440, 1920, 1600, true)]  // 90 % der Höhe (Taskleiste)
    [InlineData(1600, 1549, 1920, 1600, false)] // andere Breite
    [InlineData(1914, 1200, 1920, 1600, false)] // deutlich niedriger
    [InlineData(1914, 1549, 0, 0, false)]       // Monitor unbekannt
    public void MatchesZoneOnBounds(int w, int h, int zw, int zh, bool expected) =>
        Assert.Equal(expected, WindowTracker.MatchesZoneOnBounds(new Size(w, h), new Size(zw, zh)));
}
