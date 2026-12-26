using System.Drawing;
using LSMDisplayResizer.Interop;
using LSMDisplayResizer.Logging;
using LSMDisplayResizer.Monitors;
using LSMDisplayResizer.Resizing;
using LSMDisplayResizer.Settings;
using Microsoft.Win32;
using static LSMDisplayResizer.Interop.NativeMethods;

namespace LSMDisplayResizer.Tracking;

/// <summary>
/// Überwacht Fensterbewegungen per SetWinEventHook, merkt sich pro Fenster den letzten Monitor
/// und passt die Größe an, wenn das Fenster auf einem anderen Monitor landet. Läuft komplett auf dem UI-Thread.
/// </summary>
internal sealed class WindowTracker : IDisposable
{
    private enum Trigger
    {
        /// <summary>Bestandsaufnahme beim Start oder nach Anzeigeänderungen – nur merken.</summary>
        Snapshot,

        /// <summary>Fenster wurde eingeblendet – nur merken.</summary>
        Shown,

        /// <summary>Fenster wurde aktiviert – nur merken.</summary>
        Foreground,

        /// <summary>Position per Tastatur (Win+Umschalt+Pfeil) oder Programm geändert (entprellt).</summary>
        Location,

        /// <summary>Verschieben/Größenänderung mit der Maus beendet.</summary>
        Drag,
    }

    /// <summary>
    /// Zustand eines Fensters. Entscheidend ist der Monitor, auf dem das Fenster zuletzt im normalen
    /// Zustand (nicht maximiert/angeordnet) war: Wird es z. B. maximiert, auf einen anderen Monitor
    /// verschoben und dort wiederhergestellt, wird die gemerkte normale Größe umgerechnet.
    /// </summary>
    internal sealed class TrackedWindow
    {
        /// <summary>
        /// Monitor, auf dem <see cref="Frame"/> aufgenommen wurde – bei geteilten breiten Monitoren der Bereich (siehe
        /// <see cref="MonitorSplit"/>).
        /// </summary>
        public string MonitorId = string.Empty;
        public string MonitorName = string.Empty;

        /// <summary>Physischer Monitor zu <see cref="MonitorId"/> (bei einem Bereich der ganze Monitor).</summary>
        public string PhysicalId = string.Empty;

        /// <summary>
        /// Die freie Größe bezieht sich auf einen ganzen breiten Monitor (Fenster breiter als ein Bereich). Bleibt erhalten,
        /// wenn sie auf einen normalen Monitor (Laptop) umgerechnet wird – zurück auf dem breiten Monitor gilt wieder der
        /// ganze Monitor statt eines Bereichs (siehe <see cref="MonitorSplit.AreaFor"/>).
        /// </summary>
        public bool WholeWide;

        /// <summary>Sichtbarer Rahmen im letzten normalen Zustand (nicht maximiert/angeordnet).</summary>
        public Rectangle Frame;

        /// <summary>Arbeitsbereich des Monitors, auf dem <see cref="Frame"/> aufgenommen wurde.</summary>
        public Rectangle WorkArea;

        /// <summary>Anzeigeskalierung des Monitors, auf dem <see cref="Frame"/> aufgenommen wurde.</summary>
        public double Scale = 1.0;

        /// <summary>false, solange das Fenster nie im normalen Zustand gesehen wurde.</summary>
        public bool HasNormalFrame;

        /// <summary>
        /// Zuletzt im normalen Zustand gesehen (nicht maximiert, angeordnet oder in voller Höhe). Während einer
        /// Anzeigeänderung eingefroren: Hat erst Windows das Fenster auf volle Höhe gestaucht, wird es trotzdem angepasst.
        /// </summary>
        public bool WasNormal;

        /// <summary>Zuletzt maximiert oder minimiert gesehen – das nächste normale Erscheinen ist ein Wiederherstellen.</summary>
        public bool WasMaxOrMin;

        /// <summary>Programm und Fensterklasse ("outlook.exe|rctrl_renwnd32") – zum Wiedererkennen nach dem Schließen.</summary>
        public string Identity = string.Empty;

        public DateTime FirstSeen;
        public DateTime SuppressUntil;
        public bool InMoveSize;

        /// <summary>
        /// Ursprüngliches Seitenverhältnis (Breite ÷ Höhe), wenn die App die Höhe kürzen musste, weil der Bildschirm nicht
        /// hoch genug war. Beim nächsten Wechsel bekommt das Fenster wieder diese Form. Gilt nur, solange das Fenster die
        /// gekürzte Form hat – ändert der Benutzer die Größe, zählt die neue Form. Verschiebt Windows das Fenster auf einen
        /// Monitor mit anderer Skalierung, ändert sich nur die Größe, nicht die Form: Das gemerkte Verhältnis bleibt.
        /// </summary>
        public double? Aspect;
        private double _aspectFor;

        /// <summary>
        /// Letzte wirklich freie Größe – die einzige Vorlage beim Verkleinern, Herausziehen und als Wiederherstellungsgröße.
        /// Anders als <see cref="Frame"/> nie eine Größe, die den Bildschirm oder Bereich (fast) ausfüllt oder vom Andocken
        /// übrig ist. null = noch keine bekannt.
        /// </summary>
        public MonitorChange? Free { get; private set; }
        public DateTime FreeAt { get; private set; }

        /// <summary><see cref="Free"/> wurde an diesem Fenster selbst gesehen (nicht aus dem Gedächtnis übernommen).</summary>
        public bool FreeIsOwn { get; private set; }

        /// <summary><see cref="Frame"/> ist selbst die letzte freie Größe.</summary>
        public bool FrameIsFree { get; private set; }

        /// <summary><see cref="Frame"/> hat noch die Größe vom Ausfüllen oder Andocken, nur an einer anderen Stelle.</summary>
        public bool FrameIsLeftover { get; private set; }

        /// <summary>Größe, mit der das Fenster zuletzt einen Bereich ausfüllte oder angedockt war, und die Skalierung dort.</summary>
        private Size _filledSize;
        private double _filledScale = 1.0;

        /// <summary>
        /// Art des Fensters laut Titel (siehe <see cref="TitleKind"/>): Outlook hat für Hauptfenster und einzelne Mails dieselbe
        /// Fensterklasse – ihre freien Größen dürfen sich nicht vermischen.
        /// </summary>
        public string Kind = string.Empty;

        public void SeeTitle(WindowSnapshot snap)
        {
            if (!string.IsNullOrWhiteSpace(snap.Title)) Kind = TitleKind(snap.Title);
            CanMaximize = snap.CanMaximize;
        }

        /// <summary>Fenster mit Maximieren-Schaltfläche – Dialoge ohne werden nie zum Ausfüllen vergrößert.</summary>
        public bool CanMaximize = true;

        /// <summary>
        /// Eigentliche freie Größe, wenn die App sie auf diesem Bildschirm verkleinern musste, damit das Fenster deutlich frei
        /// steht (siehe <see cref="SizeCalculator.KeepClear"/>). Gilt, solange das Fenster die verkleinerte Größe hat – zurück
        /// auf dem alten Bildschirm bekommt es so wieder genau seine alte.
        /// </summary>
        public MonitorChange? Wanted =>
            _wanted != null && Math.Abs(Frame.Width - _wantedFor.Width) <= 8 && Math.Abs(Frame.Height - _wantedFor.Height) <= 8 ? _wanted : null;
        private MonitorChange? _wanted;
        private Size _wantedFor;

        public void KeepWanted(MonitorChange? wanted, Size actual)
        {
            (_wanted, _wantedFor) = (wanted, actual);
            if (FrameIsFree) Free = Wanted ?? MonitorChange.Of(this);
        }

        /// <summary>
        /// Die freie Größe stammt aus den ersten Augenblicken eines neuen Fensters: Programme gehen oft kurz mit einer
        /// Zwischengröße auf. Wird es gleich darauf bildschirmfüllend, zählt sie nicht.
        /// </summary>
        public bool FreeIsProvisional => FreeIsOwn && Free != null && FirstSeen != DateTime.MinValue &&
                                         FreeAt - FirstSeen < NewWindowGrace && DateTime.UtcNow - FirstSeen < ReopenWindow;

        /// <summary>Freie Größe aus dem Gedächtnis übernehmen; null = keine bekannt.</summary>
        public void UseFree(MonitorChange? free)
        {
            Free = free;
            FreeAt = default;
            FreeIsOwn = false;
            FrameIsFree = false;
        }

        /// <param name="free">true = sicher frei (vom Benutzer gezogen, aus einer freien Größe umgerechnet), false = sicher nicht,
        /// null = nach der Größe entscheiden.</param>
        private void UpdateFree(bool? free)
        {
            FrameIsLeftover = free == null && _filledSize.Width > 0 && SizeMatches(Frame.Size, _filledSize, Scale / _filledScale);
            bool isFree = free switch
            {
                true => !FillsArea(Frame, WorkArea) && !(CanMaximize && HasFillingSize(Frame.Size, WorkArea.Size)),
                false => false,
                null => !FrameIsLeftover && IsFreeSize(Frame.Size, WorkArea, cutToHeight: Aspect != null),
            };
            if (isFree)
            {
                FrameIsFree = true;
                FreeIsOwn = true;
                FreeAt = DateTime.UtcNow;
                Free = Wanted ?? MonitorChange.Of(this);
                return;
            }
            if (FreeIsProvisional) Free = null;
            FrameIsFree = false;
            if (free != true && IsQuasiMaximized(Frame.Size, WorkArea, CanMaximize)) (_filledSize, _filledScale) = (Frame.Size, Scale);
        }

        /// <summary>Gemerkte Anordnung je Monitorkonstellation (Schlüssel: Geräte-IDs aller angeschlossenen Monitore).</summary>
        public readonly Dictionary<string, LayoutEntry> Layouts = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Zuletzt gesehene Anordnung (normal, maximiert oder angedockt) – außerhalb von Anzeigeänderungen aufgenommen und
        /// damit die Ausgangsbasis danach. Minimieren ändert sie nicht.
        /// </summary>
        public LayoutEntry? Last;

        /// <summary>
        /// Angedockt (Windows-Andocken oder von der App in einen Bereich gesetzt): Bereich relativ zum Arbeitsbereich von
        /// <see cref="DockMonitorId"/>. Bleibt beim Minimieren und Maximieren erhalten – Windows meldet ein minimiertes
        /// angedocktes Fenster nicht als angedockt, stellt es aber wieder angedockt her.
        /// </summary>
        public DockZone? Dock;
        public string DockMonitorId = string.Empty;

        /// <summary>Rahmen beim Andocken.</summary>
        public Rectangle DockFrame;

        /// <summary>
        /// Von der App in einen Bereich gesetzt: Für Windows ist das ein normales Fenster, erkannt wird es an
        /// <see cref="DockFrame"/>.
        /// </summary>
        public bool AppDocked;

        /// <summary>Rahmen beim Beginn des Ziehens, wenn das Fenster da angedockt war.</summary>
        public Rectangle? DockedAtDragStart;

        /// <summary>
        /// Beim Beginn des Ziehens ein normales Fenster, aber praktisch so groß wie der Bereich bzw. Monitor – z. B. ein
        /// Programm, das mit seiner angedockten Größe aufging. Für den Benutzer ist es angedockt; Herausziehen gibt ihm eine
        /// freie Größe wie bei einem angedockten Fenster (siehe <see cref="UndockByDrag"/>).
        /// </summary>
        public bool DragFromQuasiDock;

        /// <summary>Größe, die der Benutzer zuletzt selbst am Rand gezogen hat – so ein Fenster ist nie „quasi angedockt“.</summary>
        public Size? UserSize;

        /// <summary>
        /// Bis dahin hält die App ein eben von ihr angedocktes Fenster im Bereich, falls das Programm oder Windows es gleich
        /// wieder verändert (siehe <see cref="TryKeepDock"/>); <see cref="DockGuardFixes"/> = so oft schon zurückgesetzt.
        /// </summary>
        public DateTime DockGuardUntil;
        public int DockGuardFixes;

        /// <summary>
        /// Vom Benutzer am Rand bewusst über seinen Bereich hinaus gezogen (z. B. 55 : 45): bleibt so breit, siehe
        /// <see cref="TryFillArea"/>.
        /// </summary>
        public Size? WidenedByHand;

        /// <summary>Zuletzt gewünschte Lage und die, die das Programm stattdessen angenommen hat (Mindestgröße, ganze Zeilen).</summary>
        private Rectangle _refusedTarget, _refusedFrame;
        private int _refusals;
        private int _straightened;
        private DateTime _straightenedAt;

        /// <summary>Windows hat das Andocken verweigert (Programm mit Administratorrechten) – nicht immer wieder versuchen.</summary>
        public bool DockDenied;

        /// <summary>Ergebnis des Andockens: Hat das Programm genau die gewünschte Lage angenommen?</summary>
        public void NoteDocked(Rectangle target, Rectangle actual)
        {
            DockDenied = false;
            if (actual == target) _refusals = 0;
            else if (target == _refusedTarget && actual == _refusedFrame) _refusals++;
            else (_refusedTarget, _refusedFrame, _refusals) = (target, actual, 1);
        }

        /// <summary>
        /// Das Programm nimmt <paramref name="target"/> nicht an und bleibt bei <paramref name="frame"/> – zweimal versucht,
        /// weil manche Programme beim ersten Mal noch mit einem Skalierungswechsel beschäftigt sind.
        /// </summary>
        public bool Refuses(Rectangle target, Rectangle frame) =>
            _refusals >= 2 && target == _refusedTarget && frame == _refusedFrame;

        /// <summary>
        /// Darf die App das Fenster jetzt gerade rücken? Ja, sooft es nötig ist – nur wenn das Programm es jedes Mal gleich
        /// (<see cref="StraightenFightTime"/>) wieder verändert, nach <see cref="MaxStraightenings"/> Versuchen erst nach
        /// <see cref="StraightenPause"/> wieder: Die App kämpft nie dauerhaft gegen ein Programm an.
        /// </summary>
        public bool MayStraighten(Rectangle target, Rectangle frame, DateTime now)
        {
            if (DockDenied || Refuses(target, frame)) return false;
            return _straightened < MaxStraightenings || now - _straightenedAt >= StraightenPause;
        }

        public void NoteStraightened(DateTime now)
        {
            _straightened = now - _straightenedAt < StraightenFightTime ? _straightened + 1 : 1;
            _straightenedAt = now;
        }

        /// <summary>Angedockt und über den ganzen Monitor (Vollbild) – schon protokolliert (einmal je Andocken).</summary>
        public bool FullScreenNoted;

        /// <summary>Rahmen beim Beginn des Ziehens/der Größenänderung mit der Maus.</summary>
        public Rectangle DragStartFrame;

        /// <summary>
        /// Aus einem angedockten oder (fast) maximierten Browserfenster herausgezogener Tab: freie Größe, die das neue Fenster
        /// beim Loslassen bekommt (siehe <see cref="TornOffTab"/>).
        /// </summary>
        public MonitorChange? TearOff;

        /// <summary>
        /// Der Benutzer hat das Fenster selbst frei gestellt: aus einer Anordnung gelöst (Wiederherstellen, Win+Pfeil nach
        /// unten, aus dem angedockten Bereich gezogen) oder am Rand auf eine Größe gezogen. Gilt, bis es wieder angeordnet
        /// wird (siehe <see cref="LayoutEntry.UserFree"/>).
        /// </summary>
        public bool FreeByUser;

        /// <summary>Prüfung „neu geöffnet“ ist eingeplant oder erledigt (siehe <see cref="ScheduleReopenCheck"/>).</summary>
        public bool ReopenScheduled;

        /// <summary>Wie oft die Prüfung „neu geöffnet“ für dieses Fenster schon lief.</summary>
        public int ReopenAttempts;

        public void SetDock(MonitorDescriptor area, DockZone zone, Rectangle frame, bool appDocked)
        {
            Dock = zone;
            DockMonitorId = area.Key;
            DockFrame = frame;
            AppDocked = appDocked;
            (_filledSize, _filledScale) = (frame.Size, area.Scale);
        }

        public void ClearDock()
        {
            Dock = null;
            DockMonitorId = string.Empty;
            AppDocked = false;
        }

        /// <summary>Von der App angedockt und noch an derselben Stelle?</summary>
        public bool IsAppDockedAt(Rectangle frame) => AppDocked && IsNear(frame, DockFrame);

        /// <summary>
        /// Für das Zurücksetzen des Gedächtnisses: nur den Zustand eines von der App angedockten Fensters übernehmen (freie
        /// Größe, Bereich) – ohne Konstellationen. Sonst würde die Bereichsgröße gleich als freie Größe gemerkt.
        /// </summary>
        public TrackedWindow CopyDockedState() => new()
        {
            MonitorId = MonitorId, MonitorName = MonitorName, PhysicalId = PhysicalId, WholeWide = WholeWide, Frame = Frame,
            WorkArea = WorkArea, Scale = Scale, HasNormalFrame = HasNormalFrame, Identity = Identity, FirstSeen = DateTime.MinValue,
            Aspect = Aspect, _aspectFor = _aspectFor, Dock = Dock, DockMonitorId = DockMonitorId, DockFrame = DockFrame,
            AppDocked = AppDocked, Free = Free, FreeAt = FreeAt, FreeIsOwn = FreeIsOwn, FrameIsFree = FrameIsFree, Kind = Kind,
            FrameIsLeftover = FrameIsLeftover, _filledSize = _filledSize, _filledScale = _filledScale,
            CanMaximize = CanMaximize, _wanted = _wanted, _wantedFor = _wantedFor,
        };

        /// <summary>
        /// Letzten freien Zustand eines geschlossenen Fensters übernehmen – Ausgangsbasis, wenn ein Fenster angedockt
        /// geschlossen wurde und mit der angedockten Größe wieder aufgeht.
        /// </summary>
        /// <param name="free">Letzte freie Größe dieser Art von Fenster (siehe <see cref="RememberedFree"/>).</param>
        public void UseNormalFrom(ClosedWindow closed, MonitorChange? free)
        {
            ClearDock();
            MonitorId = closed.MonitorId;
            MonitorName = closed.MonitorName;
            PhysicalId = string.Empty; // unbekannt – zählt nicht als derselbe Bildschirm
            Frame = closed.Frame;
            WorkArea = closed.WorkArea;
            Scale = closed.Scale;
            Aspect = closed.Aspect;
            _aspectFor = SizeCalculator.AspectOf(closed.Frame.Size); // gekürzte Form beim Schließen
            WholeWide = closed.IsWholeWide;
            HasNormalFrame = true;
            WasMaxOrMin = false;
            FrameIsFree = false;
            FrameIsLeftover = false;
            if (free != null) UseFree(free);
        }

        /// <summary>
        /// Merkt sich den normalen Rahmen samt Monitor. Ohne <paramref name="frame"/> (maximiert/angeordnet)
        /// bleibt alles unverändert – der letzte normale Zustand ist die Ausgangsbasis für die nächste Anpassung.
        /// </summary>
        /// <param name="free">Wirklich freie Größe? null = nach der Größe entscheiden (siehe <see cref="Free"/>).</param>
        public void Record(MonitorDescriptor monitor, Rectangle? frame, bool? free = null)
        {
            WasNormal = frame != null;
            if (frame is not { } f) return;
            WasMaxOrMin = false;
            if (Aspect != null && SizeCalculator.AspectDiffers(f.Size, _aspectFor))
                Aspect = null; // Form geändert → die neue gilt
            ClearDock();
            MonitorId = monitor.Key;
            MonitorName = monitor.DisplayName;
            PhysicalId = monitor.Whole.Key;
            if (monitor.IsPart) WholeWide = false;
            else if (MonitorSplit.IsWide(monitor.Bounds)) WholeWide = true;
            Frame = f;
            WorkArea = monitor.WorkArea;
            Scale = monitor.Scale;
            HasNormalFrame = true;
            UpdateFree(free);
        }

        /// <summary>
        /// Nach einer Anpassung: Weicht die tatsächliche Form (<paramref name="actual"/>) vom gewünschten Seitenverhältnis
        /// ab (Höhe gekürzt), das gewünschte merken; sonst vergessen.
        /// </summary>
        public void KeepAspect(double? aspect, Size actual)
        {
            Aspect = aspect is { } a && SizeCalculator.AspectDiffers(actual, a) ? a : null;
            _aspectFor = SizeCalculator.AspectOf(actual);
            if (FrameIsFree) Free = Wanted ?? MonitorChange.Of(this); // mit dem gewünschten Seitenverhältnis
        }
    }

    /// <summary>
    /// Monitor eines Fensters in einer Monitorkonstellation. Bewusst ohne Größe: Die wird immer vom letzten
    /// nicht-maximierten Zustand aus umgerechnet.
    /// </summary>
    /// <param name="MonitorId">Monitor, auf dem das Fenster lag.</param>
    /// <param name="Maximized">Fenster war maximiert.</param>
    /// <param name="Dock">Fenster war angedockt, in diesem Bereich von <paramref name="MonitorId"/>.</param>
    /// <param name="UserFree">Frei, weil der Benutzer es so wollte (siehe <see cref="TrackedWindow.FreeByUser"/>) – nicht nur,
    /// weil das Programm so aufging oder die App es umgerechnet hat. Nur dann gilt „in dieser Konstellation frei“ mehr als
    /// die Anordnung beim Schließen (siehe <see cref="TryReopenArranged"/>).</param>
    /// <param name="Side">Seite des (ungeteilten) Monitors, wenn mehrere nebeneinander standen: 1 = ganz links, 2 = ganz rechts,
    /// sonst null. Auf einem geteilten breiten Monitor gehört das Fenster in den Bereich auf derselben Seite (siehe
    /// <see cref="AreaFromHistory"/>) – die Lage innerhalb des Monitors sagt darüber nichts.</param>
    /// <param name="Filled">Normales Fenster, das den Monitor bzw. Bereich ausfüllte (siehe <see cref="FillTarget"/>).</param>
    internal readonly record struct LayoutEntry(string MonitorId, bool Maximized, DockZone? Dock = null, bool UserFree = false,
        int? Side = null, bool Filled = false)
    {
        /// <summary>Maximiert oder angedockt – Windows bzw. die App ordnen das Fenster, nicht der Benutzer frei.</summary>
        public bool IsArranged => Maximized || Dock != null;
    }

    /// <summary>
    /// Größenänderung statt Verschieben: Größe anders, aber links oder rechts und oben oder unten eine Kante an derselben
    /// Stelle (beim Verschieben auf einen Monitor mit anderer Skalierung ändert sich die Größe ebenfalls, aber alle Kanten).
    /// </summary>
    internal static bool IsResize(Rectangle start, Rectangle end, int tolerance = 2)
    {
        if (start.Width <= 0 || start.Size == end.Size) return false;
        static bool Near(int a, int b, int t) => Math.Abs(a - b) <= t;
        return (Near(start.Left, end.Left, tolerance) || Near(start.Right, end.Right, tolerance)) &&
               (Near(start.Top, end.Top, tolerance) || Near(start.Bottom, end.Bottom, tolerance));
    }

    /// <summary>Zwei Rahmen sind praktisch gleich (Ränder, Rundung).</summary>
    private static bool IsNear(Rectangle a, Rectangle b, int tolerance = 8) =>
        Math.Abs(a.Left - b.Left) <= tolerance && Math.Abs(a.Top - b.Top) <= tolerance &&
        Math.Abs(a.Right - b.Right) <= tolerance && Math.Abs(a.Bottom - b.Bottom) <= tolerance;

    /// <summary>
    /// Letzter normaler Zustand eines geschlossenen Fensters (je Programm und Fensterklasse), samt gemerktem Monitor je
    /// Monitorkonstellation. Wird dauerhaft gespeichert (siehe <see cref="WindowMemoryStore"/>).
    /// </summary>
    /// <param name="Last">Anordnung beim Schließen (frei, maximiert, angedockt) – siehe <see cref="TryReopenArranged"/>.</param>
    /// <param name="WholeWide">Siehe <see cref="TrackedWindow.WholeWide"/>; null = unbekannt (ältere Datei).</param>
    internal sealed record ClosedWindow(string MonitorId, string MonitorName, Rectangle Frame, Rectangle WorkArea, double Scale,
        double? Aspect, IReadOnlyDictionary<string, LayoutEntry> Layouts, DateTime LastUsedUtc, LayoutEntry? Last = null,
        bool? WholeWide = null)
    {
        /// <summary>Bezog sich die Größe auf einen ganzen breiten Monitor? Bei älteren Dateien am Arbeitsbereich erkannt.</summary>
        public bool IsWholeWide => WholeWide ?? MonitorSplit.IsWideWorkArea(WorkArea);

        public static ClosedWindow Of(TrackedWindow tw, DateTime nowUtc) =>
            new(tw.MonitorId, tw.MonitorName, tw.Frame, tw.WorkArea, tw.Scale, tw.Aspect,
                new Dictionary<string, LayoutEntry>(tw.Layouts, StringComparer.OrdinalIgnoreCase), nowUtc, tw.Last, tw.WholeWide);

        public StoredWindow ToStored(string identity) =>
            new(identity, MonitorId, MonitorName, StoredRect.From(Frame), StoredRect.From(WorkArea), Scale, Aspect,
                Layouts.ToDictionary(p => p.Key, p => ToStoredLayout(p.Value)), LastUsedUtc,
                Last is { } last ? ToStoredLayout(last) : null, WholeWide);

        public static ClosedWindow FromStored(StoredWindow s) =>
            new(s.MonitorId, s.MonitorName, s.Frame.ToRectangle(), s.WorkArea.ToRectangle(), s.Scale, s.Aspect,
                ToLayouts(s.Layouts), s.LastUsedUtc, s.Last is { } last ? FromStoredLayout(last) : null, s.WholeWide);

        /// <summary>Doppelte Schlüssel (z. B. nur in der Groß-/Kleinschreibung verschieden) überschreiben sich, statt zu werfen.</summary>
        private static Dictionary<string, LayoutEntry> ToLayouts(Dictionary<string, StoredLayout>? stored)
        {
            var layouts = new Dictionary<string, LayoutEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in stored ?? [])
                if (!string.IsNullOrEmpty(key) && value is { MonitorId.Length: > 0 }) layouts[key] = FromStoredLayout(value);
            return layouts;
        }

        private static StoredLayout ToStoredLayout(LayoutEntry e) => new(e.MonitorId, e.Maximized, e.Dock, e.UserFree, e.Side, e.Filled);

        private static LayoutEntry FromStoredLayout(StoredLayout s) =>
            new(s.MonitorId, s.Maximized, s.Dock, s.UserFree, s.Side is 1 or 2 ? s.Side : null, s.Filled);
    }

    /// <summary>Höchstzahl gemerkter Monitorkonstellationen je Fenster (die am längsten nicht benutzten fallen heraus).</summary>
    private const int MaxLayoutsPerWindow = 20;

    /// <summary>Höchstzahl gemerkter geschlossener Fenster (älteste fallen heraus).</summary>
    private const int MaxClosedWindows = 200;

    /// <summary>Neue Fenster positionieren sich oft selbst – in dieser Zeit nicht eingreifen.</summary>
    private static readonly TimeSpan NewWindowGrace = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// So lange nach dem ersten Erscheinen gilt ein Fenster noch als „neu geöffnet“ – für Programme, die erst minimiert,
    /// unsichtbar oder verhüllt aufgehen oder ihre Größe erst nach einer Weile wiederherstellen (z. B. Chrome beim Start).
    /// </summary>
    private static readonly TimeSpan ReopenWindow = TimeSpan.FromSeconds(30);

    /// <summary>Höchstzahl der Prüfungen „neu geöffnet“ je Fenster.</summary>
    private const int MaxReopenAttempts = 3;

    /// <summary>Nach einer eigenen Änderung werden Ereignisse dieses Fensters kurz nur protokolliert.</summary>
    private static readonly TimeSpan OwnChangeSuppression = TimeSpan.FromMilliseconds(800);

    /// <summary>So lange nach dem Andocken durch die App wird ein vom Programm gleich wieder verändertes Fenster zurückgesetzt.</summary>
    private static readonly TimeSpan DockGuardTime = TimeSpan.FromSeconds(30);

    /// <summary>Höchstens so oft je Andocken – die App kämpft nie dauerhaft gegen ein Programm an.</summary>
    private const int MaxDockGuardFixes = 2;

    /// <summary>
    /// Ein von der App angedocktes Fenster, das höchstens so weit neben seinem Platz liegt, wird wieder genau dorthin gesetzt.
    /// Weiter weg ist es keine Ungenauigkeit mehr, sondern eine Änderung (siehe <see cref="ProcessCore"/>).
    /// </summary>
    private const int StraightenTolerance = 32;

    /// <summary>
    /// So nah an einem Bereich ist ein Fenster, das weder App noch Windows angedockt haben, nur ungenau platziert – z. B. ein
    /// Programm, das mit seiner angedockten Größe wieder aufging (siehe <see cref="TryFillArea"/>).
    /// </summary>
    private const int AlignTolerance = 16;

    /// <summary>Höchstens so oft kurz nacheinander gerade rücken (siehe <see cref="TrackedWindow.MayStraighten"/>).</summary>
    private const int MaxStraightenings = 3;
    private static readonly TimeSpan StraightenFightTime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StraightenPause = TimeSpan.FromMinutes(5);

    // --- Anzeigeänderungen (An-/Abdocken) ---------------------------------------------------
    // Windows meldet nicht, wann es mit dem Umräumen fertig ist. Stattdessen wird "Ruhe" erkannt:

    /// <summary>Mindestzeit nach der (letzten) Anzeigeänderung – Docks melden oft mehrere Änderungen nacheinander.</summary>
    private static readonly TimeSpan MinSettleTime = TimeSpan.FromSeconds(2);

    /// <summary>Ein Fenster gilt als fertig umgeräumt, wenn es so lange nicht mehr bewegt wurde.</summary>
    private static readonly TimeSpan WindowCalmTime = TimeSpan.FromSeconds(1);

    /// <summary>Abschluss, wenn so lange gar kein Fenster mehr bewegt wurde (sonst nach der Höchstdauer aus den Einstellungen).</summary>
    private static readonly TimeSpan GlobalCalmTime = TimeSpan.FromSeconds(2);

    private readonly MonitorManager _monitors;
    private readonly Dictionary<IntPtr, TrackedWindow> _windows = [];
    /// <summary>
    /// Geschlossene Fenster je Programm und Fensterklasse. Öffnet das Programm später ein Fenster auf einem anderen
    /// Monitor und stellt dabei seine alte Größe wieder her, wird es wie ein verschobenes Fenster angepasst.
    /// </summary>
    private readonly Dictionary<string, ClosedWindow> _closed = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Letzte wirklich freie Größe je Programm/Fensterklasse und Art des Fensters (siehe <see cref="TrackedWindow.Kind"/>) –
    /// unabhängig davon, welches Fenster des Programms zuletzt geschlossen wurde und wie es dabei lag.
    /// </summary>
    private readonly Dictionary<string, List<FreeEntry>> _freeSizes = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="Kind">Art laut Titel; null = unbekannt (aus einer Datei älterer Versionen).</param>
    private readonly record struct FreeEntry(string? Kind, MonitorChange Size, DateTime At);

    /// <summary>Höchstzahl gemerkter Arten je Programm (Programme mit wechselnden Titeln).</summary>
    private const int MaxFreeKinds = 8;

    /// <summary>Neu geöffnete Fenster, die nach der Schonfrist mit ihrem geschlossenen Vorgänger verglichen werden.</summary>
    /// <summary>
    /// Eingeplante Prüfungen „neu geöffnet“. Ohne geschlossenes Fenster (null) nur die Prüfung, ob das neue Fenster über
    /// der Teilung eines breiten Monitors liegt (siehe <see cref="FitAcrossSplit"/>).
    /// </summary>
    private readonly Dictionary<IntPtr, (DateTime Due, ClosedWindow? Closed)> _reopenChecks = [];
    private readonly Dictionary<IntPtr, (DateTime Due, Trigger Trigger)> _pending = [];
    private readonly WinEventDelegate _winEventCallback; // Feld hält den Delegaten vor dem GC fest
    private readonly List<IntPtr> _hooks = [];
    private readonly System.Windows.Forms.Timer _debounceTimer;
    private readonly System.Windows.Forms.Timer _cleanupTimer;
    private readonly WindowMemoryStore? _store;
    private readonly MonitorProfileStore _profiles;

    // --- Frage bei neuen breiten Monitoren ---
    /// <summary>Erst fragen, wenn sich so lange nichts mehr an den Anzeigen geändert hat (zweiter Monitor kommt oft verzögert).</summary>
    private static readonly TimeSpan DecisionQuietTime = TimeSpan.FromSeconds(4);
    /// <summary>Ohne Antwort nach dieser Zeit trotzdem anordnen (automatisch), damit die Fenster nicht eingefroren bleiben.</summary>
    private static readonly TimeSpan DecisionTimeout = TimeSpan.FromMinutes(2);
    private DateTime _decisionDueAt = DateTime.MinValue;
    /// <summary>Letzte Anzeigeänderung (jede Meldung, nicht nur die erste) – für die Ruhephase vor der Frage.</summary>
    private DateTime _lastDisplayChangeAt = DateTime.MinValue;
    private DateTime _decisionAskedAt = DateTime.MinValue;
    private bool _decisionAsked;
    /// <summary>In dieser Sitzung auf „Später“ gesetzt – bis zum nächsten Start nicht erneut fragen.</summary>
    private readonly HashSet<string> _decisionPostponed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Ein neuer breiter Monitor braucht eine Entscheidung (ein Bildschirm oder zwei Bereiche). Die Oberfläche fragt und
    /// meldet das Ergebnis mit <see cref="ApplyMonitorDecisions"/>. Nach einer Anzeigeänderung wartet die Neuanordnung darauf.
    /// </summary>
    public event Action<IReadOnlyList<MonitorDescriptor>>? MonitorDecisionNeeded;
    private int _cleanupTicks;

    /// <summary>Gemerkte Fensterzustände alle so viele Aufräum-Durchgänge (je 1 min) speichern.</summary>
    private const int SaveEveryCleanupTicks = 5;

    private SynchronizationContext? _uiContext;
    private AppSettings _settings;
    private HashSet<string> _excluded;
    /// <summary>Anzeigeänderung läuft: Ausgangszustände eingefroren, Fenster werden nach und nach angepasst.</summary>
    private bool _relayoutPending;
    private DateTime _displayChangeStarted;
    private DateTime _minSettleUntil;
    private DateTime _maxSettleUntil;
    private int _adjustedThisChange;
    /// <summary>Letzte fremde Fensterbewegung (eigene Anpassungen zählen nicht).</summary>
    private DateTime _lastLocationEvent = DateTime.MinValue;
    /// <summary>Während einer Anzeigeänderung vom Benutzer mit der Maus bewegte Fenster – werden danach nicht zurückgesetzt.</summary>
    private readonly HashSet<IntPtr> _userMovedDuringChange = [];
    /// <summary>Während einer Anzeigeänderung bewegte Fenster und Zeitpunkt ihrer letzten Bewegung.</summary>
    private readonly Dictionary<IntPtr, DateTime> _movedDuringChange = [];
    /// <summary>
    /// Nur eine Ersatzanzeige aktiv (z. B. 1024×768 nach dem Abstecken bei zugeklapptem Notebook). Windows quetscht die
    /// Fenster hinein – diese Größen dürfen nicht zur Ausgangsbasis werden. Die Zustände von vorher bleiben eingefroren,
    /// bis wieder ein echter Monitor da ist; dann wird von dort aus umgerechnet.
    /// </summary>
    private bool _onPlaceholder;
    /// <summary>
    /// Monitore (Kennung, Lage) der letzten echten Konstellation – während einer Anzeigeänderung die von vorher. Für die
    /// Seite eines nicht mehr angeschlossenen Monitors bei Einträgen ohne gemerkte Seite (siehe <see cref="PreviousSide"/>).
    /// </summary>
    private List<(string Key, Rectangle Bounds)> _lastScreens = [];
    private bool _disposed;

    /// <summary>Zustände eingefroren: Anzeigeänderung läuft oder nur Ersatzanzeige aktiv.</summary>
    private bool Frozen => _relayoutPending || _onPlaceholder;

    /// <param name="store">Dauerhafte Speicherung der Fensterzustände; null = nur im Arbeitsspeicher.</param>
    /// <param name="profiles">Monitorprofile (Teilung je Monitor); null = nur im Arbeitsspeicher.</param>
    public WindowTracker(MonitorManager monitors, AppSettings settings, WindowMemoryStore? store = null, MonitorProfileStore? profiles = null)
    {
        _monitors = monitors;
        _store = store;
        _profiles = profiles ?? new MonitorProfileStore();
        _settings = settings;
        _excluded = BuildExcludedSet(settings);
        _winEventCallback = OnWinEvent;

        _debounceTimer = new System.Windows.Forms.Timer { Interval = 50 };
        _debounceTimer.Tick += (_, _) => SafeRun(OnDebounceTick);

        _cleanupTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
        _cleanupTimer.Tick += (_, _) => SafeRun(OnCleanupTick);
    }

    /// <summary>Muss auf dem UI-Thread (mit Nachrichtenschleife) aufgerufen werden.</summary>
    public void Start()
    {
        _uiContext = SynchronizationContext.Current;

        const uint flags = WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS;
        foreach (uint ev in new[]
                 {
                     EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND, EVENT_OBJECT_LOCATIONCHANGE,
                     EVENT_OBJECT_SHOW, EVENT_OBJECT_UNCLOAKED, EVENT_SYSTEM_FOREGROUND,
                 })
        {
            IntPtr hook = SetWinEventHook(ev, ev, IntPtr.Zero, _winEventCallback, 0, 0, flags);
            if (hook == IntPtr.Zero)
                Log.Error($"SetWinEventHook für Ereignis 0x{ev:X4} fehlgeschlagen");
            else
                _hooks.Add(hook);
        }

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionEnding += OnSessionEnding;

        LoadMemory();
        _profiles.Load();
        _profiles.Touch(_monitors.GetAll(), DateTime.UtcNow);
        RememberScreens();
        SnapshotAllWindows();
        // Schon beim Start ein noch nicht entschiedener breiter Monitor: nach kurzer Ruhe fragen (ohne Neuanordnung).
        if (UndecidedMonitors().Count > 0)
        {
            _decisionDueAt = DateTime.UtcNow + DecisionQuietTime;
            _debounceTimer.Start();
        }
        _cleanupTimer.Start();
        Log.Info($"Fensterüberwachung gestartet ({_windows.Count} Fenster erfasst, {_monitors.GetAll().Count} Monitor(e))");
    }

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings;
        _excluded = BuildExcludedSet(settings);
    }

    private static HashSet<string> BuildExcludedSet(AppSettings settings) =>
        new(settings.ExcludedProcesses.Select(AppSettings.NormalizeProcessName), StringComparer.OrdinalIgnoreCase);

    // --- Ereignisse ------------------------------------------------------------------------

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // Callback kommt aus nativem Code: Exceptions dürfen hier niemals hinaus.
        try
        {
            if (_disposed || hwnd == IntPtr.Zero) return;

            switch (eventType)
            {
                case EVENT_OBJECT_LOCATIONCHANGE:
                    if (idObject != OBJID_WINDOW || idChild != CHILDID_SELF) return;
                    if (GetAncestor(hwnd, GA_ROOT) != hwnd) return;
                    _windows.TryGetValue(hwnd, out var moving);
                    var moved = DateTime.UtcNow;
                    if (moving == null || moved >= moving.SuppressUntil) // eigene Anpassungen nicht mitzählen
                    {
                        _lastLocationEvent = moved;
                        if (_relayoutPending) _movedDuringChange[hwnd] = moved;
                    }
                    if (moving is { InMoveSize: true }) return;
                    // Gerade maximiert und soll nur einen Bereich füllen: sofort, damit das Fenster nicht erst sichtbar über
                    // die ganze Breite steht.
                    if (moving != null && !Frozen && _settings.MaximizeToSplitArea && moving.Last is { Maximized: false } && IsZoomed(hwnd))
                    {
                        _pending.Remove(hwnd);
                        Process(hwnd, Trigger.Location);
                        return;
                    }
                    Schedule(hwnd, Trigger.Location);
                    break;

                case EVENT_OBJECT_SHOW:
                case EVENT_OBJECT_UNCLOAKED: // z. B. Chrome: neue Fenster sind verhüllt, bis sie gezeichnet sind
                    if (idObject != OBJID_WINDOW || idChild != CHILDID_SELF) return;
                    if (GetAncestor(hwnd, GA_ROOT) != hwnd) return;
                    Schedule(hwnd, Trigger.Shown);
                    break;

                case EVENT_SYSTEM_FOREGROUND:
                    // Angedocktes oder fast füllendes Fenster nach vorn geholt: bei der Gelegenheit prüfen, ob es noch genau an
                    // seinem Platz liegt.
                    if (!_windows.TryGetValue(hwnd, out var front) ||
                        (!front.InMoveSize && (front.AppDocked || (front.WasNormal && IsFilling(front.Frame, front.WorkArea)))))
                        Schedule(hwnd, Trigger.Foreground);
                    break;

                case EVENT_SYSTEM_MOVESIZESTART:
                    _pending.Remove(hwnd);
                    BeginMoveSize(hwnd);
                    break;

                case EVENT_SYSTEM_MOVESIZEEND:
                    _pending.Remove(hwnd);
                    if (_windows.TryGetValue(hwnd, out var tw)) tw.InMoveSize = false;
                    Process(hwnd, Trigger.Drag);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Fehler bei der Verarbeitung eines Fensterereignisses", ex);
        }
    }

    private void Schedule(IntPtr hwnd, Trigger trigger)
    {
        // Ein Location-Ereignis hat Vorrang vor reinen "Merken"-Ereignissen.
        if (_pending.TryGetValue(hwnd, out var existing) && existing.Trigger == Trigger.Location)
            trigger = Trigger.Location;

        _pending[hwnd] = (DateTime.UtcNow.AddMilliseconds(_settings.DebounceMilliseconds), trigger);
        if (!_debounceTimer.Enabled) _debounceTimer.Start();
    }

    private void OnDebounceTick()
    {
        var now = DateTime.UtcNow;
        if (_pending.Count > 0)
        {
            var due = _pending.Where(p => p.Value.Due <= now).ToList();
            foreach (var (hwnd, (_, trigger)) in due)
            {
                _pending.Remove(hwnd);
                Process(hwnd, trigger);
            }
        }

        if (_relayoutPending && now >= _minSettleUntil) SettleAfterDisplayChange(now);
        else if (!_relayoutPending && !_decisionAsked && _decisionDueAt != DateTime.MinValue && now >= _decisionDueAt)
        {
            _decisionDueAt = DateTime.MinValue;
            AskForDecision(now);
        }

        // Während einer Anzeigeänderung/Ersatzanzeige warten – danach stimmen Monitor und Arbeitsbereich.
        if (_reopenChecks.Count > 0 && !Frozen)
        {
            foreach (var (hwnd, (_, closed)) in _reopenChecks.Where(p => p.Value.Due <= now).ToList())
            {
                _reopenChecks.Remove(hwnd);
                CheckReopened(hwnd, closed);
            }
        }

        if (_pending.Count == 0 && !_relayoutPending && _reopenChecks.Count == 0 && _decisionDueAt == DateTime.MinValue)
            _debounceTimer.Stop();
    }

    private void BeginMoveSize(IntPtr hwnd)
    {
        var reason = WindowInspector.Check(hwnd, _excluded, out var snap);
        if (snap == null || reason is not (SkipReason.None or SkipReason.Maximized or SkipReason.Arranged)) return;
        var physical = _monitors.FromWindow(hwnd);
        if (physical == null) return;

        // Während einer Anzeigeänderung (auch nur Entsperren/Standby) zieht der Benutzer selbst: dieses Fenster danach nicht
        // zurücksetzen, und den Zustand mitten im Umbau nicht als Ausgangsbasis merken.
        if (Frozen)
        {
            _userMovedDuringChange.Add(hwnd);
            if (_windows.TryGetValue(hwnd, out var frozenTw)) frozenTw.InMoveSize = true;
            return;
        }

        // Ausgangszustand vor dem Ziehen. Bei angedockten Fenstern und solchen mit voller Höhe bleibt der letzte normale
        // Rahmen – zieht man sie heraus, bekommen sie ihn umgerechnet zurück (siehe UndockByDrag).
        bool isNew = !_windows.ContainsKey(hwnd);
        // Chrome, Edge & Co. erzeugen beim Herausziehen eines Tabs ein neues Fenster und ziehen es gleich mit der Maus weiter.
        var tearOff = isNew && reason == SkipReason.None ? TornOffTab(hwnd, snap, physical) : null;
        var tw = GetOrAdd(hwnd, firstSeen: DateTime.MinValue, snap);
        tw.TearOff = tearOff;
        // Vom Benutzer mit der Maus bewegt: nicht mehr als „neu geöffnet“ anpassen. Eine eingeplante Prüfung entfällt; der
        // Zustand des geschlossenen Fensters bleibt für ein anderes Fenster des Programms.
        tw.ReopenScheduled = true;
        if (_reopenChecks.Remove(hwnd, out var pendingCheck) && pendingCheck.Closed is { } pendingClosed)
            _closed.TryAdd(tw.Identity, pendingClosed);
        var startArea = Reference(physical, snap.FrameRect);
        bool quasiDocked = reason == SkipReason.None && !tw.AppDocked && tearOff == null && _settings.Enabled &&
                           tw.UserSize != snap.FrameRect.Size &&
                           (FillsArea(snap.FrameRect, startArea.WorkArea) || FillsArea(snap.FrameRect, physical.WorkArea) ||
                            (snap.CanMaximize && (HasFillingSize(snap.FrameRect.Size, startArea.WorkArea.Size) ||
                                                  HasFillingSize(snap.FrameRect.Size, physical.WorkArea.Size))));
        tw.DragFromQuasiDock = quasiDocked;
        bool docked = reason == SkipReason.Arranged || (reason == SkipReason.None && tw.AppDocked) || quasiDocked;
        tw.DockedAtDragStart = docked ? snap.FrameRect : null;
        tw.DragStartFrame = snap.FrameRect;
        bool normal = reason == SkipReason.None && !docked && tearOff == null && !IsFullHeight(snap, physical);
        tw.Record(startArea, normal ? snap.FrameRect : null);
        tw.InMoveSize = true;
    }

    // --- Kernlogik -------------------------------------------------------------------------

    private void Process(IntPtr hwnd, Trigger trigger)
    {
        try
        {
            ProcessCore(hwnd, trigger);
        }
        catch (Exception ex)
        {
            Log.Error($"Fehler bei Fenster 0x{hwnd.ToInt64():X}", ex);
        }
    }

    private void ProcessCore(IntPtr hwnd, Trigger trigger)
    {
        var reason = WindowInspector.Check(hwnd, _excluded, out var snap);
        if (reason == SkipReason.Invalid)
        {
            Forget(hwnd);
            return;
        }

        _windows.TryGetValue(hwnd, out var known);
        Rectangle? dockedAtDragStart = null;
        MonitorChange? tearOff = null;
        if (trigger == Trigger.Drag && known != null)
        {
            dockedAtDragStart = known.DockedAtDragStart;
            known.DockedAtDragStart = null;
            tearOff = known.TearOff;
            known.TearOff = null;
        }

        if (reason == SkipReason.Maximized && snap != null && trigger is Trigger.Location or Trigger.Drag && known != null &&
            ((trigger == Trigger.Location && _monitors.FromWindow(hwnd) is { } maxScreen && TryKeepDock(hwnd, snap, maxScreen, known)) ||
             TryMaximizeToArea(hwnd, snap, known, byDrag: trigger == Trigger.Drag) ||
             (trigger == Trigger.Location && TryMaximizedOntoWideMonitor(hwnd, snap, known))))
        {
            return;
        }

        if (reason != SkipReason.None || snap == null)
        {
            HandleSkipped(hwnd, reason, snap, trigger);
            return;
        }

        var physical = _monitors.FromWindow(hwnd);
        if (physical == null) return;

        // Eben angedockt, und das Programm hat es selbst wieder verändert (z. B. Outlook über den ganzen Monitor): zurück.
        if (trigger == Trigger.Location && known != null && TryKeepDock(hwnd, snap, physical, known)) return;

        if (WindowInspector.IsFullScreen(snap, physical.Bounds))
        {
            // Von der App angedockt, jetzt über den ganzen Monitor: einmal protokollieren – sonst bliebe unsichtbar, warum das
            // Fenster nicht mehr im Bereich ist. Ein echtes Vollbild (Video, Präsentation) bleibt unberührt.
            if (known is { AppDocked: true, FullScreenNoted: false } && trigger == Trigger.Location && !Frozen)
            {
                known.FullScreenNoted = true;
                Log.Info($"{snap.Describe()}: angedockt, füllt jetzt den ganzen Monitor {physical.DisplayName} " +
                         $"({snap.FrameRect.Width}×{snap.FrameRect.Height}, Vollbild) – unverändert");
            }
            HandleSkipped(hwnd, SkipReason.FullScreen, snap, trigger);
            return;
        }

        // Tab aus einem angedockten oder (fast) maximierten Browserfenster herausgezogen: freie Größe dort, wo er landet.
        // Chrome, Edge, Brave, Opera, Vivaldi ziehen das neue Fenster mit der Maus (Ende des Ziehens), Firefox öffnet es erst
        // beim Loslassen (neues Fenster erscheint).
        if (!Frozen && _settings.Enabled)
        {
            if (tearOff is { } dragged && known != null && ResizeTornOff(snap, physical, known, dragged)) return;
            bool newBrowserWindow = known == null && trigger is Trigger.Shown or Trigger.Location or Trigger.Foreground &&
                                    IsBrowser(snap.ProcessName);
            // Hängt das neue Fenster noch an der Maus (Browser ohne Windows-Ziehschleife), erst nach dem Loslassen prüfen.
            if (newBrowserWindow && MouseButtonDown())
            {
                Schedule(hwnd, trigger);
                return;
            }
            if (newBrowserWindow && TornOffTab(hwnd, snap, physical) is { } opened)
            {
                var added = GetOrAdd(hwnd, DateTime.UtcNow, snap);
                added.ReopenScheduled = true; // kein wieder geöffnetes Fenster
                if (ResizeTornOff(snap, physical, added, opened)) return;
            }
        }

        // Angedocktes Fenster herausgezogen: Größe für den Monitor, auf dem es landet.
        if (dockedAtDragStart is { } dragStart && known != null && !Frozen && UndockByDrag(snap, physical, known, dragStart))
            return;

        // Von der App in einen Bereich gesetzt: bleibt angedockt, bis der Benutzer es mit der Maus verschiebt oder am Rand zieht
        // (siehe UndockByDrag). Ändert das Programm selbst seine Größe ein wenig (z. B. nach einem Skalierungswechsel), wird das
        // nie als freie Größe gemerkt – sonst wäre die gemerkte Anordnung überschrieben.
        if (known is { AppDocked: true } && (trigger != Trigger.Drag || IsNear(snap.FrameRect, known.DockFrame, 4)))
        {
            // Per Tastatur (Win+Umschalt+Pfeil) oder vom Programm auf einen anderen Monitor verschoben: dort ebenso andocken.
            if (!Frozen && _settings.Enabled && DateTime.UtcNow >= known.SuppressUntil && known.Dock is { } zone &&
                !string.Equals(FindMonitor(known.DockMonitorId)?.Whole.Key, physical.Key, StringComparison.OrdinalIgnoreCase))
            {
                // Monitor des Andockens nicht mehr angeschlossen (Windows verschiebt manche Fenster erst nach dem Umbau, z. B.
                // beim Entsperren): wie nach einer Anzeigeänderung auf den entsprechenden Platz.
                if (FindMonitor(known.DockMonitorId) == null && known.Last is { Dock: not null } &&
                    TryMapArrangement(hwnd, snap, physical, known, out _))
                {
                    return;
                }
                var center = new Point(snap.FrameRect.Left + snap.FrameRect.Width / 2, snap.FrameRect.Top + snap.FrameRect.Height / 2);
                var area = MonitorSplit.AreaFor(physical, wholeWide: false, center, SplitFor(physical));
                if (zone.IsFull && !area.IsPart) MaximizeOn(hwnd, snap, known, area, "angedockt auf einen anderen Monitor verschoben");
                else DockInto(hwnd, snap, known, area, zone, "angedockt auf einen anderen Monitor verschoben");
                return;
            }
            // Daneben, aber noch lange nicht frei – nur ein paar Pixel (Chrome & Co. wachsen nach dem Andocken gern um 2–5 Pixel
            // und ragen dann über die Mitte) oder immer noch fast so groß wie der Bereich: wieder genau an den Platz.
            if (trigger != Trigger.Snapshot && known.Dock is { } place && FindMonitor(known.DockMonitorId) is { } placeArea &&
                TryStraighten(hwnd, snap, known, placeArea, place, StraightenTolerance))
            {
                return;
            }
            // Vom Programm oder einem anderen Werkzeug deutlich verändert – nicht nur ein paar Pixel, nicht vom Benutzer gezogen
            // und nicht kurz nach dem Andocken (das fängt TryKeepDock ab): nicht mehr angedockt. Das Fenster bleibt, wie es ist,
            // und gilt als frei – sonst hielte die App es weiter für angedockt und setzte es beim nächsten Wechsel zurück.
            if (trigger == Trigger.Location && !Frozen && DateTime.UtcNow >= known.SuppressUntil && known.Dock is { } kept &&
                FindMonitor(known.DockMonitorId) is { } keptArea && !IsNear(snap.FrameRect, known.DockFrame, 32) &&
                !IsNear(snap.FrameRect, kept.On(keptArea.WorkArea), 32))
            {
                var here = Reference(physical, snap.FrameRect);
                known.ClearDock();
                known.Record(here, snap.FrameRect, free: false); // Größe des Programms, nicht des Benutzers – keine Vorlage
                RememberLayout(known, here, maximized: false);
                Log.Info($"{snap.Describe()}: war angedockt, vom Programm auf {snap.FrameRect.Width}×{snap.FrameRect.Height} " +
                         $"verändert – gilt jetzt als freies Fenster auf {here.DisplayName}, unverändert");
                return;
            }
            HandleSkipped(hwnd, SkipReason.Arranged, snap, trigger, appDocked: true);
            return;
        }

        var monitor = Reference(physical, snap.FrameRect);

        // Wiederhergestellt (war maximiert/minimiert) auf einem anderen Monitor als dem seines letzten normalen Zustands:
        // Windows zieht zu große Fenster dabei oft auf volle Höhe – das ist kein Andocken, also trotzdem anpassen.
        bool restoredElsewhere = trigger == Trigger.Location && !Frozen &&
                                 _windows.TryGetValue(hwnd, out var before) && before is { WasMaxOrMin: true, HasNormalFrame: true } &&
                                 !string.Equals(before.MonitorId, monitor.Key, StringComparison.OrdinalIgnoreCase);
        // Vom Benutzer aus dem Vollbild geholt: Bekommt das Fenster dabei (fast) die Größe des Bildschirms, ist das kein
        // Andocken, sondern eine unbrauchbare Wiederherstellungsgröße – siehe RestoreFreeSize.
        bool restoredFromMax = trigger == Trigger.Location && !Frozen && _windows.TryGetValue(hwnd, out var maxBefore) &&
                               maxBefore is { WasMaxOrMin: true, Last.Maximized: true } && DateTime.UtcNow >= maxBefore.SuppressUntil;
        // Aus dem Andocken durch Windows gelöst (Win+Pfeil nach unten), aber Windows gibt ihm eine Größe, mit der es den Bereich
        // immer noch fast ausfüllt: ebenso eine unbrauchbare Wiederherstellungsgröße.
        bool unsnapped = trigger == Trigger.Location && !Frozen && known is { AppDocked: false, WasMaxOrMin: false, Dock: not null } &&
                         DateTime.UtcNow >= known.SuppressUntil && !IsNear(snap.FrameRect, known.DockFrame, StraightenTolerance) &&
                         IsFilling(snap.FrameRect, monitor.WorkArea);
        bool released = restoredFromMax || unsnapped;
        // Per Tastatur (Win+Umschalt+Pfeil) oder vom Programm mit seiner freien Größe auf einen kleineren Monitor gebracht, den
        // sie zufällig fast füllt: unten umrechnen, nicht maximieren.
        bool carriedOver = trigger == Trigger.Location && !Frozen && known is { HasNormalFrame: true, FrameIsFree: true } &&
                           !string.Equals(known.PhysicalId, physical.Key, StringComparison.OrdinalIgnoreCase) &&
                           IsFilling(snap.FrameRect, monitor.WorkArea) &&
                           SizeMatches(snap.FrameRect.Size, known.Frame.Size, known.Scale > 0 ? monitor.Scale / known.Scale : 1.0,
                               monitor.WorkArea.Size);
        if (trigger == Trigger.Drag && known != null && IsResize(known.DragStartFrame, snap.FrameRect))
        {
            known.WidenedByHand = MonitorSplit.Parts(physical, SplitFor(physical)).Any(p => IsFilling(snap.FrameRect, p.WorkArea) &&
                Exceeds(snap.FrameRect, p.WorkArea)) ? snap.FrameRect.Size : null;
        }
        // Steht nicht deutlich frei: wie maximiert behandeln. Mit der Maus nur, wenn die Größe gezogen (oder das Fenster kaum
        // bewegt) wurde – ein verschobenes bekommt weiter unten seine freie Größe.
        bool keptPlace = trigger != Trigger.Drag || (known != null && (IsResize(known.DragStartFrame, snap.FrameRect) ||
                                                                      IsNear(snap.FrameRect, known.DragStartFrame, 4)));
        if (trigger != Trigger.Snapshot && keptPlace && !restoredElsewhere && !released && !carriedOver && known != null &&
            TryFillArea(hwnd, snap, physical, known, trigger))
        {
            return;
        }
        if (IsFullHeight(snap, monitor) && !restoredElsewhere && !released && !carriedOver)
        {
            HandleSkipped(hwnd, SkipReason.FullHeight, snap, trigger);
            return;
        }

        var now = DateTime.UtcNow;
        if (!_windows.TryGetValue(hwnd, out var tw))
        {
            tw = GetOrAdd(hwnd, trigger == Trigger.Snapshot ? DateTime.MinValue : now, snap);
            tw.Record(monitor, snap.FrameRect);
            RememberLayout(tw, monitor, maximized: false);
            // Auch beim Start: Ein Programm, das vor dem Neustart auf einem anderen Monitor geschlossen wurde, kann
            // inzwischen wieder offen sein.
            ScheduleReopenCheck(hwnd, tw, now);
            return;
        }

        tw.SeeTitle(snap);

        // Zuerst minimiert aufgegangen oder Größe erst später wiederhergestellt: Prüfung „neu geöffnet“ jetzt (bzw. erneut).
        if (!tw.ReopenScheduled && trigger != Trigger.Drag && now - tw.FirstSeen < ReopenWindow)
            ScheduleReopenCheck(hwnd, tw, now);

        // Während einer Anzeigeänderung räumt Windows die Fenster um. Den Zustand von vorher behalten –
        // SettleAfterDisplayChange passt anschließend alle Fenster an. Ebenso, solange nur eine Ersatzanzeige aktiv ist.
        if (Frozen) return;

        // Vom Benutzer aus einer Anordnung gelöst (Wiederherstellen, Win+Pfeil nach unten): frei ist hier gewollt. Nicht kurz
        // nach dem Öffnen (das Programm selbst) und nicht nach einer eigenen Änderung der App.
        if (trigger is Trigger.Location or Trigger.Drag && tw.Last is { IsArranged: true } && now >= tw.SuppressUntil &&
            now - tw.FirstSeen >= NewWindowGrace)
        {
            tw.FreeByUser = true;
        }

        // Größe mit der Maus am Rand geändert (eine Kante blieb stehen): Das ist die Größe, die der Benutzer will – übernehmen,
        // nie umrechnen (auch nicht, wenn das Fenster vorher angedockt war oder von einem anderen Monitor kam).
        if (trigger == Trigger.Drag && IsResize(tw.DragStartFrame, snap.FrameRect))
        {
            tw.FreeByUser = true;
            tw.UserSize = snap.FrameRect.Size;
            tw.Record(monitor, snap.FrameRect, free: true);
            RememberLayout(tw, monitor, maximized: false);
            return;
        }

        // Vergleich mit dem Monitor des letzten normalen Zustands (siehe TrackedWindow).
        bool monitorChanged = tw.HasNormalFrame &&
                              !string.Equals(tw.MonitorId, monitor.Key, StringComparison.OrdinalIgnoreCase);
        // Innerhalb desselben geteilten Monitors zählt nur das Verschieben mit der Maus von einem Bereich in den anderen
        // als Wechsel – nicht z. B. ein Fenster, das breiter als ein Bereich gezogen wurde.
        if (monitorChanged && string.Equals(tw.PhysicalId, monitor.Whole.Key, StringComparison.OrdinalIgnoreCase))
        {
            monitorChanged = trigger == Trigger.Drag && monitor.IsPart && tw.DragStartFrame.Size == snap.FrameRect.Size &&
                             !string.Equals(tw.MonitorId, tw.PhysicalId, StringComparison.OrdinalIgnoreCase) &&
                             tw.WorkArea.Size != monitor.WorkArea.Size; // gleich große Bereiche: nichts umzurechnen
        }
        if (!monitorChanged || trigger is Trigger.Snapshot or Trigger.Shown or Trigger.Foreground)
        {
            bool restored = !tw.HasNormalFrame || tw.WasMaxOrMin;
            var freeBefore = released ? FreeFor(tw) : null;
            tw.Record(monitor, snap.FrameRect);
            RememberLayout(tw, monitor, maximized: false);

            if (released && _settings.Enabled &&
                IsArrangedSize(snap.FrameRect.Size, monitor.WorkArea, physical.WorkArea, null) &&
                RestoreFreeSize(snap, physical, tw, freeBefore, unsnapped ? "aus dem Andocken gelöst" : "aus dem Vollbild geholt"))
            {
                return;
            }

            // Wiederhergestellt (oder zum ersten Mal normal gesehen) und größer als der Bildschirm – typisch für ein Fenster
            // mit der Größe eines anderen Monitors: mit gleicher Form einpassen statt über den Rand ragen zu lassen.
            if (restored && trigger == Trigger.Location && _settings.Enabled && now >= tw.SuppressUntil &&
                SizeCalculator.FitKeepingAspect(snap.FrameRect, monitor.WorkArea) is { } fitted && fitted.Size != snap.FrameRect.Size)
            {
                Apply(snap, fitted, $"wiederhergestellt auf {monitor.DisplayName}",
                    "größer als der Bildschirm, mit gleicher Form eingepasst", monitor, tw, SizeCalculator.AspectOf(snap.FrameRect.Size));
            }
            return;
        }

        // Monitor hat gewechselt – prüfen, ob angepasst werden darf.
        string? blocked =
            !_settings.Enabled ? "pausiert" :
            now < tw.SuppressUntil ? "eigene Änderung" :
            now - tw.FirstSeen < NewWindowGrace ? "Fenster ist neu" :
            null;

        var previous = Basis(tw);
        if (blocked == null && IsQuasiMaximized(tw))
        {
            // Füllte seinen Bildschirm bzw. Bereich aus: Das ist keine freie Größe, die man umrechnen könnte. Per Tastatur oder
            // vom Programm so verschoben, füllt es auch den neuen aus; mit der Maus gezogen oder aus dem Vollbild geholt, bekommt
            // es seine letzte freie Größe.
            var filled = ConversionTarget(monitor, previous, snap.FrameRect);
            if (trigger != Trigger.Drag && tw.WasNormal &&
                SizeMatches(snap.FrameRect.Size, tw.Frame.Size, tw.Scale > 0 ? monitor.Scale / tw.Scale : 1.0, monitor.WorkArea.Size) &&
                FillTarget(hwnd, snap, tw, filled, $"füllte {previous.OldMonitorName} aus"))
            {
                return;
            }
            previous = (FreeFor(tw) ?? DefaultFree(filled)) with { OldMonitorName = previous.OldMonitorName };
        }
        tw.Record(monitor, snap.FrameRect, blocked == null ? BeforeAdjusting : null);
        RememberLayout(tw, monitor, maximized: false);

        if (blocked != null)
        {
            Log.Debug($"Monitorwechsel ohne Anpassung ({blocked}): {snap.Describe()} → {monitor.DisplayName}");
            return;
        }

        OnMonitorChanged(snap, previous, ConversionTarget(monitor, previous, snap.FrameRect), trigger == Trigger.Drag, tw);
    }

    /// <summary>Zustand des Fensters auf dem vorherigen Monitor.</summary>
    /// <param name="Aspect">Ursprüngliches Seitenverhältnis, falls die Höhe zuvor gekürzt wurde (siehe <see cref="TrackedWindow.Aspect"/>).</param>
    /// <param name="WholeWide">Größe bezog sich auf einen ganzen breiten Monitor (siehe <see cref="TrackedWindow.WholeWide"/>).</param>
    /// <param name="IsFree">Wirklich freie Größe (siehe <see cref="TrackedWindow.Free"/>) – die umgerechnete ist es dann auch.</param>
    internal readonly record struct MonitorChange(string OldMonitorName, Rectangle OldWorkArea, Rectangle OldFrame, double OldScale,
        double? Aspect = null, bool WholeWide = false, bool IsFree = false)
    {
        public static MonitorChange Of(TrackedWindow tw) =>
            new(tw.MonitorName, tw.WorkArea, tw.Frame, tw.Scale, tw.Aspect, tw.WholeWide, tw.FrameIsFree);

        public double IntendedAspect => Aspect ?? SizeCalculator.AspectOf(OldFrame.Size);
    }

    private void OnMonitorChanged(WindowSnapshot window, MonitorChange previous, MonitorDescriptor target,
        bool byDrag, TrackedWindow tw, string note = "")
    {
        bool keepPosition = byDrag && _settings.KeepDropPositionOnDrag;
        if (TargetFrame(window, previous, target, keepPosition) is not (Rectangle targetFrame, string how, var aspect, var wanted))
        {
            Log.Info($"{window.Describe()}: keine Regel für {target.DisplayName} – unverändert");
            return;
        }
        // Mit der Maus verschoben: Das Fenster bleibt, wo es losgelassen wurde. Im Bildschirm gehalten wird es auf dem ganzen
        // Monitor – nicht in den Bereich geschoben, nach dem sich die Größe richtet.
        if (keepPosition)
        {
            Point? cursor = GetCursorPos(out POINT c) ? new Point(c.X, c.Y) : null;
            targetFrame = DropFrame(window.FrameRect, targetFrame.Size, cursor, target.Whole.WorkArea);
        }

        Apply(window, targetFrame, $"{previous.OldMonitorName} → {target.DisplayName}{note}", how, target, tw, aspect, previous.IsFree, wanted);
    }

    /// <summary>
    /// Zielrahmen auf <paramref name="target"/> ausgehend vom vorherigen Zustand; null = keine passende Regel.
    /// Aspect = gewünschtes Seitenverhältnis, wenn es beibehalten wird (sonst null). Wanted = eigentliche freie Größe, wenn das
    /// Fenster hier kleiner werden musste (siehe <see cref="TrackedWindow.Wanted"/>).
    /// </summary>
    private (Rectangle Frame, string How, double? Aspect, MonitorChange? Wanted)? TargetFrame(WindowSnapshot window, MonitorChange previous,
        MonitorDescriptor target, bool keepPosition)
    {
        FixedRule? rule = _settings.Mode == ResizeMode.FixedRules
            ? RuleMatcher.Find(_settings.Rules, window.ProcessName, target)
            : null;

        if (rule != null)
            return (SizeCalculator.FromRule(rule, previous.OldWorkArea, previous.OldFrame, target.WorkArea,
                window.FrameRect, keepPosition), $"Regel {rule.Width:0.#} × {rule.Height:0.#} {rule.UnitText}", null, null);

        if (_settings.Mode == ResizeMode.Percent || _settings.PercentFallbackWithoutRule)
        {
            double? aspect = _settings.PercentKeepAspectRatio ? previous.IntendedAspect : null;
            var (frame, wanted) = FreeFrame(previous, target, window.FrameRect, keepPosition, aspect);
            string how = _settings.Mode == ResizeMode.Percent ? "prozentual" : "prozentual, keine Regel";
            if (wanted != null) how += ", verkleinert, damit es deutlich frei steht";
            else if (aspect is { } a && SizeCalculator.AspectDiffers(frame.Size, a)) how += ", Höhe auf den Bildschirm gekürzt";
            return (frame, how, aspect, wanted);
        }

        return null;
    }

    /// <summary>
    /// Freie Größe prozentual auf <paramref name="target"/> umgerechnet – immer so, dass das Fenster dort deutlich frei steht
    /// (sonst hielte die App es gleich wieder für maximiert). Wanted = <paramref name="free"/>, wenn es dafür kleiner wurde.
    /// </summary>
    internal (Rectangle Frame, MonitorChange? Wanted) FreeFrame(MonitorChange free, MonitorDescriptor target, Rectangle current,
        bool keepPosition, double? aspect)
    {
        var frame = SizeCalculator.Percent(free.OldWorkArea, free.OldFrame, target.WorkArea, current, keepPosition,
            _settings.PercentHeightScaling / 100.0, free.OldScale, target.Scale, _settings.PercentKeepAspectRatio, aspect);
        if (free.OldWorkArea.Height <= 0) return (frame, null);
        // Von der App gekürzte Höhe (Aspect): keine Wahl des Benutzers.
        double heightShare = free.Aspect != null ? 0 : (double)free.OldFrame.Height / free.OldWorkArea.Height;
        var clear = SizeCalculator.KeepClear(frame, target.WorkArea, heightShare, aspect, keepPosition);
        return clear.Size == frame.Size ? (frame, null) : (clear, free.IsFree ? free : null);
    }

    /// <summary>
    /// Manuelle Anpassung (Tastenkürzel), unabhängig von Aktiv/Pausiert: passende feste Regel anwenden,
    /// sonst das Fenster vollständig in den Arbeitsbereich holen.
    /// </summary>
    public void AdjustNow(IntPtr hwnd)
    {
        try
        {
            var reason = WindowInspector.Check(hwnd, _excluded, out var snap);
            if (reason != SkipReason.None || snap == null)
            {
                Log.Info($"Tastenkürzel: aktives Fenster wird nicht angepasst ({WindowInspector.SkipReasonText(reason)})");
                return;
            }

            var physical = _monitors.FromWindow(hwnd);
            if (physical == null) return;
            var monitor = Reference(physical, snap.FrameRect);
            if (WindowInspector.IsFullScreen(snap, physical.Bounds))
            {
                Log.Info($"Tastenkürzel: {snap.Describe()} ist im Vollbild – unverändert");
                return;
            }

            var rule = RuleMatcher.Find(_settings.Rules, snap.ProcessName, monitor);
            Rectangle target;
            string how;
            if (rule != null)
            {
                target = SizeCalculator.FromRule(rule, null, null, monitor.WorkArea, snap.FrameRect, keepCurrentPosition: true);
                how = $"Regel {rule.Width:0.#} × {rule.Height:0.#} {rule.UnitText}";
            }
            else
            {
                target = SizeCalculator.ClampToWorkArea(snap.FrameRect, monitor.WorkArea);
                how = "keine Regel, nur in den Arbeitsbereich eingepasst";
            }

            _windows.TryGetValue(hwnd, out var tw);
            Apply(snap, target, $"Tastenkürzel auf {monitor.DisplayName}", how, monitor, tw);
        }
        catch (Exception ex)
        {
            Log.Error("Fehler bei der manuellen Anpassung", ex);
        }
    }

    /// <param name="aspect">Gewünschtes Seitenverhältnis (bei beibehaltenem Seitenverhältnis), siehe <see cref="TrackedWindow.KeepAspect"/>.</param>
    /// <param name="fromFree">Aus einer wirklich freien Größe umgerechnet – das Ergebnis ist dann auch eine.</param>
    /// <param name="wanted">Eigentliche freie Größe, siehe <see cref="TrackedWindow.Wanted"/>.</param>
    private void Apply(WindowSnapshot window, Rectangle targetFrame, string context, string how,
        MonitorDescriptor monitor, TrackedWindow? tw, double? aspect = null, bool fromFree = false, MonitorChange? wanted = null)
    {
        bool? free = fromFree && _settings.Mode == ResizeMode.Percent ? true : null; // eine feste Regel kann alles ergeben
        string sizes = $"{window.FrameRect.Width}×{window.FrameRect.Height} → {targetFrame.Width}×{targetFrame.Height}";
        if (targetFrame == window.FrameRect)
        {
            if (tw != null)
            {
                tw.Record(monitor, targetFrame, free);
                tw.KeepAspect(aspect, targetFrame.Size);
                tw.KeepWanted(wanted, targetFrame.Size);
                RememberLayout(tw, monitor, maximized: false);
            }
            Log.Info($"{window.Describe()}: {context}; Größe passt bereits ({how})");
            return;
        }

        // Vor dem Verschieben: Ereignisse, die schon währenddessen eintreffen, sind eigene.
        if (tw != null) tw.SuppressUntil = DateTime.UtcNow + OwnChangeSuppression;
        MoveResult result = WindowMover.Move(window.Handle, targetFrame);

        if (tw != null)
        {
            tw.SuppressUntil = DateTime.UtcNow + OwnChangeSuppression;
            if (result.Outcome is MoveOutcome.Ok or MoveOutcome.Partial)
            {
                tw.Record(monitor, result.ActualFrame, result.Outcome == MoveOutcome.Ok ? free : null);
                tw.KeepAspect(aspect, result.ActualFrame.Size);
                tw.KeepWanted(wanted, result.ActualFrame.Size);
                RememberLayout(tw, monitor, maximized: false);
            }
        }

        switch (result.Outcome)
        {
            case MoveOutcome.Ok:
                Log.Info($"{window.Describe()}: {context}; {sizes} ({how})");
                break;
            case MoveOutcome.Partial:
                Log.Info($"{window.Describe()}: {context}; {sizes} ({how}) – Programm hat " +
                         $"{result.ActualFrame.Width}×{result.ActualFrame.Height} gewählt (eigene Mindest-/Höchstgröße)");
                break;
            case MoveOutcome.Gone:
                Log.Debug($"{window.Describe()}: währenddessen geschlossen");
                break;
            case MoveOutcome.AccessDenied:
                Log.Warn($"{window.Describe()}: Zugriff verweigert. Das Programm läuft vermutlich mit " +
                         $"Administratorrechten – dafür muss {AppInfo.Name} ebenfalls als Administrator laufen.");
                break;
            default:
                Log.Warn($"{window.Describe()}: Anpassung fehlgeschlagen (Win32-Fehler {result.Win32Error})");
                break;
        }
    }

    /// <param name="appDocked">Fenster wurde von der App in einen Bereich gesetzt (für Windows normal).</param>
    private void HandleSkipped(IntPtr hwnd, SkipReason reason, WindowSnapshot? snap, Trigger trigger, bool appDocked = false)
    {
        // Maximierte/minimierte/angedockte Fenster weiter verfolgen: Monitor merken, letzten normalen Rahmen behalten.
        if (snap != null && reason is SkipReason.Maximized or SkipReason.Minimized or SkipReason.Arranged or SkipReason.FullHeight)
        {
            var monitor = _monitors.FromWindow(hwnd);
            if (monitor != null)
            {
                bool isNew = !_windows.ContainsKey(hwnd);
                var now = DateTime.UtcNow;
                var tw = GetOrAdd(hwnd, trigger == Trigger.Snapshot ? DateTime.MinValue : now, snap);
                // Maximiert, in voller Höhe oder angedockt geöffnet: kann ein Programm sein, das angedockt geschlossen wurde und
                // mit der angedockten Größe wieder aufgeht (siehe CheckReopened) – auch wenn es zuerst minimiert aufging.
                bool opening = isNew || now - tw.FirstSeen < ReopenWindow;
                // Angedockt nur beim ersten Erscheinen – später kann es der Benutzer selbst (per Tastatur) angedockt haben.
                if ((opening && reason is SkipReason.Maximized or SkipReason.FullHeight) ||
                    (isNew && reason == SkipReason.Arranged && !appDocked && trigger != Trigger.Snapshot))
                {
                    ScheduleReopenCheck(hwnd, tw, now);
                }
                // Eingefroren (Anzeigeänderung/Ersatzanzeige): Zustand von vorher behalten – Windows staucht beim
                // Umräumen Fenster auf volle Höhe, das ist kein Andocken durch den Benutzer.
                if (!Frozen)
                {
                    bool maxOrMin = reason is SkipReason.Maximized or SkipReason.Minimized;
                    // Nie normal gesehen (z. B. maximiert geöffnet oder angedockt beim Start): normale Größe bei Windows
                    // abfragen – sonst fehlt beim Wiederherstellen/Herausziehen auf einem anderen Monitor die Ausgangsbasis.
                    if ((maxOrMin || reason == SkipReason.Arranged) && !appDocked && !tw.HasNormalFrame &&
                        WindowInspector.GetNormalFrame(hwnd) is { } normal && _monitors.FromRect(normal) is { } home)
                    {
                        var homeArea = Reference(home, normal);
                        tw.Record(homeArea, normal);
                        Log.Debug($"{snap.Describe()}: normale Größe {normal.Width}×{normal.Height} auf {homeArea.DisplayName} übernommen ({WindowInspector.SkipReasonText(reason)})");
                    }
                    tw.Record(monitor, frame: null);
                    tw.WasMaxOrMin = maxOrMin;

                    // Angedockt: Bereich merken – je Konstellation und als Ausgangsbasis für Monitorwechsel.
                    if (reason == SkipReason.Arranged)
                    {
                        MonitorDescriptor area;
                        DockZone zone;
                        if (appDocked && tw.Dock is { } kept && FindMonitor(tw.DockMonitorId) is { } keptArea)
                        {
                            // Von der App gesetzt: der gewollte Bereich gilt, auch wenn das Programm seine Größe etwas geändert hat.
                            (area, zone) = (keptArea, kept);
                        }
                        else
                        {
                            if (!appDocked) LearnDivider(hwnd, monitor, snap.FrameRect);
                            area = MonitorSplit.ForZone(monitor, snap.FrameRect, SplitFor(monitor));
                            zone = DockZone.Of(snap.FrameRect, area.WorkArea);
                        }
                        bool changed = tw.Dock != zone || !string.Equals(tw.DockMonitorId, area.Key, StringComparison.OrdinalIgnoreCase);
                        tw.SetDock(area, zone, snap.FrameRect, appDocked);
                        RememberLayout(tw, area, maximized: false, zone);
                        if (changed && trigger != Trigger.Snapshot)
                            Log.Debug($"{snap.Describe()}: angedockt auf {area.DisplayName} ({zone})");
                    }
                }
                // Maximierte Fenster: Monitor je Konstellation merken.
                if (reason == SkipReason.Maximized) RememberLayout(tw, monitor, maximized: true);
            }
        }

        if (trigger == Trigger.Drag && Log.VerboseEnabled)
        {
            string what = snap?.Describe() ?? $"0x{hwnd.ToInt64():X}";
            Log.Debug($"Ignoriert ({WindowInspector.SkipReasonText(reason)}): {what}");
        }
    }

    /// <summary>Volle Höhe des Arbeitsbereichs (angedockt/aufgezogen) – nur wenn in den Einstellungen aktiviert.</summary>
    private bool IsFullHeight(WindowSnapshot snap, MonitorDescriptor monitor) =>
        _settings.TreatFullHeightAsSnapped && WindowInspector.SpansFullHeight(snap.FrameRect, monitor.WorkArea);

    private TrackedWindow GetOrAdd(IntPtr hwnd, DateTime firstSeen, WindowSnapshot? snap = null)
    {
        if (!_windows.TryGetValue(hwnd, out var tw))
        {
            tw = new TrackedWindow { FirstSeen = firstSeen };
            _windows[hwnd] = tw;
        }
        if (tw.Identity.Length == 0 && snap != null) tw.Identity = $"{snap.ProcessName}|{snap.ClassName}";
        if (snap != null) tw.SeeTitle(snap);
        return tw;
    }

    /// <summary>Fenster ist geschlossen: letzten normalen Zustand je Programm/Fensterklasse merken.</summary>
    private void Forget(IntPtr hwnd)
    {
        if (!_windows.Remove(hwnd, out var tw)) return;
        _reopenChecks.Remove(hwnd);
        RememberFree(tw);
        if (tw.Identity.Length == 0 || !tw.HasNormalFrame) return;

        PutLast(_closed, tw.Identity, ClosedWindow.Of(tw, DateTime.UtcNow)); // ans Ende (jüngster Eintrag)
        if (_closed.Count > MaxClosedWindows) _closed.Remove(_closed.MinBy(p => p.Value.LastUsedUtc).Key);
    }

    /// <summary>
    /// Beim Start der App (z. B. nach einem Update) schon offenes Fenster: nicht umräumen (nur eines, das seinen Platz fast
    /// ausfüllt, genau darauf setzen), aber das Gedächtnis des Programms übernehmen – die gemerkten Anordnungen je Konstellation
    /// und, liegt es so wie von der App angedockt (in einem Bereich eines geteilten Monitors oder wie in dieser Konstellation
    /// gemerkt), den angedockten Zustand samt freier Größe.
    /// Sonst wäre ein angedocktes Fenster nach jedem Neustart der App nur noch ein freies Fenster in Bereichsgröße, und beim
    /// nächsten Monitorwechsel ginge die Anordnung verloren.
    /// </summary>
    private void AdoptRunning(IntPtr hwnd, TrackedWindow tw)
    {
        _closed.TryGetValue(tw.Identity, out var closed);
        if (closed != null)
            foreach (var (config, layout) in closed.Layouts) tw.Layouts.TryAdd(config, layout);

        if (tw.AppDocked || !_settings.Enabled || WindowInspector.Check(hwnd, _excluded, out var snap) != SkipReason.None ||
            snap == null || _monitors.FromWindow(hwnd) is not { } physical || WindowInspector.IsFullScreen(snap, physical.Bounds))
        {
            return;
        }
        var frame = snap.FrameRect;
        MonitorDescriptor? area = null;
        var zone = DockZone.Full;
        if (closed != null && closed.Layouts.TryGetValue(CurrentConfigKey(), out var known) && known.Dock is { } knownZone &&
            FindMonitor(known.MonitorId) is { } knownArea && IsNear(frame, knownZone.On(knownArea.WorkArea), 16))
        {
            (area, zone) = (knownArea, knownZone);
        }
        else
        {
            var parts = MonitorSplit.Parts(physical, SplitFor(physical));
            // Die Lage zählt mit: Bei 50 : 50 sind beide Bereiche gleich groß.
            area = parts.FirstOrDefault(p => Covers(frame, p.WorkArea) &&
                                             (FillsArea(frame, p.WorkArea) ||
                                              (snap.CanMaximize && !HasFixedSize(snap, p) && IsFilling(frame, p.WorkArea))));
            if (parts.Count == 0 && snap.CanMaximize && IsFilling(frame, physical.WorkArea))
            {
                tw.UseFree(RememberedFree(tw));
                TryFillArea(hwnd, snap, physical, tw, Trigger.Snapshot);
                return;
            }
        }
        if (area == null) return;

        // Freie Größe von vorher als Ausgangsbasis (Herausziehen, Monitorwechsel) – die Bereichsgröße ist keine.
        var free = RememberedFree(tw);
        if (closed != null && free != null) tw.UseNormalFrom(closed, free);
        else tw.UseFree(free);
        tw.SetDock(area, zone, frame, appDocked: true);
        RememberLayout(tw, area, maximized: false, zone);
        Log.Info($"{snap.Describe()}: beim Start angedockt vorgefunden auf {area.DisplayName} ({zone})");
        TryStraighten(hwnd, snap, tw, area, zone, StraightenTolerance);
    }

    /// <summary>
    /// Neues Fenster eines Programms, dessen Fenster zuvor geschlossen wurde: nach der Schonfrist prüfen, ob es mit der
    /// alten Größe auf einem anderen Monitor geöffnet wurde (siehe <see cref="CheckReopened"/>).
    /// </summary>
    private void ScheduleReopenCheck(IntPtr hwnd, TrackedWindow tw, DateTime now)
    {
        if (tw.Identity.Length == 0 || tw.ReopenScheduled || tw.ReopenAttempts >= MaxReopenAttempts) return;
        tw.ReopenScheduled = true;
        // Beim Start der App vorgefunden: nur prüfen, wenn das Programm gerade erst gestartet ist (Autostart nach dem
        // Anmelden). Startet die App mitten in der Arbeit neu (Update), sind die Fenster so, wie der Benutzer sie will –
        // sonst würde z. B. ein eben verkleinertes Chrome wieder maximiert.
        if (tw.FirstSeen == DateTime.MinValue && !ProcessStartedRecently(hwnd))
        {
            AdoptRunning(hwnd, tw);
            return;
        }
        RemoveDeadWindows(); // gerade geschlossene Fenster sofort übernehmen, nicht erst beim nächsten Aufräumen
        if (!_closed.Remove(tw.Identity, out var closed))
        {
            // Kein geschlossenes Fenster des Programms: Ein während der Laufzeit neu geöffnetes Fenster trotzdem darauf
            // prüfen, ob es über der Teilung eines breiten Monitors liegt (nicht beim Start – die lagen schon so).
            if (tw.FirstSeen != DateTime.MinValue)
            {
                _reopenChecks[hwnd] = (now + NewWindowGrace, null);
                if (!_debounceTimer.Enabled) _debounceTimer.Start();
            }
            return;
        }
        tw.ReopenAttempts++;
        // Gemerkten Monitor je Konstellation übernehmen (z. B. nach einem Neustart).
        foreach (var (config, layout) in closed.Layouts) tw.Layouts.TryAdd(config, layout);
        _reopenChecks[hwnd] = (now + NewWindowGrace, closed);
        if (!_debounceTimer.Enabled) _debounceTimer.Start();
    }

    /// <summary>
    /// Passt ein neu geöffnetes Fenster an, wenn das Programm die Größe seines zuletzt geschlossenen Fensters von einem
    /// anderen Monitor (oder anderer Auflösung) wiederhergestellt hat – ausgehend von dessen Zustand.
    /// </summary>
    private void CheckReopened(IntPtr hwnd, ClosedWindow? closed)
    {
        try
        {
            if (!_settings.Enabled || !_windows.TryGetValue(hwnd, out var tw) || tw.InMoveSize) return;
            var reason = WindowInspector.Check(hwnd, _excluded, out var snap);
            if (snap != null) tw.SeeTitle(snap); // der endgültige Titel steht oft erst jetzt fest
            if (closed == null)
            {
                if (snap == null || _monitors.FromWindow(hwnd) is not { } screen || WindowInspector.IsFullScreen(snap, screen.Bounds))
                    return;
                // Ohne Gedächtnis maximiert über einen ganzen geteilten Monitor aufgegangen: in den Bereich.
                if (reason == SkipReason.Maximized)
                {
                    MaximizedOpenIntoArea(hwnd, snap, screen, tw, "neu geöffnet, maximiert aufgegangen");
                    return;
                }
                if (reason == SkipReason.None && TryFillArea(hwnd, snap, screen, tw, Trigger.Snapshot)) return;
                if (reason != SkipReason.None || IsFullHeight(snap, screen)) return;
                FitAcrossSplit(hwnd, snap, screen, tw, null);
                return;
            }
            if (snap == null || reason is not (SkipReason.None or SkipReason.Maximized or SkipReason.Arranged))
            {
                // Noch minimiert, unsichtbar oder verhüllt (Chrome verhüllt neue Fenster, bis sie gezeichnet sind): später
                // erneut prüfen, statt den Zustand des geschlossenen Fensters zu verlieren.
                PutBackClosed(tw, closed);
                return;
            }
            var physical = _monitors.FromWindow(hwnd);
            if (physical == null || WindowInspector.IsFullScreen(snap, physical.Bounds)) return;
            // Angedockt oder maximiert geschlossen (z. B. beim Herunterfahren): an den entsprechenden Platz – vor der Prüfung
            // auf volle Höhe, denn angedockte Fenster gehen meist mit der angedockten Größe als normale Fenster wieder auf.
            if (TryReopenArranged(hwnd, snap, reason, physical, tw, closed)) return;
            var monitor = Reference(physical, snap.FrameRect);
            bool otherMonitor = !string.Equals(closed.MonitorId, monitor.Key, StringComparison.OrdinalIgnoreCase);
            bool sameScreen = (!otherMonitor && closed.WorkArea == monitor.WorkArea) ||
                              MonitorSplit.IsSameScreen(closed.MonitorId, closed.WorkArea, monitor, SplitFor(monitor));
            bool sameSize = SizeMatches(snap.FrameRect.Size, closed.Frame.Size, closed.Scale > 0 ? monitor.Scale / closed.Scale : 1.0,
                monitor.WorkArea.Size);
            bool wasFree = IsRememberedFree(tw.Identity, closed.Frame.Size, closed.WorkArea) ||
                           IsFreeSize(closed.Frame.Size, closed.WorkArea, cutToHeight: closed.Aspect != null);
            // Steht nicht deutlich frei: wie maximiert – außer es ist die freie Größe von einem anderen (größeren) Monitor, die
            // hier nur zufällig fast den Bildschirm füllt. Die wird unten umgerechnet.
            bool oversized = wasFree && !sameScreen && sameSize && IsFilling(snap.FrameRect, monitor.WorkArea);
            if (reason == SkipReason.None && !oversized && TryFillArea(hwnd, snap, physical, tw, Trigger.Snapshot)) return;
            if (reason != SkipReason.None || (IsFullHeight(snap, physical) && !oversized)) return;
            if (FitAcrossSplit(hwnd, snap, physical, tw, closed)) return;

            if (sameScreen)
            {
                // Gleicher Monitor wie beim Schließen – das Programm hat seine Größe selbst richtig wiederhergestellt.
                Log.Debug($"{snap.Describe()}: neu geöffnet auf {monitor.DisplayName}, dort zuletzt geschlossen – unverändert");
                return;
            }

            if (!sameSize)
            {
                Log.Debug($"{snap.Describe()}: neu geöffnet auf {monitor.DisplayName}, Größe {snap.FrameRect.Width}×{snap.FrameRect.Height} " +
                          $"passt nicht zum geschlossenen Fenster ({closed.Frame.Width}×{closed.Frame.Height})");
                // Vielleicht ein anderes Fenster des Programms oder die Größe kommt erst noch: Zustand behalten.
                PutBackClosed(tw, closed);
                // Ragt es trotzdem über den Bildschirm hinaus, wenigstens in den Arbeitsbereich holen.
                var fitted = SizeCalculator.ClampToWorkArea(snap.FrameRect, monitor.WorkArea);
                if (fitted != snap.FrameRect)
                    Apply(snap, fitted, $"neu geöffnet auf {monitor.DisplayName}", "in den Arbeitsbereich eingepasst", monitor, tw);
                return;
            }

            var previous = new MonitorChange(closed.MonitorName, closed.WorkArea, closed.Frame, closed.Scale, closed.Aspect,
                closed.IsWholeWide, wasFree);
            var target = ConversionTarget(monitor, previous, snap.FrameRect);
            // Bildschirmfüllend geschlossen und mit dieser Größe wieder aufgegangen: füllt auch hier den Bildschirm bzw. Bereich.
            if (!wasFree && IsQuasiMaximized(closed.Frame.Size, closed.WorkArea, tw.CanMaximize) &&
                FillTarget(hwnd, snap, tw, target, $"neu geöffnet, füllte beim Schließen {closed.MonitorName} aus"))
            {
                return;
            }
            OnMonitorChanged(snap, previous, target, byDrag: false, tw, " (neu geöffnet, dort zuletzt geschlossen)");
        }
        catch (Exception ex)
        {
            Log.Error($"Fehler bei neu geöffnetem Fenster 0x{hwnd.ToInt64():X}", ex);
        }
    }

    /// <summary>
    /// Neu geöffnetes Fenster liegt über der Teilung eines geteilten breiten Monitors – z. B. öffnet Excel eine Mappe mit der
    /// Fenstergröße, die in der Datei gespeichert ist (womöglich auf einem ganz anderen Bildschirm). Die App holt es in den
    /// Bereich unter seiner Mitte: mit der gemerkten freien Größe des Programms (vom geschlossenen Fenster oder einem
    /// anderen offenen), sonst verkleinert mit gleicher Form. Nicht, wenn das Programm zuletzt bewusst über den ganzen
    /// breiten Monitor ging. Rückgabe: erledigt.
    /// </summary>
    private bool FitAcrossSplit(IntPtr hwnd, WindowSnapshot snap, MonitorDescriptor physical, TrackedWindow tw, ClosedWindow? closed)
    {
        if (!_settings.Enabled || Frozen || DateTime.UtcNow < tw.SuppressUntil) return false;
        double? split = SplitFor(physical);
        var parts = MonitorSplit.Parts(physical, split);
        if (!CrossesSplit(snap.FrameRect, parts.Select(p => p.WorkArea).ToList())) return false;
        if (closed is { IsWholeWide: true }) return false;

        // Ein anderes offenes Fenster des Programms geht ebenfalls über den ganzen breiten Monitor: so gewollt.
        foreach (var (other, otherTw) in _windows)
        {
            if (other == hwnd || otherTw.Identity != tw.Identity || !otherTw.HasNormalFrame) continue;
            if (otherTw.WholeWide && otherTw.WasNormal &&
                string.Equals(otherTw.MonitorId, physical.Key, StringComparison.OrdinalIgnoreCase)) return false;
        }
        // Vorlage: die letzte freie Größe des Programms – nie die eines Fensters, das den Bildschirm oder Bereich ausfüllte.
        MonitorChange? free = RememberedFree(tw, notWholeWide: true);

        var frame = snap.FrameRect;
        var target = MonitorSplit.AreaFor(physical, wholeWide: false,
            new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), split);
        string context = $"neu geöffnet über beide Bereiche von {physical.DisplayName}";
        if (free is { } previous &&
            TargetFrame(snap, previous, target, keepPosition: closed == null) is (Rectangle targetFrame, string how, var aspect, var wanted))
        {
            Apply(snap, targetFrame, context, how + ", gemerkte freie Größe", target, tw, aspect, fromFree: true, wanted);
            return true;
        }

        // Keine gemerkte Größe: mit gleicher Form so verkleinern, dass es in 90 % des Bereichs passt.
        var work = target.WorkArea;
        double f = Math.Min(1.0, Math.Min(work.Width * 0.9 / frame.Width, work.Height * 0.9 / frame.Height));
        var size = new Size((int)Math.Round(frame.Width * f), (int)Math.Round(frame.Height * f));
        var fitted = SizeCalculator.KeepClear(SizeCalculator.ClampToWorkArea(new Rectangle(frame.Location, size), work), work,
            oldHeightShare: 0, aspect: null, keepPosition: true);
        Apply(snap, fitted, context, "mit gleicher Form in den Bereich geholt", target, tw,
            _settings.PercentKeepAspectRatio ? SizeCalculator.AspectOf(frame.Size) : null);
        return true;
    }

    /// <summary>
    /// Liegt der Rahmen deutlich in mindestens zwei Bereichen eines geteilten Monitors (je mindestens 10 % der Bereichsbreite)?
    /// Ein knapp über die Teilung ragendes Fenster zählt nicht.
    /// </summary>
    internal static bool CrossesSplit(Rectangle frame, IReadOnlyList<Rectangle> areaWorks)
    {
        if (areaWorks.Count < 2) return false;
        int count = 0;
        foreach (var work in areaWorks)
        {
            int overlap = Math.Min(frame.Right, work.Right) - Math.Max(frame.Left, work.Left);
            if (overlap >= work.Width * 0.1) count++;
        }
        return count >= 2;
    }

    /// <summary>Wie lange nach seinem Start ein beim Start der App vorgefundenes Programm noch als „neu geöffnet“ gilt.</summary>
    private static readonly TimeSpan StartupReopenAge = TimeSpan.FromMinutes(5);

    /// <summary>Ist das Programm des Fensters erst vor Kurzem gestartet? Unbekannt (kein Zugriff) = nein.</summary>
    private static bool ProcessStartedRecently(IntPtr hwnd)
    {
        try
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return false;
            using var process = System.Diagnostics.Process.GetProcessById((int)pid);
            return DateTime.Now - process.StartTime < StartupReopenAge;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Prüfung „neu geöffnet“ hat (noch) nicht gepasst: Zustand des geschlossenen Fensters zurücklegen – für ein späteres
    /// Ereignis dieses Fensters (innerhalb von <see cref="ReopenWindow"/>) oder ein anderes Fenster desselben Programms.
    /// </summary>
    private void PutBackClosed(TrackedWindow tw, ClosedWindow closed)
    {
        if (tw.Identity.Length > 0) _closed.TryAdd(tw.Identity, closed);
        tw.ReopenScheduled = false;
    }

    /// <summary>
    /// Hat das Programm die alte Größe wiederhergestellt? Gleiche Pixelgröße oder – bei Programmen, die ihre Größe in
    /// logischen Einheiten speichern – um das Skalierungsverhältnis umgerechnet. Toleranz 3 % (mindestens 16 px) – die Titelleiste ist bei anderer Skalierung unterschiedlich hoch.
    /// Ist die alte Größe größer als der Bildschirm, begrenzen Programm oder Windows sie meist auf den Arbeitsbereich
    /// (WinBox: 2381 px breit gespeichert, auf 1720 px geöffnet) – eine so begrenzte Seite zählt ebenfalls als passend.
    /// </summary>
    internal static bool SizeMatches(Size actual, Size remembered, double scaleRatio, Size workArea = default)
    {
        static double Tol(double v) => Math.Max(16, v * 0.03);
        static bool Close(int a, double b) => Math.Abs(a - b) <= Tol(b);
        // Begrenzt: füllt den Arbeitsbereich (Rahmen darf etwas überstehen) und die alte Größe war mindestens so groß.
        static bool Limited(int a, double b, int work) => work > 0 && a >= work - Tol(work) && b >= a - Tol(a);
        static bool Side(int a, double b, int work) => Close(a, b) || Limited(a, b, work);
        static bool Matches(Size a, Size r, double f, Size work) =>
            Side(a.Width, r.Width * f, work.Width) && Side(a.Height, r.Height * f, work.Height);
        return Matches(actual, remembered, 1.0, workArea) || Matches(actual, remembered, scaleRatio, workArea);
    }

    private void SnapshotAllWindows()
    {
        foreach (var hwnd in WindowInspector.EnumerateTopLevelWindows())
            Process(hwnd, Trigger.Snapshot);
    }

    /// <summary>
    /// Läuft nach einer Anzeigeänderung (An-/Abdocken, Monitor ab-/angesteckt, Standby) bei jedem Timer-Tick, sobald
    /// die Mindestzeit vorbei ist: Fenster, die Windows umgeräumt hat und die seit <see cref="WindowCalmTime"/> ruhen,
    /// werden sofort angepasst. Ruhen alle Fenster seit <see cref="GlobalCalmTime"/> (spätestens nach der Höchstdauer),
    /// prüft ein letzter Durchgang alle Fenster – auch solche ohne eigenes Ereignis (z. B. nur andere Auflösung).
    /// </summary>
    private void SettleAfterDisplayChange(DateTime now)
    {
        bool adjust = _settings.Enabled && _settings.AdjustAfterDisplayChange;

        // Neuer breiter Monitor ohne Entscheidung: erst fragen, dann anordnen – sonst wären die Fenster schon nach der
        // Automatik verteilt. Gefragt wird nach einer Ruhephase, damit zwei kurz nacheinander erkannte Monitore als eine
        // Kombination kommen.
        if (WaitingForDecision(now)) return;

        var calmWindows = _movedDuringChange.Where(p => now - p.Value >= WindowCalmTime).Select(p => p.Key).ToList();
        if (calmWindows.Count > 0)
        {
            // Monitorkennungen frisch lesen: Mitten im Umbau zwischengespeicherte können schon veraltet sein.
            _monitors.Invalidate();
            bool placeholderNow = MonitorDescriptor.OnlyPlaceholders(_monitors.GetAll());
            foreach (var hwnd in calmWindows)
            {
                _movedDuringChange.Remove(hwnd);
                _pending.Remove(hwnd);
                // Auf der Ersatzanzeige nichts anpassen – der letzte Durchgang entscheidet mit dem endgültigen Stand.
                if (!placeholderNow && AdjustAfterDisplayChange(hwnd, adjust)) _adjustedThisChange++;
            }
        }

        bool calm = now - _lastLocationEvent >= GlobalCalmTime;
        if (!calm && now < _maxSettleUntil) return;

        _relayoutPending = false;
        _movedDuringChange.Clear();
        _pending.Clear();
        _monitors.Invalidate();

        var monitors = _monitors.GetAll();
        if (MonitorDescriptor.OnlyPlaceholders(monitors))
        {
            if (!_onPlaceholder)
                Log.Info($"Nur Ersatzanzeige ohne Monitor aktiv ({string.Join(", ", monitors.Select(m => $"{m.Bounds.Width}×{m.Bounds.Height}"))}, " +
                         "z. B. abgesteckt bei zugeklapptem Notebook) – Fenster werden erst angepasst, wenn wieder ein Monitor da ist");
            _onPlaceholder = true;
            return;
        }
        bool afterPlaceholder = _onPlaceholder;
        _onPlaceholder = false;

        // Zur Nachvollziehbarkeit: welche Konstellation erkannt wurde und für wie viele Fenster eine Anordnung bekannt ist.
        string configKey = CurrentConfigKey();
        int known = _windows.Values.Count(t => t.Layouts.ContainsKey(configKey));
        Log.Info($"Monitorkonstellation: {string.Join(", ", monitors.Select(m => $"{m.FriendlyName} [{m.Key}]"))}" +
                 $" – gemerkte Anordnung für {known} Fenster{(afterPlaceholder ? " (Ausgangsbasis: Stand vor der Ersatzanzeige)" : string.Empty)}");
        foreach (var hwnd in WindowInspector.EnumerateTopLevelWindows())
        {
            if (AdjustAfterDisplayChange(hwnd, adjust)) _adjustedThisChange++;
        }
        _userMovedDuringChange.Clear();
        RememberScreens();

        string how = calm ? "alle Fenster ruhen" : "Höchstdauer erreicht";
        Log.Info(adjust
            ? $"Anzeigeänderung abgeschlossen nach {(now - _displayChangeStarted).TotalSeconds:0.0} s ({how}): " +
              $"{_adjustedThisChange} Fenster angepasst, {_monitors.GetAll().Count} Monitor(e)"
            : $"Anzeigeänderung abgeschlossen ({how}), Fenster nicht angepasst " +
              $"({(_settings.Enabled ? "Anpassung nach Anzeigeänderungen ausgeschaltet" : "pausiert")})");
    }

    /// <summary>
    /// Passt ein Fenster nach einer Anzeigeänderung an, falls es jetzt auf einem anderen Monitor liegt oder sein Monitor
    /// einen anderen Arbeitsbereich hat – ausgehend vom gemerkten Zustand vor der Änderung. Rückgabe: angepasst.
    /// </summary>
    private bool AdjustAfterDisplayChange(IntPtr hwnd, bool adjust)
    {
        try
        {
            var reason = WindowInspector.Check(hwnd, _excluded, out var snap);
            if (reason == SkipReason.Invalid)
            {
                Forget(hwnd);
                return false;
            }

            // Vom Benutzer währenddessen verschoben: nichts zurücksetzen, nach dem Umbau nur den Stand übernehmen.
            if (_userMovedDuringChange.Contains(hwnd))
            {
                if (!Frozen) Process(hwnd, Trigger.Snapshot);
                return false;
            }

            if (snap != null && reason is SkipReason.None or SkipReason.Maximized or SkipReason.Arranged && _settings.Enabled &&
                _windows.TryGetValue(hwnd, out var known) && _monitors.FromWindow(hwnd) is { } current)
            {
                // Zuerst: Ist diese Monitorkonstellation bekannt, kommt das Fenster dorthin zurück, wo es zuletzt war –
                // vor allem anderen, damit die von Windows umgeräumte Position nicht als neue Anordnung gemerkt wird.
                if (_settings.RestoreLayoutPerConfiguration &&
                    TryRestoreLayout(hwnd, snap, reason, current, known, out bool restored))
                {
                    return restored;
                }

                // Sonst: maximierte und angedockte Fenster auf den entsprechenden Platz der neuen Konstellation.
                if (adjust && TryMapArrangement(hwnd, snap, current, known, out bool mapped)) return mapped;
            }

            if (reason != SkipReason.None || snap == null)
            {
                HandleSkipped(hwnd, reason, snap, Trigger.Snapshot);
                return false;
            }

            var physical = _monitors.FromWindow(hwnd);
            if (physical == null || WindowInspector.IsFullScreen(snap, physical.Bounds)) return false;

            _windows.TryGetValue(hwnd, out var tw);
            if (tw is { AppDocked: true })
            {
                if (adjust && tw.Dock is { } place && FindMonitor(tw.DockMonitorId) is { } placeArea &&
                    TryStraighten(hwnd, snap, tw, placeArea, place, StraightenTolerance))
                {
                    return true;
                }
                HandleSkipped(hwnd, SkipReason.Arranged, snap, Trigger.Snapshot, appDocked: true);
                return false;
            }
            var monitor = Reference(physical, snap.FrameRect);
            // Volle Höhe: angedockt lassen – außer das Fenster war vorher normal und erst Windows hat es beim Umräumen
            // auf die Höhe des (kleineren) Bildschirms gestaucht. Ebenso, wenn es vorher deutlich frei stand und jetzt fast füllt.
            bool filling = snap.CanMaximize && IsFilling(snap.FrameRect, monitor.WorkArea);
            bool squeezed = tw is { WasNormal: true, HasNormalFrame: true } &&
                            (IsFullHeight(snap, monitor) || (filling && tw.FrameIsFree));
            if (IsFullHeight(snap, monitor) && !squeezed)
            {
                if (adjust && tw != null && TryFillArea(hwnd, snap, physical, tw, Trigger.Snapshot)) return true;
                HandleSkipped(hwnd, SkipReason.FullHeight, snap, Trigger.Snapshot);
                return false;
            }

            if (tw is not { HasNormalFrame: true })
            {
                GetOrAdd(hwnd, DateTime.MinValue, snap).Record(monitor, snap.FrameRect);
                return false;
            }

            bool otherMonitor = !string.Equals(tw.MonitorId, monitor.Key, StringComparison.OrdinalIgnoreCase);
            bool otherWorkArea = tw.WorkArea != monitor.WorkArea;
            if ((!otherMonitor && !otherWorkArea) || MonitorSplit.IsSameScreen(tw.MonitorId, tw.WorkArea, monitor, SplitFor(monitor)))
            {
                if (squeezed && adjust && snap.FrameRect != tw.Frame)
                {
                    // Zurück auf demselben Monitor, aber von Windows gestaucht: alte Größe wiederherstellen.
                    Apply(snap, tw.Frame, $"zurück auf {monitor.DisplayName}", "Größe von vor der Anzeigeänderung", monitor, tw,
                        tw.Aspect, tw.FrameIsFree, tw.Wanted);
                    return true;
                }
                if (adjust && filling && TryFillArea(hwnd, snap, physical, tw, Trigger.Snapshot)) return true;
                tw.Record(monitor, snap.FrameRect);
                RememberLayout(tw, monitor, maximized: false);
                return false;
            }

            var previous = Basis(tw);
            var target = SameSideTarget(tw, physical, previous) ?? ConversionTarget(monitor, previous, snap.FrameRect);
            // Füllte vorher seinen Bildschirm bzw. Bereich aus: auch auf dem neuen – vor dem Merken der von Windows gesetzten Größe.
            if (adjust && IsQuasiMaximized(tw) && FillTarget(hwnd, snap, tw, target, $"füllte {previous.OldMonitorName} aus"))
                return true;
            tw.Record(monitor, snap.FrameRect, adjust ? BeforeAdjusting : null);
            RememberLayout(tw, monitor, maximized: false);
            if (!adjust) return false;

            OnMonitorChanged(snap, previous, target, byDrag: false, tw);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Fehler bei Fenster 0x{hwnd.ToInt64():X} nach der Anzeigeänderung", ex);
            return false;
        }
    }

    /// <summary>
    /// Freies Fenster nach einer Anzeigeänderung, sein Monitor bzw. Bereich ist nicht mehr angeschlossen: Lag es ganz links
    /// bzw. rechts (linker/rechter Bereich eines geteilten Monitors, linker/rechter von mehreren Monitoren), kommt es auf die
    /// gleiche Seite – in den Bereich des geteilten Monitors, auf dem es jetzt liegt, bzw. auf den Monitor derselben Seite.
    /// Windows legt die Fenster beim Wechsel irgendwohin (nach einer Ersatzanzeige alle nach links oben). null = keine Seite.
    /// </summary>
    private MonitorDescriptor? SameSideTarget(TrackedWindow tw, MonitorDescriptor physical, MonitorChange previous)
    {
        if (previous.WholeWide || FindMonitor(tw.MonitorId) != null) return null;
        int index = MonitorSplit.PartIndex(tw.MonitorId);
        int? side = index >= 1
            ? (index == 1 ? 1 : 2)
            : PreviousSide(tw.Last is { } l && string.Equals(l.MonitorId, tw.MonitorId, StringComparison.OrdinalIgnoreCase)
                ? l
                : new LayoutEntry(tw.MonitorId, false));
        if (side is not { } s) return null;
        return SideArea(MonitorSplit.Parts(physical, SplitFor(physical)), s) ?? SameSideMonitor(s);
    }

    /// <summary>
    /// Stellt die gemerkte Anordnung für die aktuelle Monitorkonstellation wieder her.
    /// Gemerkt ist nur der Monitor: Normale Fenster werden dorthin umgerechnet (vom letzten nicht-maximierten Zustand aus),
    /// maximierte bleiben maximiert.
    /// Rückgabe true = für diese Konstellation ist eine Anordnung bekannt (das Fenster ist damit erledigt);
    /// <paramref name="restored"/> = es wurde tatsächlich verschoben.
    /// </summary>
    private bool TryRestoreLayout(IntPtr hwnd, WindowSnapshot snap, SkipReason reason, MonitorDescriptor physical,
        TrackedWindow tw, out bool restored)
    {
        restored = false;
        if (!tw.Layouts.TryGetValue(CurrentConfigKey(), out var entry)) return false;

        // Maximiert/angedockt gegenüber frei: Hat sich das seitdem geändert, gilt die normale Logik. Maßgeblich ist der
        // Zustand vor der Anzeigeänderung – Windows räumt angedockte Fenster dabei um.
        bool isMaximized = reason == SkipReason.Maximized;
        bool arrangedNow = isMaximized || reason == SkipReason.Arranged || tw.AppDocked;
        bool wasArranged = tw.Last?.IsArranged ?? arrangedNow;
        bool wasFull = tw.Last is { } state ? state.Maximized || state.Dock is { IsFull: true } : isMaximized;
        // Bildschirmfüllend, ohne angedockt oder maximiert zu sein: gehört ebenso auf einen gemerkten angeordneten Platz – und
        // umgekehrt ein inzwischen maximiertes dorthin, wo es den Bildschirm so ausfüllte.
        bool filled = !wasArranged && IsQuasiMaximized(tw);
        if (entry.IsArranged && !wasArranged && !filled) return false;
        if (!entry.IsArranged && wasArranged && !(entry.Filled && wasFull)) return false;

        var target = FindMonitor(entry.MonitorId);
        if (target == null) return false;

        if (entry.Maximized)
        {
            if (isMaximized && string.Equals(physical.Key, target.Whole.Key, StringComparison.OrdinalIgnoreCase))
            {
                // Schon richtig: trotzdem als letzte Anordnung merken – Ausgangsbasis für den nächsten Wechsel, sonst gälte
                // noch die der Konstellation davor (samt einem veralteten Andock-Zustand).
                ClearStaleDock(tw, target);
                RememberLayout(tw, target.Whole, maximized: true, own: true);
                return true;
            }
            restored = MaximizeOn(hwnd, snap, tw, target, "Anordnung wiederhergestellt (bekannte Monitorkonstellation)");
            return true;
        }

        if (entry.Dock is { } zone)
        {
            restored = DockInto(hwnd, snap, tw, target, zone, "Anordnung wiederhergestellt (bekannte Monitorkonstellation)");
            return true;
        }

        if (wasArranged) // jetzt maximiert oder angedockt, dort füllte es den Bildschirm aus
        {
            if (isMaximized && !target.IsPart && string.Equals(physical.Key, target.Key, StringComparison.OrdinalIgnoreCase))
            {
                ClearStaleDock(tw, target);
                RememberLayout(tw, target, maximized: true, own: true);
                return true;
            }
            restored = FillTarget(hwnd, snap, tw, target, "füllte diesen Platz aus (bekannte Monitorkonstellation)");
            return restored;
        }

        var current = Reference(physical, snap.FrameRect);
        // Gemerkt ist der Monitor; liegt das Fenster schon auf diesem Bildschirm (ganz oder in einem Bereich), gilt die
        // normale Logik – sie erkennt auch von Windows gestauchte Fenster.
        if (string.Equals(current.Whole.Key, target.Whole.Key, StringComparison.OrdinalIgnoreCase)) return false;

        // Normales Fenster: angedockte/Vollbild-Fenster nicht anfassen (volle Höhe nur, wenn nicht erst Windows gestaucht hat).
        if (reason != SkipReason.None || WindowInspector.IsFullScreen(snap, physical.Bounds) ||
            (IsFullHeight(snap, current) && !tw.WasNormal))
        {
            return false;
        }

        // Gemerkt ist nur der Monitor. Größe und Position werden wie bei jedem Monitorwechsel vom letzten
        // nicht-maximierten Zustand aus umgerechnet – Änderungen auf dem anderen Monitor bleiben so erhalten.
        if (!tw.HasNormalFrame) return false;
        var previous = Basis(tw);
        // Ganzer geteilter Monitor gemerkt: Bereich nach der übertragenen Lage der Fenstermitte (bzw. der ganze Monitor, wenn
        // sich die Größe auf einen ganzen breiten Monitor bezog).
        if (!target.IsPart && previous.OldWorkArea.Width > 0)
        {
            var old = previous.OldWorkArea;
            double relX = (previous.OldFrame.Left + previous.OldFrame.Width / 2.0 - old.Left) / old.Width;
            var center = new Point(target.WorkArea.Left + (int)(relX * target.WorkArea.Width), target.WorkArea.Top);
            target = MonitorSplit.AreaFor(target, previous.WholeWide, center, SplitFor(target));
        }
        if (filled && FillTarget(hwnd, snap, tw, target, $"füllte {previous.OldMonitorName} aus (gemerkter Monitor dieser Konstellation)"))
        {
            restored = true;
            return true;
        }
        if (TargetFrame(snap, previous, target, keepPosition: false) is not (Rectangle targetFrame, string how, var aspect, var wanted))
            return false;

        Apply(snap, targetFrame, $"{previous.OldMonitorName} → {target.DisplayName} (gemerkter Monitor dieser Konstellation)",
            how, target, tw, aspect, previous.IsFree, wanted);
        restored = true;
        return true;
    }

    /// <summary>Breite Monitore der aktuellen Konstellation ohne Entscheidung (siehe <see cref="MonitorSplit.NeedsDecision"/>).</summary>
    private List<MonitorDescriptor> UndecidedMonitors()
    {
        if (!_settings.AskForNewMonitors) return [];
        return _monitors.GetAll()
            .Where(m => !_decisionPostponed.Contains(m.Key) && MonitorSplit.NeedsDecision(m, _profiles.Get(m.Key)))
            .ToList();
    }

    /// <summary>Während einer Anzeigeänderung: true = mit dem Anordnen warten, weil eine Entscheidung aussteht.</summary>
    private bool WaitingForDecision(DateTime now)
    {
        if (_decisionAsked)
        {
            if (now - _decisionAskedAt < DecisionTimeout) return true;
            Log.Warn("Keine Antwort zur Monitorbehandlung – Fenster werden vorerst automatisch angeordnet");
            _decisionAsked = false;
            foreach (var m in UndecidedMonitors()) _decisionPostponed.Add(m.Key);
            return false;
        }

        if (MonitorDescriptor.OnlyPlaceholders(_monitors.GetAll())) return false; // Ersatzanzeige: nichts zu fragen
        _profiles.Touch(_monitors.GetAll(), DateTime.UtcNow);
        if (UndecidedMonitors().Count == 0) return false;

        // Ruhephase nach der letzten Anzeigeänderung und Fensterbewegung abwarten.
        var quietSince = _lastLocationEvent > _lastDisplayChangeAt ? _lastLocationEvent : _lastDisplayChangeAt;
        if (_decisionDueAt == DateTime.MinValue || _decisionDueAt < quietSince + DecisionQuietTime)
            _decisionDueAt = quietSince + DecisionQuietTime;
        if (now < _decisionDueAt) return true;

        _decisionDueAt = DateTime.MinValue;
        return AskForDecision(now);
    }

    /// <summary>Fragt die Oberfläche nach der Behandlung der neuen breiten Monitore. Rückgabe: Es wird gefragt.</summary>
    private bool AskForDecision(DateTime now)
    {
        var undecided = UndecidedMonitors();
        if (undecided.Count == 0 || MonitorDecisionNeeded == null) return false;
        _decisionAsked = true;
        _decisionAskedAt = now;
        Log.Info($"Neuer breiter Monitor: {string.Join(", ", undecided.Select(m => $"{m.FriendlyName} ({m.Bounds.Width}×{m.Bounds.Height})"))} – " +
                 "frage, ob ein Bildschirm oder zwei Bereiche");
        MonitorDecisionNeeded.Invoke(undecided);
        return true;
    }

    /// <summary>
    /// Antwort auf <see cref="MonitorDecisionNeeded"/>: je Monitor zwei Bereiche (mit Anteil links) oder ein Bildschirm;
    /// null = „später“ (in dieser Sitzung nicht erneut fragen, vorerst automatisch). Danach geht eine wartende
    /// Neuanordnung weiter.
    /// </summary>
    public void ApplyMonitorDecisions(IReadOnlyDictionary<string, (bool Split, double LeftPercent)?> decisions)
    {
        foreach (var (key, decision) in decisions)
        {
            if (decision is { } d)
            {
                _profiles.SetChoice(key, d.Split, d.Split ? d.LeftPercent : _profiles.Get(key)?.LeftPercent);
                Log.Info($"Monitor {_profiles.Get(key)?.Name} [{key}]: {(d.Split ? $"zwei Bereiche ({d.LeftPercent:0} : {100 - d.LeftPercent:0})" : "ein Bildschirm")}");
            }
            else
            {
                _decisionPostponed.Add(key);
                Log.Info($"Monitor [{key}]: später entscheiden – vorerst automatisch");
            }
        }
        _decisionAsked = false;
        if (_relayoutPending && !_debounceTimer.Enabled) _debounceTimer.Start();
    }

    /// <summary>Schlüssel der aktuellen Monitorkonstellation: Geräte-IDs aller angeschlossenen Monitore.</summary>
    private string CurrentConfigKey() =>
        string.Join("|", _monitors.GetAll().Select(m => m.Key).OrderBy(id => id, StringComparer.OrdinalIgnoreCase));

    // --- Breite Monitore und angedockte Fenster --------------------------------------------

    /// <summary>
    /// Anteil des linken Bereichs eines geteilten Monitors: vom Windows-Teiler übernommen (siehe <see cref="LearnDivider"/>),
    /// sonst aus den Einstellungen; null = breite Monitore nicht teilen.
    /// </summary>
    private double? SplitFor(MonitorDescriptor monitor) =>
        MonitorSplit.Decide(monitor.Whole, _profiles.Get(monitor.Whole.Key), _settings.SplitWideMonitors, _settings.SplitLeftPercent);

    /// <summary>
    /// Hat der Benutzer den Windows-Teiler zwischen zwei nebeneinander angedockten Fenstern verschoben, folgt die Teilung des
    /// Monitors diesem Teiler – für das Umrechnen, „Maximieren auf einen Bereich“ und den Wechsel zu Bild-neben-Bild.
    /// </summary>
    private void LearnDivider(IntPtr hwnd, MonitorDescriptor physical, Rectangle frame)
    {
        if (physical.IsPart || SplitFor(physical) == null) return;
        foreach (var (other, otherTw) in _windows)
        {
            if (other == hwnd || otherTw.Dock == null || otherTw.AppDocked || !IsWindowArranged(other) || IsIconic(other)) continue;
            if (MonitorSplit.DividerPercent(physical.WorkArea, frame, WindowInspector.GetFrameBounds(other)) is not double percent)
                continue;
            if (Math.Abs(percent - (SplitFor(physical) ?? 50)) < 0.5) return;
            _profiles.SetLearnedPercent(physical.Key, percent);
            Log.Info($"Teilung von {physical.DisplayName} folgt dem Windows-Teiler: {percent:0.#} : {100 - percent:0.#}");
            return;
        }
    }

    /// <summary>Bezugsbereich eines freien Fensters: bei geteilten breiten Monitoren der Bereich, sonst der Monitor.</summary>
    private MonitorDescriptor Reference(MonitorDescriptor physical, Rectangle frame) =>
        MonitorSplit.ForFrame(physical, frame, SplitFor(physical));

    /// <summary>
    /// Ziel einer Umrechnung auf einen anderen Monitor. Der Bereich wird nach der Lage des Fensters gewählt, nicht nach
    /// seiner (noch nicht umgerechneten) Breite – sonst würde ein in Pixeln breites Fenster vom Laptop auf den ganzen
    /// breiten Monitor bezogen (siehe <see cref="MonitorSplit.AreaFor"/>).
    /// </summary>
    /// <param name="current">Bezugsbereich nach dem aktuellen Rahmen.</param>
    private MonitorDescriptor ConversionTarget(MonitorDescriptor current, MonitorChange previous, Rectangle frame)
    {
        var whole = current.Whole;
        var center = new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);
        return MonitorSplit.AreaFor(whole, previous.WholeWide, center, SplitFor(whole));
    }

    /// <summary>Monitor oder Bereich mit dieser Kennung in der aktuellen Konstellation.</summary>
    private MonitorDescriptor? FindMonitor(string key)
    {
        var all = _monitors.GetAll();
        var found = MonitorSplit.WithParts(all, SplitFor).FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));
        if (found != null) return found;
        // Teilung ausgeschaltet, aber ein Bereich gemerkt: den Bereich mit der zuletzt gültigen Teilung nachbilden, damit
        // ein dort angedocktes Fenster an derselben Stelle bleibt (statt seinen Anteil auf den ganzen Monitor zu beziehen).
        return MonitorSplit.WithParts(all.Where(m => MonitorSplit.IsWide(m.Bounds)),
                m => _profiles.Get(m.Key)?.LeftPercent ?? _settings.SplitLeftPercent)
            .FirstOrDefault(m => m.IsPart && string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Setzt ein Fenster angedockt in <paramref name="zone"/> von <paramref name="area"/> (ein maximiertes wird dabei
    /// normal). Windows kennt so gesetzte Fenster nicht als angedockt; die App erkennt sie an ihrem Rahmen.
    /// Gesetzt wird aufs Pixel genau, wie Windows es tut: Der linke Bereich endet, wo der rechte beginnt. Dazwischen
    /// schimmern nur die feinen, halb durchsichtigen Fensterränder. Rückgabe: Das Fenster wurde verändert.
    /// </summary>
    private bool DockInto(IntPtr hwnd, WindowSnapshot snap, TrackedWindow tw, MonitorDescriptor area, DockZone zone, string context)
    {
        Rectangle target = zone.On(area.WorkArea);
        bool zoomed = IsZoomed(hwnd);
        // Von Windows selbst angedockt: Rundung um einen Pixel lassen, sonst verlöre das Fenster für nichts seinen Andock-Zustand.
        if (!zoomed && (snap.FrameRect == target || tw.Refuses(target, snap.FrameRect) ||
                        (IsWindowArranged(hwnd) && IsNear(snap.FrameRect, target, 1))))
        {
            tw.SetDock(area, zone, snap.FrameRect, appDocked: !IsWindowArranged(hwnd) || tw.AppDocked);
            RememberLayout(tw, area, maximized: false, zone, own: true);
            if (tw.AppDocked) StartDockGuard(tw);
            return false;
        }

        tw.SuppressUntil = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        var result = WindowMover.Dock(hwnd, target, area.Whole.WorkArea);
        if (result.Outcome == MoveOutcome.Gone)
        {
            Log.Debug($"{snap.Describe()}: beim Andocken geschlossen");
            return false;
        }
        // Liegt schon (fast) dort, und das Programm lässt es nicht genauer zu – kein fehlender Zugriff.
        bool ownSize = !zoomed && result is { Outcome: MoveOutcome.AccessDenied, Win32Error: 0 } &&
                       IsNear(result.ActualFrame, target, StraightenTolerance);
        if (!ownSize && result.Outcome is not (MoveOutcome.Ok or MoveOutcome.Partial))
        {
            tw.DockDenied = result.Outcome == MoveOutcome.AccessDenied;
            Log.Warn($"{snap.Describe()}: konnte nicht in {area.DisplayName} gesetzt werden ({result.Outcome})");
            return false;
        }

        tw.WasNormal = false;
        tw.WasMaxOrMin = false;
        tw.SetDock(area, zone, result.ActualFrame, appDocked: true);
        tw.NoteDocked(target, result.ActualFrame);
        RememberLayout(tw, area, maximized: false, zone, own: true);
        StartDockGuard(tw);
        // Nicht genau angekommen: gleich noch einmal, falls das Programm nur beschäftigt war (z. B. mit einem Skalierungswechsel).
        if (result.ActualFrame != target && !tw.Refuses(target, result.ActualFrame)) Schedule(hwnd, Trigger.Location);
        if (!zoomed && result.ActualFrame == snap.FrameRect) return false;
        string where = zone.IsFull ? "füllt den Bereich" : $"Bereich {zone}";
        string own = result.ActualFrame == target ? string.Empty : $" statt {target.Width}×{target.Height}, vom Programm so gewählt";
        Log.Info($"{snap.Describe()}: {context}; angedockt auf {area.DisplayName}, {where} " +
                 $"({result.ActualFrame.Width}×{result.ActualFrame.Height}{own})");
        return true;
    }

    /// <summary>Liegt ein Fenster nicht genau, aber höchstens <paramref name="tolerance"/> Pixel neben seinem Platz?</summary>
    internal static bool IsSlightlyOff(Rectangle frame, Rectangle target, int tolerance) =>
        frame != target && IsNear(frame, target, tolerance);

    /// <summary>
    /// Liegt ein angedocktes Fenster neben seinem Platz, ohne deutlich frei zu stehen – höchstens <paramref name="tolerance"/>
    /// Pixel daneben oder (füllt es einen ganzen Bereich) immer noch fast so groß wie der Bereich?
    /// </summary>
    internal static bool IsMisplaced(Rectangle frame, DockZone zone, Rectangle work, int tolerance)
    {
        var target = zone.On(work);
        return IsSlightlyOff(frame, target, tolerance) || (frame != target && zone.IsFull && IsFilling(frame, work));
    }

    /// <summary>
    /// Angedocktes Fenster liegt neben seinem Platz (siehe <see cref="IsMisplaced"/>): wieder genau dorthin. Nicht, solange der
    /// Benutzer es bewegt, und nicht endlos gegen ein Programm, das seine Größe selbst bestimmt. Rückgabe: erledigt.
    /// </summary>
    private bool TryStraighten(IntPtr hwnd, WindowSnapshot snap, TrackedWindow tw, MonitorDescriptor area, DockZone zone, int tolerance)
    {
        if (Frozen || !_settings.Enabled || tw.InMoveSize || IsZoomed(hwnd)) return false;
        var target = zone.On(area.WorkArea);
        var now = DateTime.UtcNow;
        if (!IsMisplaced(snap.FrameRect, zone, area.WorkArea, tolerance) || !tw.MayStraighten(target, snap.FrameRect, now)) return false;
        if (MouseButtonDown())
        {
            Schedule(hwnd, Trigger.Location); // vielleicht zieht der Benutzer gerade – nach dem Loslassen
            return true;
        }
        tw.NoteStraightened(now);
        var (docked, fixes, until) = (tw.AppDocked, tw.DockGuardFixes, tw.DockGuardUntil);
        var f = snap.FrameRect;
        DockInto(hwnd, snap, tw, area, zone, $"lag nicht genau an seinem Platz ({f.Width}×{f.Height} bei {f.Left},{f.Top})");
        if (docked) (tw.DockGuardFixes, tw.DockGuardUntil) = (fixes, until);
        return true;
    }

    /// <summary>Bereich, den das Fenster (fast) ausfüllt (siehe <see cref="IsFilling"/>); -1 = keiner, es steht deutlich frei.</summary>
    internal static int FillIndex(Rectangle frame, IReadOnlyList<Rectangle> areas)
    {
        for (int i = 0; i < areas.Count; i++)
            if (IsFilling(frame, areas[i])) return i;
        return -1;
    }

    /// <summary>
    /// Frei ist ein Fenster nur, wenn es deutlich von den Rändern entfernt liegt. Eines, das einen Bereich bzw. den ganzen
    /// Bildschirm fast ausfüllt, wird wie ein maximiertes behandelt und genau eingepasst: in einen Bereich angedockt, auf einem
    /// ungeteilten Monitor maximiert (im Hintergrund nur auf dessen Größe gesetzt). So gehen Programme auf, die sich nur ihre angedockte Größe merken; auch wer ein Fenster
    /// am Rand so groß zieht, will es füllend. Seine letzte freie Größe bleibt für später gemerkt. Rückgabe: erledigt.
    /// </summary>
    private bool TryFillArea(IntPtr hwnd, WindowSnapshot snap, MonitorDescriptor physical, TrackedWindow tw, Trigger trigger)
    {
        if (tw.AppDocked || Frozen || !_settings.Enabled || tw.InMoveSize || IsZoomed(hwnd) || _reopenChecks.ContainsKey(hwnd)) return false;
        var now = DateTime.UtcNow;
        // Gerade aufgegangen: erst die Prüfung „neu geöffnet“ (sie kennt die gemerkte Anordnung).
        if (now - tw.FirstSeen < NewWindowGrace || (!tw.ReopenScheduled && now - tw.FirstSeen < ReopenWindow)) return false;
        // Von Windows angedockt, vom Programm danach leicht verändert (z. B. ein Viertel): zurück an diesen Platz.
        if (tw.Dock is { } zone && FindMonitor(tw.DockMonitorId) is { } docked && !HasFixedSize(snap, docked) &&
            string.Equals(docked.Whole.Key, physical.Key, StringComparison.OrdinalIgnoreCase) &&
            IsSlightlyOff(snap.FrameRect, zone.On(docked.WorkArea), AlignTolerance) &&
            TryStraighten(hwnd, snap, tw, docked, zone, AlignTolerance))
        {
            return true;
        }

        bool widened = tw.WidenedByHand == snap.FrameRect.Size;
        List<MonitorDescriptor> areas = [.. MonitorSplit.Parts(physical, SplitFor(physical))];
        // Über beide Bereiche nur, wenn der Benutzer es selbst so groß gezogen hat – sonst siehe FitAcrossSplit.
        if (areas.Count == 0 || trigger == Trigger.Drag) areas.Add(physical);
        if (widened) areas.RemoveAll(a => a.IsPart);
        int index = FillIndex(snap.FrameRect, areas.Select(a => a.WorkArea).ToList());
        if (index < 0) return false;
        var area = areas[index];
        var (frame, work) = (snap.FrameRect, area.WorkArea);
        bool near = IsNear(frame, work, AlignTolerance);
        if (HasFixedSize(snap, area) || (!near && !snap.CanMaximize) || !tw.MayStraighten(work, frame, now)) return false;
        if (MouseButtonDown())
        {
            Schedule(hwnd, Trigger.Location); // vielleicht zieht der Benutzer gerade – nach dem Loslassen
            return true;
        }

        tw.SeeTitle(snap);
        if (frame != work) tw.NoteStraightened(now);
        string context = near
            ? $"lag nicht genau an seinem Platz ({frame.Width}×{frame.Height} bei {frame.Left},{frame.Top})"
            : $"steht nicht deutlich frei ({frame.Width}×{frame.Height} von {work.Width}×{work.Height})";
        // Maximieren holte ein Fenster im Hintergrund nach vorn: das nur genau auf die Größe des Bildschirms setzen.
        if (area.IsPart || !snap.CanMaximize || GetForegroundWindow() != hwnd || !MaximizeOn(hwnd, snap, tw, area, context))
            DockInto(hwnd, snap, tw, area, DockZone.Full, context);
        return true;
    }

    /// <summary>
    /// Maximiertes Fenster auf <paramref name="monitor"/>: Ein Andock-Zustand von einem anderen Monitor ist veraltet und wird
    /// vergessen – sonst würde das Fenster beim Verkleinern als „angedockt auf einen anderen Monitor verschoben“ behandelt.
    /// Einer auf demselben Monitor bleibt (verkleinert kommt es dorthin zurück).
    /// </summary>
    private void ClearStaleDock(TrackedWindow tw, MonitorDescriptor monitor)
    {
        if (tw.Dock != null && !string.Equals(FindMonitor(tw.DockMonitorId)?.Whole.Key, monitor.Whole.Key, StringComparison.OrdinalIgnoreCase))
            tw.ClearDock();
    }

    private static void StartDockGuard(TrackedWindow tw)
    {
        tw.DockGuardUntil = DateTime.UtcNow + DockGuardTime;
        tw.DockGuardFixes = 0;
        tw.FullScreenNoted = false;
    }

    /// <summary>Hat der Benutzer innerhalb von <paramref name="within"/> Maus oder Tastatur benutzt? Unbekannt = ja.</summary>
    private static bool RecentUserInput(TimeSpan within)
    {
        var info = new LASTINPUTINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return true;
        return unchecked((uint)Environment.TickCount - info.dwTime) < within.TotalMilliseconds;
    }

    /// <summary>
    /// Kurz nachdem die App ein Fenster angedockt hat, verändert das Programm oder Windows es selbst wieder – Outlook z. B.
    /// zieht sich nach einem Monitorwechsel als normales Fenster mit dem Rechteck eines maximierten über den ganzen Monitor
    /// samt Taskleiste auf, andere maximieren sich. Der Benutzer war es nicht (Ziehen und Andocken per Tastatur kommen anders
    /// an, Maximieren zählt nur ohne gerade erfolgte Eingabe): zurück
    /// in den Bereich – höchstens <see cref="MaxDockGuardFixes"/>-mal, damit die App nie dauerhaft gegen ein Programm ankämpft.
    /// Ein echtes Vollbild (genau der Monitor) und ein Wechsel auf einen anderen Monitor bleiben unberührt. Rückgabe: erledigt.
    /// </summary>
    private bool TryKeepDock(IntPtr hwnd, WindowSnapshot snap, MonitorDescriptor physical, TrackedWindow tw)
    {
        if (!tw.AppDocked || tw.Dock is not { } zone || tw.InMoveSize || Frozen || !_settings.Enabled) return false;
        if (DateTime.UtcNow >= tw.DockGuardUntil || tw.DockGuardFixes >= MaxDockGuardFixes) return false;
        if (IsNear(snap.FrameRect, tw.DockFrame) || IsNear(snap.FrameRect, physical.Bounds, 1)) return false;
        // Maximiert: nur, wenn der Benutzer gerade nichts getan hat (Doppelklick, Schaltfläche und Win+Pfeil sind Eingaben).
        if (IsZoomed(hwnd) && RecentUserInput(TimeSpan.FromSeconds(2))) return false;
        if (FindMonitor(tw.DockMonitorId) is not { } area ||
            !string.Equals(area.Whole.Key, physical.Key, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (!IsZoomed(hwnd) && IsMisplaced(snap.FrameRect, zone, area.WorkArea, StraightenTolerance)) return false; // siehe TryStraighten
        int fixes = tw.DockGuardFixes + 1;
        var until = tw.DockGuardUntil;
        DockInto(hwnd, snap, tw, area, zone,
            $"vom Programm gleich wieder verändert ({snap.FrameRect.Width}×{snap.FrameRect.Height})");
        tw.DockGuardFixes = fixes;
        tw.DockGuardUntil = until;
        return true;
    }

    /// <summary>
    /// Maximiert ein Fenster auf dem Monitor von <paramref name="target"/>. Das Wiederherstellungsrechteck wird vom
    /// letzten nicht-maximierten Zustand aus umgerechnet, damit das Fenster beim Verkleinern schon passt.
    /// </summary>
    private bool MaximizeOn(IntPtr hwnd, WindowSnapshot snap, TrackedWindow tw, MonitorDescriptor target, string context)
    {
        // Nur eine wirklich freie Größe taugt als Wiederherstellungsgröße – sonst bliebe das Fenster beim Verkleinern so groß
        // wie der Bildschirm (siehe TrackedWindow.Free).
        tw.SeeTitle(snap);
        var free = FreeFor(tw);
        double? normalAspect = _settings.PercentKeepAspectRatio ? free?.IntendedAspect : null;
        // Wiederherstellungsgröße auf den Bereich beziehen, in dem das Fenster liegt (nicht auf den ganzen breiten Monitor –
        // sonst würde ein 60-%-Fenster vom Laptop beim Verkleinern 60 % von 3440 Pixeln).
        var area = target;
        if (free is { OldWorkArea.Width: > 0 } known && !target.IsPart)
        {
            double relX = (known.OldFrame.Left + known.OldFrame.Width / 2.0 - known.OldWorkArea.Left) / known.OldWorkArea.Width;
            var center = new Point(target.WorkArea.Left + (int)(relX * target.WorkArea.Width), target.WorkArea.Top);
            area = MonitorSplit.AreaFor(target, known.WholeWide, center, SplitFor(target));
        }
        var (normal, wanted) = free is { } f
            ? FreeFrame(f, area, f.OldFrame, keepPosition: false, normalAspect)
            : (DefaultFreeFrame(area.WorkArea), null);

        tw.SuppressUntil = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        bool ok = WindowMover.MoveMaximized(hwnd, normal);
        if (!ok)
        {
            Log.Warn($"{snap.Describe()}: konnte nicht auf {target.Whole.DisplayName} maximiert werden");
            return false;
        }

        // Ohne bekannte freie Größe ist die übliche nur ein Vorschlag für Windows – nie als Größe des Fensters merken.
        tw.Record(area, normal, free: free != null);
        tw.KeepAspect(normalAspect, normal.Size);
        tw.KeepWanted(wanted, normal.Size);
        tw.WasNormal = false;
        RememberLayout(tw, target.Whole, maximized: true, own: true);
        Log.Info($"{snap.Describe()}: {context}; maximiert auf {target.Whole.DisplayName}");
        return true;
    }

    /// <summary>
    /// Nach einer Anzeigeänderung ohne gemerkte Anordnung: Maximierte und angedockte Fenster an den entsprechenden Platz
    /// der neuen Konstellation. Eine Monitorhälfte (Bild-neben-Bild) und der gleichnamige Bereich eines geteilten
    /// Monitors gelten als derselbe Platz – maximiert auf der einen wird zu angedockt im anderen und umgekehrt.
    /// Rückgabe true = das Fenster ist damit erledigt; <paramref name="changed"/> = es wurde verändert.
    /// </summary>
    private bool TryMapArrangement(IntPtr hwnd, WindowSnapshot snap, MonitorDescriptor physical, TrackedWindow tw, out bool changed)
    {
        changed = false;
        if (tw.Last is not { IsArranged: true } last) return false;

        if (last.Maximized)
        {
            // Maximiert auf einer Monitorhälfte, die jetzt ein Bereich ist (Bild-neben-Bild ausgeschaltet): im Bereich andocken.
            if (FindMonitor(last.MonitorId) is { IsPart: true } half)
            {
                changed = DockInto(hwnd, snap, tw, half, DockZone.Full, "war auf dieser Monitorhälfte maximiert");
                return true;
            }
            // Maximiert auf einem normalen Monitor, jetzt auf einem geteilten breiten: den Bereich auf derselben Seite (rechter
            // Monitor → rechter Bereich) bzw. den, in dem das Fenster zuletzt auf diesem Monitor war.
            if (MaximizedTargetArea(tw, last, physical) is { } area)
            {
                changed = DockInto(hwnd, snap, tw, area, DockZone.Full, "war auf einem anderen Monitor maximiert");
                return true;
            }
            // Monitor nicht mehr angeschlossen, jetzt mehrere ungeteilte nebeneinander: auf dem Monitor derselben Seite
            // maximieren (Windows legt beim Wechsel meist alles auf den Hauptmonitor).
            if (FindMonitor(last.MonitorId) == null && PreviousSide(last) is { } side && SameSideMonitor(side) is { } sameSide)
            {
                if (IsZoomed(hwnd) && string.Equals(physical.Key, sameSide.Key, StringComparison.OrdinalIgnoreCase))
                {
                    ClearStaleDock(tw, sameSide);
                    RememberLayout(tw, sameSide, maximized: true, own: true);
                    return true;
                }
                tw.ClearDock();
                changed = MaximizeOn(hwnd, snap, tw, sameSide, "war auf dieser Seite maximiert");
                return true;
            }
            return false;
        }

        var zone = last.Dock!.Value;
        var target = FindMonitor(last.MonitorId);
        if (target == null)
        {
            // Monitor nicht mehr da: auf dem Monitor, auf den Windows das Fenster geschoben hat – bei einem geteilten im
            // Bereich mit derselben Nummer (links/rechts).
            var parts = MonitorSplit.Parts(physical, SplitFor(physical));
            int index = MonitorSplit.PartIndex(last.MonitorId);
            target = index >= 1 && index <= parts.Count ? parts[index - 1]
                : SameSideMonitor(index) ?? SideArea(parts, PreviousSide(last)) ??
                  MonitorSplit.ForZone(physical, snap.FrameRect, SplitFor(physical));
        }

        // Füllte den Bereich ganz aus und landet auf einem ganzen Monitor (z. B. Bild-neben-Bild eingeschaltet): maximieren.
        if (zone.IsFull && !target.IsPart)
        {
            if (IsZoomed(hwnd) && string.Equals(physical.Key, target.Key, StringComparison.OrdinalIgnoreCase))
            {
                ClearStaleDock(tw, target);
                RememberLayout(tw, target, maximized: true, own: true);
                return true;
            }
            tw.ClearDock();
            changed = MaximizeOn(hwnd, snap, tw, target, "füllte einen Bereich aus");
            return true;
        }

        changed = DockInto(hwnd, snap, tw, target, zone, "war angedockt");
        return true;
    }

    /// <summary>
    /// Bereich <paramref name="index"/> (1 = links) eines nicht angeschlossenen geteilten Monitors, jetzt mehrere ungeteilte
    /// Monitore nebeneinander: der Monitor auf derselben Seite – links der linke, rechts der rechte. Windows legt die
    /// Fenster beim Wechsel meist alle auf den Hauptmonitor; die Seite ist das, was der Benutzer erwartet.
    /// null = keine solche Konstellation.
    /// </summary>
    private MonitorDescriptor? SameSideMonitor(int index)
    {
        if (index < 1) return null;
        var screens = _monitors.GetAll().Where(m => !m.IsPlaceholder).ToList();
        if (screens.Count < 2 || screens.Any(m => MonitorSplit.Parts(m, SplitFor(m)).Count > 0)) return null;
        return SideOf(screens.Select(m => m.Bounds).ToList(), index) is { } i ? screens[i] : null;
    }

    /// <summary>
    /// Seite des Bildschirms <paramref name="index"/> unter mehreren nebeneinander: 1 = ganz links, 2 = ganz rechts; null bei
    /// nur einem Bildschirm, einem mittleren oder übereinander liegenden (siehe <see cref="SideOf"/>).
    /// </summary>
    internal static int? SideOfScreen(IReadOnlyList<Rectangle> screens, int index)
    {
        if (index < 0 || index >= screens.Count) return null;
        if (SideOf(screens, 1) is not { } left || SideOf(screens, 2) is not { } right) return null;
        return index == left ? 1 : index == right ? 2 : null;
    }

    /// <summary>Seite eines ungeteilten Monitors der aktuellen Konstellation (siehe <see cref="SideOfScreen"/>).</summary>
    private int? CurrentSide(string monitorKey)
    {
        var screens = _monitors.GetAll().Where(m => !m.IsPlaceholder).ToList();
        int i = screens.FindIndex(m => string.Equals(m.Key, monitorKey, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? null : SideOfScreen(screens.Select(m => m.Bounds).ToList(), i);
    }

    /// <summary>
    /// Seite des Monitors, auf dem das Fenster zuletzt angeordnet war (siehe <see cref="LayoutEntry.Side"/>). Einträge älterer
    /// Versionen haben keine – dann aus der letzten echten Konstellation, falls der Monitor dazugehörte.
    /// </summary>
    private int? PreviousSide(LayoutEntry? last)
    {
        if (last is not { } entry) return null;
        if (entry.Side is { } side) return side;
        if (MonitorSplit.PartIndex(entry.MonitorId) >= 1) return null;
        int i = _lastScreens.FindIndex(s => string.Equals(s.Key, entry.MonitorId, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? null : SideOfScreen(_lastScreens.Select(s => s.Bounds).ToList(), i);
    }

    /// <summary>Merkt sich die angeschlossenen Monitore als letzte echte Konstellation (nie die Ersatzanzeige).</summary>
    private void RememberScreens()
    {
        var screens = _monitors.GetAll().Where(m => !m.IsPlaceholder).Select(m => (m.Key, m.Bounds)).ToList();
        if (screens.Count > 0) _lastScreens = screens;
    }

    /// <summary>
    /// Index des Bildschirms auf der Seite des Bereichs <paramref name="part"/> (1 = links, sonst rechts): der linke bzw.
    /// rechte. null, wenn die Bildschirme nicht nebeneinander liegen (z. B. übereinander).
    /// </summary>
    internal static int? SideOf(IReadOnlyList<Rectangle> screens, int part)
    {
        if (screens.Count < 2 || part < 1) return null;
        int left = 0, right = 0;
        for (int i = 1; i < screens.Count; i++)
        {
            if (screens[i].Left < screens[left].Left) left = i;
            if (screens[i].Right > screens[right].Right) right = i;
        }
        // Übereinander statt nebeneinander: keine linke/rechte Seite.
        if (screens[right].Left < screens[left].Right) return null;
        return part == 1 ? left : right;
    }

    /// <summary>
    /// Fenster, das angedockt geschlossen wurde (z. B. beim Herunterfahren), geht wieder auf: Programme öffnen es dann
    /// meist mit der angedockten Größe als normales Fenster. Ist die Anordnung für die aktuelle Konstellation bekannt, gilt
    /// sie; sonst wie nach einem Monitorwechsel – ein ausgefüllter Bereich wird auf einem ganzen Monitor (z. B. dem
    /// Laptop allein) maximiert, ein anderer Bereich bleibt angedockt. Die freie Größe von vor dem Andocken bleibt die
    /// Ausgangsbasis. Rückgabe: erledigt.
    /// </summary>
    private bool TryReopenArranged(IntPtr hwnd, WindowSnapshot snap, SkipReason reason, MonitorDescriptor physical,
        TrackedWindow tw, ClosedWindow closed)
    {
        bool maximizedNow = reason == SkipReason.Maximized;
        if (closed.Last is not { IsArranged: true } && !maximizedNow) return false;
        const string context = "neu geöffnet";

        // Nur, wenn das neue Fenster zu dem geschlossenen passt (seine freie Größe, die angedockte volle Höhe oder maximiert) –
        // nicht für ein ganz anderes Fenster desselben Programms.
        double scaleRatio = closed.Scale > 0 ? physical.Scale / closed.Scale : 1.0;
        bool plausible = maximizedNow || WindowInspector.SpansFullHeight(snap.FrameRect, physical.WorkArea) ||
                         SizeMatches(snap.FrameRect.Size, closed.Frame.Size, scaleRatio, physical.WorkArea.Size) ||
                         ReopenedLikeArranged(snap.FrameRect, physical, closed, scaleRatio);
        if (!plausible)
        {
            if (closed.Last is { IsArranged: true })
                Log.Info($"{snap.Describe()}: {context} auf {physical.DisplayName}, beim Schließen angeordnet – Größe " +
                         $"{snap.FrameRect.Width}×{snap.FrameRect.Height} passt nicht dazu, unverändert");
            return false;
        }

        // Bekannte Konstellation: dort zuletzt maximiert oder angedockt → wieder so. Aus dem geschlossenen Fenster – der
        // Eintrag des neuen Fensters beschreibt nur, wie es gerade aufgegangen ist.
        LayoutEntry? known = _settings.RestoreLayoutPerConfiguration && closed.Layouts.TryGetValue(CurrentConfigKey(), out var e) ? e : null;
        if (known is { Maximized: true } max && FindMonitor(max.MonitorId) is { } maxTarget)
        {
            if (maximizedNow && string.Equals(physical.Key, maxTarget.Whole.Key, StringComparison.OrdinalIgnoreCase)) return true;
            tw.UseNormalFrom(closed, RememberedFree(tw));
            MaximizeOn(hwnd, snap, tw, maxTarget, context + ", gemerkte Anordnung dieser Konstellation");
            return true;
        }
        if (known is { Dock: { } zone } dock && FindMonitor(dock.MonitorId) is { } area)
        {
            // Von Windows schon so angedockt wiederhergestellt: nichts zu tun.
            if (reason == SkipReason.Arranged && IsNear(snap.FrameRect, zone.On(area.WorkArea))) return true;
            tw.UseNormalFrom(closed, RememberedFree(tw));
            DockInto(hwnd, snap, tw, area, zone, context + ", gemerkte Anordnung dieser Konstellation");
            return true;
        }
        // In dieser Konstellation vom Benutzer frei gestellt → normale Logik. War es dort nur frei, weil das Programm so
        // aufging oder die App es umgerechnet hat, gilt die Anordnung beim Schließen – sonst bliebe ein zuletzt (fast)
        // maximiertes Fenster für immer frei, sobald es einmal frei aufgegangen ist.
        if (known is { IsArranged: false, UserFree: true }) return false;

        // Programm maximiert sich beim Öffnen selbst (z. B. Outlook), zuletzt war es aber frei oder auf einem anderen
        // Monitor: Auf einem geteilten breiten Monitor nie über beide Bereiche – in den Bereich, in dem es zuletzt auf
        // diesem Monitor war bzw. nach der Lage seiner freien Größe. (Über den ganzen Monitor nur, wenn es dort in dieser
        // Konstellation zuletzt so maximiert war – siehe oben.)
        if (maximizedNow && closed.Last is not { IsArranged: true })
        {
            tw.UseNormalFrom(closed, RememberedFree(tw));
            return MaximizedOpenIntoArea(hwnd, snap, physical, tw, context + ", maximiert aufgegangen", PreviousSide(closed.Last));
        }

        // Unbekannte Konstellation (oder dort nicht bewusst frei): wie nach einem Monitorwechsel von der Anordnung beim
        // Schließen aus.
        if (closed.Last is not { IsArranged: true } last) return false;
        // Maximiert geschlossen: Das Programm maximiert sich selbst – nur auf einem geteilten breiten Monitor in einen Bereich.
        if (last.Maximized && FindMonitor(last.MonitorId) is not { IsPart: true } && MaximizedTargetArea(tw, last, physical) == null)
            return false;
        tw.UseNormalFrom(closed, RememberedFree(tw));
        tw.Last = last;
        if (!TryMapArrangement(hwnd, snap, physical, tw, out _))
            Log.Debug($"{snap.Describe()}: {context}, beim Schließen angeordnet – kein passender Platz gefunden");
        return true;
    }

    /// <summary>
    /// Geht ein Fenster, das angedockt oder maximiert geschlossen wurde, so wieder auf, wie Programme das tun? Sie stellen
    /// die angedockte Größe als normales Fenster wieder her und verkleinern sie auf einem kleineren Bildschirm auf (fast)
    /// den Arbeitsbereich – Chrome z. B. rechnet in logischen Einheiten und lässt etwas Rand.
    /// </summary>
    private bool ReopenedLikeArranged(Rectangle frame, MonitorDescriptor physical, ClosedWindow closed, double scaleRatio)
    {
        if (closed.Last is not { IsArranged: true } last) return false;
        var work = physical.WorkArea;
        // Auf einem geteilten Monitor zählt der Bereich, in dem das Fenster liegt – ein ausgefüllter Bereich füllt nur die
        // Hälfte des ganzen Monitors.
        var areaWork = Reference(physical, frame).WorkArea;
        // Gefüllt geschlossen (maximiert oder Bereich ausgefüllt) und füllt jetzt fast den Arbeitsbereich bzw. Bereich.
        if ((last.Maximized || last.Dock is { IsFull: true }) && (NearlyFills(frame, work) || NearlyFills(frame, areaWork)))
            return true;
        if (last.Dock is not { } zone) return false;
        // Angedockte Größe wiederhergestellt: Bereich des Andockens, wenn er noch angeschlossen ist (sonst der des letzten
        // freien Zustands, wenn es derselbe war), oder der Bereich, in dem das Fenster jetzt liegt.
        Rectangle? dockWork = FindMonitor(last.MonitorId)?.WorkArea ??
                              (string.Equals(last.MonitorId, closed.MonitorId, StringComparison.OrdinalIgnoreCase) &&
                               closed.WorkArea.Width > 0 ? closed.WorkArea : null);
        if (dockWork is { } dw && SizeMatches(frame.Size, zone.On(dw).Size, scaleRatio, work.Size)) return true;
        // Monitor des Andockens nicht angeschlossen: seine Größe aus den Monitorprofilen (z. B. auf dem breiten Monitor
        // angedockt geschlossen, mit dieser Größe auf dem Laptop wieder aufgegangen).
        if (dockWork == null && RememberedBounds(last.MonitorId) is { } rb && MatchesZoneOnBounds(frame.Size, zone.On(rb).Size))
            return true;
        return SizeMatches(frame.Size, zone.On(areaWork).Size, 1.0, work.Size);
    }

    /// <summary>Füllt der Rahmen den Arbeitsbereich fast ganz aus (je mindestens 85 %)?</summary>
    internal static bool NearlyFills(Rectangle frame, Rectangle work) =>
        work.Width > 0 && work.Height > 0 && frame.Width >= work.Width * SizeCalculator.FillingShare &&
        frame.Height >= work.Height * SizeCalculator.FillingShare;

    /// <summary>
    /// Größe zwischen 85 % und 115 % des Arbeitsbereichs, in beiden Richtungen: weder deutlich kleiner (frei) noch bewusst
    /// größer (über den Bereich hinaus).
    /// </summary>
    internal static bool HasFillingSize(Size size, Size work) =>
        work.Width > 0 && work.Height > 0 &&
        size.Width >= work.Width * SizeCalculator.FillingShare && size.Width <= work.Width * (2 - SizeCalculator.FillingShare) &&
        size.Height >= work.Height * SizeCalculator.FillingShare && size.Height <= work.Height * (2 - SizeCalculator.FillingShare);

    /// <summary>Deutlich breiter oder höher als der Arbeitsbereich, nicht nur ungenau platziert.</summary>
    internal static bool Exceeds(Rectangle frame, Rectangle work) =>
        frame.Width > work.Width + StraightenTolerance || frame.Height > work.Height + StraightenTolerance;

    /// <summary>Liegt der Rahmen überwiegend auf diesem Arbeitsbereich (verdeckt je mindestens 70 % seiner Breite und Höhe)?</summary>
    internal static bool Covers(Rectangle frame, Rectangle work)
    {
        var common = Rectangle.Intersect(frame, work);
        return common.Width >= work.Width * 0.7 && common.Height >= work.Height * 0.7;
    }

    /// <summary>
    /// Steht das Fenster auf diesem Bildschirm bzw. Bereich nicht deutlich frei? Dann ist es wie ein maximiertes zu behandeln –
    /// ein freies Fenster liegt deutlich von den Rändern entfernt.
    /// </summary>
    internal static bool IsFilling(Rectangle frame, Rectangle work) => HasFillingSize(frame.Size, work.Size) && Covers(frame, work);

    /// <summary>
    /// Hat ein normales Fenster praktisch die Größe des Arbeitsbereichs (je mindestens 95 %, höchstens etwas größer)? So
    /// gehen Programme auf, die maximiert oder angedockt geschlossen wurden und sich nur ihre Größe merken.
    /// </summary>
    internal static bool FillsArea(Rectangle frame, Rectangle work) =>
        work.Width > 0 && work.Height > 0 &&
        frame.Width >= work.Width * 0.95 && frame.Height >= work.Height * 0.95 &&
        frame.Width <= work.Width + 32 && frame.Height <= work.Height + 32;

    /// <summary>
    /// Passt die Größe zu einem angedockten Platz (<paramref name="zoneBounds"/> = Platz auf dem ganzen Bildschirm bzw. Bereich,
    /// ohne Taskleiste)? Breite ±3 % (mindestens 16 px), Höhe 90–100 % – die Taskleiste fehlt in der Rechnung.
    /// </summary>
    internal static bool MatchesZoneOnBounds(Size frame, Size zoneBounds) =>
        zoneBounds.Width > 0 && zoneBounds.Height > 0 &&
        Math.Abs(frame.Width - zoneBounds.Width) <= Math.Max(16, zoneBounds.Width * 0.03) &&
        frame.Height >= zoneBounds.Height * 0.9 && frame.Height <= zoneBounds.Height + 16;

    /// <summary>
    /// Größe (in Pixeln, mit Taskleiste) eines gemerkten Monitors oder Bereichs, der gerade nicht angeschlossen ist – aus den
    /// Monitorprofilen. null = unbekannt.
    /// </summary>
    private Rectangle? RememberedBounds(string monitorId)
    {
        int index = MonitorSplit.PartIndex(monitorId);
        int hash = monitorId.LastIndexOf('#');
        string key = index >= 1 && hash > 0 ? monitorId[..hash] : monitorId;
        if (_profiles.Get(key) is not { Width: > 0, Height: > 0 } p) return null;
        if (index < 1) return new Rectangle(0, 0, p.Width, p.Height);
        int left = (int)Math.Round(p.Width * (p.LeftPercent ?? _settings.SplitLeftPercent) / 100.0);
        return index == 1 ? new Rectangle(0, 0, left, p.Height) : new Rectangle(left, 0, p.Width - left, p.Height);
    }

    /// <summary>
    /// Maximiertes Fenster per Tastatur (Win+Umschalt+Pfeil) oder vom Programm von einem anderen Monitor auf einen geteilten
    /// breiten Monitor verschoben: Windows maximiert es dort über die ganze Breite – die App setzt es in den Bereich, in dem
    /// es zuletzt auf diesem Monitor war. Rückgabe: erledigt.
    /// </summary>
    private bool TryMaximizedOntoWideMonitor(IntPtr hwnd, WindowSnapshot snap, TrackedWindow tw)
    {
        if (!_settings.Enabled || Frozen || DateTime.UtcNow < tw.SuppressUntil) return false;
        if (tw.Last is not { Maximized: true } last || _monitors.FromWindow(hwnd) is not { } physical) return false;
        if (MaximizedTargetArea(tw, last, physical) is not { } area) return false;
        DockInto(hwnd, snap, tw, area, DockZone.Full, $"maximiert auf {physical.DisplayName} verschoben");
        return true;
    }

    /// <summary>
    /// Neu geöffnetes Fenster ist über einen ganzen geteilten breiten Monitor maximiert aufgegangen (das Programm maximiert
    /// sich selbst): den Bereich ausfüllen (siehe <see cref="AreaFromHistory"/>). Rückgabe: erledigt (false, wenn der Monitor
    /// nicht geteilt ist).
    /// </summary>
    private bool MaximizedOpenIntoArea(IntPtr hwnd, WindowSnapshot snap, MonitorDescriptor physical, TrackedWindow tw, string context,
        int? side = null)
    {
        if (!_settings.Enabled || Frozen) return false;
        var parts = MonitorSplit.Parts(physical, SplitFor(physical));
        if (parts.Count == 0) return false;
        if (!tw.HasNormalFrame && WindowInspector.GetNormalFrame(hwnd) is { } normal && _monitors.FromRect(normal) is { } home)
            tw.Record(Reference(home, normal), normal);
        DockInto(hwnd, snap, tw, AreaFromHistory(tw, physical, parts, side), DockZone.Full, context);
        return true;
    }

    /// <summary>
    /// Bereich für ein Fenster, das auf einem anderen Monitor maximiert war und jetzt auf dem geteilten Monitor
    /// <paramref name="physical"/> liegt; null, wenn <paramref name="physical"/> nicht geteilt ist oder das Fenster dort schon
    /// maximiert war. Siehe <see cref="AreaFromHistory"/>.
    /// </summary>
    private MonitorDescriptor? MaximizedTargetArea(TrackedWindow tw, LayoutEntry last, MonitorDescriptor physical)
    {
        var parts = MonitorSplit.Parts(physical, SplitFor(physical));
        if (parts.Count == 0) return null;
        string lastPhysical = FindMonitor(last.MonitorId)?.Whole.Key ?? last.MonitorId;
        if (string.Equals(lastPhysical, physical.Key, StringComparison.OrdinalIgnoreCase)) return null;
        return AreaFromHistory(tw, physical, parts, PreviousSide(last));
    }

    /// <summary>Bereich auf der Seite <paramref name="side"/> (1 = links, 2 = rechts); null ohne Seite oder Bereiche.</summary>
    private static MonitorDescriptor? SideArea(IReadOnlyList<MonitorDescriptor> parts, int? side) =>
        parts.Count == 0 ? null : side switch { 1 => parts[0], 2 => parts[^1], _ => null };

    /// <summary>
    /// Bereich des geteilten Monitors <paramref name="physical"/> für ein Fenster: Stand es zuletzt auf einem Monitor ganz links
    /// bzw. rechts (<paramref name="side"/>, z. B. rechter Monitor der Station), der Bereich auf derselben Seite. Sonst der, in
    /// dem es zuletzt auf diesem Monitor war, und erst dann nach der Lage seiner freien Größe.
    /// </summary>
    private MonitorDescriptor AreaFromHistory(TrackedWindow tw, MonitorDescriptor physical, IReadOnlyList<MonitorDescriptor> parts,
        int? side = null)
    {
        if (SideArea(parts, side) is { } sameSide) return sameSide;
        // Zuletzt benutzte Konstellationen zuerst.
        foreach (var entry in tw.Layouts.Values.Reverse())
        {
            int index = MonitorSplit.PartIndex(entry.MonitorId);
            if (index >= 1 && index <= parts.Count &&
                string.Equals(entry.MonitorId, MonitorSplit.PartKey(physical.Key, index), StringComparison.OrdinalIgnoreCase))
            {
                return parts[index - 1];
            }
        }
        double relX = tw.HasNormalFrame && tw.WorkArea.Width > 0
            ? (tw.Frame.Left + tw.Frame.Width / 2.0 - tw.WorkArea.Left) / tw.WorkArea.Width
            : 0.0;
        var point = new Point(physical.WorkArea.Left + (int)(relX * physical.WorkArea.Width), physical.WorkArea.Top);
        return MonitorSplit.AreaFor(physical, wholeWide: false, point, SplitFor(physical));
    }

    /// <summary>
    /// Vergisst alle gemerkten Fensterzustände (Größen, Monitore, Anordnungen je Konstellation, Teilung vom Windows-Teiler) und
    /// merkt sich die aktuelle Anordnung neu. Von der App angedockte Fenster bleiben angedockt. Rückgabe: Anzahl der neu
    /// gemerkten Fenster, -1 während einer Anzeigeänderung.
    /// </summary>
    public int ResetMemory()
    {
        if (Frozen) return -1;
        var appDocked = _windows.Where(p => p.Value.AppDocked && IsWindow(p.Key))
            .ToDictionary(p => p.Key, p => p.Value.CopyDockedState());
        _closed.Clear();
        _freeSizes.Clear();
        _reopenChecks.Clear();
        _pending.Clear();
        _movedDuringChange.Clear();
        _userMovedDuringChange.Clear();
        _windows.Clear();
        foreach (var (hwnd, tw) in appDocked) _windows[hwnd] = tw;

        SnapshotAllWindows();
        SaveMemory();
        Log.Info($"Gemerkte Fensteranordnung zurückgesetzt – {_windows.Count} offene Fenster neu gemerkt" +
                 (appDocked.Count > 0 ? $", davon {appDocked.Count} weiter angedockt" : string.Empty) +
                 " (vorheriger Stand als windows.json.bak)");
        return _windows.Count;
    }

    /// <summary>
    /// Angedocktes Fenster mit der Maus herausgezogen. Windows gibt ihm seine Größe von vor dem Andocken zurück – aber nicht
    /// passend zu dem Monitor, auf dem es landet (von der App angedockte Fenster behalten sogar die Größe des Bereichs).
    /// Die App rechnet die letzte freie Größe auf den neuen Monitor bzw. Bereich um; der Mauszeiger bleibt dabei auf
    /// der Titelleiste. Rückgabe: erledigt.
    /// </summary>
    private bool UndockByDrag(WindowSnapshot snap, MonitorDescriptor physical, TrackedWindow tw, Rectangle dragStart)
    {
        bool quasi = tw.DragFromQuasiDock;
        tw.DragFromQuasiDock = false;
        // Von der App angedockt oder nur (fast) so groß wie der Bereich: Für Windows ein normales Fenster, das beim Ziehen
        // seine Größe behält.
        if (tw.AppDocked || quasi)
        {
            if (snap.FrameRect.Size != dragStart.Size)
            {
                tw.ClearDock(); // am Rand größer/kleiner gezogen → jetzt ein freies Fenster mit dieser Größe
                return false;
            }
            if (IsNear(snap.FrameRect, dragStart, 4)) return false; // nur angeklickt
        }
        tw.FreeByUser = true; // aus dem angedockten Bereich gezogen
        // Von Windows angedockt, ohne gemerkte freie Größe: Windows gibt dem Fenster seine Größe von vor dem Andocken zurück.
        if (!_settings.Enabled || (!tw.HasNormalFrame && !tw.AppDocked && !quasi))
        {
            tw.ClearDock();
            return false;
        }

        tw.SeeTitle(snap);
        var free = FreeFor(tw);
        tw.ClearDock();
        // Bezugsbereich: der Bereich unter dem Mauszeiger – oder der ganze Monitor, wenn sich die freie Größe auf einen ganzen
        // breiten Monitor bezog.
        bool hasCursor = GetCursorPos(out POINT cursor);
        var point = hasCursor && physical.Bounds.Contains(cursor.X, cursor.Y)
            ? new Point(cursor.X, cursor.Y)
            : new Point(snap.FrameRect.Left + snap.FrameRect.Width / 2, snap.FrameRect.Top + snap.FrameRect.Height / 2);
        var target = MonitorSplit.AreaFor(physical, free?.WholeWide ?? false, point, SplitFor(physical));
        // Gemerkt ist nur eine Bildschirmgröße (z. B. mit der angedockten Größe aufgegangen): übliche freie Größe.
        var previous = free ?? DefaultFree(target);
        if (TargetFrame(snap, previous, target, keepPosition: true) is not (Rectangle frame, string how, var aspect, var wanted)) return false;
        if (free == null) how += ", übliche Fenstergröße 16:10 (keine freie Größe gemerkt)";

        // Das Fenster bleibt, wo der Benutzer es losgelassen hat: Mauszeiger an derselben relativen Stelle der Titelleiste
        // halten. Nur die Größe richtet sich nach dem Bereich – im Bildschirm gehalten wird es auf dem ganzen Monitor, sonst
        // würde ein Fenster, das über den Teiler ragt, in die Hälfte unter dem Mauszeiger geschoben.
        frame = DropFrame(snap.FrameRect, frame.Size, hasCursor ? new Point(cursor.X, cursor.Y) : null, target.Whole.WorkArea);

        Apply(snap, frame, $"aus dem angedockten Bereich gezogen auf {target.DisplayName}", how, target, tw, aspect, previous.IsFree, wanted);
        return true;
    }

    /// <summary>Gängige Browser, die herausgezogene Tabs als neues Fenster öffnen.</summary>
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe", "chromium.exe", "librewolf.exe",
        "waterfox.exe", "floorp.exe", "zen.exe", "thorium.exe", "arc.exe", "iridium.exe", "palemoon.exe",
    };

    internal static bool IsBrowser(string processName) => Browsers.Contains(processName);

    /// <summary>Linke oder rechte Maustaste gedrückt (auch bei vertauschten Tasten).</summary>
    private static bool MouseButtonDown() =>
        (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0 || (GetAsyncKeyState(VK_RBUTTON) & 0x8000) != 0;

    /// <summary>Ein Quellfenster muss mindestens so lange offen sein (sonst z. B. mehrere Fenster beim Browserstart).</summary>
    private static readonly TimeSpan TearOffSourceMinAge = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Neues Browserfenster aus einem herausgezogenen Tab? Das ist es, wenn schon ein Fenster desselben Browsers offen ist und
    /// das neue die Größe eines angedockten oder (fast) maximierten Fensters hat – Browser übernehmen beim Herausziehen die
    /// Größe des Fensters, aus dem der Tab kommt. Rückgabe: freie Größe, die das neue Fenster bekommen soll, sonst null.
    /// </summary>
    private MonitorChange? TornOffTab(IntPtr hwnd, WindowSnapshot snap, MonitorDescriptor physical)
    {
        if (!IsBrowser(snap.ProcessName)) return null;
        string identity = $"{snap.ProcessName}|{snap.ClassName}";
        var now = DateTime.UtcNow;
        bool hasCursor = GetCursorPos(out POINT cursor);

        // Quellfenster: bevorzugt das unter dem Mauszeiger (dort wurde der Tab gegriffen).
        (TrackedWindow Tw, WindowSnapshot Snap, SkipReason Reason)? source = null;
        foreach (var (other, otherTw) in _windows)
        {
            if (other == hwnd || otherTw.Identity != identity || now - otherTw.FirstSeen < TearOffSourceMinAge) continue;
            var otherReason = WindowInspector.Check(other, _excluded, out var otherSnap);
            if (otherSnap == null || otherReason is not (SkipReason.None or SkipReason.Maximized or SkipReason.Arranged)) continue;
            bool underCursor = hasCursor && otherSnap.FrameRect.Contains(cursor.X, cursor.Y);
            if (source == null || underCursor) source = (otherTw, otherSnap, otherReason);
            if (underCursor) break;
        }
        if (source is not { } src) return null;

        var area = Reference(physical, snap.FrameRect);
        bool srcArranged = src.Reason == SkipReason.Arranged || src.Tw.IsAppDockedAt(src.Snap.FrameRect);
        if (!IsArrangedSize(snap.FrameRect.Size, area.WorkArea, physical.WorkArea, srcArranged ? src.Snap.FrameRect.Size : null))
            return null;

        // Freie Größe: die letzte des Quellfensters, sonst die eines anderen Fensters desselben Browsers (mit seinem
        // Seitenverhältnis). Gibt es keine, eine übliche Fenstergröße – nicht die Form des Bildschirms.
        return FreeFor(src.Tw) ?? DefaultFree(area);
    }

    // --- Freie Größe (Vorlage für jede Umrechnung) --------------------------------------------

    /// <summary>
    /// Letzte wirklich freie Größe des Fensters; ist keine bekannt, die eines anderen Fensters derselben Art bzw. die gemerkte
    /// des Programms. null = keine bekannt.
    /// </summary>
    private MonitorChange? FreeFor(TrackedWindow tw) => tw.Free ?? RememberedFree(tw);

    /// <summary>
    /// Ausgangsbasis für einen Monitorwechsel: der letzte normale Rahmen, wenn das Fenster so zu sehen war. Sonst – es war
    /// maximiert oder angedockt, oder der Rahmen ist noch davon übrig – die letzte freie Größe.
    /// </summary>
    private MonitorChange Basis(TrackedWindow tw) => Basis(tw, FreeFor(tw));

    internal static MonitorChange Basis(TrackedWindow tw, MonitorChange? remembered)
    {
        var own = MonitorChange.Of(tw);
        if (tw.FrameIsFree && tw.Wanted is { } wanted) return wanted with { OldMonitorName = own.OldMonitorName };
        if (tw.FrameIsFree || (tw.WasNormal && (!tw.FrameIsLeftover || IsQuasiMaximized(tw)))) return own;
        return remembered is { } free ? free with { OldMonitorName = own.OldMonitorName } : own;
    }

    /// <summary>
    /// Größe, die Windows einem Fenster beim Wechsel gegeben hat und die die App gleich anpasst: nie eine freie Größe. Mit
    /// festen Regeln bleibt sie vielleicht stehen – dann entscheidet die Größe.
    /// </summary>
    private bool? BeforeAdjusting => _settings.Mode == ResizeMode.Percent ? false : null;

    /// <summary>
    /// Freie Größe aus den anderen offenen Fenstern und dem Gedächtnis des Programms – bevorzugt von derselben Art von Fenster
    /// (siehe <see cref="PickFree"/>).
    /// </summary>
    private MonitorChange? RememberedFree(TrackedWindow tw, bool notWholeWide = false)
    {
        if (tw.Identity.Length == 0) return null;
        var found = _windows.Values
            .Where(o => o != tw && o.Free != null && o.FreeIsOwn && !o.FreeIsProvisional &&
                        string.Equals(o.Identity, tw.Identity, StringComparison.OrdinalIgnoreCase))
            .Select(o => new FreeEntry(o.Kind, o.Free!.Value, o.FreeAt))
            .Concat(_freeSizes.TryGetValue(tw.Identity, out var stored) ? stored : [])
            .Where(e => !notWholeWide || !e.Size.WholeWide)
            .ToList();
        int i = PickFree(found.Select(e => (e.Kind, e.At)).ToList(), tw.Kind, tw.Identity);
        return i < 0 ? null : found[i].Size with { IsFree = true };
    }

    /// <summary>
    /// Welche gemerkte freie Größe passt zu einem Fenster der Art <paramref name="kind"/>? Die jüngste derselben Art, sonst die
    /// jüngste überhaupt – außer für das Hauptfenster (sein Titel endet auf den Programmnamen, z. B. „… - Outlook“): Das
    /// bekommt nie die Größe eines Fensters bekannter anderer Art („… - Nachricht (HTML)“). -1 = keine.
    /// </summary>
    internal static int PickFree(IReadOnlyList<(string? Kind, DateTime At)> entries, string kind, string identity)
    {
        bool main = IsProgramKind(kind, identity);
        int best = -1;
        for (int i = 0; i < entries.Count; i++)
        {
            if (main && Rank(i) == 0 && entries[i].Kind != null) continue;
            if (best < 0 || Rank(i) > Rank(best) || (Rank(i) == Rank(best) && entries[i].At > entries[best].At)) best = i;
        }
        return best;

        int Rank(int i) => string.Equals(entries[i].Kind, kind, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    /// <summary>
    /// Art des Fensters: der letzte Teil des Titels nach „ - “ bzw. „ – “ („Posteingang - … - Outlook“ → „Outlook“,
    /// „AW: Angebot - Nachricht (HTML)“ → „Nachricht (HTML)“). Leer, wenn der Titel keinen solchen Teil hat.
    /// </summary>
    internal static string TitleKind(string title)
    {
        int at = -1;
        foreach (string separator in (string[])[" - ", " – ", " — "])
            at = Math.Max(at, title.LastIndexOf(separator, StringComparison.Ordinal));
        if (at < 0) return string.Empty;
        string kind = title[(at + 3)..].Trim();
        return kind.Length > 60 || kind.Contains('@') ? string.Empty : kind; // kein Programm- oder Fenstername
    }

    /// <summary>Ist die Art der Programmname („Outlook“ – outlook.exe, „Google Chrome“ – chrome.exe)?</summary>
    internal static bool IsProgramKind(string kind, string identity)
    {
        string program = identity.Split('|')[0];
        if (program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) program = program[..^4];
        return program.Length >= 3 && kind.Contains(program, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Freie Größe des Fensters ins Gedächtnis des Programms übernehmen (je Art nur die jüngste).</summary>
    private void RememberFree(TrackedWindow tw)
    {
        if (tw.Identity.Length == 0 || tw.Free is not { } free || !tw.FreeIsOwn || tw.FreeIsProvisional) return;
        AddFree(tw.Identity, new FreeEntry(tw.Kind, free, tw.FreeAt));
    }

    private void AddFree(string identity, FreeEntry entry)
    {
        if (!_freeSizes.TryGetValue(identity, out var list)) _freeSizes[identity] = list = [];
        int same = list.FindIndex(e => string.Equals(e.Kind, entry.Kind, StringComparison.OrdinalIgnoreCase));
        if (same >= 0)
        {
            if (list[same].At > entry.At) return;
            list.RemoveAt(same);
        }
        list.Add(entry);
        if (list.Count > MaxFreeKinds) list.Remove(list.MinBy(e => e.At));
    }

    /// <summary>Ist genau diese Größe (auf einem gleich großen Arbeitsbereich) als freie Größe des Programms gemerkt?</summary>
    private bool IsRememberedFree(string identity, Size size, Rectangle work) =>
        _freeSizes.TryGetValue(identity, out var list) &&
        list.Any(e => e.Size.OldFrame.Size == size && e.Size.OldWorkArea.Size == work.Size);

    /// <summary>Nie null: Daran erkennt <see cref="LoadFreeSizes"/> eine Datei dieser Version.</summary>
    private List<StoredFreeSize> StoredFreeSizes(string identity) =>
        !_freeSizes.TryGetValue(identity, out var list)
            ? []
            : list.Select(e => new StoredFreeSize(e.Kind, StoredRect.From(e.Size.OldFrame), StoredRect.From(e.Size.OldWorkArea),
                e.Size.OldScale, e.Size.Aspect, e.Size.WholeWide, e.At)).ToList();

    /// <summary>
    /// Gemerkte freie Größen laden. Dateien älterer Versionen haben nur den letzten normalen Rahmen: Der zählt, wenn er
    /// wirklich frei ist – eine bildschirmfüllende Größe wird nicht übernommen.
    /// </summary>
    private void LoadFreeSizes(StoredWindow stored)
    {
        if (stored.FreeSizes == null)
        {
            var (frame, work) = (stored.Frame.ToRectangle(), stored.WorkArea.ToRectangle());
            if (IsFreeSize(frame.Size, work, cutToHeight: stored.Aspect != null))
                AddFree(stored.Identity, new FreeEntry(null, new MonitorChange(stored.MonitorName, work, frame, stored.Scale, stored.Aspect,
                    stored.WholeWide ?? MonitorSplit.IsWideWorkArea(work)), stored.LastUsedUtc));
            return;
        }
        foreach (var s in stored.FreeSizes)
        {
            if (s is not { IsValid: true } || NearlyFills(s.Frame.ToRectangle(), s.WorkArea.ToRectangle())) continue;
            AddFree(stored.Identity, new FreeEntry(s.Kind, new MonitorChange(stored.MonitorName, s.WorkArea.ToRectangle(),
                s.Frame.ToRectangle(), s.Scale, s.Aspect, s.WholeWide), s.AtUtc));
        }
    }

    /// <summary>Übliche Fenstergröße auf <paramref name="target"/>, wenn keine freie Größe bekannt ist.</summary>
    private static MonitorChange DefaultFree(MonitorDescriptor target) =>
        new(target.DisplayName, target.WorkArea, DefaultFreeFrame(target.WorkArea), target.Scale);

    /// <summary>
    /// Füllt diese Größe den Arbeitsbereich praktisch aus, ohne maximiert oder angedockt zu sein (je mindestens 85 %)? So gehen
    /// Programme auf, die maximiert oder angedockt geschlossen wurden. Dialoge ohne Maximieren-Schaltfläche dürfen groß sein –
    /// sie zählen erst, wenn sie eine Richtung ganz ausfüllen (95 %).
    /// </summary>
    internal static bool IsQuasiMaximized(Size size, Rectangle work, bool canMaximize = true) =>
        NearlyFills(new Rectangle(Point.Empty, size), work) &&
        (canMaximize || size.Width >= work.Width * 0.95 || size.Height >= work.Height * 0.95);

    /// <summary>Letzter normaler Rahmen des Fensters bildschirmfüllend – und nicht vom Benutzer so gezogen?</summary>
    internal static bool IsQuasiMaximized(TrackedWindow tw) =>
        tw.HasNormalFrame && !tw.FrameIsFree && tw.UserSize != tw.Frame.Size &&
        IsQuasiMaximized(tw.Frame.Size, tw.WorkArea, tw.CanMaximize);

    /// <summary>Feste Regel für das Programm auf diesem Monitor (oder ohne Regel nichts verändern): Die Regel bestimmt die Größe.</summary>
    private bool HasFixedSize(WindowSnapshot snap, MonitorDescriptor target) =>
        _settings.Mode == ResizeMode.FixedRules &&
        (!_settings.PercentFallbackWithoutRule || RuleMatcher.Find(_settings.Rules, snap.ProcessName, target) != null);

    /// <summary>
    /// Fenster, das seinen Bildschirm bzw. Bereich ausfüllte, ohne angedockt zu sein, auf einen anderen: Es füllt auch diesen
    /// aus (Bereich eines geteilten Monitors: angedockt, sonst maximiert) – wie ein angedocktes. Rückgabe: erledigt (false,
    /// wenn eine feste Regel gilt oder ohne Regel nichts verändert werden soll).
    /// </summary>
    private bool FillTarget(IntPtr hwnd, WindowSnapshot snap, TrackedWindow tw, MonitorDescriptor target, string context)
    {
        if (HasFixedSize(snap, target)) return false;
        if (target.IsPart)
        {
            DockInto(hwnd, snap, tw, target, DockZone.Full, context);
            return true;
        }
        // Fenster ohne Maximieren-Schaltfläche (Dialoge) nie maximieren.
        if ((GetWindowLong(hwnd, GWL_STYLE) & WS_MAXIMIZEBOX) == 0) return false;
        MaximizeOn(hwnd, snap, tw, target, context);
        return true;
    }

    /// <summary>
    /// Größe eines angedockten oder (fast) maximierten Fensters: füllt den Arbeitsbereich (des Bereichs oder ganzen Monitors)
    /// fast aus, hat dessen volle Höhe oder genau die Größe des angedockten Quellfensters. Nur die Größe zählt – das neue
    /// Fenster hängt beim Herausziehen am Mauszeiger.
    /// </summary>
    internal static bool IsArrangedSize(Size size, Rectangle areaWork, Rectangle monitorWork, Size? arrangedSource)
    {
        static bool Fills(Size s, Rectangle w) => NearlyFills(new Rectangle(Point.Empty, s), w);
        static bool FullHeight(Size s, Rectangle w) => w.Height > 0 && s.Height >= w.Height - Math.Max(8, w.Height / 100);
        if (Fills(size, areaWork) || Fills(size, monitorWork) || FullHeight(size, areaWork) || FullHeight(size, monitorWork)) return true;
        return arrangedSource is { } a && Math.Abs(size.Width - a.Width) <= 8 && Math.Abs(size.Height - a.Height) <= 8;
    }

    /// <summary>
    /// Ist die gemerkte normale Größe wirklich frei? Nicht, wenn sie (fast) den ganzen Arbeitsbereich füllt oder dessen volle
    /// Höhe hat – z. B. weil ein von der App angedocktes Programm (Chrome) mit der Größe des Bereichs als normales Fenster
    /// wieder aufging. Eine solche Größe als Wiederherstellungs- oder Ausgangsgröße zu nehmen, ließe das Fenster beim
    /// Verkleinern, Herausziehen oder Herausziehen eines Tabs so groß wie den Bildschirm. Eine wegen eines niedrigen
    /// Bildschirms gekürzte Größe (<see cref="TrackedWindow.Aspect"/>) hat die volle Höhe – dort zählt nur die Breite.
    /// </summary>
    internal static bool IsFreeSize(Size size, Rectangle work, bool cutToHeight) =>
        cutToHeight ? !NearlyFills(new Rectangle(Point.Empty, size), work) : !IsArrangedSize(size, work, work, null);

    /// <summary>
    /// Vom Benutzer aus dem Vollbild geholt, aber Windows hat eine Wiederherstellungsgröße (fast) wie der Bildschirm
    /// gesetzt: Das Fenster bekommt die letzte freie Größe, umgerechnet auf den Bereich unter seiner Mitte, sonst eine übliche
    /// Fenstergröße. Rückgabe: erledigt.
    /// </summary>
    private bool RestoreFreeSize(WindowSnapshot snap, MonitorDescriptor physical, TrackedWindow tw, MonitorChange? free, string context)
    {
        var f = snap.FrameRect;
        var target = MonitorSplit.AreaFor(physical, free?.WholeWide ?? false,
            new Point(f.Left + f.Width / 2, f.Top + f.Height / 2), SplitFor(physical));
        Rectangle frame;
        string how;
        double? aspect = null;
        MonitorChange? wanted = null;
        if (free is { } previous && TargetFrame(snap, previous, target, keepPosition: false) is (Rectangle t, string h, var a, var w))
        {
            (frame, how, aspect, wanted) = (t, h + ", letzte freie Größe", a, w);
        }
        else
        {
            frame = DefaultFreeFrame(target.WorkArea);
            how = "übliche Fenstergröße 16:10 (keine freie Größe gemerkt)";
        }
        if (IsNear(frame, f)) return false;
        Apply(snap, frame, $"{context} auf {target.DisplayName}", how, target, tw, aspect, free is { IsFree: true }, wanted);
        return true;
    }

    /// <summary>Seitenverhältnis einer freien Größe ohne gemerkten Wert (16:10, übliche Fensterform).</summary>
    internal const double DefaultFreeAspect = 16.0 / 10.0;

    /// <summary>
    /// Freie Größe ohne gemerkten Wert: Fenster im Verhältnis 16:10, so groß, dass es in 60 % der Breite und 75 % der Höhe
    /// des Arbeitsbereichs passt (auf einem hochkant gestellten Bildschirm in 90 % der Breite), mittig. Nicht die Form des
    /// Bildschirms – sonst würde ein Fenster auf einem halben breiten Monitor fast quadratisch.
    /// </summary>
    internal static Rectangle DefaultFreeFrame(Rectangle work)
    {
        double maxW = work.Width * (work.Width < work.Height ? 0.9 : 0.6), maxH = work.Height * 0.75;
        double w = Math.Min(maxW, maxH * DefaultFreeAspect);
        var size = new Size((int)Math.Round(w), (int)Math.Round(w / DefaultFreeAspect));
        return new Rectangle(work.Left + (work.Width - size.Width) / 2, work.Top + (work.Height - size.Height) / 2, size.Width, size.Height);
    }

    /// <summary>
    /// Herausgezogenen Tab auf die freie Größe <paramref name="free"/> bringen, umgerechnet auf den Bereich unter dem
    /// Mauszeiger. Das Fenster bleibt, wo es losgelassen wurde (Mauszeiger an derselben Stelle der Tableiste).
    /// Rückgabe: erledigt.
    /// </summary>
    private bool ResizeTornOff(WindowSnapshot snap, MonitorDescriptor physical, TrackedWindow tw, MonitorChange free)
    {
        bool hasCursor = GetCursorPos(out POINT cursor);
        var point = hasCursor && physical.Bounds.Contains(cursor.X, cursor.Y)
            ? new Point(cursor.X, cursor.Y)
            : new Point(snap.FrameRect.Left + snap.FrameRect.Width / 2, snap.FrameRect.Top + snap.FrameRect.Height / 2);
        var target = MonitorSplit.AreaFor(physical, free.WholeWide, point, SplitFor(physical));
        if (TargetFrame(snap, free, target, keepPosition: true) is not (Rectangle frame, string how, var aspect, var wanted)) return false;
        frame = DropFrame(snap.FrameRect, frame.Size, hasCursor ? new Point(cursor.X, cursor.Y) : null, target.Whole.WorkArea);
        Apply(snap, frame, $"Tab herausgezogen auf {target.DisplayName}", how, target, tw, aspect, free.IsFree, wanted);
        return true;
    }

    /// <summary>
    /// Rahmen für ein mit der Maus losgelassenes Fenster mit neuer Größe: Es bleibt, wo es losgelassen wurde. Liegt der
    /// Mauszeiger über dem Fenster, bleibt er an derselben relativen Stelle (die Titelleiste wandert nicht unter ihm weg),
    /// sonst bleibt die linke Kante. Danach nur so weit verschoben, dass es ganz auf dem Monitor liegt.
    /// </summary>
    /// <param name="work">Arbeitsbereich des ganzen Monitors – nicht eines Bereichs.</param>
    internal static Rectangle DropFrame(Rectangle dropped, Size size, Point? cursor, Rectangle work)
    {
        int left = dropped.Left;
        if (cursor is { } c && dropped.Width > 0 && c.X >= dropped.Left && c.X <= dropped.Right)
        {
            double rel = (double)(c.X - dropped.Left) / dropped.Width;
            left = c.X - (int)Math.Round(rel * size.Width);
        }
        return SizeCalculator.ClampToWorkArea(new Rectangle(new Point(left, dropped.Top), size), work);
    }

    /// <summary>
    /// Option „Maximieren füllt nur den Bereich“: Ein gerade maximiertes Fenster auf einem geteilten Monitor füllt nur den
    /// Bereich unter dem Mauszeiger. Füllte es schon einen Bereich aus (zweites Maximieren) oder wird Umschalt gehalten,
    /// bleibt es über den ganzen Monitor maximiert. Rückgabe: erledigt.
    /// </summary>
    /// <param name="byDrag">Per Ziehen an den oberen Rand maximiert: Bereich unter dem Mauszeiger.</param>
    private bool TryMaximizeToArea(IntPtr hwnd, WindowSnapshot snap, TrackedWindow tw, bool byDrag = false)
    {
        if (!_settings.MaximizeToSplitArea || !_settings.Enabled || Frozen || DateTime.UtcNow < tw.SuppressUntil) return false;
        if (tw.Last is not { Maximized: false } last || last.Dock is { IsFull: true }) return false;
        if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0) return false;

        var physical = _monitors.FromWindow(hwnd);
        if (physical == null) return false;
        var parts = MonitorSplit.Parts(physical, SplitFor(physical));
        if (parts.Count == 0) return false;

        // Schaltfläche/Doppelklick: Bereich unter dem Mauszeiger (der auf der Titelleiste des Fensters liegt). Per Tastatur
        // (Win+Pfeil oben – Zeiger irgendwo): Bereich, in dem das Fenster vorher lag.
        var before = tw.Dock != null ? tw.DockFrame : tw.Frame;
        MonitorDescriptor? area = null;
        if (GetCursorPos(out POINT cursor) && (byDrag || before.Contains(cursor.X, cursor.Y)))
            area = MonitorSplit.PartAt(physical, new Point(cursor.X, cursor.Y), SplitFor(physical));
        if (area == null)
        {
            var center = new Point(before.Left + before.Width / 2, before.Top + before.Height / 2);
            area = MonitorSplit.PartAt(physical, center, SplitFor(physical)) ?? parts[0];
        }

        DockInto(hwnd, snap, tw, area, DockZone.Full, "maximiert");
        return true;
    }

    /// <summary>Merkt sich die Anordnung des Fensters für die aktuelle Monitorkonstellation (nicht während einer Anzeigeänderung).</summary>
    /// <param name="monitor">Monitor bzw. Bereich (bei geteilten breiten Monitoren).</param>
    /// <param name="dock">Angedockt in diesem Bereich von <paramref name="monitor"/>.</param>
    /// <param name="own">Eigene Anordnung der App: zählt auch während einer Anzeigeänderung als letzte Anordnung.</param>
    private void RememberLayout(TrackedWindow tw, MonitorDescriptor monitor, bool maximized, DockZone? dock = null, bool own = false)
    {
        if (Frozen && !own) return;
        bool arranged = maximized || dock != null;
        if (arranged) tw.FreeByUser = false;
        string key = CurrentConfigKey();
        // Frei: vom Benutzer gewollt, wenn er es gerade so gestellt hat oder es in dieser Konstellation schon bewusst frei war.
        bool userFree = !arranged && (tw.FreeByUser ||
                                      (tw.Layouts.TryGetValue(key, out var before) && before is { IsArranged: false, UserFree: true }));
        var entry = new LayoutEntry(monitor.Key, maximized, dock, userFree, monitor.IsPart ? null : CurrentSide(monitor.Key),
            Filled: !arranged && IsQuasiMaximized(tw));
        tw.Last = entry;
        if (!_settings.RestoreLayoutPerConfiguration || Frozen) return;
        // Nur merken, wenn der Monitor zur ermittelten Konstellation gehört (Schutz vor Momentaufnahmen mitten im Umbau).
        if (!key.Split('|').Contains(monitor.Whole.Key, StringComparer.OrdinalIgnoreCase)) return;
        // Ans Ende (zuletzt benutzt); nur die jüngsten Konstellationen behalten.
        PutLast(tw.Layouts, key, entry);
        while (tw.Layouts.Count > MaxLayoutsPerWindow) tw.Layouts.Remove(tw.Layouts.Keys.First());
    }

    /// <summary>
    /// Setzt <paramref name="key"/> ans Ende (zuletzt benutzt). Entfernen und neu Einfügen genügt bei Dictionary nicht: Der
    /// frei gewordene Platz wird wiederverwendet, der Eintrag stünde wieder an derselben Stelle.
    /// </summary>
    internal static void PutLast<TKey, TValue>(Dictionary<TKey, TValue> dict, TKey key, TValue value) where TKey : notnull
    {
        if (dict.Count > 0 && dict.Comparer.Equals(dict.Keys.Last(), key))
        {
            dict[key] = value;
            return;
        }
        var rest = dict.Where(p => !dict.Comparer.Equals(p.Key, key)).ToList();
        dict.Clear();
        foreach (var (k, v) in rest) dict[k] = v;
        dict[key] = value;
    }

    private void OnCleanupTick()
    {
        RemoveDeadWindows();
        if (++_cleanupTicks % SaveEveryCleanupTicks == 0) SaveMemory();
    }

    /// <summary>Gespeicherte Fensterzustände laden (vor der ersten Bestandsaufnahme).</summary>
    private void LoadMemory()
    {
        if (_store == null) return;
        var entries = _store.Load(DateTime.UtcNow);
        int loaded = 0;
        foreach (var e in entries) // älteste zuerst
        {
            try
            {
                _closed[e.Identity] = ClosedWindow.FromStored(e);
                LoadFreeSizes(e);
                loaded++;
            }
            catch (Exception ex)
            {
                Log.Warn($"Gemerkter Zustand von {e.Identity} übersprungen: {ex.Message}");
            }
        }
        if (loaded > 0) Log.Info($"{loaded} gemerkte Fenster geladen");
    }

    /// <summary>
    /// Fensterzustände dauerhaft speichern: geschlossene und – als wären sie gerade geschlossen worden – offene Fenster.
    /// Auch während einer Anzeigeänderung: Dann gilt der eingefrorene Zustand von vorher, den Windows nicht verändert hat –
    /// so geht beim Abmelden oder Herunterfahren direkt nach dem An-/Abdocken nichts verloren.
    /// </summary>
    private void SaveMemory()
    {
        if (_store == null) return;
        var now = DateTime.UtcNow;
        foreach (var tw in _windows.Values) RememberFree(tw);
        var entries = _closed.Select(p => p.Value.ToStored(p.Key))
            .Concat(_windows.Values.Where(t => t.Identity.Length > 0 && t.HasNormalFrame)
                .Select(t => ClosedWindow.Of(t, now).ToStored(t.Identity)))
            .Select(e => e with { FreeSizes = StoredFreeSizes(e.Identity) });
        _store.Save(entries, now);
    }

    private void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        var ctx = _uiContext;
        if (ctx == null) return;
        ctx.Send(_ => SafeRun(() => { if (!_disposed) SaveMemory(); }), null);
    }

    private void RemoveDeadWindows()
    {
        foreach (var hwnd in _windows.Keys.Where(h => !IsWindow(h)).ToList())
            Forget(hwnd);
    }

    // --- Systemereignisse (kommen ggf. auf einem anderen Thread) ---------------------------

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => PostQuietPeriod("Anzeigeeinstellungen geändert");

#if DEBUG
    /// <summary>Nur Debug-Build: Anzeigeänderung simulieren (für Tests ohne echtes An-/Abdocken).</summary>
    public void SimulateDisplayChange() => PostQuietPeriod("Simulierte Anzeigeänderung");
#endif

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e) => PostQuietPeriod($"Sitzungswechsel ({e.Reason})");

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) PostQuietPeriod("Standby beendet");
    }

    private void PostQuietPeriod(string reason)
    {
        var ctx = _uiContext;
        if (ctx == null) return;
        ctx.Post(_ => SafeRun(() =>
        {
            if (_disposed) return;
            var now = DateTime.UtcNow;
            int maxSeconds = _settings.DisplayChangeDelaySeconds;
            _monitors.Invalidate();

            if (!_relayoutPending)
            {
                _displayChangeStarted = now;
                _adjustedThisChange = 0;
                _movedDuringChange.Clear();
                _maxSettleUntil = DateTime.MinValue;
            }

            // Jede weitere Meldung (Docks melden oft mehrere Änderungen nacheinander) verlängert Mindest- und Höchstdauer.
            _minSettleUntil = now + (MinSettleTime < TimeSpan.FromSeconds(maxSeconds) ? MinSettleTime : TimeSpan.FromSeconds(maxSeconds));
            var max = now + TimeSpan.FromSeconds(maxSeconds);
            if (max > _maxSettleUntil) _maxSettleUntil = max;
            _relayoutPending = true;
            _debounceTimer.Start();
            // Weitere Änderung: eine anstehende Frage erst nach erneuter Ruhe stellen.
            _lastDisplayChangeAt = now;
            if (!_decisionAsked) _decisionDueAt = DateTime.MinValue;
            Log.Info($"{reason} – passe umgeräumte Fenster an, sobald sie ruhen (höchstens {maxSeconds} s)");
        }), null);
    }

    private static void SafeRun(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Error("Unerwarteter Fehler in der Fensterüberwachung", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        SafeRun(() =>
        {
            RemoveDeadWindows();
            SaveMemory();
        });
        _disposed = true;

        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.SessionEnding -= OnSessionEnding;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;

        foreach (var hook in _hooks) UnhookWinEvent(hook);
        _hooks.Clear();

        _debounceTimer.Dispose();
        _cleanupTimer.Dispose();
        _windows.Clear();
        _pending.Clear();
    }
}
