using System.Drawing;
using System.Runtime.InteropServices;
using LSMDisplayResizer.Interop;
using LSMDisplayResizer.Tracking;
using static LSMDisplayResizer.Interop.NativeMethods;

namespace LSMDisplayResizer.Resizing;

internal enum MoveOutcome
{
    /// <summary>Fenster hat die Zielgröße angenommen.</summary>
    Ok,

    /// <summary>Fenster wurde verändert, hat aber eigene Grenzen (Mindest-/Höchstgröße) durchgesetzt.</summary>
    Partial,

    /// <summary>Zugriff verweigert – typischerweise ein Programm mit Administratorrechten.</summary>
    AccessDenied,

    /// <summary>Sonstiger Fehler.</summary>
    Failed,

    /// <summary>Fenster wurde währenddessen geschlossen.</summary>
    Gone,
}

internal readonly record struct MoveResult(MoveOutcome Outcome, Rectangle ActualFrame, int Win32Error);

/// <summary>Setzt den sichtbaren Rahmen eines Fensters per SetWindowPos.</summary>
internal static class WindowMover
{
    /// <summary>
    /// Verschiebt das Fenster so, dass sein <b>sichtbarer</b> Rahmen <paramref name="targetFrame"/> entspricht.
    /// Die unsichtbaren Ränder (Differenz GetWindowRect ↔ DWMWA_EXTENDED_FRAME_BOUNDS) werden aufgeschlagen.
    /// </summary>
    public static MoveResult Move(IntPtr hwnd, Rectangle targetFrame)
    {
        Rectangle window = WindowInspector.GetWindowRectangle(hwnd);
        Rectangle frame = WindowInspector.GetFrameBounds(hwnd);

        // Unsichtbare Ränder (unter Windows 10/11 meist ~7 px links/rechts/unten, skaliert mit DPI).
        int left = frame.Left - window.Left;
        int top = frame.Top - window.Top;
        int right = window.Right - frame.Right;
        int bottom = window.Bottom - frame.Bottom;
        if (left < 0 || top < 0 || right < 0 || bottom < 0 || left + right > 100 || top + bottom > 100)
        {
            left = top = right = bottom = 0; // unplausibel → ohne Korrektur
        }

        int x = targetFrame.Left - left;
        int y = targetFrame.Top - top;
        int cx = targetFrame.Width + left + right;
        int cy = targetFrame.Height + top + bottom;

        bool ok = SetWindowPos(hwnd, IntPtr.Zero, x, y, cx, cy, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        int error = ok ? 0 : Marshal.GetLastWin32Error();
        Rectangle actual = WindowInspector.GetFrameBounds(hwnd);

        // Wechselt das Fenster dabei auf einen Monitor mit anderer Skalierung, passen DPI-fähige Programme ihre Größe
        // (WM_DPICHANGED) selbst an. Dann die Zielgröße einmal neu setzen – jetzt mit den Rändern der neuen Skalierung.
        // Schon bei einem Pixel: Nebeneinander angedockte Fenster würden sich sonst in der Mitte überlappen.
        if (ok && actual != targetFrame && actual != frame)
        {
            Rectangle w2 = WindowInspector.GetWindowRectangle(hwnd);
            int l2 = actual.Left - w2.Left, t2 = actual.Top - w2.Top, r2 = w2.Right - actual.Right, b2 = w2.Bottom - actual.Bottom;
            if (l2 >= 0 && t2 >= 0 && r2 >= 0 && b2 >= 0 && l2 + r2 <= 100 && t2 + b2 <= 100)
            {
                SetWindowPos(hwnd, IntPtr.Zero, targetFrame.Left - l2, targetFrame.Top - t2,
                    targetFrame.Width + l2 + r2, targetFrame.Height + t2 + b2, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
                actual = WindowInspector.GetFrameBounds(hwnd);
            }
        }

        if (!IsWindow(hwnd) || actual.Width <= 0 || actual.Height <= 0) return new MoveResult(MoveOutcome.Gone, actual, error);

        if (!ok)
        {
            return new MoveResult(error == ERROR_ACCESS_DENIED ? MoveOutcome.AccessDenied : MoveOutcome.Failed, actual, error);
        }

        // Kein Effekt, obwohl eine Änderung nötig war → vermutlich blockiert (UIPI/Admin-Fenster).
        if (actual == frame && frame != targetFrame && IsClearlyDifferent(frame, targetFrame))
        {
            return new MoveResult(MoveOutcome.AccessDenied, actual, 0);
        }

        return new MoveResult(IsClearlyDifferent(actual, targetFrame) ? MoveOutcome.Partial : MoveOutcome.Ok, actual, 0);
    }

    /// <summary>
    /// Verschiebt ein maximiertes Fenster auf einen anderen Monitor und maximiert es dort wieder: kurz wiederherstellen
    /// (ohne Aktivieren), auf <paramref name="normalFrameOnTarget"/> setzen, erneut maximieren.
    /// </summary>
    public static bool MoveMaximized(IntPtr hwnd, Rectangle normalFrameOnTarget)
    {
        ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        Move(hwnd, normalFrameOnTarget);
        ShowWindow(hwnd, SW_MAXIMIZE);
        return IsZoomed(hwnd);
    }

    /// <summary>
    /// Setzt ein Fenster auf <paramref name="targetFrame"/> und – falls es maximiert ist – zugleich in den normalen Zustand,
    /// ohne erst auf seine alte Größe zurückzuspringen (Wiederherstellungsrechteck = Ziel, dann genau setzen).
    /// </summary>
    public static MoveResult MoveNormal(IntPtr hwnd, Rectangle targetFrame)
    {
        if (IsZoomed(hwnd))
        {
            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (GetWindowPlacement(hwnd, ref wp))
            {
                var r = WindowInspector.ToPlacementRect(hwnd, targetFrame);
                wp.rcNormalPosition = new RECT { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom };
                wp.showCmd = SW_SHOWNOACTIVATE;
                wp.flags = 0;
                SetWindowPlacement(hwnd, ref wp);
            }
        }
        return Move(hwnd, targetFrame);
    }

    /// <summary>
    /// Setzt ein Fenster angedockt auf <paramref name="targetFrame"/>. Erzwingt das Programm eine eigene Größe (Mindestgröße,
    /// ganze Textzeilen), bleibt es wenigstens am äußeren Rand von <paramref name="screen"/> bündig (siehe <see cref="Flush"/>).
    /// </summary>
    public static MoveResult Dock(IntPtr hwnd, Rectangle targetFrame, Rectangle screen)
    {
        var result = MoveNormal(hwnd, targetFrame);
        // Auch ohne jede Wirkung (Win32Error 0): Hat es schon seine Mindestgröße, lässt es sich trotzdem noch verschieben.
        bool answered = result.Outcome is MoveOutcome.Ok or MoveOutcome.Partial ||
                        result is { Outcome: MoveOutcome.AccessDenied, Win32Error: 0 };
        if (!answered || result.ActualFrame.Size == targetFrame.Size) return result;
        var flush = Flush(targetFrame, result.ActualFrame.Size, screen);
        if (flush == result.ActualFrame) return result;
        var moved = Move(hwnd, flush);
        return moved.Outcome is MoveOutcome.Ok or MoveOutcome.Partial ? moved : result;
    }

    /// <summary>
    /// Lage für ein Fenster, das statt der Größe von <paramref name="target"/> seine eigene (<paramref name="actual"/>)
    /// behält: Der Rand, der an der rechten bzw. unteren Kante des Bildschirms liegt, bleibt dort – sonst links bzw. oben.
    /// </summary>
    internal static Rectangle Flush(Rectangle target, Size actual, Rectangle screen)
    {
        bool toRight = target.Right == screen.Right && target.Left != screen.Left;
        bool toBottom = target.Bottom == screen.Bottom && target.Top != screen.Top;
        return new Rectangle(
            toRight ? Math.Max(screen.Left, target.Right - actual.Width) : target.Left,
            toBottom ? Math.Max(screen.Top, target.Bottom - actual.Height) : target.Top,
            actual.Width, actual.Height);
    }

    private static bool IsClearlyDifferent(Rectangle a, Rectangle b, int tolerance = 2) =>
        Math.Abs(a.Left - b.Left) > tolerance || Math.Abs(a.Top - b.Top) > tolerance ||
        Math.Abs(a.Width - b.Width) > tolerance || Math.Abs(a.Height - b.Height) > tolerance;
}
