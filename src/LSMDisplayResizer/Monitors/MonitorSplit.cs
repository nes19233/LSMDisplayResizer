using System.Drawing;

namespace LSMDisplayResizer.Monitors;

/// <summary>
/// Teilt breite Monitore (Seitenverhältnis ab <see cref="MinAspect"/>, z. B. 3440 × 1440) in zwei virtuelle Bereiche, die
/// die App wie eigene Monitore behandelt. Die Bereiche bekommen dieselben Kennungen wie die Hälften desselben Monitors im
/// Bild-neben-Bild-Modus ("S:Seriennummer#1" links, "#2" rechts, siehe <see cref="MonitorManager.ComputeStableKeys"/>) –
/// beim Umschalten zwischen beiden Modi bleibt so jedes Fenster auf „seiner“ Hälfte.
/// Reine Berechnung ohne Win32, damit sie testbar ist.
/// </summary>
internal static class MonitorSplit
{
    /// <summary>Ab diesem Verhältnis Breite ÷ Höhe gilt ein Monitor als breit (21:9 und breiter, nicht 16:9/16:10).</summary>
    public const double MinAspect = 2.0;

    public const int MinPercent = 20;
    public const int MaxPercent = 80;

    /// <summary>Toleranz in Pixeln, mit der ein Rahmen noch als „passt in den Bereich“ gilt (Ränder, Rundung).</summary>
    public const int Tolerance = 16;

    public static bool IsWide(Rectangle bounds) => bounds.Height > 0 && bounds.Width >= MinAspect * bounds.Height;

    /// <summary>Kennung des Bereichs <paramref name="part"/> (1 = links) eines Monitors.</summary>
    public static string PartKey(string monitorKey, int part) => $"{monitorKey}#{part}";

    /// <summary>
    /// Nummer am Ende einer Kennung ("…#2" → 2), sonst 0. Gilt für Bereiche wie für Bild-neben-Bild-Hälften – beide sind
    /// von links nach rechts nummeriert.
    /// </summary>
    public static int PartIndex(string key)
    {
        int hash = key.LastIndexOf('#');
        // "S:DEL:#12345" ist eine numerische Seriennummer, keine Bereichsnummer.
        if (hash <= 0 || key[hash - 1] == ':') return 0;
        return int.TryParse(key.AsSpan(hash + 1), out int n) && n > 0 ? n : 0;
    }

    /// <summary>
    /// Teilung eines Monitors: die eigene Wahl aus seinem Profil, sonst automatisch (ab 2:1, wenn eingeschaltet).
    /// Rückgabe: Anteil des linken Bereichs in Prozent, null = nicht teilen.
    /// </summary>
    /// <param name="autoSplit">Breite Monitore ohne eigene Wahl teilen (Einstellung).</param>
    /// <param name="defaultPercent">Anteil links, wenn das Profil keinen eigenen hat.</param>
    public static double? Decide(MonitorDescriptor monitor, MonitorProfile? profile, bool autoSplit, double defaultPercent)
    {
        if (monitor.IsPart || monitor.IsPlaceholder) return null;
        bool split = profile?.Split ?? (autoSplit && IsWide(monitor.Bounds));
        return split ? Math.Clamp(profile?.LeftPercent ?? defaultPercent, MinPercent, MaxPercent) : null;
    }

    /// <summary>Breiter Monitor, für den der Benutzer noch nicht entschieden hat (und noch nicht gefragt wurde).</summary>
    public static bool NeedsDecision(MonitorDescriptor monitor, MonitorProfile? profile) =>
        !monitor.IsPart && !monitor.IsPlaceholder && IsWide(monitor.Bounds) && profile is not { Asked: true } && profile?.Split == null;

    /// <summary>
    /// Virtuelle Bereiche eines Monitors (links, rechts); leer, wenn nicht geteilt wird (<paramref name="leftPercent"/>
    /// null, siehe <see cref="Decide"/>). Geteilt wird der Arbeitsbereich.
    /// </summary>
    public static IReadOnlyList<MonitorDescriptor> Parts(MonitorDescriptor monitor, double? leftPercent)
    {
        if (leftPercent is not double percent || monitor.IsPart || monitor.WorkArea.Width <= 0)
            return [];
        percent = Math.Clamp(percent, MinPercent, MaxPercent);

        var work = monitor.WorkArea;
        int split = work.Left + (int)Math.Round(work.Width * percent / 100.0, MidpointRounding.AwayFromZero);
        var b = monitor.Bounds;
        return
        [
            Part(monitor, 1, Rectangle.FromLTRB(b.Left, b.Top, split, b.Bottom), Rectangle.FromLTRB(work.Left, work.Top, split, work.Bottom)),
            Part(monitor, 2, Rectangle.FromLTRB(split, b.Top, b.Right, b.Bottom), Rectangle.FromLTRB(split, work.Top, work.Right, work.Bottom)),
        ];
    }

    private static MonitorDescriptor Part(MonitorDescriptor m, int part, Rectangle bounds, Rectangle work) =>
        m with { StableKey = PartKey(m.Key, part), Bounds = bounds, WorkArea = work, Parent = m, Part = part };

    /// <summary>Alle Monitore samt ihrer Bereiche (Teilung je Monitor).</summary>
    public static List<MonitorDescriptor> WithParts(IEnumerable<MonitorDescriptor> monitors, Func<MonitorDescriptor, double?> leftPercent) =>
        monitors.SelectMany(m => Parts(m, leftPercent(m)).Prepend(m)).ToList();

    /// <summary>Alle Monitore samt ihrer Bereiche.</summary>
    public static List<MonitorDescriptor> WithParts(IEnumerable<MonitorDescriptor> monitors, double? leftPercent) =>
        WithParts(monitors, _ => leftPercent);

    /// <summary>
    /// Teiler zwischen zwei nebeneinander angedockten Fenstern: Nutzen beide die volle Höhe, füllen zusammen die Breite des
    /// Arbeitsbereichs und stoßen aneinander, ist ihre gemeinsame Kante die Teilung (Anteil links in Prozent). Sonst null –
    /// ebenso, wenn sie außerhalb von <see cref="MinPercent"/>–<see cref="MaxPercent"/> liegt.
    /// </summary>
    public static double? DividerPercent(Rectangle work, Rectangle a, Rectangle b)
    {
        if (work.Width <= 0) return null;
        var (left, right) = a.Left <= b.Left ? (a, b) : (b, a);
        static bool Near(int x, int y) => Math.Abs(x - y) <= Tolerance;
        bool FullHeight(Rectangle r) => Near(r.Top, work.Top) && Near(r.Bottom, work.Bottom);

        if (!FullHeight(left) || !FullHeight(right)) return null;
        if (!Near(left.Left, work.Left) || !Near(right.Right, work.Right) || !Near(left.Right, right.Left)) return null;
        double edge = (left.Right + right.Left) / 2.0;
        double percent = (edge - work.Left) * 100.0 / work.Width;
        return percent is >= MinPercent and <= MaxPercent ? percent : null;
    }

    /// <summary>
    /// Bezugsbereich für ein freies Fenster: der Bereich, in dem seine Mitte liegt – sofern das Fenster nicht breiter ist
    /// als dieser Bereich. Breitere Fenster beziehen sich auf den ganzen Monitor.
    /// </summary>
    public static MonitorDescriptor ForFrame(MonitorDescriptor monitor, Rectangle frame, double? leftPercent)
    {
        var parts = Parts(monitor, leftPercent);
        if (parts.Count == 0) return monitor;
        int centerX = frame.Left + frame.Width / 2;
        var part = parts.FirstOrDefault(p => centerX < p.WorkArea.Right) ?? parts[^1];
        return frame.Width <= part.WorkArea.Width + Tolerance ? part : monitor;
    }

    /// <summary>Bezugsbereich für ein angedocktes Fenster: der Bereich, der es ganz enthält, sonst der ganze Monitor.</summary>
    public static MonitorDescriptor ForZone(MonitorDescriptor monitor, Rectangle frame, double? leftPercent) =>
        Parts(monitor, leftPercent).FirstOrDefault(p => Rectangle.Inflate(p.WorkArea, Tolerance, Tolerance).Contains(frame))
        ?? monitor;

    /// <summary>
    /// Derselbe Bildschirm bei unveränderter Auflösung, nur anders betrachtet: ganzer Monitor ↔ Bereich (z. B. aus einer
    /// älteren Version oder vor dem Ein-/Ausschalten der Teilung gemerkt) oder Bild-neben-Bild-Hälfte ↔ gleich großer
    /// Bereich. Dann gelten die Pixelgrößen weiter – nichts umrechnen.
    /// </summary>
    /// <param name="oldKey">Gemerkter Monitor bzw. Bereich.</param>
    /// <param name="oldWork">Arbeitsbereich, auf den sich die gemerkte Größe bezog.</param>
    /// <param name="current">Aktueller Monitor bzw. Bereich.</param>
    public static bool IsSameScreen(string oldKey, Rectangle oldWork, MonitorDescriptor current, double? leftPercent)
    {
        var whole = current.Whole;
        bool samePhysical = string.Equals(oldKey, whole.Key, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(oldKey, PartKey(whole.Key, 1), StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(oldKey, PartKey(whole.Key, 2), StringComparison.OrdinalIgnoreCase);
        if (!samePhysical) return false;
        // Ganzer Arbeitsbereich oder ein Streifen in voller Höhe daraus – bei jeder Teilung, auch nachdem sie geändert oder
        // ausgeschaltet wurde. Die Pixel bleiben dieselben.
        return oldWork == current.WorkArea || oldWork == whole.WorkArea ||
               (whole.WorkArea.Contains(oldWork) && oldWork.Top == whole.WorkArea.Top && oldWork.Height == whole.WorkArea.Height);
    }

    /// <summary>
    /// Bezugsbereich auf einem (anderen) Monitor für eine gemerkte Größe: Bezog sie sich auf einen ganzen breiten Monitor
    /// (Fenster breiter als ein Bereich, oder aus einer älteren Version), wieder auf den ganzen Monitor – sonst auf den
    /// Bereich, in dem <paramref name="point"/> liegt (Mauszeiger bzw. Mitte des Fensters). So bleibt das Verhältnis
    /// erhalten: 80 % eines Bereichs werden nie 80 % des ganzen breiten Monitors.
    /// </summary>
    /// <param name="wholeWide">Die Größe bezog sich auf einen ganzen breiten Monitor – auch wenn sie inzwischen auf einen
    /// anderen (z. B. den Laptop) umgerechnet wurde.</param>
    public static MonitorDescriptor AreaFor(MonitorDescriptor monitor, bool wholeWide, Point point, double? leftPercent)
    {
        var parts = Parts(monitor, leftPercent);
        if (parts.Count == 0 || wholeWide) return monitor;
        return parts.FirstOrDefault(p => point.X < p.WorkArea.Right) ?? parts[^1];
    }

    /// <summary>Arbeitsbereich eines ganzen breiten Monitors (ohne Taskleiste noch breiter als der Monitor).</summary>
    public static bool IsWideWorkArea(Rectangle work) => work.Height > 0 && work.Width >= MinAspect * work.Height;

    /// <summary>Bereich unter einem Punkt (z. B. dem Mauszeiger); null, wenn der Punkt nicht auf einem Bereich liegt.</summary>
    public static MonitorDescriptor? PartAt(MonitorDescriptor monitor, Point point, double? leftPercent) =>
        Parts(monitor, leftPercent).FirstOrDefault(p => p.Bounds.Contains(point));
}
