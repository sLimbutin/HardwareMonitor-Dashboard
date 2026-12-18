// Custom painted top navigation bar with sync status chip, host chip and preview selector.

using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace HardwareMonitor;

public sealed class TopBar : Control
{
    public Pal Pal = Theme.BuildPalette(Model.Defaults(), null, false);
    public string ViewKind = "dashboard"; // dashboard | settings | card
    public string SyncText = "Connecting…";
    public Color SyncColor = Color.Gray;
    public string HostText = "searching…";
    public string SensorText = "";
    public List<(string label, string pid)> PreviewOptions = new();
    public string PreviewPid = "auto";

    public event Action DashboardClicked;
    public event Action SettingsClicked;
    public event Action StatusClicked;
    public event Action<string> PreviewChanged;

    private RectangleF _rDash, _rSettings, _rSync, _rPreview;
    private bool _hoverSync;

    public TopBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 54;
        Dock = DockStyle.Top;
        BackColor = Color.FromArgb(17, 24, 39);
    }

    private static StringFormat Typographic()
    {
        var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
        sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        return sf;
    }

    private Font F(bool bold, float px) => new Font("Segoe UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);

    private float Tw(Graphics g, string s, Font f) => g.MeasureString(s, f, 10000, Typographic()).Width;

    private static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        if (d <= 1) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private void FillRound(Graphics g, RectangleF r, float rad, Color c)
    {
        if (c.A == 0) return;
        using var path = Round(r, rad);
        using var b = new SolidBrush(c);
        g.FillPath(b, path);
    }

    private void StrokeRound(Graphics g, RectangleF r, float rad, Color c, float w)
    {
        if (c.A == 0) return;
        using var path = Round(r, rad);
        using var pen = new Pen(c, w);
        g.DrawPath(pen, path);
    }

    private void Text(Graphics g, RectangleF r, string align, string text, Font f, Color c)
    {
        float tw = Tw(g, text, f);
        float x = align == "center" ? r.X + (r.Width - tw) / 2f : align == "right" ? r.Right - tw : r.X;
        float th = f.GetHeight(g);
        float y = r.Y + (r.Height - th) / 2f;
        using var br = new SolidBrush(c);
        g.DrawString(text, f, br, x, y, Typographic());
    }

    private void TextFit(Graphics g, RectangleF r, string align, string text, Font f, Color c)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (Tw(g, text, f) <= r.Width) { Text(g, r, align, text, f, c); return; }
        int lo = 0, hi = text.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (Tw(g, text.Substring(0, mid) + "…", f) <= r.Width) lo = mid; else hi = mid - 1;
        }
        Text(g, r, align, lo <= 0 ? "" : text.Substring(0, lo) + "…", f, c);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using (var bg = new SolidBrush(Pal.Card)) g.FillRectangle(bg, ClientRectangle);
        using (var ln = new Pen(Theme.Mix(Pal.Card, Pal.Text, 0.09f), 1f))
            g.DrawLine(ln, 0, Height - 0.5f, Width, Height - 0.5f);

        float cy = Height / 2f;
        using Font brandF = F(true, 15.5f);
        float w1 = Tw(g, "Hardware ", brandF);
        Text(g, new RectangleF(16, 0, 140, Height), "left", "Hardware ", brandF, Pal.Text);
        Text(g, new RectangleF(16 + w1, 0, 140, Height), "left", "Monitor", brandF, Pal.Accent);

        // EDITOR badge
        var badge = new RectangleF(16 + 148, cy - 9, 50, 18);
        FillRound(g, badge, 6, Pal.SoftChip());
        using (Font bf = F(true, 9.0f)) Text(g, badge, "center", Loc.T("EDITOR"), bf, Pal.Muted);

        float bx = 16 + 148 + 58 + 10;
        _rDash = new RectangleF(bx, cy - 16, 92, 32);
        DrawBtn(g, _rDash, Loc.T("Dashboard"), ViewKind == "dashboard");
        _rSettings = new RectangleF(bx + 94, cy - 16, 86, 32);
        DrawBtn(g, _rSettings, Loc.T("Settings"), ViewKind == "settings");
        if (ViewKind == "card")
        {
            using Font cf = F(true, 12f);
            Text(g, new RectangleF(bx + 94 + 86 + 12, 0, 140, Height), "left", Loc.T("Card Editor"), cf, Pal.Accent);
        }

        // Right cluster (same order as the old app: preview, sensors, host, sync status)
        float right = Width - 16;
        {
            using Font sf = F(true, 11.5f);
            float w = Tw(g, SyncText, sf) + 38;
            _rSync = new RectangleF(right - w, cy - 15, w, 30);
            FillRound(g, _rSync, 15, _hoverSync ? Theme.Mix(Pal.SoftChip(), Pal.Text, 0.06f) : Pal.SoftChip());
            StrokeRound(g, _rSync, 15, Pal.SoftChipBorder(), 1f);
            using var dot = new SolidBrush(SyncColor);
            g.FillEllipse(dot, _rSync.X + 11, cy - 4, 8, 8);
            Text(g, new RectangleF(_rSync.X + 25, _rSync.Y, _rSync.Width - 28, _rSync.Height), "left", SyncText, sf, Pal.Text);
            right = _rSync.X - 6;
        }
        {
            using Font hf = F(false, 11f);
            float w = Tw(g, HostText, hf) + 24;
            var r = new RectangleF(right - w, cy - 14, w, 28);
            StrokeRound(g, r, 14, Pal.SoftChipBorder(), 1f);
            Text(g, r, "center", HostText, hf, Pal.Muted);
            right = r.X - 6;
        }
        if (!string.IsNullOrEmpty(SensorText))
        {
            using Font sf = F(false, 11f);
            float w = Tw(g, SensorText, sf) + 22;
            var r = new RectangleF(right - w, cy - 14, w, 28);
            StrokeRound(g, r, 14, Pal.SoftChipBorder(), 1f);
            Text(g, r, "center", SensorText, sf, Pal.Muted);
            right = r.X - 6;
        }
        if (ViewKind == "dashboard")
        {
            float comboW = 210, comboH = 30;
            _rPreview = new RectangleF(right - comboW, cy - comboH / 2f, comboW, comboH);
            FillRound(g, _rPreview, Pal.InputRadius(), Pal.InputBg());
            StrokeRound(g, _rPreview, Pal.InputRadius(), Pal.InputBorder(), 1f);
            string sel = Loc.T("Auto (running game)");
            foreach (var o in PreviewOptions) if (o.pid == PreviewPid) sel = o.label;
            using Font vf = F(false, 12f);
            TextFit(g, new RectangleF(_rPreview.X + 12, _rPreview.Y, _rPreview.Width - 34, _rPreview.Height), "left", sel, vf, Pal.Text);
            Text(g, new RectangleF(_rPreview.Right - 24, _rPreview.Y, 16, _rPreview.Height), "center", "▾", vf, Pal.Muted);
        }
    }

    private void DrawBtn(Graphics g, RectangleF r, string label, bool active)
    {
        if (active)
        {
            FillRound(g, r, Pal.ButtonRadius(), Pal.TonalBg());
            StrokeRound(g, r, Pal.ButtonRadius(), Pal.TonalBorder(), 1f);
        }
        else
        {
            FillRound(g, r, Pal.ButtonRadius(), Theme.Mix(Pal.Card, Pal.Text, 0.055f));
            StrokeRound(g, r, Pal.ButtonRadius(), Theme.Mix(Pal.Card, Pal.Text, 0.10f), 1f);
        }
        using Font f = F(true, 12.5f);
        Text(g, r, "center", label, f, Pal.Text);
    }

    private bool Hit(RectangleF r, Point p) => !r.IsEmpty && r.Contains(p);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool over = Hit(_rDash, e.Location) || Hit(_rSettings, e.Location) || Hit(_rSync, e.Location) || Hit(_rPreview, e.Location);
        Cursor = over ? Cursors.Hand : Cursors.Default;
        bool hs = Hit(_rSync, e.Location);
        if (hs != _hoverSync) { _hoverSync = hs; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverSync) { _hoverSync = false; Invalidate(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (Hit(_rDash, e.Location)) { DashboardClicked?.Invoke(); return; }
        if (Hit(_rSettings, e.Location)) { SettingsClicked?.Invoke(); return; }
        if (Hit(_rSync, e.Location)) { StatusClicked?.Invoke(); return; }
        if (!_rPreview.IsEmpty && Hit(_rPreview, e.Location))
        {
            var labels = new string[PreviewOptions.Count];
            int sel = 0;
            for (int i = 0; i < PreviewOptions.Count; i++)
            {
                labels[i] = PreviewOptions[i].label;
                if (PreviewOptions[i].pid == PreviewPid) sel = i;
            }
            Point screen = PointToScreen(new Point((int)_rPreview.Left, (int)_rPreview.Bottom + 3));
            UiPopupList.Show(this, new Rectangle(screen, new Size(Math.Max((int)_rPreview.Width, 200), 0)), labels, sel, Pal, i =>
            {
                if (i >= 0 && i < PreviewOptions.Count) PreviewChanged?.Invoke(PreviewOptions[i].pid);
            });
        }
    }
}
