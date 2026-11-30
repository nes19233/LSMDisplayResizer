using LSMDisplayResizer.UI.Fluent;

namespace LSMDisplayResizer.UI;

/// <summary>Kleine Helfer, damit die per Code gebauten Formulare einheitlich aussehen.</summary>
internal static class Ui
{
    public static TableLayoutPanel Table(int columns, int rows = 0)
    {
        var t = new TableLayoutPanel
        {
            ColumnCount = columns,
            RowCount = rows,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        return t;
    }

    /// <summary>Beschriftung; umbricht in einer TableLayoutPanel-Spalte mit Prozentbreite automatisch.</summary>
    public static Label Text(string text, bool hint = false, int indent = 0)
    {
        var label = new Label
        {
            Text = text,
            AutoSize = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(3 + indent, hint ? 0 : 4, 3, 4),
        };
        if (hint) label.ForeColor = Theme.Current.TextSecondary; // sonst Schriftfarbe des Fensters
        return label;
    }

    /// <summary>Zwischenüberschrift (halbfett wie in den Windows-Einstellungen).</summary>
    public static Label Heading(string text)
    {
        var label = Text(text);
        label.Font = new Font(Theme.SemiboldFont, 10F);
        label.Margin = new Padding(2, 18, 3, 6);
        return label;
    }

    /// <summary>Seitentitel oben im Inhaltsbereich.</summary>
    public static Label PageTitle(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font(Theme.DisplayFont, 20F),
        Margin = new Padding(0, 0, 0, 12),
    };

    public static CheckBox Check(string text, int indent = 0) => new FluentCheckBox
    {
        Text = text,
        Margin = new Padding(3 + indent, 4, 3, 2),
    };

    /// <summary>Kippschalter für Einstellungskarten.</summary>
    public static CheckBox Toggle() => new ToggleSwitch();

    public static RadioButton Radio(string text) => new FluentRadioButton
    {
        Text = text,
        Margin = new Padding(3, 4, 3, 0),
    };

    public static Button Button(string text, EventHandler onClick, bool accent = false)
    {
        var b = new FluentButton
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8, 0, 8, 0),
            Margin = new Padding(3),
            Accent = accent,
        };
        b.Click += onClick;
        return b;
    }

    /// <summary>Kleine Beschriftung neben einem Eingabefeld (z. B. „%“, „Sekunden“).</summary>
    public static Label Unit(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 3, 6, 3),
    };

    public static FlowLayoutPanel ButtonRow(params Control[] buttons)
    {
        var flow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
        };
        flow.Controls.AddRange(buttons);
        return flow;
    }

    public static void AddRow(TableLayoutPanel table, Control control, int columnSpan = 1, SizeType sizeType = SizeType.AutoSize, float height = 0)
    {
        int row = table.RowCount;
        table.RowCount = row + 1;
        table.RowStyles.Add(new RowStyle(sizeType, height));
        table.Controls.Add(control, 0, row);
        if (columnSpan > 1) table.SetColumnSpan(control, columnSpan);
    }

    /// <summary>Nimmt den restlichen Platz einer Tabelle ein.</summary>
    public static void AddFiller(TableLayoutPanel table) =>
        AddRow(table, new Panel { Margin = Padding.Empty, Height = 1 }, Math.Max(1, table.ColumnCount), SizeType.Percent, 100);

    public static ColumnHeader Column(ListView list, string text, int width, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var col = list.Columns.Add(text, width, align);
        col.Tag = width; // logische Breite bei 96 DPI, wird in ScaleColumns umgerechnet
        return col;
    }

    /// <summary>Spaltenbreiten an die DPI des Formulars anpassen (ListView skaliert sie nicht selbst).</summary>
    public static void ScaleColumns(ListView list)
    {
        foreach (ColumnHeader col in list.Columns)
        {
            if (col.Tag is int logical) col.Width = list.LogicalToDeviceUnits(logical);
        }
    }

    public static ListView DetailsList() => new()
    {
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
        GridLines = false,
        Dock = DockStyle.Fill,
    };

    /// <summary>Laufende Programme mit Fenstern (für Vorschlagslisten).</summary>
    public static string[] RunningProcessNames()
    {
        try
        {
            return Tracking.WindowInspector.EnumerateCandidateWindows()
                .Select(w => w.ProcessName)
                .Where(p => !p.StartsWith("pid", StringComparison.Ordinal))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return [];
        }
    }
}
