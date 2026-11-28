using System.Drawing;

namespace LSMDisplayResizer.Tracking;

/// <summary>
/// Bereich eines angedockten Fensters als Anteile am Arbeitsbereich seines (ggf. virtuellen) Monitors, z. B. linke Hälfte
/// = (0, 0, 0,5, 1). So lässt er sich auf jeden anderen Monitor übertragen.
/// </summary>
internal readonly record struct DockZone(double X, double Y, double W, double H)
{
    /// <summary>Der ganze Arbeitsbereich – wie ein maximiertes Fenster auf diesem (virtuellen) Monitor.</summary>
    public static readonly DockZone Full = new(0, 0, 1, 1);

    /// <summary>Abweichung (Anteil), bis zu der ein Rand noch als „am Rand“ gilt.</summary>
    private const double Tolerance = 0.012;

    public static DockZone Of(Rectangle frame, Rectangle work)
    {
        if (work.Width <= 0 || work.Height <= 0) return Full;
        return new DockZone(
            (double)(frame.Left - work.Left) / work.Width, (double)(frame.Top - work.Top) / work.Height,
            (double)frame.Width / work.Width, (double)frame.Height / work.Height);
    }

    /// <summary>Rahmen auf einem Arbeitsbereich; Ränder nahe am Rand des Arbeitsbereichs werden genau auf ihn gelegt.</summary>
    public Rectangle On(Rectangle work)
    {
        static int Edge(double fraction, int start, int length) =>
            fraction <= Tolerance ? start
            : fraction >= 1 - Tolerance ? start + length
            : start + (int)Math.Round(fraction * length, MidpointRounding.AwayFromZero);

        return Rectangle.FromLTRB(Edge(X, work.Left, work.Width), Edge(Y, work.Top, work.Height),
            Edge(X + W, work.Left, work.Width), Edge(Y + H, work.Top, work.Height));
    }

    /// <summary>Füllt den Arbeitsbereich (fast) ganz aus.</summary>
    public bool IsFull => X <= Tolerance && Y <= Tolerance && X + W >= 1 - Tolerance && Y + H >= 1 - Tolerance;

    public override string ToString() => $"{X:P0}/{Y:P0} {W:P0}×{H:P0}";
}
