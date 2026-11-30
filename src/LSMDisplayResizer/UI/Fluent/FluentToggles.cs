using System.Drawing.Drawing2D;
using LSMDisplayResizer.Localization;

namespace LSMDisplayResizer.UI.Fluent;

/// <summary>Gemeinsame Grundlage: selbst gezeichnete CheckBox (Checked/CheckedChanged bleiben wie gewohnt).</summary>
internal abstract class FluentCheckBase : CheckBox
{
    protected bool Hover;
    protected bool Pressed;

    protected FluentCheckBase()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Cursor = Cursors.Default;
    }

    protected override void OnMouseEnter(EventArgs eventargs)
    {
        Hover = true;
        Invalidate();
        base.OnMouseEnter(eventargs);
    }

    protected override void OnMouseLeave(EventArgs eventargs)
    {
        Hover = false;
        Pressed = false;
        Invalidate();
        base.OnMouseLeave(eventargs);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        Pressed = true;
        Invalidate();
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        Pressed = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Current.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Draw(g, Theme.Current);
    }

    protected abstract void Draw(Graphics g, Palette p);

    protected void DrawFocus(Graphics g, Palette p, Rectangle around, float radius)
    {
        if (!Focused || !ShowFocusCues) return;
        using var pen = new Pen(p.Text, 1.5f);
        using var path = Theme.RoundedRect(new RectangleF(around.X - 2.5f, around.Y - 2.5f, around.Width + 4f, around.Height + 4f), radius + 2);
        g.DrawPath(pen, path);
    }
}

/// <summary>Kippschalter wie in den Windows-Einstellungen, mit „Ein“/„Aus“ links daneben.</summary>
internal sealed class ToggleSwitch : FluentCheckBase
{
    public ToggleSwitch()
    {
        AutoSize = true;
        Text = string.Empty;
        Tag = L.NoTranslate;
        Margin = new Padding(3);
    }

    private static string OnText => L.T("Ein");
    private static string OffText => L.T("Aus");

    public override Size GetPreferredSize(Size proposedSize)
    {
        int text = Math.Max(TextRenderer.MeasureText(OnText, Font).Width, TextRenderer.MeasureText(OffText, Font).Width);
        return new Size(text + LogicalToDeviceUnits(12 + 40 + 4), LogicalToDeviceUnits(28));
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        Invalidate();
        base.OnCheckedChanged(e);
    }

    protected override void Draw(Graphics g, Palette p)
    {
        int sw = LogicalToDeviceUnits(40), sh = LogicalToDeviceUnits(20);
        var track = new Rectangle(Width - sw - LogicalToDeviceUnits(2), (Height - sh) / 2, sw, sh);
        var textRect = new Rectangle(0, 0, track.Left - LogicalToDeviceUnits(12), Height);
        TextRenderer.DrawText(g, Checked ? OnText : OffText, Font, textRect, Enabled ? p.Text : p.TextDisabled,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

        float r = sh / 2f;
        using var path = Theme.RoundedRect(new RectangleF(track.X + 0.5f, track.Y + 0.5f, track.Width - 1, track.Height - 1), r);
        int knob = LogicalToDeviceUnits(Pressed ? 14 : Hover ? 14 : 12);
        int knobY = track.Y + (sh - knob) / 2;
        int pad = (sh - knob) / 2;
        if (Checked)
        {
            Color fill = !Enabled ? p.TextDisabled : Hover ? p.AccentHover : p.Accent;
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
            using var knobBrush = new SolidBrush(Enabled ? p.AccentText : p.Background);
            g.FillEllipse(knobBrush, track.Right - pad - knob, knobY, knob, knob);
        }
        else
        {
            Color stroke = Enabled ? p.ToggleOff : p.TextDisabled;
            if (Hover && Enabled)
            {
                using var hover = new SolidBrush(p.ControlHover);
                g.FillPath(hover, path);
            }
            using var pen = new Pen(stroke);
            g.DrawPath(pen, path);
            int k = knob - LogicalToDeviceUnits(2);
            using var knobBrush = new SolidBrush(stroke);
            g.FillEllipse(knobBrush, track.X + pad + 1, track.Y + (sh - k) / 2, k, k);
        }
        DrawFocus(g, p, track, r);
    }
}

/// <summary>Kontrollkästchen im Stil von Windows 11 (abgerundet, Akzentfarbe).</summary>
internal sealed class FluentCheckBox : FluentCheckBase
{
    public FluentCheckBox() => AutoSize = true;

    private int Box => LogicalToDeviceUnits(18);
    private int Gap => LogicalToDeviceUnits(8);

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = TextRenderer.MeasureText(Text, Font);
        return new Size(Box + Gap + text.Width + LogicalToDeviceUnits(2), Math.Max(text.Height, Box) + LogicalToDeviceUnits(6));
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        Invalidate();
        base.OnCheckedChanged(e);
    }

    protected override void Draw(Graphics g, Palette p)
    {
        var box = new Rectangle(1, (Height - Box) / 2, Box, Box);
        using var path = Theme.RoundedRect(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1), LogicalToDeviceUnits(4));
        if (Checked)
        {
            using var brush = new SolidBrush(!Enabled ? p.TextDisabled : Hover ? p.AccentHover : p.Accent);
            g.FillPath(brush, path);
            using var font = new Font(Theme.IconFont, Font.Size * 8F / 9F);
            Theme.DrawIcon(g, Theme.Icons.Checkmark, font, Enabled ? p.AccentText : p.Background, box);
        }
        else
        {
            using var brush = new SolidBrush(Hover && Enabled ? p.ControlHover : p.Input);
            g.FillPath(brush, path);
            using var pen = new Pen(Enabled ? p.ToggleOff : p.TextDisabled);
            g.DrawPath(pen, path);
        }
        var textRect = new Rectangle(box.Right + Gap, 0, Width - box.Right - Gap, Height);
        TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? p.Text : p.TextDisabled,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        DrawFocus(g, p, box, LogicalToDeviceUnits(4));
    }
}

/// <summary>Optionsfeld im Stil von Windows 11.</summary>
internal sealed class FluentRadioButton : RadioButton
{
    private bool _hover;

    public FluentRadioButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        AutoSize = true;
    }

    private int Dot => LogicalToDeviceUnits(18);
    private int Gap => LogicalToDeviceUnits(8);

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = TextRenderer.MeasureText(Text, Font);
        return new Size(Dot + Gap + text.Width + LogicalToDeviceUnits(2), Math.Max(text.Height, Dot) + LogicalToDeviceUnits(6));
    }

    protected override void OnMouseEnter(EventArgs eventargs)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(eventargs);
    }

    protected override void OnMouseLeave(EventArgs eventargs)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(eventargs);
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        Invalidate();
        base.OnCheckedChanged(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var p = Theme.Current;
        var g = pevent.Graphics;
        g.Clear(Parent?.BackColor ?? p.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var circle = new RectangleF(1.5f, (Height - Dot) / 2f + 0.5f, Dot - 1, Dot - 1);
        if (Checked)
        {
            using var brush = new SolidBrush(Enabled ? p.Accent : p.TextDisabled);
            g.FillEllipse(brush, circle);
            float inner = Dot * (_hover ? 0.5f : 0.42f);
            using var dot = new SolidBrush(Enabled ? p.AccentText : p.Background);
            g.FillEllipse(dot, circle.X + (circle.Width - inner) / 2, circle.Y + (circle.Height - inner) / 2, inner, inner);
        }
        else
        {
            using var brush = new SolidBrush(_hover && Enabled ? p.ControlHover : p.Input);
            g.FillEllipse(brush, circle);
            using var pen = new Pen(Enabled ? p.ToggleOff : p.TextDisabled);
            g.DrawEllipse(pen, circle);
        }
        var textRect = new Rectangle(Dot + Gap + 1, 0, Width - Dot - Gap - 1, Height);
        TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? p.Text : p.TextDisabled,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(p.Text, 1.5f);
            g.DrawEllipse(pen, circle.X - 1.5f, circle.Y - 1.5f, circle.Width + 3, circle.Height + 3);
        }
    }
}
