using LSMDisplayResizer.Monitors;
using LSMDisplayResizer.Resizing;
using LSMDisplayResizer.Tracking;

namespace LSMDisplayResizer.Tests;

/// <summary>
/// Angedockte Fenster liegen aufs Pixel genau: Schon wenige Pixel Abweichung ergeben in der Mitte eines geteilten Monitors
/// eine Überlappung. Weicht ein Programm davon ab, rückt die App es gerade – aber nie endlos.
/// </summary>
public class ExactDockTests
{
    // Dell U3425WE, 50 : 50 geteilt
    private static readonly Rectangle Screen = new(0, 0, 3440, 1392);
    private static readonly Rectangle Left = new(0, 0, 1720, 1392);
    private static readonly Rectangle Right = new(1720, 0, 1720, 1392);
    private static readonly DateTime Now = new(2026, 12, 26, 20, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(0, 0, 1722, 1393, 0)]     // Chrome am 26.12.: 2 Pixel über die Mitte, 1 Pixel zu hoch
    [InlineData(1720, 0, 1725, 1394, 1)]  // rechts, ragt über den Bildschirmrand
    [InlineData(1718, 0, 1722, 1392, 1)]  // rechts, ragt über die Mitte
    [InlineData(1, 0, 1719, 1392, 0)]     // ein Pixel Lücke am Rand
    [InlineData(0, 0, 1720, 1392, 0)]     // genau richtig
    [InlineData(0, 0, 1740, 1392, 0)]     // etwas zu breit
    [InlineData(0, 0, 1720, 1300, 0)]     // unten etwas frei
    [InlineData(1820, 60, 1550, 1250, 1)] // rundum nur ein schmaler Rand
    [InlineData(300, 100, 1200, 900, -1)] // freies Fenster
    [InlineData(860, 0, 1720, 1392, -1)]  // so groß wie ein Bereich, liegt aber quer über der Mitte
    [InlineData(0, 0, 2100, 1392, -1)]    // deutlich breiter als der Bereich
    [InlineData(0, 0, 3440, 1392, -1)]    // über beide Bereiche
    public void FillIndex(int x, int y, int w, int h, int expected) =>
        Assert.Equal(expected, WindowTracker.FillIndex(new Rectangle(x, y, w, h), [Left, Right]));

    [Fact]
    public void SlightlyOff_IsAnyPixelUpToTheTolerance()
    {
        Assert.False(WindowTracker.IsSlightlyOff(Left, Left, 32));
        Assert.True(WindowTracker.IsSlightlyOff(new Rectangle(0, 0, 1721, 1392), Left, 32));
        Assert.True(WindowTracker.IsSlightlyOff(new Rectangle(0, 0, 1752, 1392), Left, 32));
        Assert.False(WindowTracker.IsSlightlyOff(new Rectangle(0, 0, 1753, 1392), Left, 32));
    }

    [Theory]
    [InlineData(3440, 50)]
    [InlineData(3840, 50)]
    [InlineData(3441, 50)]
    [InlineData(3440, 33.3)]
    [InlineData(2560, 60)]
    public void Areas_TouchWithoutOverlapOrGap(int width, double percent)
    {
        var monitor = new MonitorDescriptor(IntPtr.Zero, @"\\.\DISPLAY1", "x", "DEL1", "DELL", new Rectangle(0, 0, width, 1440),
            new Rectangle(0, 0, width, 1392), true, StableKey: "S:X");
        var parts = MonitorSplit.Parts(monitor, percent);
        var (left, right) = (DockZone.Full.On(parts[0].WorkArea), DockZone.Full.On(parts[1].WorkArea));
        Assert.Equal(0, left.Left);
        Assert.Equal(left.Right, right.Left);
        Assert.Equal(width, right.Right);
    }

    [Fact]
    public void OwnSize_StaysFlushWithTheOuterEdge()
    {
        // Mindestbreite 1800: links am linken, rechts am rechten Bildschirmrand
        Assert.Equal(new Rectangle(0, 0, 1800, 1392), WindowMover.Flush(Left, new Size(1800, 1392), Screen));
        Assert.Equal(new Rectangle(1640, 0, 1800, 1392), WindowMover.Flush(Right, new Size(1800, 1392), Screen));
        // Konsole: nur ganze Zeichen, etwas kleiner
        Assert.Equal(new Rectangle(1726, 0, 1714, 1384), WindowMover.Flush(Right, new Size(1714, 1384), Screen));
        // rechtes unteres Viertel: unten rechts
        Assert.Equal(new Rectangle(1640, 692, 1800, 700),
            WindowMover.Flush(new Rectangle(1720, 696, 1720, 696), new Size(1800, 700), Screen));
        // ganzer Bildschirm und breiter als der Bildschirm: links oben beginnen
        Assert.Equal(new Rectangle(0, 0, 3430, 1384), WindowMover.Flush(Screen, new Size(3430, 1384), Screen));
        Assert.Equal(0, WindowMover.Flush(Right, new Size(4000, 1392), Screen).Left);
    }

    [Fact]
    public void Straighten_GivesUpAfterThreeTimes_AndTriesAgainLater()
    {
        var tw = new WindowTracker.TrackedWindow();
        var off = new Rectangle(0, 0, 1722, 1393);
        for (int i = 0; i < 3; i++)
        {
            Assert.True(tw.MayStraighten(Left, off, Now.AddSeconds(i)));
            tw.NoteStraightened(Now.AddSeconds(i));
            tw.NoteDocked(Left, Left); // angenommen – das Programm ändert es danach wieder
        }
        Assert.False(tw.MayStraighten(Left, off, Now.AddSeconds(5)));
        Assert.False(tw.MayStraighten(Left, off, Now.AddMinutes(4)));
        Assert.True(tw.MayStraighten(Left, off, Now.AddMinutes(6)));
    }

    [Fact]
    public void Straighten_NowAndThen_IsNeverLimited()
    {
        // Chrome wächst z. B. bei jedem Wiederherstellen ein wenig – das ist kein Kampf, sondern jedes Mal zu korrigieren.
        var tw = new WindowTracker.TrackedWindow();
        for (int i = 0; i < 20; i++)
        {
            var at = Now.AddSeconds(i * 15);
            Assert.True(tw.MayStraighten(Left, new Rectangle(0, 0, 1722, 1393), at));
            tw.NoteStraightened(at);
            tw.NoteDocked(Left, Left);
        }
    }

    [Fact]
    public void Refusal_IsAcceptedAfterTheSecondTry()
    {
        var tw = new WindowTracker.TrackedWindow();
        var own = new Rectangle(0, 0, 1731, 1392);
        tw.NoteDocked(Left, own);
        Assert.False(tw.Refuses(Left, own)); // einmal kann Zufall sein
        tw.NoteDocked(Left, own);
        Assert.True(tw.Refuses(Left, own));
        Assert.False(tw.MayStraighten(Left, own, Now));
        // andere Lage oder anderer Platz (z. B. auf einem anderen Monitor): wieder versuchen
        Assert.True(tw.MayStraighten(Left, new Rectangle(0, 0, 1740, 1392), Now));
        Assert.True(tw.MayStraighten(Right, own, Now));
        // einmal genau angenommen: vergessen
        tw.NoteDocked(Left, Left);
        Assert.False(tw.Refuses(Left, own));
    }

    /// <summary>
    /// Mit einem echten Fenster (außerhalb des sichtbaren Bildschirms; Tool-Fenster, damit eine laufende App es ignoriert).
    /// </summary>
    [Fact]
    public void Dock_SetsRealWindowToThePixel()
    {
        OnSta(() =>
        {
            using var form = Window(new Size(200, 150));
            var target = new Rectangle(-9000, -9000, 641, 483);
            // Von wenigen Pixeln daneben genau an den Platz
            foreach (var frame in new[] { new Rectangle(-9000, -9000, 643, 484), target })
            {
                var result = WindowMover.Dock(form.Handle, frame, Screen);
                Assert.Equal(MoveOutcome.Ok, result.Outcome);
                Assert.Equal(frame, result.ActualFrame);
            }
        });
    }

    [Fact]
    public void Dock_WindowWithMinimumSize_StaysAtTheRightEdge()
    {
        OnSta(() =>
        {
            using var form = Window(new Size(700, 500));
            var screen = new Rectangle(-10000, -9000, 1000, 600);
            var target = new Rectangle(-9500, -9000, 500, 600);
            for (int i = 0; i < 2; i++) // beim zweiten Mal hat das Setzen gar keine Wirkung mehr
            {
                var frame = WindowMover.Dock(form.Handle, target, screen).ActualFrame;
                Assert.True(frame.Width > 600, $"Mindestbreite nicht wirksam: {frame}");
                Assert.Equal(screen.Right, frame.Right);
                Assert.Equal(screen.Top, frame.Top);
            }
        });
    }

    [Fact]
    public void Dock_ClosedWindow_IsReportedAsGone()
    {
        OnSta(() =>
        {
            var form = Window(new Size(200, 150));
            var handle = form.Handle;
            form.Dispose();
            Assert.Equal(MoveOutcome.Gone, WindowMover.Dock(handle, Left, Screen).Outcome);
        });
    }

    private sealed class HiddenForm : Form
    {
        protected override bool ShowWithoutActivation => true;
    }

    private static Form Window(Size minimum)
    {
        var form = new HiddenForm
        {
            FormBorderStyle = FormBorderStyle.SizableToolWindow, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(-9000, -9000, 720, 520), MinimumSize = minimum,
        };
        form.Show();
        return form;
    }

    private static void OnSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }
}
