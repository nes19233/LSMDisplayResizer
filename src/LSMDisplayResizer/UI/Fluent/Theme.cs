using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LSMDisplayResizer.UI.Fluent;

/// <summary>Farben eines Erscheinungsbilds (hell, dunkel oder Kontrast).</summary>
internal sealed record Palette(
    bool Dark,
    bool HighContrast,
    Color Background,
    Color Card,
    Color CardBorder,
    Color Text,
    Color TextSecondary,
    Color TextDisabled,
    Color Accent,
    Color AccentHover,
    Color AccentText,
    Color Control,
    Color ControlHover,
    Color ControlPressed,
    Color ControlBorder,
    Color ControlBorderBottom,
    Color Input,
    Color Divider,
    Color NavSelected,
    Color NavHover,
    Color Footer,
    Color Warning,
    Color ToggleOff);

/// <summary>
/// Erscheinungsbild im Stil von Windows 11: folgt der Windows-Einstellung „App-Modus“ (hell/dunkel) und der Akzentfarbe.
/// Bei hohem Kontrast werden die Systemfarben verwendet. Gilt nur für die Fenster der App, nicht anwendungsweit.
/// </summary>
internal static class Theme
{
    private static Palette? _current;

    /// <summary>Aktuelle Farben (beim ersten Zugriff bzw. nach <see cref="Refresh"/> aus Windows gelesen).</summary>
    public static Palette Current => _current ??= Detect();

    /// <summary>Windows-Einstellungen neu lesen – vor dem Aufbau eines Fensters, damit es zum aktuellen Modus passt.</summary>
    public static void Refresh() => _current = Detect();

    /// <summary>Nur für Tests/Screenshots: hell (false) oder dunkel (true) erzwingen, null = Windows-Einstellung.</summary>
    internal static bool? DarkOverride { get; set; }

    public static readonly string TextFont = FirstInstalled("Segoe UI Variable Text", "Segoe UI");
    public static readonly string SemiboldFont = FirstInstalled("Segoe UI Variable Text Semibold", "Segoe UI Semibold", "Segoe UI");
    public static readonly string DisplayFont = FirstInstalled("Segoe UI Variable Display Semib", "Segoe UI Semibold", "Segoe UI");
    public static readonly string IconFont = FirstInstalled("Segoe Fluent Icons", "Segoe MDL2 Assets");

    /// <summary>Symbole aus „Segoe Fluent Icons“ (in „Segoe MDL2 Assets“ unter Windows 10 weitgehend gleich).</summary>
    public static class Icons
    {
        public const string Settings = "";
        public const string Monitor = "";
        public const string List = "";
        public const string Blocked = "";
        public const string Picture = "";
        public const string System = "";
        public const string Search = "";
        public const string Resize = "";
        public const string Mode = "";
        public const string Drag = "";
        public const string FullHeight = "";
        public const string Layout = "";
        public const string Dock = "";
        public const string Reset = "";
        public const string Split = "";
        public const string Question = "";
        public const string Maximize = "";
        public const string Line = "";
        public const string Keyboard = "";
        public const string Power = "";
        public const string Document = "";
        public const string Update = "";
        public const string Language = "";
        public const string Info = "";
        public const string Warning = "";
        public const string ChevronDown = "";
        public const string ChevronUp = "";
        public const string Checkmark = "";
    }

    private static Palette Detect()
    {
        if (SystemInformation.HighContrast)
        {
            return new Palette(false, true,
                SystemColors.Window, SystemColors.Window, SystemColors.WindowText,
                SystemColors.WindowText, SystemColors.WindowText, SystemColors.GrayText,
                SystemColors.Highlight, SystemColors.Highlight, SystemColors.HighlightText,
                SystemColors.ButtonFace, SystemColors.ButtonFace, SystemColors.ButtonFace, SystemColors.ButtonShadow, SystemColors.ButtonShadow,
                SystemColors.Window, SystemColors.WindowText, SystemColors.Highlight, SystemColors.ButtonFace,
                SystemColors.Window, SystemColors.WindowText, SystemColors.WindowText);
        }

        bool dark = DarkOverride ?? AppsUseDarkTheme();
        var (accentLight, accentDark) = ReadAccent();
        if (dark)
        {
            return new Palette(true, false,
                Background: Rgb(0x202020), Card: Rgb(0x2B2B2B), CardBorder: Rgb(0x1C1C1C),
                Text: Color.White, TextSecondary: Rgb(0xCFCFCF), TextDisabled: Rgb(0x7A7A7A),
                Accent: accentLight, AccentHover: Blend(accentLight, Rgb(0x202020), 0.9), AccentText: Color.Black,
                Control: Rgb(0x2D2D2D), ControlHover: Rgb(0x323232), ControlPressed: Rgb(0x272727),
                ControlBorder: Rgb(0x3A3A3A), ControlBorderBottom: Rgb(0x343434),
                Input: Rgb(0x2D2D2D), Divider: Rgb(0x1C1C1C), NavSelected: Rgb(0x2D2D2D), NavHover: Rgb(0x292929),
                Footer: Rgb(0x1B1B1B), Warning: Rgb(0xFCE100), ToggleOff: Rgb(0xCFCFCF));
        }
        return new Palette(false, false,
            Background: Rgb(0xF3F3F3), Card: Rgb(0xFBFBFB), CardBorder: Rgb(0xE5E5E5),
            Text: Rgb(0x1B1B1B), TextSecondary: Rgb(0x5D5D5D), TextDisabled: Rgb(0xA0A0A0),
            Accent: accentDark, AccentHover: Blend(accentDark, Color.White, 0.9), AccentText: Color.White,
            Control: Rgb(0xFEFEFE), ControlHover: Rgb(0xF6F6F6), ControlPressed: Rgb(0xF0F0F0),
            ControlBorder: Rgb(0xE3E3E3), ControlBorderBottom: Rgb(0xC6C6C6),
            Input: Color.White, Divider: Rgb(0xEAEAEA), NavSelected: Rgb(0xE9E9E9), NavHover: Rgb(0xEDEDED),
            Footer: Rgb(0xEBEBEB), Warning: Rgb(0x9D5D00), ToggleOff: Rgb(0x8A8A8A));
    }

    private static bool AppsUseDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Akzentfarbe wie Windows 11 sie verwendet: hell (Light 2) auf dunklem, dunkel (Dark 1) auf hellem Grund.</summary>
    private static (Color Light, Color Dark) ReadAccent()
    {
        Color light = Rgb(0x60CDFF), darkShade = Rgb(0x005FB8); // Standard von Windows 11
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
            if (key?.GetValue("AccentPalette") is byte[] { Length: >= 32 } p)
            {
                // 8 Einträge RGBA: Light3, Light2, Light1, Akzent, Dark1, Dark2, Dark3, …
                light = Color.FromArgb(p[4], p[5], p[6]);
                darkShade = Color.FromArgb(p[16], p[17], p[18]);
            }
        }
        catch
        {
            // Standardfarben
        }
        return (light, darkShade);
    }

    private static string FirstInstalled(params string[] names)
    {
        try
        {
            using var fonts = new System.Drawing.Text.InstalledFontCollection();
            var installed = fonts.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return names.FirstOrDefault(installed.Contains) ?? names[^1];
        }
        catch
        {
            return names[^1];
        }
    }

    public static Color Rgb(int rgb) => Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

    /// <summary>Mischt <paramref name="a"/> mit Anteil <paramref name="amount"/> und <paramref name="b"/> mit dem Rest.</summary>
    public static Color Blend(Color a, Color b, double amount) => Color.FromArgb(
        (int)Math.Round(a.R * amount + b.R * (1 - amount)),
        (int)Math.Round(a.G * amount + b.G * (1 - amount)),
        (int)Math.Round(a.B * amount + b.B * (1 - amount)));

    // ---------------- Fenster und Steuerelemente einfärben ----------------

    /// <summary>
    /// Färbt ein Fenster samt Inhalt ein: Hintergrund, Schrift, Eingabefelder, Listen; Titelleiste passend (dunkel bzw. in
    /// der Hintergrundfarbe, abgerundete Ecken). Eigene Fluent-Steuerelemente zeichnen sich selbst.
    /// </summary>
    public static void ApplyForm(Form form)
    {
        var p = Current;
        if (!p.HighContrast) form.Font = new Font(TextFont, 9F);
        form.BackColor = p.Background;
        form.ForeColor = p.Text;
        Apply(form);
        if (form.IsHandleCreated) StyleTitleBar(form);
        else form.HandleCreated += (_, _) => StyleTitleBar(form);
    }

    /// <summary>Färbt ein Steuerelement und alle darin enthaltenen ein (auch später hinzugefügte nicht – dann erneut aufrufen).</summary>
    public static void Apply(Control root)
    {
        var p = Current;
        if (p.HighContrast) return;
        foreach (Control c in root.Controls) ApplyControl(c, p);
    }

    private static void ApplyControl(Control c, Palette p)
    {
        switch (c)
        {
            case TextBox tb:
                tb.BackColor = tb.ReadOnly && !tb.Multiline ? p.Control : p.Input;
                tb.ForeColor = p.Text;
                if (p.Dark)
                {
                    if (tb.BorderStyle == BorderStyle.Fixed3D) tb.BorderStyle = BorderStyle.FixedSingle; // sonst heller Rahmen
                    DarkScrollbars(tb);
                }
                break;
            case ComboBox combo:
                combo.BackColor = p.Input;
                combo.ForeColor = p.Text;
                if (p.Dark) WhenCreated(combo, h => SetWindowTheme(h, "DarkMode_CFD", null));
                break;
            case NumericUpDown num:
                num.BackColor = p.Input;
                num.ForeColor = p.Text;
                if (p.Dark) DarkScrollbars(num);
                break;
            case ListView lv:
                lv.BackColor = p.Card;
                lv.ForeColor = p.Text;
                lv.BorderStyle = BorderStyle.None;
                if (p.Dark) DarkListView(lv);
                break;
            case ListBox lb:
                lb.BackColor = p.Card;
                lb.ForeColor = p.Text;
                lb.BorderStyle = BorderStyle.None;
                if (p.Dark) DarkScrollbars(lb);
                break;
            case DataGridView grid:
                StyleGrid(grid, p);
                break;
            case LinkLabel link:
                link.LinkColor = p.Accent;
                link.ActiveLinkColor = p.Accent;
                link.VisitedLinkColor = p.Accent;
                link.LinkBehavior = LinkBehavior.HoverUnderline;
                break;
        }
        // Eigenen Fluent-Steuerelementen und Karten ihre Farben lassen, Inhalt aber einfärben.
        foreach (Control child in c.Controls) ApplyControl(child, p);
    }

    private static void StyleGrid(DataGridView grid, Palette p)
    {
        grid.BackgroundColor = p.Card;
        grid.BorderStyle = BorderStyle.None;
        grid.GridColor = p.Divider;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.ColumnHeadersDefaultCellStyle.BackColor = p.Card;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = p.TextSecondary;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = p.Card;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = p.TextSecondary;
        grid.DefaultCellStyle.BackColor = p.Card;
        grid.DefaultCellStyle.ForeColor = p.Text;
        grid.DefaultCellStyle.SelectionBackColor = Blend(p.Accent, p.Card, 0.25);
        grid.DefaultCellStyle.SelectionForeColor = p.Text;
        grid.RowHeadersDefaultCellStyle.BackColor = p.Card;
        if (p.Dark)
        {
            foreach (Control child in grid.Controls)
                if (child is ScrollBar) DarkScrollbars(child);
        }
    }

    private static void WhenCreated(Control c, Action<IntPtr> action)
    {
        if (c.IsHandleCreated) action(c.Handle);
        c.HandleCreated += (_, _) => action(c.Handle);
    }

    private static void DarkScrollbars(Control c) => WhenCreated(c, h =>
    {
        AllowDark(h);
        SetWindowTheme(h, "DarkMode_Explorer", null);
    });

    private static void DarkListView(ListView lv) => WhenCreated(lv, h =>
    {
        AllowDark(h);
        SetWindowTheme(h, "DarkMode_ItemsView", null);
        IntPtr header = SendMessage(h, LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);
        if (header != IntPtr.Zero)
        {
            AllowDark(header);
            SetWindowTheme(header, "DarkMode_ItemsView", null);
        }
    });

    /// <summary>Titelleiste: dunkel im dunklen Modus, Farbe des Fensterhintergrunds, abgerundete Ecken (ab Windows 11).</summary>
    private static void StyleTitleBar(Form form)
    {
        var p = Current;
        if (p.HighContrast) return;
        try
        {
            int dark = p.Dark ? 1 : 0;
            DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            int caption = ColorTranslator.ToWin32(p.Background);
            DwmSetWindowAttribute(form.Handle, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
            int round = DWMWCP_ROUND;
            DwmSetWindowAttribute(form.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        }
        catch
        {
            // Ältere Windows-Versionen: normale Titelleiste
        }
    }

    private static bool _appModeSet;

    /// <summary>Erlaubt dunkle Systemdarstellung (Bildlaufleisten, Listenköpfe) für ein Fenster – nicht dokumentiert, daher abgesichert.</summary>
    private static void AllowDark(IntPtr hwnd)
    {
        try
        {
            if (!_appModeSet)
            {
                _appModeSet = true;
                SetPreferredAppMode(1); // AllowDark
            }
            AllowDarkModeForWindow(hwnd, true);
        }
        catch
        {
            // ohne dunkle Bildlaufleisten weiter
        }
    }

    // ---------------- Zeichenhilfen ----------------

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Symbol aus der Symbolschrift mittig in ein Rechteck zeichnen.</summary>
    public static void DrawIcon(Graphics g, string glyph, Font font, Color color, Rectangle bounds) =>
        TextRenderer.DrawText(g, glyph, font, bounds, color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

    // ---------------- Interop ----------------

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWCP_ROUND = 2;
    private const int LVM_GETHEADER = 0x1000 + 31;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? subAppName, string? subIdList);

    [DllImport("uxtheme.dll", EntryPoint = "#135")]
    private static extern int SetPreferredAppMode(int mode);

    [DllImport("uxtheme.dll", EntryPoint = "#133")]
    private static extern bool AllowDarkModeForWindow(IntPtr hwnd, bool allow);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
}
