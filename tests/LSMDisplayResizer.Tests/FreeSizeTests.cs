using LSMDisplayResizer.Monitors;
using LSMDisplayResizer.Tracking;

namespace LSMDisplayResizer.Tests;

/// <summary>
/// Vorlage für jede Umrechnung ist nur die letzte wirklich freie Größe eines Fensters – nie eine, mit der es maximiert,
/// angedockt oder bildschirmfüllend war, und beim Hauptfenster nie die eines anderen Fensters des Programms.
/// </summary>
public class FreeSizeTests
{
    private const string Outlook = "outlook.exe|rctrl_renwnd32";
    private static readonly DateTime Now = new(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(1906, 1025, 1920, 1032, true)]   // Outlook an der Station: füllt den Monitor, ohne maximiert zu sein
    [InlineData(2859, 1538, 2880, 1716, true)]   // dto. auf dem Laptop: 99 % breit, 90 % hoch
    [InlineData(1920, 1552, 1920, 1552, true)]   // ganzer Bereich des Dell
    [InlineData(1700, 1400, 1920, 1552, true)]   // 89 % × 90 %: nicht deutlich frei
    [InlineData(1644, 823, 1920, 1032, false)]   // VS Code, 86 % × 80 %: oben und unten deutlich Rand
    [InlineData(1920, 1000, 1920, 1552, false)]  // volle Breite, nicht die Höhe
    [InlineData(1099, 797, 1920, 1552, false)]
    public void QuasiMaximized(int w, int h, int workW, int workH, bool expected) =>
        Assert.Equal(expected, WindowTracker.IsQuasiMaximized(new Size(w, h), new Rectangle(0, 0, workW, workH)));

    [Theory]
    [InlineData("Posteingang - max@firma.de - Outlook", "Outlook")]
    [InlineData("AW: Angebot 2026-1127 - Nachricht (HTML) ", "Nachricht (HTML)")]
    [InlineData("Downloads – Datei-Explorer", "Datei-Explorer")]
    [InlineData("Neuer Tab - Google Chrome", "Google Chrome")]
    [InlineData("Claude", "")]
    [InlineData("Kalender - max@firma.de", "")]  // Adresse, keine Art
    [InlineData("", "")]
    public void TitleKind(string title, string expected) => Assert.Equal(expected, WindowTracker.TitleKind(title));

    [Theory]
    [InlineData("Outlook", Outlook, true)]
    [InlineData("Google Chrome", "chrome.exe|Chrome_WidgetWin_1", true)]
    [InlineData("Nachricht (HTML)", Outlook, false)]
    [InlineData("", Outlook, false)]
    public void ProgramKind(string kind, string identity, bool expected) =>
        Assert.Equal(expected, WindowTracker.IsProgramKind(kind, identity));

    [Fact]
    public void MainWindow_NeverGetsSizeOfMailWindow()
    {
        // Eine Mail wurde zuletzt geschlossen – das Hauptfenster bekommt trotzdem seine eigene freie Größe.
        (string?, DateTime)[] both = [("Outlook", Now.AddDays(-3)), ("Nachricht (HTML)", Now)];
        Assert.Equal(0, WindowTracker.PickFree(both, "Outlook", Outlook));
        Assert.Equal(1, WindowTracker.PickFree(both, "Nachricht (HTML)", Outlook));

        // Keine eigene bekannt: lieber keine (übliche Größe) als die der Mail.
        Assert.Equal(-1, WindowTracker.PickFree([("Nachricht (HTML)", Now)], "Outlook", Outlook));
    }

    [Fact]
    public void OtherWindows_FallBackToNewestSize()
    {
        // Programm mit wechselnden Titeln: wie bisher die jüngste Größe.
        (string?, DateTime)[] sizes = [("Kunde A", Now.AddHours(-2)), ("Kunde B", Now.AddHours(-1))];
        Assert.Equal(1, WindowTracker.PickFree(sizes, "Kunde C", "wawi.exe|Main"));
        Assert.Equal(-1, WindowTracker.PickFree([], "Kunde C", "wawi.exe|Main"));
    }

    [Fact]
    public void SizeFromOlderFile_CountsUntilOwnSizeIsKnown()
    {
        Assert.Equal(0, WindowTracker.PickFree([(null, Now)], "Outlook", Outlook));
        Assert.Equal(1, WindowTracker.PickFree([(null, Now), ("Outlook", Now.AddDays(-1))], "Outlook", Outlook));
    }

    [Fact]
    public void Store_KeepsFreeSizes_AndReadsOlderFiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), "LSMDisplayResizer.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            string file = Path.Combine(dir, "windows.json");
            var entry = new StoredWindow(Outlook, "S:IVM:1", "PLX2783H", new StoredRect(7, 0, 1906, 1025), new StoredRect(0, 0, 1920, 1032),
                1.0, null, [], Now, null, false,
                [new StoredFreeSize("Outlook", new StoredRect(50, 50, 1251, 734), new StoredRect(0, 0, 1720, 1392), 1.0, 1.7, false, Now)]);
            Assert.True(new WindowMemoryStore(file).Save([entry], Now));

            var loaded = Assert.Single(new WindowMemoryStore(file).Load(Now));
            Assert.Equal(entry.FreeSizes, loaded.FreeSizes);
            Assert.True(Assert.Single(loaded.FreeSizes!).IsValid);
            Assert.DoesNotContain("isValid", File.ReadAllText(file));

            // Datei einer älteren Version: ohne freie Größen, der Rest bleibt lesbar.
            Assert.True(new WindowMemoryStore(file).Save([entry with { FreeSizes = null }], Now));
            Assert.Null(Assert.Single(new WindowMemoryStore(file).Load(Now)).FreeSizes);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    // --- Was gilt als letzte freie Größe? ---

    private static readonly MonitorDescriptor Dell = Screen("S:DEL:D6HQZR3", 3840, 1600, 48, 1.0);
    private static readonly MonitorDescriptor Right = MonitorSplit.Parts(Dell, 50)[1];
    private static readonly MonitorDescriptor Laptop = Screen("M:LEN414D", 2880, 1800, 84, 1.75);
    private static readonly MonitorDescriptor Station = Screen("S:IVM:1155891524190", 1920, 1080, 48, 1.0);
    private static readonly Rectangle Own = new(2074, 327, 1644, 897);

    private static MonitorDescriptor Screen(string key, int width, int height, int taskbar, double scale) =>
        new(IntPtr.Zero, @"\\.\DISPLAY1", key, key, key, new Rectangle(0, 0, width, height),
            new Rectangle(0, 0, width, height - taskbar), true, scale, key);

    private static WindowTracker.TrackedWindow Window() => new() { Identity = Outlook, FirstSeen = DateTime.MinValue };

    [Fact]
    public void Free_SurvivesDockingAndMaximizing()
    {
        var tw = Window();
        tw.Record(Right, Own);
        tw.SetDock(Right, DockZone.Full, Right.WorkArea, appDocked: true);
        tw.Record(Right, Right.WorkArea);                       // angedockte Größe als normales Fenster gemeldet
        tw.Record(Station, new Rectangle(7, 0, 1906, 1025));    // bildschirmfüllend, nicht maximiert
        tw.Record(Station, null);                               // maximiert

        Assert.Equal(Own, tw.Free!.Value.OldFrame);
        Assert.False(tw.FrameIsFree);
        Assert.Equal(Own, WindowTracker.Basis(tw, tw.Free).OldFrame);
    }

    [Fact]
    public void FilledWindow_IsRecognizedAsFilled()
    {
        var tw = Window();
        tw.Record(Station, new Rectangle(7, 0, 1906, 1025));
        Assert.Null(tw.Free);
        Assert.True(WindowTracker.IsQuasiMaximized(tw));
        tw.Record(Station, new Rectangle(100, 100, 1200, 800));
        Assert.False(WindowTracker.IsQuasiMaximized(tw));
    }

    [Theory]
    [InlineData(1920, 1552)]  // gleiche Pixel auf dem Laptop: nur 67 % × 90 %
    [InlineData(1097, 887)]   // von Windows auf 1/1,75 umgerechnet
    public void DockedSizeLeftOver_IsNeverFree(int w, int h)
    {
        var from = w == 1097 ? Laptop : Right;
        var to = w == 1097 ? Station : Laptop;
        var tw = Window();
        tw.Record(Right, Own);
        tw.SetDock(from, DockZone.Full, new Rectangle(0, 0, 1920, 1552), appDocked: true);
        tw.Record(to, new Rectangle(50, 50, w, h));

        Assert.Equal(Own, tw.Free!.Value.OldFrame);
        Assert.Equal(Own, WindowTracker.Basis(tw, tw.Free).OldFrame);
    }

    [Fact]
    public void SizeDrawnByUser_IsFree_UnlessItFillsTheScreen()
    {
        var tw = Window();
        tw.Record(Right, new Rectangle(1950, 40, 1600, 1200), free: true); // 83 % × 77 %, von Hand gezogen
        Assert.Equal(1600, tw.Free!.Value.OldFrame.Width);
        tw.Record(Right, new Rectangle(1950, 40, 1700, 1400), free: true); // 89 % × 90 %: nicht mehr deutlich frei
        tw.Record(Right, new Rectangle(1920, 0, 1915, 1545), free: true);  // ganz aufgezogen
        Assert.Equal(1600, tw.Free!.Value.OldFrame.Width);
    }

    [Fact]
    public void SizeChosenByProgram_DoesNotReplaceFreeSize()
    {
        var tw = Window();
        tw.Record(Right, Own);
        tw.Record(Laptop, new Rectangle(0, 0, 1769, 1247), free: false);
        Assert.Equal(Own, tw.Free!.Value.OldFrame);
        Assert.False(tw.FrameIsFree);
    }

    [Fact]
    public void FreeSize_KeepsShapeWhenHeightWasCut()
    {
        // 1100 × 900 auf einen niedrigen Bildschirm umgerechnet, Höhe gekürzt: gemerkt bleibt die ursprüngliche Form.
        var tw = Window();
        tw.Record(Station, new Rectangle(0, 0, 1400, 1032), free: true);
        tw.KeepAspect(1100.0 / 900, new Size(1400, 1032));
        Assert.Equal(1100.0 / 900, tw.Free!.Value.IntendedAspect, 6);
        Assert.True(tw.Free!.Value.IsFree);
    }

    [Fact]
    public void SizeSeenOnlyWhileOpening_IsDropped()
    {
        var tw = new WindowTracker.TrackedWindow { Identity = Outlook, FirstSeen = DateTime.UtcNow };
        tw.Record(Right, new Rectangle(2000, 100, 800, 600)); // Zwischengröße beim Öffnen
        Assert.True(tw.FreeIsProvisional);
        tw.Record(Right, Right.WorkArea);
        Assert.Null(tw.Free);
    }

    [Fact]
    public void ReopenedWindow_UsesRememberedFreeSize_NotTheClosedFrame()
    {
        var mail = Window();
        mail.Record(Right, new Rectangle(2000, 100, 1099, 797));
        var closed = WindowTracker.ClosedWindow.Of(mail, Now);
        var main = Window();
        var own = new WindowTracker.MonitorChange("Dell", Right.WorkArea, Own, 1.0, IsFree: true);
        main.UseNormalFrom(closed, own);
        main.WasNormal = false; // gleich darauf angedockt
        Assert.Equal(Own, WindowTracker.Basis(main, main.Free).OldFrame);
    }

    [Fact]
    public void StoredFreeSize_RejectsBrokenEntries()
    {
        var work = new StoredRect(0, 0, 1920, 1032);
        Assert.False(new StoredFreeSize("x", null!, work, 1.0, null, false, Now).IsValid);
        Assert.False(new StoredFreeSize("x", new StoredRect(0, 0, 0, 500), work, 1.0, null, false, Now).IsValid);
        Assert.False(new StoredFreeSize("x", new StoredRect(0, 0, 900, 500), work, 0, null, false, Now).IsValid);
        Assert.False(new StoredFreeSize("x", new StoredRect(0, 0, 900, 500), work, 1.0, double.NaN, false, Now).IsValid);
    }
}
