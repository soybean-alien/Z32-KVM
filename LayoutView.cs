// Z32 KVM by soybean_alien
using System.Drawing.Drawing2D;

namespace Z32KVM;

/// <summary>Scaled drawing of the Windows display layout. Highlights one monitor; click to pick one.</summary>
sealed class LayoutView : Control
{
    public List<Monitor> Monitors { get; set; } = new();
    public Monitor? Highlight { get; set; }
    public Func<Monitor, string>? Label { get; set; }
    public bool Compact { get; set; }
    public event Action<Monitor>? MonitorClicked;

    readonly Dictionary<Monitor, RectangleF> _hit = new();

    public LayoutView()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Theme.Panel;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        _hit.Clear();
        if (Monitors.Count == 0) return;

        var all = Monitors.Select(m => m.Bounds).Aggregate(Rectangle.Union);
        float pad = Compact ? 4 : 12;
        float scale = Math.Min((Width - 2 * pad) / all.Width, (Height - 2 * pad) / all.Height);
        float ox = (Width - all.Width * scale) / 2, oy = (Height - all.Height * scale) / 2;

        using var font = new Font("Segoe UI Semibold", Compact ? 7.5f : 11f);
        using var small = new Font("Segoe UI", Compact ? 6.5f : 8.5f);
        foreach (var m in Monitors)
        {
            var r = new RectangleF(ox + (m.Bounds.X - all.X) * scale + 2, oy + (m.Bounds.Y - all.Y) * scale + 2,
                                   m.Bounds.Width * scale - 4, m.Bounds.Height * scale - 4);
            _hit[m] = r;
            bool hot = m == Highlight;
            using var path = Rounded(r, Compact ? 3 : 6);
            using var fill = new SolidBrush(hot ? Theme.Accent : m.HasDdc ? Theme.Tile : Theme.TileDim);
            using var pen = new Pen(hot ? Theme.AccentLight : Theme.Border, hot ? 2 : 1);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);

            var text = Label?.Invoke(m) ?? m.DisplayNumber.ToString();
            var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var tb = new SolidBrush(hot ? Color.White : Theme.Text);
            if (Compact)
                g.DrawString(m.DisplayNumber.ToString(), font, tb, r, fmt);
            else
            {
                g.DrawString(text, font, tb, r, fmt);
                using var sb = new SolidBrush(hot ? Color.White : Theme.Muted);
                if (r.Height < 60) continue;
                var sub = new RectangleF(r.X, r.Bottom - 22, r.Width, 18);
                g.DrawString(m.Name + (m.Primary ? "  (main)" : ""), small, sb, sub, fmt);
            }
        }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        foreach (var (m, r) in _hit)
            if (r.Contains(e.Location)) { MonitorClicked?.Invoke(m); return; }
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

static class Theme
{
    public static readonly Color Back = Color.FromArgb(24, 24, 27);
    public static readonly Color Panel = Color.FromArgb(32, 32, 36);
    public static readonly Color Card = Color.FromArgb(39, 39, 44);
    public static readonly Color Tile = Color.FromArgb(58, 58, 66);
    public static readonly Color TileDim = Color.FromArgb(44, 44, 50);
    public static readonly Color Border = Color.FromArgb(78, 78, 88);
    public static readonly Color Accent = Color.FromArgb(124, 58, 237);       // purple
    public static readonly Color AccentLight = Color.FromArgb(196, 168, 255);
    public static readonly Color CardSelected = Color.FromArgb(48, 36, 78);
    public static readonly Color Text = Color.FromArgb(240, 240, 244);
    public static readonly Color Muted = Color.FromArgb(160, 160, 172);
    public static readonly Color Good = Color.FromArgb(34, 197, 94);
    public static readonly Color Yellow = Color.FromArgb(250, 204, 21);
}
