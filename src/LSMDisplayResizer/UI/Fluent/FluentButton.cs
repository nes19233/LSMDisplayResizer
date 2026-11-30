using System.Drawing.Drawing2D;

namespace LSMDisplayResizer.UI.Fluent;

/// <summary>Schaltfläche im Stil von Windows 11: abgerundet, Akzentfarbe für die Hauptaktion.</summary>
internal sealed class FluentButton : Button
{
    private bool _hover;
    private bool _pressed;

    public FluentButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        FlatStyle = FlatStyle.Flat; // keine native Darstellung
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Default;
    }

    /// <summary>Hauptaktion (Akzentfarbe).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Accent
    {
        get => _accent;
        set
        {
            _accent = value;
            Invalidate();
        }
    }

    private bool _accent;

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = TextRenderer.MeasureText(Text.Length > 0 ? Text : " ", Font, Size.Empty, TextFormatFlags.SingleLine);
        int w = text.Width + Padding.Horizontal + LogicalToDeviceUnits(22);
        int h = Math.Max(text.Height + LogicalToDeviceUnits(12), LogicalToDeviceUnits(32));
        return new Size(Math.Max(w, MinimumSize.Width), Math.Max(h, MinimumSize.Height));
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
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        if (mevent.Button == MouseButtons.Left) _pressed = true;
        Invalidate();
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        bool accent = _accent;
        Color fill, border, borderBottom, text;
        if (!Enabled)
        {
            fill = accent ? Theme.Blend(p.TextDisabled, p.Background, 0.5) : p.Control;
            border = borderBottom = accent ? fill : p.ControlBorder;
            text = accent ? p.Background : p.TextDisabled;
        }
        else if (accent)
        {
            fill = _pressed ? Theme.Blend(p.Accent, p.Background, 0.8) : _hover ? p.AccentHover : p.Accent;
            border = fill;
            borderBottom = Theme.Blend(Color.Black, fill, p.Dark ? 0.1 : 0.25);
            text = p.AccentText;
        }
        else
        {
            fill = _pressed ? p.ControlPressed : _hover ? p.ControlHover : p.Control;
            border = p.ControlBorder;
            borderBottom = _pressed ? p.ControlBorder : p.ControlBorderBottom;
            text = _pressed ? p.TextSecondary : p.Text;
        }

        float radius = LogicalToDeviceUnits(4);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.RoundedRect(rect, radius))
        {
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
            using var pen = new Pen(border);
            g.DrawPath(pen, path);
        }
        if (borderBottom != border)
        {
            // Untere Kante etwas dunkler wie bei Windows 11
            var clip = g.Clip;
            g.SetClip(new RectangleF(0, Height - radius - 1, Width, radius + 1));
            using var path = Theme.RoundedRect(rect, radius);
            using var pen = new Pen(borderBottom);
            g.DrawPath(pen, path);
            g.Clip = clip;
        }

        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);

        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(p.Text, LogicalToDeviceUnits(2) > 2 ? 2 : 1.5f);
            using var path = Theme.RoundedRect(new RectangleF(1.5f, 1.5f, Width - 3.5f, Height - 3.5f), radius);
            g.DrawPath(focus, path);
        }
    }
}
