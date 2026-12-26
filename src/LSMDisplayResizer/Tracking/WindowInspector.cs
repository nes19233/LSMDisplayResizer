using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using LSMDisplayResizer.Interop;
using static LSMDisplayResizer.Interop.NativeMethods;

namespace LSMDisplayResizer.Tracking;

/// <summary>Grund, warum ein Fenster nicht angepasst wird.</summary>
internal enum SkipReason
{
    None,
    Invalid,
    NotTopLevel,
    Child,
    Invisible,
    Minimized,
    Cloaked,
    ToolWindow,
    ShellWindow,
    NoFrame,
    NotResizable,
    OwnProcess,
    Excluded,
    Maximized,
    Arranged,
    Hung,
    FullScreen,
    FullHeight,
}

/// <summary>Momentaufnahme eines Fensters.</summary>
internal sealed record WindowSnapshot(
    IntPtr Handle,
    uint ProcessId,
    string ProcessName,
    string Title,
    string ClassName,
    Rectangle WindowRect,
    Rectangle FrameRect,
    bool CanMaximize = true)
{
    public string Describe() =>
        string.IsNullOrWhiteSpace(Title) ? ProcessName : $"{ProcessName} \"{Shorten(Title, 60)}\"";

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}

/// <summary>Prüft Fenster gegen die Ausschlussregeln und liest ihre Eigenschaften.</summary>
internal static class WindowInspector
{
    private static readonly uint OwnProcessId = (uint)Environment.ProcessId;

    /// <summary>Fensterklassen der Shell, die nie angefasst werden.</summary>
    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow",
        "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "TaskListThumbnailWnd",
        "ForegroundStaging", "MultitaskingViewFrame", "TopLevelWindowForOverflowXamlIsland",
        "Shell_InputSwitchTopLevelWindow", "#32768", "tooltips_class32",
    };

    public static string SkipReasonText(SkipReason reason) => reason switch
    {
        SkipReason.Invalid => "Fenster existiert nicht mehr",
        SkipReason.NotTopLevel or SkipReason.Child => "Kind-Fenster",
        SkipReason.Invisible => "unsichtbar",
        SkipReason.Minimized => "minimiert",
        SkipReason.Cloaked => "verborgen (cloaked)",
        SkipReason.ToolWindow => "Tool-Fenster",
        SkipReason.ShellWindow => "Windows-Shell",
        SkipReason.NoFrame => "ohne Rahmen",
        SkipReason.NotResizable => "Größe nicht veränderbar",
        SkipReason.OwnProcess => "eigenes Fenster",
        SkipReason.Excluded => "auf der Ausschlussliste",
        SkipReason.Maximized => "maximiert",
        SkipReason.Arranged => "per Snap angeordnet",
        SkipReason.Hung => "Programm reagiert nicht",
        SkipReason.FullScreen => "Vollbild",
        SkipReason.FullHeight => "volle Bildschirmhöhe (angedockt)",
        _ => "-",
    };

    /// <summary>
    /// Prüft, ob das Fenster für eine Anpassung in Frage kommt. Vollbild wird hier nicht geprüft,
    /// weil dafür der Monitor nötig ist (siehe <see cref="IsFullScreen"/>).
    /// </summary>
    public static SkipReason Check(IntPtr hwnd, ISet<string>? excludedProcesses, out WindowSnapshot? snapshot)
    {
        snapshot = null;
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return SkipReason.Invalid;
        if (GetAncestor(hwnd, GA_ROOT) != hwnd) return SkipReason.NotTopLevel;

        long style = GetWindowLong(hwnd, GWL_STYLE);
        long exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);

        if ((style & WS_CHILD) != 0) return SkipReason.Child;
        if (!IsWindowVisible(hwnd)) return SkipReason.Invisible;
        bool minimized = IsIconic(hwnd);
        if (!minimized && IsCloaked(hwnd)) return SkipReason.Cloaked;
        if ((exStyle & WS_EX_TOOLWINDOW) != 0) return SkipReason.ToolWindow;

        string className = NativeMethods.GetClassName(hwnd);
        if (ShellClasses.Contains(className)) return SkipReason.ShellWindow;

        bool hasCaption = (style & WS_CAPTION) == WS_CAPTION;
        bool hasThickFrame = (style & WS_THICKFRAME) != 0;
        if (!hasCaption && !hasThickFrame) return SkipReason.NoFrame;
        if (!hasThickFrame) return SkipReason.NotResizable;

        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == OwnProcessId) return SkipReason.OwnProcess;

        string processName = GetProcessName(pid);
        if (excludedProcesses != null && excludedProcesses.Contains(processName)) return SkipReason.Excluded;

        if (minimized)
        {
            // Minimiert: Rahmen = Lage beim Wiederherstellen (die echte Position liegt außerhalb des Bildschirms).
            if (GetNormalFrame(hwnd) is { } normal)
                snapshot = new WindowSnapshot(hwnd, pid, processName, NativeMethods.GetWindowText(hwnd), className, normal, normal,
                    (style & WS_MAXIMIZEBOX) != 0);
            return SkipReason.Minimized;
        }

        snapshot = new WindowSnapshot(hwnd, pid, processName, NativeMethods.GetWindowText(hwnd), className,
            GetWindowRectangle(hwnd), GetFrameBounds(hwnd), (style & WS_MAXIMIZEBOX) != 0);

        if (IsZoomed(hwnd)) return SkipReason.Maximized;
        if (IsWindowArranged(hwnd)) return SkipReason.Arranged;
        if (IsHungAppWindow(hwnd)) return SkipReason.Hung;
        return SkipReason.None;
    }

    /// <summary>Vollbild: Das Fenster deckt den gesamten Monitor (nicht nur den Arbeitsbereich) ab.</summary>
    /// <summary>
    /// Fenster nutzt die volle Höhe des Arbeitsbereichs – typisch für angedockte (Snap) oder senkrecht maximierte
    /// Fenster, die Windows nur aufzieht statt maximiert. Kleine Abweichungen (Ränder, Rundung) werden toleriert.
    /// </summary>
    public static bool SpansFullHeight(Rectangle frame, Rectangle workArea)
    {
        if (workArea.Height <= 0) return false;
        int tolerance = Math.Max(4, workArea.Height / 200); // ≥ 4 px, bei hohen Monitoren 0,5 %
        return Math.Abs(frame.Top - workArea.Top) <= tolerance && Math.Abs(frame.Bottom - workArea.Bottom) <= tolerance;
    }

    /// <summary>
    /// Vollbild: Fenster- oder sichtbarer Rahmen entspricht dem ganzen Monitor (ein paar Pixel Toleranz). Ein normales Fenster,
    /// das nur größer als der Monitor ist (z. B. mit der Größe eines anderen Monitors wiederhergestellt), zählt nicht – das
    /// soll ja gerade eingepasst werden.
    /// </summary>
    public static bool IsFullScreen(WindowSnapshot window, Rectangle monitorBounds) =>
        Matches(window.FrameRect, monitorBounds) || Matches(window.WindowRect, monitorBounds);

    private static bool Matches(Rectangle r, Rectangle bounds, int tolerance = 8) =>
        r.Contains(bounds) && r.Left >= bounds.Left - tolerance && r.Top >= bounds.Top - tolerance &&
        r.Right <= bounds.Right + tolerance && r.Bottom <= bounds.Bottom + tolerance;

    public static bool IsCloaked(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    public static Rectangle GetWindowRectangle(IntPtr hwnd) =>
        GetWindowRect(hwnd, out RECT r) ? r.ToRectangle() : Rectangle.Empty;

    /// <summary>
    /// Sichtbarer Rahmen, den ein maximiertes oder minimiertes Fenster beim Wiederherstellen bekommt, in
    /// Bildschirmkoordinaten. Windows liefert ihn in Arbeitsbereichskoordinaten (verschoben um eine Taskleiste oben/links
    /// am Hauptmonitor) und samt unsichtbarer Ränder links, rechts und unten – beides wird herausgerechnet.
    /// </summary>
    public static Rectangle? GetNormalFrame(IntPtr hwnd)
    {
        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref wp)) return null;
        var r = wp.rcNormalPosition.ToRectangle();
        if (r.Width <= 0 || r.Height <= 0) return null;

        if (System.Windows.Forms.Screen.PrimaryScreen is { } primary)
            r.Offset(primary.WorkingArea.Left - primary.Bounds.Left, primary.WorkingArea.Top - primary.Bounds.Top);

        int border = InvisibleBorder(hwnd);
        if (r.Width <= 2 * border || r.Height <= border) return r;
        return Rectangle.FromLTRB(r.Left + border, r.Top, r.Right - border, r.Bottom - border);
    }

    /// <summary>
    /// Umkehrung von <see cref="GetNormalFrame"/>: sichtbarer Rahmen → Wiederherstellungsrechteck für SetWindowPlacement
    /// (Arbeitsbereichskoordinaten, mit unsichtbaren Rändern). Nur ungefähr – danach den Rahmen mit
    /// <see cref="Resizing.WindowMover.Move"/> genau setzen.
    /// </summary>
    public static Rectangle ToPlacementRect(IntPtr hwnd, Rectangle frame)
    {
        int border = InvisibleBorder(hwnd);
        var r = Rectangle.FromLTRB(frame.Left - border, frame.Top, frame.Right + border, frame.Bottom + border);
        if (System.Windows.Forms.Screen.PrimaryScreen is { } primary)
            r.Offset(primary.Bounds.Left - primary.WorkingArea.Left, primary.Bounds.Top - primary.WorkingArea.Top);
        return r;
    }

    /// <summary>Breite der unsichtbaren Ränder (links, rechts, unten) bei der DPI des Fensters.</summary>
    private static int InvisibleBorder(IntPtr hwnd)
    {
        uint dpi = GetDpiForWindow(hwnd);
        return dpi == 0 ? 7
            : Math.Max(0, GetSystemMetricsForDpi(SM_CXSIZEFRAME, dpi) + GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpi) - 1);
    }

    /// <summary>
    /// Sichtbarer Fensterrahmen ohne die unsichtbaren Ränder (DWMWA_EXTENDED_FRAME_BOUNDS).
    /// Fällt auf GetWindowRect zurück, wenn DWM keine Angabe liefert.
    /// </summary>
    public static Rectangle GetFrameBounds(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, Marshal.SizeOf<RECT>()) == 0)
        {
            var rect = r.ToRectangle();
            if (rect.Width > 0 && rect.Height > 0) return rect;
        }
        return GetWindowRectangle(hwnd);
    }

    /// <summary>Dateiname der EXE in Kleinbuchstaben, z. B. "chrome.exe". Funktioniert auch für Admin-Prozesse.</summary>
    public static string GetProcessName(uint pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(1024);
                uint size = (uint)sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref size))
                    return Path.GetFileName(sb.ToString()).ToLowerInvariant();
            }
            finally
            {
                CloseHandle(h);
            }
        }

        try
        {
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return (p.ProcessName + ".exe").ToLowerInvariant();
        }
        catch
        {
            return $"pid{pid}";
        }
    }

    /// <summary>Alle Fenster, die angepasst werden könnten (für Auswahllisten in der Oberfläche).</summary>
    public static List<WindowSnapshot> EnumerateCandidateWindows()
    {
        var result = new List<WindowSnapshot>();
        foreach (var h in EnumerateTopLevelWindows())
        {
            var reason = Check(h, null, out var snap);
            if (snap != null && reason is SkipReason.None or SkipReason.Maximized or SkipReason.Arranged)
                result.Add(snap);
        }
        return result;
    }

    /// <summary>Alle Top-Level-Fenster-Handles in Z-Reihenfolge.</summary>
    public static List<IntPtr> EnumerateTopLevelWindows()
    {
        var handles = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            handles.Add(h);
            return true;
        }, IntPtr.Zero);
        return handles;
    }
}
