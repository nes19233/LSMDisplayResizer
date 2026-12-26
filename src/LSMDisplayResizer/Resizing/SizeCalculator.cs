using System.Drawing;
using LSMDisplayResizer.Settings;

namespace LSMDisplayResizer.Resizing;

/// <summary>
/// Reine Berechnungen (ohne Win32), damit sie testbar sind. Alle Rechtecke sind sichtbare
/// Fensterrahmen bzw. Arbeitsbereiche in echten Pixeln.
/// </summary>
internal static class SizeCalculator
{
    /// <summary>Kleinste Zielgröße, damit ein Fenster nie unbedienbar klein wird.</summary>
    public const int MinimumSize = 120;

    /// <summary>
    /// Prozentual: Größe relativ zum alten Arbeitsbereich auf den neuen Arbeitsbereich übertragen.
    /// </summary>
    /// <param name="oldWork">Arbeitsbereich des alten Monitors.</param>
    /// <param name="oldFrame">Fensterrahmen auf dem alten Monitor.</param>
    /// <param name="newWork">Arbeitsbereich des neuen Monitors.</param>
    /// <param name="currentFrame">Aktueller Fensterrahmen (bereits auf dem neuen Monitor).</param>
    /// <param name="keepCurrentPosition">true: linke obere Ecke von <paramref name="currentFrame"/> beibehalten
    /// (z. B. nach dem Ziehen mit der Maus), false: Position ebenfalls relativ übertragen.</param>
    /// <param name="heightScaling">Wie stark die Höhe mitwächst bzw. -schrumpft: 1 = voll proportional zum Arbeitsbereich,
    /// 0 = sichtbare Höhe bleibt gleich, dazwischen gedämpft (siehe <see cref="ScaleHeight"/>).</param>
    /// <param name="oldScale">Anzeigeskalierung des alten Monitors (1,0 = 100 %).</param>
    /// <param name="newScale">Anzeigeskalierung des neuen Monitors.</param>
    /// <param name="keepAspectRatio">true: Breite behält ihren Anteil an der Bildschirmbreite, die Höhe folgt dem
    /// Seitenverhältnis (siehe <see cref="ScaleByWidth"/>, <paramref name="heightScaling"/> gilt dann nicht);
    /// false: Breite voll proportional, Höhe gedämpft.</param>
    /// <param name="aspect">Seitenverhältnis (Breite ÷ Höhe), das das Fenster bekommen soll; null = das von
    /// <paramref name="oldFrame"/>. Nach einer gekürzten Höhe ist das die ursprüngliche Form.</param>
    public static Rectangle Percent(Rectangle oldWork, Rectangle oldFrame, Rectangle newWork, Rectangle currentFrame,
        bool keepCurrentPosition, double heightScaling = 1.0, double oldScale = 1.0, double newScale = 1.0,
        bool keepAspectRatio = false, double? aspect = null)
    {
        if (oldWork.Width <= 0 || oldWork.Height <= 0) return ClampToWorkArea(currentFrame, newWork);

        Size size;
        if (keepAspectRatio)
        {
            size = ScaleByWidth(oldFrame.Size, oldWork.Size, newWork.Size, aspect);
        }
        else
        {
            double relW = (double)oldFrame.Width / oldWork.Width;
            size = new Size(Round(relW * newWork.Width),
                ScaleHeight(oldFrame.Height, oldWork.Height, newWork.Height, heightScaling, oldScale, newScale));
        }

        Point location = keepCurrentPosition
            ? currentFrame.Location
            : TransferPosition(oldWork, oldFrame, newWork);

        return ClampToWorkArea(new Rectangle(location, size), newWork);
    }

    /// <summary>
    /// Ab diesem Anteil am Arbeitsbereich in beiden Richtungen steht ein Fenster nicht mehr deutlich frei – es liegt überall
    /// nahe am Rand und zählt wie ein maximiertes.
    /// </summary>
    public const double FillingShare = 0.85;

    /// <summary>So groß darf ein freies Fenster höchstens werden, das sonst nicht mehr deutlich frei stünde.</summary>
    private const double ClearShare = 0.80;

    /// <summary>
    /// Ein umgerechnetes freies Fenster muss deutlich frei stehen: Reicht seine Höhe auf dem neuen Bildschirm (fast) von oben
    /// bis unten oder füllt es ihn fast aus, wird es mit gleicher Form verkleinert. Was der Benutzer selbst so hoch gewählt
    /// hatte (<paramref name="oldHeightShare"/>), bleibt so hoch.
    /// </summary>
    /// <param name="frame">Umgerechneter Rahmen, die Höhe evtl. schon auf den Bildschirm gekürzt.</param>
    /// <param name="oldHeightShare">Anteil der Höhe am alten Arbeitsbereich.</param>
    /// <param name="aspect">Gewünschtes Seitenverhältnis; null = das von <paramref name="frame"/>.</param>
    /// <param name="keepPosition">Linke obere Ecke behalten, sonst die Mitte.</param>
    public static Rectangle KeepClear(Rectangle frame, Rectangle work, double oldHeightShare, double? aspect, bool keepPosition)
    {
        if (work.Width <= 0 || work.Height <= 0 || frame.Width <= 0 || frame.Height <= 0) return frame;
        double w = frame.Width, h = aspect is > 0 and var a ? Math.Max(w / a, frame.Height) : frame.Height;
        double maxHeight = Math.Clamp(oldHeightShare, FillingShare, 1.0) * work.Height;
        double f = h > maxHeight + 0.5 ? maxHeight / h : 1.0;
        if (w * f >= FillingShare * work.Width && h * f >= FillingShare * work.Height)
            f = Math.Max(ClearShare * work.Width / w, ClearShare * work.Height / h);
        if (f >= 1.0) return frame;

        var size = new Size(Round(w * f), Round(h * f));
        var location = keepPosition
            ? frame.Location
            : new Point(frame.Left + (frame.Width - size.Width) / 2, frame.Top + (frame.Height - size.Height) / 2);
        return ClampToWorkArea(new Rectangle(location, size), work);
    }

    /// <summary>
    /// Seitenverhältnis beibehalten: Die Breite behält ihren Anteil an der Breite des Arbeitsbereichs (60 % → 60 %), die
    /// Höhe ergibt sich aus dem Seitenverhältnis. Reicht die Höhe des Arbeitsbereichs nicht, wird nur die Höhe gekürzt.
    /// Unabhängig von der Anzeigeskalierung, da nur Anteile am selben Monitor verglichen werden. Hin und zurück ergibt
    /// wieder die Ausgangsgröße – nach einer gekürzten Höhe nur, wenn die ursprüngliche Form als
    /// <paramref name="aspect"/> mitgegeben wird.
    /// </summary>
    /// <param name="aspect">Gewünschtes Seitenverhältnis (Breite ÷ Höhe); null = das von <paramref name="frame"/>.</param>
    public static Size ScaleByWidth(Size frame, Size oldWork, Size newWork, double? aspect = null)
    {
        if (oldWork.Width <= 0 || newWork.Width <= 0 || newWork.Height <= 0 || frame.Width <= 0 || frame.Height <= 0)
            return frame;
        double ratio = aspect is > 0 and var a ? a : AspectOf(frame);

        double w = Math.Min((double)frame.Width / oldWork.Width * newWork.Width, newWork.Width);
        double h = Math.Min(w / ratio, newWork.Height);
        return new Size(Round(w), Round(h));
    }

    /// <summary>Seitenverhältnis Breite ÷ Höhe (1, wenn die Höhe 0 ist).</summary>
    public static double AspectOf(Size size) => size.Height > 0 ? (double)size.Width / size.Height : 1.0;

    /// <summary>Weicht die Form von <paramref name="size"/> um mehr als 2 % vom Seitenverhältnis ab (Höhe gekürzt)?</summary>
    public static bool AspectDiffers(Size size, double aspect) =>
        aspect > 0 && size.Height > 0 && Math.Abs(AspectOf(size) - aspect) / aspect > 0.02;

    /// <summary>
    /// Gedämpfte Höhenskalierung, gerechnet in <b>sichtbarer</b> Größe (Pixel ÷ Skalierung): Ein Laptop-Display mit
    /// 2880 × 1800 bei 200 % ist sichtbar kleiner als ein Monitor mit 1440 Pixeln Höhe bei 100 % – obwohl es mehr Pixel hat.
    /// <para>sichtbare Höhe neu = sichtbare Höhe alt × (sichtbare Arbeitshöhe neu / alt) ^ Faktor</para>
    /// Faktor 1 = voll proportional zum Arbeitsbereich, 0 = sichtbare Höhe bleibt gleich, 2/3 = etwa zwei Drittel der
    /// Änderung. Durch den Exponenten landet ein Fenster nach Monitor A → B → A exakt wieder bei seiner Ausgangshöhe.
    /// </summary>
    public static int ScaleHeight(int height, int oldWorkHeight, int newWorkHeight, double factor,
        double oldScale = 1.0, double newScale = 1.0)
    {
        if (oldWorkHeight <= 0 || newWorkHeight <= 0) return height;
        if (oldScale <= 0) oldScale = 1.0;
        if (newScale <= 0) newScale = 1.0;
        factor = Math.Clamp(factor, 0, 1);

        double ratio = (newWorkHeight / newScale) / (oldWorkHeight / oldScale); // Verhältnis der sichtbaren Arbeitshöhen
        return Round(height * (newScale / oldScale) * Math.Pow(ratio, factor));
    }

    /// <summary>Feste Regel: Zielgröße aus der Regel, Position wie im prozentualen Modus.</summary>
    /// <param name="oldWork">Arbeitsbereich des alten Monitors oder null (z. B. bei manueller Auslösung).</param>
    /// <param name="oldFrame">Fensterrahmen auf dem alten Monitor oder null.</param>
    public static Rectangle FromRule(FixedRule rule, Rectangle? oldWork, Rectangle? oldFrame, Rectangle newWork,
        Rectangle currentFrame, bool keepCurrentPosition)
    {
        var size = RuleSize(rule, newWork);

        Point location = !keepCurrentPosition && oldWork is { Width: > 0, Height: > 0 } ow && oldFrame is { } of
            ? TransferPosition(ow, of, newWork)
            : currentFrame.Location;

        return ClampToWorkArea(new Rectangle(location, size), newWork);
    }

    /// <summary>Größe in Pixeln, die eine Regel auf einem Arbeitsbereich ergibt.</summary>
    public static Size RuleSize(FixedRule rule, Rectangle work) => rule.Unit == SizeUnit.Percent
        ? new Size(Round(rule.Width / 100.0 * work.Width), Round(rule.Height / 100.0 * work.Height))
        : new Size(Round(rule.Width), Round(rule.Height));

    /// <summary>Linke obere Ecke relativ zum alten Arbeitsbereich → gleiche relative Lage im neuen.</summary>
    public static Point TransferPosition(Rectangle oldWork, Rectangle oldFrame, Rectangle newWork)
    {
        double relX = (double)(oldFrame.Left - oldWork.Left) / oldWork.Width;
        double relY = (double)(oldFrame.Top - oldWork.Top) / oldWork.Height;
        return new Point(newWork.Left + Round(relX * newWork.Width), newWork.Top + Round(relY * newWork.Height));
    }

    /// <summary>
    /// Ist das Rechteck größer als der Arbeitsbereich, wird es gleichmäßig verkleinert (gleiche Form) und hineingeschoben;
    /// sonst nur hineingeschoben.
    /// </summary>
    public static Rectangle FitKeepingAspect(Rectangle r, Rectangle work)
    {
        if (r.Width <= 0 || r.Height <= 0 || work.Width <= 0 || work.Height <= 0) return ClampToWorkArea(r, work);
        double f = Math.Min(1.0, Math.Min((double)work.Width / r.Width, (double)work.Height / r.Height));
        return ClampToWorkArea(new Rectangle(r.Location, new Size(Round(r.Width * f), Round(r.Height * f))), work);
    }

    /// <summary>Hält das Rechteck vollständig im Arbeitsbereich (verkleinert es notfalls).</summary>
    public static Rectangle ClampToWorkArea(Rectangle r, Rectangle work)
    {
        int minW = Math.Min(MinimumSize, work.Width);
        int minH = Math.Min(MinimumSize, work.Height);
        int w = Math.Clamp(r.Width, minW, work.Width);
        int h = Math.Clamp(r.Height, minH, work.Height);
        int x = Math.Clamp(r.Left, work.Left, work.Right - w);
        int y = Math.Clamp(r.Top, work.Top, work.Bottom - h);
        return new Rectangle(x, y, w, h);
    }

    private static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
}
