using System.Drawing.Drawing2D;
using LSMDisplayResizer.Localization;

namespace LSMDisplayResizer.UI.Fluent;

/// <summary>
/// Einstellungskarte wie in den Windows-11-Einstellungen: Symbol, Titel, Beschreibung, rechts die Bedienelemente.
/// Darunter optional weitere Zeilen (mit Trennlinie) und eine aufklappbare ausführliche Erklärung.
/// </summary>
internal sealed class SettingsCard : TableLayoutPanel
{
    private readonly List<Control> _dividers = [];
    private Label? _details;
    private IconButton? _expander;

    public Label Title { get; }
    public Label Description { get; }
    public FlowLayoutPanel Actions { get; }

    public SettingsCard(string? icon, string title, string? description, params Control[] actions)
    {
        var p = Theme.Current;
        ColumnCount = 3;
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Anchor = AnchorStyles.Left | AnchorStyles.Right;
        Margin = new Padding(0, 0, 0, 4);
        Padding = new Padding(16, 10, 12, 10);
        BackColor = p.Card;
        DoubleBuffered = true;

        if (icon != null)
        {
            var glyph = new Label
            {
                Text = icon,
                Font = new Font(Theme.IconFont, 14F),
                AutoSize = false,
                Size = new Size(26, 26),
                TextAlign = ContentAlignment.MiddleCenter,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 14, 0),
                Anchor = AnchorStyles.None,
                Tag = L.NoTranslate,
            };
            Controls.Add(glyph, 0, 0);
            SetRowSpan(glyph, 2);
        }

        Title = new Label
        {
            Text = title,
            AutoSize = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 4, 12, 0),
            Font = new Font(Theme.TextFont, 10F),
        };
        Description = new Label
        {
            Text = description ?? string.Empty,
            AutoSize = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 1, 12, 4),
            ForeColor = p.TextSecondary,
            Visible = !string.IsNullOrEmpty(description),
        };
        Actions = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty,
        };
        Actions.Controls.AddRange(actions);
        foreach (var a in actions) a.Anchor = AnchorStyles.None;

        RowCount = 2;
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(Title, 1, 0);
        Controls.Add(Description, 1, 1);
        Controls.Add(Actions, 2, 0);
        SetRowSpan(Actions, 2);
    }

    /// <summary>Weitere Einstellung in derselben Karte (eingerückt, mit Trennlinie darüber).</summary>
    public SettingRow AddRow(string title, string? description, params Control[] actions)
    {
        var row = new SettingRow(title, description, actions);
        AddContent(row);
        return row;
    }

    /// <summary>Beliebiger Inhalt in voller Breite unter der Kopfzeile (mit Trennlinie darüber).</summary>
    public void AddContent(Control content, bool divider = true)
    {
        int r = RowCount;
        RowCount = r + 1;
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        content.Margin = new Padding(0, 10, 0, 0);
        Controls.Add(content, 1, r);
        SetColumnSpan(content, 2);
        if (divider) _dividers.Add(content);
        content.VisibleChanged += (_, _) => Invalidate();
    }

    /// <summary>Ausführliche Erklärung, die sich über einen Pfeil rechts auf- und zuklappen lässt.</summary>
    public void SetDetails(string text)
    {
        _details = new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = Theme.Current.TextSecondary,
            Visible = false,
        };
        AddContent(_details);
        _details.Margin = new Padding(0, 10, 12, 2);
        _expander = new IconButton(Theme.Icons.ChevronDown, L.T("Mehr erfahren")) { Anchor = AnchorStyles.None };
        _expander.Click += (_, _) => ToggleDetails();
        Actions.Controls.Add(_expander);
        // Klick auf Titel oder Beschreibung klappt ebenfalls auf.
        Title.Cursor = Description.Cursor = Cursors.Hand;
        Title.Click += (_, _) => ToggleDetails();
        Description.Click += (_, _) => ToggleDetails();
    }

    private void ToggleDetails()
    {
        if (_details == null || _expander == null) return;
        _details.Visible = !_details.Visible;
        _expander.Glyph = _details.Visible ? Theme.Icons.ChevronUp : Theme.Icons.ChevronDown;
    }

    /// <summary>Alle Texte der Karte (für die Suche).</summary>
    public string SearchText => string.Join(" ", Controls.OfType<Control>().SelectMany(Texts));

    private static IEnumerable<string> Texts(Control c) =>
        new[] { c is Label or ButtonBase ? c.Text : string.Empty }.Concat(c.Controls.OfType<Control>().SelectMany(Texts));

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), LogicalToDeviceUnits(6)))
        {
            using var brush = new SolidBrush(p.Card);
            g.FillPath(brush, path);
            using var pen = new Pen(p.CardBorder);
            g.DrawPath(pen, path);
        }
        g.SmoothingMode = SmoothingMode.None;
        using var divider = new Pen(p.Divider);
        foreach (var c in _dividers)
        {
            if (!c.Visible) continue;
            int y = c.Top - c.Margin.Top / 2 - 1;
            g.DrawLine(divider, 1, y, Width - 2, y);
        }
    }
}

/// <summary>Zeile innerhalb einer Karte: Titel und Beschreibung links, Bedienelemente rechts.</summary>
internal sealed class SettingRow : TableLayoutPanel
{
    public Label Title { get; }
    public Label Description { get; }
    public FlowLayoutPanel Actions { get; }

    public SettingRow(string title, string? description, params Control[] actions)
    {
        ColumnCount = 2;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        RowCount = 2;
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = Padding.Empty;

        Title = new Label
        {
            Text = title,
            AutoSize = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 4, 12, 0),
            Font = new Font(Theme.TextFont, 10F),
        };
        Description = new Label
        {
            Text = description ?? string.Empty,
            AutoSize = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 1, 12, 2),
            ForeColor = Theme.Current.TextSecondary,
            Visible = !string.IsNullOrEmpty(description),
        };
        Actions = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty,
        };
        foreach (var a in actions) a.Anchor = AnchorStyles.None;
        Actions.Controls.AddRange(actions);
        Controls.Add(Title, 0, 0);
        Controls.Add(Description, 0, 1);
        Controls.Add(Actions, 1, 0);
        SetRowSpan(Actions, 2);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        var p = Theme.Current;
        Title.ForeColor = Enabled ? p.Text : p.TextDisabled;
        Description.ForeColor = Enabled ? p.TextSecondary : p.TextDisabled;
    }
}

/// <summary>Kleine Symbol-Schaltfläche ohne Rahmen (z. B. Auf-/Zuklappen).</summary>
internal sealed class IconButton : Button
{
    private bool _hover;
    private string _glyph;

    public IconButton(string glyph, string toolTip)
    {
        _glyph = glyph;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat;
        Size = new Size(32, 32);
        Margin = new Padding(4, 0, 0, 0);
        Tag = L.NoTranslate;
        AccessibleName = toolTip;
        new ToolTip().SetToolTip(this, toolTip);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Glyph
    {
        get => _glyph;
        set
        {
            _glyph = value;
            Invalidate();
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Card);
        if (_hover)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Theme.RoundedRect(new RectangleF(0, 0, Width - 1, Height - 1), LogicalToDeviceUnits(4));
            using var brush = new SolidBrush(p.Dark ? Theme.Blend(Color.White, p.Card, 0.06) : Theme.Blend(Color.Black, p.Card, 0.04));
            g.FillPath(brush, path);
        }
        using var font = new Font(Theme.IconFont, Font.Size);
        Theme.DrawIcon(g, _glyph, font, p.Text, ClientRectangle);
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(p.Text, 1.5f);
            g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
        }
    }
}

/// <summary>Eintrag der linken Navigation.</summary>
internal sealed class NavItem : Control
{
    private bool _hover;

    public NavItem(string glyph, string text)
    {
        Glyph = glyph;
        Text = text;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Size = new Size(240, 38);
        Margin = new Padding(0, 1, 0, 1);
        Anchor = AnchorStyles.Left | AnchorStyles.Right;
        TabStop = true;
        AccessibleRole = AccessibleRole.PageTab;
    }

    public string Glyph { get; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            Invalidate();
        }
    }

    private bool _selected;

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    internal void PerformClickForTest() => OnClick(EventArgs.Empty);

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty);
        else if (e.KeyCode is Keys.Up or Keys.Down && Parent != null)
        {
            var items = Parent.Controls.OfType<NavItem>().ToList();
            int i = items.IndexOf(this) + (e.KeyCode == Keys.Down ? 1 : -1);
            if (i >= 0 && i < items.Count)
            {
                items[i].Focus();
                items[i].OnClick(EventArgs.Empty);
            }
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0, 0, Width - 1, Height - 1);
        if (Selected || _hover)
        {
            using var path = Theme.RoundedRect(rect, LogicalToDeviceUnits(4));
            using var brush = new SolidBrush(Selected ? p.NavSelected : p.NavHover);
            g.FillPath(brush, path);
        }
        if (Selected)
        {
            int h = LogicalToDeviceUnits(16), w = LogicalToDeviceUnits(3);
            using var path = Theme.RoundedRect(new RectangleF(0, (Height - h) / 2f, w, h), w / 2f);
            using var brush = new SolidBrush(p.Accent);
            g.FillPath(brush, path);
        }
        using var iconFont = new Font(Theme.IconFont, Font.Size * 11F / 9F);
        int pad = LogicalToDeviceUnits(14), iconW = LogicalToDeviceUnits(20);
        Theme.DrawIcon(g, Glyph, iconFont, p.Text, new Rectangle(pad, 0, iconW, Height));
        TextRenderer.DrawText(g, Text, Font, new Rectangle(pad + iconW + LogicalToDeviceUnits(14), 0, Width, Height), p.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(p.Text, 1.5f);
            using var path = Theme.RoundedRect(new RectangleF(1, 1, Width - 3, Height - 3), LogicalToDeviceUnits(4));
            g.DrawPath(pen, path);
        }
    }
}

/// <summary>Suchfeld mit abgerundetem Rahmen und Lupe.</summary>
internal sealed class SearchBox : Panel
{
    public TextBox Box { get; }

    public SearchBox(string placeholder)
    {
        var p = Theme.Current;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 34;
        Padding = new Padding(11, 8, 34, 4);
        BackColor = p.Input;
        Box = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Dock = DockStyle.Fill,
            PlaceholderText = placeholder,
            BackColor = p.Input,
            ForeColor = p.Text,
        };
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
        Controls.Add(Box);
        Click += (_, _) => Box.Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float r = LogicalToDeviceUnits(4);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.RoundedRect(rect, r))
        {
            using var brush = new SolidBrush(p.Input);
            g.FillPath(brush, path);
            using var pen = new Pen(p.ControlBorder);
            g.DrawPath(pen, path);
        }
        g.SmoothingMode = SmoothingMode.None;
        bool focused = Box.Focused;
        using (var bottom = new Pen(focused ? p.Accent : p.ControlBorderBottom, focused ? LogicalToDeviceUnits(2) : 1))
        {
            float y = Height - (focused ? LogicalToDeviceUnits(2) / 2f + 0.5f : 1);
            g.DrawLine(bottom, r, y, Width - r - 1, y);
        }
        using var icon = new Font(Theme.IconFont, Font.Size);
        Theme.DrawIcon(g, Theme.Icons.Search, icon, p.TextSecondary,
            new Rectangle(Width - LogicalToDeviceUnits(32), 0, LogicalToDeviceUnits(28), Height));
    }
}
