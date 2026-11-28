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
        return hash >= 0 && int.TryParse(key.AsSpan(hash + 1), out int n) && n > 0 ? n : 0;
    }

    /// <summary>
    /// Virtuelle Bereiche eines Monitors (links, rechts); leer, wenn nicht geteilt wird (<paramref name="leftPercent"/>
    /// null = Teilen ausgeschaltet) oder der Monitor nicht breit genug ist. Geteilt wird der Arbeitsbereich.
    /// </summary>
    public static IReadOnlyList<MonitorDescriptor> Parts(MonitorDescriptor monitor, int? leftPercent)
    {
        if (leftPercent is not int percent || monitor.IsPart || !IsWide(monitor.Bounds) || monitor.WorkArea.Width <= 0)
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

    /// <summary>Alle Monitore samt ihrer Bereiche.</summary>
    public static List<MonitorDescriptor> WithParts(IEnumerable<MonitorDescriptor> monitors, int? leftPercent) =>
        monitors.SelectMany(m => Parts(m, leftPercent).Prepend(m)).ToList();

    /// <summary>
    /// Bezugsbereich für ein freies Fenster: der Bereich, in dem seine Mitte liegt – sofern das Fenster nicht breiter ist
    /// als dieser Bereich. Breitere Fenster beziehen sich auf den ganzen Monitor.
    /// </summary>
    public static MonitorDescriptor ForFrame(MonitorDescriptor monitor, Rectangle frame, int? leftPercent)
    {
        var parts = Parts(monitor, leftPercent);
        if (parts.Count == 0) return monitor;
        int centerX = frame.Left + frame.Width / 2;
        var part = parts.FirstOrDefault(p => centerX < p.WorkArea.Right) ?? parts[^1];
        return frame.Width <= part.WorkArea.Width + Tolerance ? part : monitor;
    }

    /// <summary>Bezugsbereich für ein angedocktes Fenster: der Bereich, der es ganz enthält, sonst der ganze Monitor.</summary>
    public static MonitorDescriptor ForZone(MonitorDescriptor monitor, Rectangle frame, int? leftPercent) =>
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
    public static bool IsSameScreen(string oldKey, Rectangle oldWork, MonitorDescriptor current, int? leftPercent)
    {
        var whole = current.Whole;
        bool samePhysical = string.Equals(oldKey, whole.Key, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(oldKey, PartKey(whole.Key, 1), StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(oldKey, PartKey(whole.Key, 2), StringComparison.OrdinalIgnoreCase);
        if (!samePhysical) return false;
        return oldWork == current.WorkArea || oldWork == whole.WorkArea ||
               Parts(whole, leftPercent ?? 50).Any(p => p.WorkArea == oldWork);
    }

    /// <summary>Bereich unter einem Punkt (z. B. dem Mauszeiger); null, wenn der Punkt nicht auf einem Bereich liegt.</summary>
    public static MonitorDescriptor? PartAt(MonitorDescriptor monitor, Point point, int? leftPercent) =>
        Parts(monitor, leftPercent).FirstOrDefault(p => p.Bounds.Contains(point));
}
