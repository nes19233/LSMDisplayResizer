using LSMDisplayResizer.Tracking;
using LSMDisplayResizer.Resizing;

namespace LSMDisplayResizer.Tests;

/// <summary>
/// Aus einem Browser herausgezogener Tab: Das neue Fenster übernimmt die Größe des Fensters, aus dem er kommt. War das
/// angedockt oder (fast) maximiert, bekommt der Tab eine freie Größe.
/// </summary>
public class TearOffTests
{
    // Dell U3824DW geteilt: Bereich 1920 × 1552, ganzer Monitor 3840 × 1552; Laptop 2880 × 1716.
    private static readonly Rectangle Area = new(0, 0, 1920, 1552);
    private static readonly Rectangle Whole = new(0, 0, 3840, 1552);
    private static readonly Rectangle Laptop = new(0, 0, 2880, 1716);

    [Theory]
    [InlineData(1920, 1552, true)]   // füllt den Bereich (angedockt bzw. von der App maximiert)
    [InlineData(1700, 1400, true)]   // quasi maximiert
    [InlineData(960, 1552, true)]    // linke Hälfte eines Bereichs, volle Höhe
    [InlineData(3840, 1552, true)]   // über den ganzen breiten Monitor
    [InlineData(1200, 900, false)]   // normales Fenster
    [InlineData(1920, 1000, false)]  // breit, aber nicht hoch
    public void ArrangedSize_OnSplitMonitor(int w, int h, bool expected) =>
        Assert.Equal(expected, WindowTracker.IsArrangedSize(new Size(w, h), Area, Whole, null));

    [Fact]
    public void ArrangedSize_MatchesDockedSource()
    {
        // Viertel angedockt: weder hoch noch groß genug, aber genau so groß wie das angedockte Quellfenster.
        var quarter = new Size(1440, 858);
        Assert.True(WindowTracker.IsArrangedSize(new Size(1444, 855), Laptop, Laptop, quarter));
        Assert.False(WindowTracker.IsArrangedSize(new Size(1444, 855), Laptop, Laptop, null));
        Assert.False(WindowTracker.IsArrangedSize(new Size(1200, 800), Laptop, Laptop, quarter));
    }

    [Fact]
    public void DefaultFreeFrame_IsCentered16By10()
    {
        var frame = WindowTracker.DefaultFreeFrame(new Rectangle(100, 0, 2880, 1716));
        Assert.Equal(new Rectangle(676, 318, 1728, 1080), frame);
        Assert.False(WindowTracker.IsArrangedSize(frame.Size, Laptop, Laptop, null));
    }

    [Theory]
    [InlineData(1920, 1552, 1152, 720)]  // halber breiter Monitor: nicht fast quadratisch wie der Bereich
    [InlineData(1920, 1032, 1152, 720)]  // Full HD
    [InlineData(1920, 700, 840, 525)]    // sehr niedrig: durch 75 % der Höhe begrenzt
    [InlineData(1080, 1872, 972, 608)]   // hochkant
    public void DefaultFreeFrame_KeepsWindowShapeNotScreenShape(int workW, int workH, int w, int h)
    {
        var frame = WindowTracker.DefaultFreeFrame(new Rectangle(0, 0, workW, workH));
        Assert.Equal(new Size(w, h), frame.Size);
        Assert.InRange(SizeCalculator.AspectOf(frame.Size), 1.59, 1.61);
    }

    [Theory]
    [InlineData(1920, 1032, false, false)] // Chrome mit der Größe des Bildschirms gemerkt: keine freie Größe
    [InlineData(1920, 1032, true, false)]  // dto., als „gekürzt“ gemerkt (Bereichsform des Dell): trotzdem nicht frei
    [InlineData(1283, 1032, true, true)]   // auf Full HD gekürzt, aber nur 2/3 breit: frei
    [InlineData(1283, 1032, false, false)] // volle Höhe ohne Kürzung: wie angedockt
    [InlineData(1461, 857, false, true)]   // normales freies Fenster
    public void FreeSize_IgnoresScreenSizedFrames(int w, int h, bool cut, bool expected) =>
        Assert.Equal(expected, WindowTracker.IsFreeSize(new Size(w, h), new Rectangle(0, 0, 1920, 1032), cut));

    [Fact]
    public void ScaledCutWindow_KeepsShape()
    {
        // Höhe auf Full HD gekürzt (1283 × 1032), dann von Windows auf einen Monitor mit 150 % skaliert: gleiche Form –
        // das gemerkte ursprüngliche Seitenverhältnis gilt weiter.
        double cut = SizeCalculator.AspectOf(new Size(1283, 1032));
        Assert.False(SizeCalculator.AspectDiffers(new Size(1925, 1548), cut));
        Assert.True(SizeCalculator.AspectDiffers(new Size(1500, 1032), cut)); // vom Benutzer breiter gezogen
    }

    [Theory]
    [InlineData("chrome.exe", true)]
    [InlineData("MSEDGE.EXE", true)]
    [InlineData("firefox.exe", true)]
    [InlineData("brave.exe", true)]
    [InlineData("opera.exe", true)]
    [InlineData("vivaldi.exe", true)]
    [InlineData("outlook.exe", false)]
    [InlineData("explorer.exe", false)]
    public void Browsers(string process, bool expected) => Assert.Equal(expected, WindowTracker.IsBrowser(process));
}
