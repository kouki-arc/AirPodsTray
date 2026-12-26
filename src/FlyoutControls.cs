using System.Drawing.Drawing2D;

namespace AirPodsTray;

internal enum OptionIcon { Pause, Case, Bell, Sound, Updates, Power }
internal sealed record TrayOption(OptionIcon Icon, string Label, Func<bool> Read, Action Toggle, string Hint = "");

internal readonly record struct CardColors(Color Surface, Color Ink, Color Muted, Color Border,
    Color Track, Color Hover, Color Blue, Color Good, Color Low)
{
    private static Color Rgb(int rgb) => Color.FromArgb(rgb | unchecked((int)0xff000000));

    public static readonly CardColors Light = new(Color.White, Rgb(0x1d1d1f), Rgb(0x64646b), Rgb(0xdedee3),
        Rgb(0xe4e5e8), Rgb(0xf3f3f6), Rgb(0x0066cc), Rgb(0x29b75a), Rgb(0xd12c2d));
    public static readonly CardColors Dark = new(Rgb(0x262628), Rgb(0xf7f7fa), Rgb(0xb6b6bf), Rgb(0x434347),
        Rgb(0x434449), Rgb(0x39393d), Rgb(0x2997ff), Rgb(0x37d868), Rgb(0xff625c));
}

// 保留原生按鈕、核取方塊的鍵盤與輔助工具行為，只自繪外觀。
internal sealed class NavigationButton : Button
{
    public bool Back { get; private set; }

    public void SetPage(string? backTarget)
    {
        Back = backTarget != null;
        AccessibleName = Back ? $"返回{backTarget}" : "開啟設定";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var colors = ((FlyoutForm)Parent!).Colors;
        g.Clear(colors.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(Width / 30f, Height / 30f);
        using var bg = new SolidBrush(ClientRectangle.Contains(PointToClient(MousePosition)) ? colors.Track : colors.Hover);
        using var ink = new SolidBrush(colors.Blue);
        g.FillEllipse(bg, 1.5f, 1.5f, 27, 27);
        if (Back)
        {
            using var pen = new Pen(ink, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, 9, 15, 21, 15);
            g.DrawLines(pen, new PointF[] { new(14, 10), new(9, 15), new(14, 20) });
        }
        else
            for (int i = 0; i < 3; i++) g.FillEllipse(ink, 7 + 6 * i, 13, 4, 4);
        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(ink, 1.5f);
            g.DrawEllipse(focus, 1.5f, 1.5f, 27, 27);
        }
    }
}

internal sealed class CardAction : Button
{
    private readonly bool _primary;
    private bool _hover;

    public CardAction(string label, bool primary = false)
    {
        _primary = primary;
        Text = label;
        Visible = false;
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var form = (FlyoutForm)Parent!;
        var colors = form.Colors;
        float scale = form.ClientSize.Width / 320f;
        var bounds = new RectangleF(0, 0, Width / scale, Height / scale);
        g.Clear(colors.Surface);
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        if (_primary || _hover)
        {
            var fill = _primary ? colors.Blue : colors.Hover;
            using var brush = new SolidBrush(_primary && _hover ? Color.FromArgb(220, fill) : fill);
            g.FillRoundedRectangle(brush, bounds, new SizeF(18, 18));
        }
        using var ink = new SolidBrush(_primary ? Color.White : colors.Blue);
        using var font = new Font("Microsoft JhengHei UI", _primary ? 13 : 12,
            _primary ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(Text, font, ink, bounds, center);
        if (Focused && ShowFocusCues)
        {
            bounds.Inflate(-2, -2);
            using var focus = new Pen(ink, 1.3f);
            g.DrawRoundedRectangle(focus, bounds, new SizeF(14, 14));
        }
    }
}

internal sealed class OptionRow : CheckBox
{
    private readonly TrayOption _option;
    private bool _hover;

    public OptionRow(TrayOption option)
    {
        _option = option;
        DoubleBuffered = true;
        AutoSize = AutoCheck = false;
        AccessibleName = Text = option.Label;
        AccessibleDescription = option.Hint;
    }

    public void RefreshValue() => Checked = _option.Read();

    protected override void OnClick(EventArgs e)
    {
        _option.Toggle();
        RefreshValue();
        base.OnClick(e);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var colors = ((FlyoutForm)Parent!).Colors;
        g.Clear(colors.Surface);
        g.ScaleTransform(Width / 308f, Height / 32f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_hover || (Focused && ShowFocusCues))
        {
            using var hover = new SolidBrush(colors.Hover);
            g.FillRoundedRectangle(hover, new Rectangle(2, 0, 304, 32), new Size(14, 14));
        }
        using var font = new Font("Microsoft JhengHei UI", 13, GraphicsUnit.Pixel);
        using var ink = new SolidBrush(colors.Ink);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawString(Text, font, ink, 34, 7.5f);
        using var track = new SolidBrush(Checked ? colors.Blue : Color.FromArgb(124, 125, 133));
        g.FillRoundedRectangle(track, new Rectangle(270, 8, 27, 16), new Size(16, 16));
        g.FillEllipse(Brushes.White, Checked ? 283 : 272, 10, 12, 12);

        using var p = new Pen(colors.Muted, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.TranslateTransform(11, 8);
        switch (_option.Icon)
        {
            case OptionIcon.Pause:
                g.DrawEllipse(p, 1, 1, 14, 14);
                g.DrawLine(p, 6, 5.5f, 6, 10.5f);
                g.DrawLine(p, 10, 5.5f, 10, 10.5f);
                break;
            case OptionIcon.Case:
                g.DrawRoundedRectangle(p, new Rectangle(1, 3, 14, 10), new Size(3, 3));
                g.DrawLine(p, 1, 6, 15, 6);
                g.DrawLine(p, 7.8f, 9, 8.2f, 9);
                break;
            case OptionIcon.Bell:
                g.DrawBezier(p, 2, 12, 5, 10, 1, 3, 8, 2);
                g.DrawBezier(p, 8, 2, 15, 3, 11, 10, 14, 12);
                g.DrawLine(p, 2, 12, 14, 12);
                g.DrawArc(p, 6, 11, 4, 4, 30, 120);
                break;
            case OptionIcon.Sound:
                g.DrawPolygon(p, new Point[] { new(1, 6), new(4, 6), new(8, 3), new(8, 13), new(4, 10), new(1, 10) });
                g.DrawArc(p, 5, 4, 7, 8, -44, 88);
                g.DrawArc(p, 2, 1, 13, 14, -44, 88);
                break;
            case OptionIcon.Updates:
                g.DrawArc(p, 1, 1, 14, 14, -95, 305);
                g.DrawLines(p, new Point[] { new(1, 2), new(1, 6), new(5, 6) });
                g.DrawLine(p, 8, 5, 8, 11);
                g.DrawLines(p, new Point[] { new(5, 8), new(8, 11), new(11, 8) });
                break;
            case OptionIcon.Power:
                g.DrawArc(p, 2, 3, 12, 12, -55, 290);
                g.DrawLine(p, 8, 1, 8, 7);
                break;
        }
    }
}
