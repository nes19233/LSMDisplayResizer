using LSMDisplayResizer.Localization;
using LSMDisplayResizer.Monitors;

using LSMDisplayResizer.UI.Fluent;

namespace LSMDisplayResizer.UI;

/// <summary>
/// Fragt bei neu angeschlossenen breiten Monitoren, ob sie als ein Bildschirm oder als zwei Bereiche (wie zwei Bildschirme
/// nebeneinander) behandelt werden sollen. Mehrere gleichzeitig erkannte Monitore stehen in einem Fenster.
/// </summary>
internal sealed class MonitorDecisionDialog : Form
{
    private readonly List<(string Key, RadioButton Split, NumericUpDown Percent)> _rows = [];

    /// <summary>Ergebnis je Monitor; null = später entscheiden.</summary>
    public Dictionary<string, (bool Split, double LeftPercent)?> Decisions { get; } = new(StringComparer.OrdinalIgnoreCase);

    public MonitorDecisionDialog(IReadOnlyList<MonitorDescriptor> monitors, double defaultPercent)
    {
        SuspendLayout();
        Theme.Refresh();
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Text = L.F("{0} – Neuer Monitor", AppInfo.Name);
        Tag = L.NoTranslate; // Titel ist schon übersetzt
        Icon = AppIcons.LoadForm();
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var table = Ui.Table(1);
        table.AutoSize = true;
        table.Dock = DockStyle.Fill;
        Ui.AddRow(table, Ui.Heading(monitors.Count == 1 ? "Neuer breiter Monitor erkannt" : "Neue breite Monitore erkannt"));
        var intro = Ui.Text("Wie soll die App ihn behandeln? Als zwei Bereiche wird er wie zwei Bildschirme nebeneinander geführt: " +
                            "Fenster werden auf einen Bereich umgerechnet, ein maximiertes Fenster füllt einen Bereich, und beim " +
                            "Umschalten auf Bild-neben-Bild bleibt jedes Fenster auf seiner Hälfte. Als ein Bildschirm verhält er sich " +
                            "wie jeder andere Monitor. Später änderbar unter Einstellungen → Allgemein.");
        intro.MaximumSize = new Size(560, 0);
        Ui.AddRow(table, intro);

        foreach (var m in monitors)
        {
            var name = Ui.Heading($"{m.FriendlyName} ({m.Bounds.Width} × {m.Bounds.Height})");
            name.Tag = L.NoTranslate;
            Ui.AddRow(table, name);

            var splitRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(16, 0, 0, 0) };
            var split = Ui.Radio("Zwei Bereiche, wie zwei Bildschirme – linker Bereich:");
            split.Margin = new Padding(3, 6, 6, 3);
            var percent = new NumericUpDown
            {
                Width = 60, Minimum = MonitorSplit.MinPercent, Maximum = MonitorSplit.MaxPercent, Increment = 5,
                Value = (decimal)Math.Clamp(defaultPercent, MonitorSplit.MinPercent, MonitorSplit.MaxPercent),
                TextAlign = HorizontalAlignment.Right,
            };
            splitRow.Controls.Add(split);
            splitRow.Controls.Add(percent);
            splitRow.Controls.Add(new Label { Text = "%", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });

            var single = Ui.Radio("Ein Bildschirm");
            single.Margin = new Padding(19, 3, 3, 3);
            // Je Monitor eine eigene Gruppe von Optionsfeldern.
            var group = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
            group.Controls.Add(splitRow);
            group.Controls.Add(single);
            // Die beiden Optionsfelder liegen in verschiedenen Containern – gegenseitig ausschließen.
            split.CheckedChanged += (_, _) =>
            {
                if (split.Checked) single.Checked = false;
                percent.Enabled = split.Checked;
            };
            single.CheckedChanged += (_, _) =>
            {
                if (single.Checked) split.Checked = false;
            };
            split.Checked = true;
            Ui.AddRow(table, group);
            _rows.Add((m.Key, split, percent));
        }

        // Das Fenster wird nicht modal gezeigt (Show) – dort schließt ein Button mit DialogResult das Fenster nicht von
        // selbst, also ausdrücklich schließen.
        var ok = Ui.Button("Übernehmen", (_, _) => { DialogResult = DialogResult.OK; Close(); }, accent: true);
        var later = Ui.Button("Später entscheiden", (_, _) => { DialogResult = DialogResult.Cancel; Close(); });
        Ui.AddRow(table, Ui.ButtonRow(ok, later));
        AcceptButton = ok;
        CancelButton = later;
        Controls.Add(table);

        FormClosing += (_, _) =>
        {
            foreach (var (key, split, percent) in _rows)
                Decisions[key] = DialogResult == DialogResult.OK ? (split.Checked, (double)percent.Value) : null;
        };

        L.Translate(this);
        Theme.ApplyForm(this);
        ResumeLayout(true);
    }
}
