using System.Drawing;
using LSMDisplayResizer.Monitors;
using LSMDisplayResizer.UI;

namespace LSMDisplayResizer.Tests;

/// <summary>
/// Der Dialog wird in der App nicht modal gezeigt (Show). Dort schließt ein Button mit DialogResult das Fenster nicht von
/// selbst – deshalb hier wirklich anzeigen, klicken und prüfen, dass er sich schließt. Ohne Desktop (CI) übersprungen.
/// </summary>
public class MonitorDecisionDialogTests
{
    private static readonly MonitorDescriptor Wide = new(IntPtr.Zero, @"\\.\DISPLAY1", "x", "DEL4300", "DELL U3425WE",
        new Rectangle(0, 0, 3440, 1440), new Rectangle(0, 0, 3440, 1392), true, StableKey: "S:DEL:TEST");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Buttons_CloseModelessDialog(bool accept)
    {
        if (!Environment.UserInteractive || Environment.GetEnvironmentVariable("CI") != null) return;

        Exception? failure = null;
        bool closed = false;
        Dictionary<string, (bool Split, double LeftPercent)?>? decisions = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();
                using var dialog = new MonitorDecisionDialog([Wide], 60);
                dialog.FormClosed += (_, _) =>
                {
                    closed = true;
                    decisions = dialog.Decisions;
                    Application.ExitThread();
                };
                dialog.Shown += (_, _) =>
                {
                    string text = accept ? "Übernehmen" : "Später entscheiden";
                    var button = Find<Button>(dialog).First(b => b.Text == text || (accept ? b.Text == "Apply" : b.Text == "Decide later"));
                    button.PerformClick();
                    // Falls der Klick das Fenster nicht schließt: Schleife trotzdem beenden.
                    if (!closed) Application.ExitThread();
                };
                dialog.Show();
                Application.Run();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "Dialog hängt");
        Assert.Null(failure);
        Assert.True(closed, "Dialog wurde durch den Klick nicht geschlossen");
        Assert.NotNull(decisions);
        var decision = decisions!["S:DEL:TEST"];
        if (accept) Assert.Equal((true, 60.0), decision);
        else Assert.Null(decision);
    }

    private static IEnumerable<T> Find<T>(Control parent) where T : Control
    {
        foreach (Control c in parent.Controls)
        {
            if (c is T t) yield return t;
            foreach (var inner in Find<T>(c)) yield return inner;
        }
    }
}
