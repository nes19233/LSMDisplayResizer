using System.Runtime.InteropServices;
using LSMDisplayResizer.Monitors;
using LSMDisplayResizer.Settings;
using LSMDisplayResizer.UI;
using LSMDisplayResizer.UI.Fluent;
using LSMDisplayResizer.Wallpaper;

namespace LSMDisplayResizer.Tests;

/// <summary>
/// Öffnet die Fenster wirklich und prüft, dass sie sich ohne Fehler aufbauen und jede Seite anzeigen lassen. Mit der
/// Umgebungsvariable LSM_UI_SCREENSHOTS (Ordner) werden dabei Screenshots gespeichert (hell und dunkel).
/// Ohne Desktop (CI) übersprungen. Ändert nichts am Hintergrundbild und speichert keine Einstellungen.
/// </summary>
public class UiScreenshotTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SettingsForm_AllPagesBuildAndShow(bool dark)
    {
        if (!Environment.UserInteractive || Environment.GetEnvironmentVariable("CI") != null) return;
        string? folder = Environment.GetEnvironmentVariable("LSM_UI_SCREENSHOTS");

        RunSta(() =>
        {
            Theme.DarkOverride = dark;
            try
            {
                var dir = Directory.CreateTempSubdirectory("lsm-ui-");
                var profiles = new MonitorProfileStore(Path.Combine(dir.FullName, "monitors.json"));
                var wideMonitor = new MonitorDescriptor(IntPtr.Zero, @"\\.\DISPLAY9", "x", "DELA244", "DELL U3824DW",
                    new Rectangle(0, 0, 3840, 1600), new Rectangle(0, 0, 3840, 1552), false, StableKey: "S:DEL:TEST");
                profiles.Touch([wideMonitor], DateTime.UtcNow);
                profiles.SetChoice("S:DEL:TEST", true, 50);

                var settings = new AppSettings();
                var monitors = new MonitorManager();
                var wallpaper = new WallpaperService(monitors, () => settings);
                using var form = new SettingsForm(settings, monitors, wallpaper, _ => null, () => { }, () => { }, _ => { }, _ => { }, profiles)
                {
                    StartPosition = FormStartPosition.Manual,
                    Location = new Point(40, 40),
                };
                form.Show();
                Application.DoEvents();

                var nav = Find<NavItem>(form).ToList();
                Assert.Equal(6, nav.Count);
                for (int i = 0; i < nav.Count; i++)
                {
                    nav[i].PerformClickForTest();
                    for (int k = 0; k < 5; k++) Application.DoEvents();
                    if (folder != null) Capture(form, Path.Combine(folder, $"settings-{(dark ? "dark" : "light")}-{i + 1}.png"));
                }

                // Eine Erklärung aufklappen (Allgemein → Modus) und festhalten.
                nav[0].PerformClickForTest();
                var expander = Find<IconButton>(form).First(b => b.Visible);
                expander.PerformClick();
                Application.DoEvents();
                if (folder != null) Capture(form, Path.Combine(folder, $"settings-{(dark ? "dark" : "light")}-details.png"));
                form.Close();
            }
            finally
            {
                Theme.DarkOverride = null;
                Theme.Refresh();
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Dialogs_Build(bool dark)
    {
        if (!Environment.UserInteractive || Environment.GetEnvironmentVariable("CI") != null) return;
        string? folder = Environment.GetEnvironmentVariable("LSM_UI_SCREENSHOTS");
        string suffix = dark ? "dark" : "light";

        RunSta(() =>
        {
            Theme.DarkOverride = dark;
            try
            {
                var wide = new MonitorDescriptor(IntPtr.Zero, @"\\.\DISPLAY9", "x", "DELA244", "DELL U3824DW",
                    new Rectangle(0, 0, 3840, 1600), new Rectangle(0, 0, 3840, 1552), false, StableKey: "S:DEL:TEST");
                using (var decision = new MonitorDecisionDialog([wide], 50) { StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) })
                {
                    decision.Show();
                    Application.DoEvents();
                    if (folder != null) Capture(decision, Path.Combine(folder, $"dialog-monitor-{suffix}.png"));
                    decision.Close();
                }

                var rule = new FixedRule { ProcessName = "chrome.exe", MonitorId = FixedRule.Any, Width = 60, Height = 70 };
                using (var edit = new RuleEditDialog(rule, [wide], "Regel bearbeiten") { StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) })
                {
                    edit.Show();
                    Application.DoEvents();
                    if (folder != null) Capture(edit, Path.Combine(folder, $"dialog-rule-{suffix}.png"));
                    edit.Close();
                }

                using (var log = new LogForm { StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) })
                {
                    log.Show();
                    Application.DoEvents();
                    if (folder != null) Capture(log, Path.Combine(folder, $"dialog-log-{suffix}.png"));
                    log.Close();
                }
            }
            finally
            {
                Theme.DarkOverride = null;
                Theme.Refresh();
            }
        });
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                // Wie die App (Manifest): pro Monitor DPI-bewusst, damit die Skalierung (z. B. 175 %) echt geprüft wird.
                SetThreadDpiAwarenessContext(new IntPtr(-4));
                Application.EnableVisualStyles();
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "Fenster hängt");
        Assert.Null(failure);
    }

    private static void Capture(Form form, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        form.Refresh();
        Application.DoEvents();
        using var bmp = new Bitmap(form.Width, form.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            IntPtr hdc = g.GetHdc();
            PrintWindow(form.Handle, hdc, 2); // PW_RENDERFULLCONTENT: mit Titelleiste
            g.ReleaseHdc(hdc);
        }
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static IEnumerable<T> Find<T>(Control root) where T : Control
    {
        foreach (Control c in root.Controls)
        {
            if (c is T t) yield return t;
            foreach (var inner in Find<T>(c)) yield return inner;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
}
