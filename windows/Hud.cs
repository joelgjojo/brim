using System.Drawing.Drawing2D;

namespace Brim;

/// Small floating pill above the taskbar, used for brightness and scrubbing.
/// Volume uses the real Windows volume flyout instead (Brim presses the volume keys).
sealed class Hud : Form
{
    private static readonly Color Bg = Color.FromArgb(30, 28, 24);
    private static readonly Color Ink = Color.FromArgb(236, 232, 223);
    private static readonly Color Mute = Color.FromArgb(154, 149, 138);
    private static readonly Color Accent = Color.FromArgb(200, 241, 105);

    private string text = "";
    private float level = -1;
    private readonly System.Windows.Forms.Timer hideTimer = new();

    public Hud()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Bg;
        DoubleBuffered = true;
        Opacity = 0.96;
        hideTimer.Tick += (_, _) => { hideTimer.Stop(); Hide(); };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 /* NOACTIVATE */ | 0x00000080 /* TOOLWINDOW */ | 0x00000020 /* TRANSPARENT */ | 0x00000008 /* TOPMOST */;
            return cp;
        }
    }

    /// Shows `label` with an optional level bar (0..1, or -1 for none). Hides after `hideAfterMs` (0 = stay).
    public void Display(string label, float barLevel = -1, int hideAfterMs = 1000)
    {
        text = label;
        level = barLevel;
        float s = DeviceDpi / 96f;
        var size = new Size((int)(340 * s), (int)(barLevel >= 0 ? 86 * s : 64 * s));
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        Bounds = new Rectangle(wa.Left + (wa.Width - size.Width) / 2, wa.Bottom - size.Height - (int)(56 * s), size.Width, size.Height);
        var old = Region;
        using (var path = Rounded(new RectangleF(0, 0, Width, Height), 18 * s)) Region = new Region(path);
        old?.Dispose();
        if (!Visible) Show();
        Invalidate();
        hideTimer.Stop();
        if (hideAfterMs > 0) { hideTimer.Interval = hideAfterMs; hideTimer.Start(); }
    }

    public void HideAfter(int ms)
    {
        hideTimer.Stop();
        if (ms <= 0) { Hide(); return; }
        hideTimer.Interval = ms;
        hideTimer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        float s = DeviceDpi / 96f;
        using var font = new Font("Segoe UI Semibold", 13f);
        if (level < 0)
        {
            TextRenderer.DrawText(g, text, font, ClientRectangle, Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        using var small = new Font("Segoe UI", 10f);
        TextRenderer.DrawText(g, text, small, new Point((int)(22 * s), (int)(14 * s)), Mute);
        TextRenderer.DrawText(g, $"{Math.Round(level * 100)}%", small, new Rectangle(0, (int)(14 * s), Width - (int)(22 * s), (int)(22 * s)), Ink, TextFormatFlags.Right);
        var track = new RectangleF(22 * s, 46 * s, Width - 44 * s, 14 * s);
        using (var b = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) using (var p = Rounded(track, 7 * s)) g.FillPath(b, p);
        if (level > 0)
        {
            var fill = new RectangleF(track.X, track.Y, Math.Max(track.Height, track.Width * level), track.Height);
            using var b = new SolidBrush(Accent);
            using var p = Rounded(fill, 7 * s);
            g.FillPath(b, p);
        }
    }

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
