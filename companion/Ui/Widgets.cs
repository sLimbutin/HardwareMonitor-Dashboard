// Custom owner-drawn UI controls: rounded buttons, dropdowns, check toggles, inputs, number boxes,
// color chips, theme swatches and the hidden-sensor checklist. One visual language on every theme.

using System.Globalization;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HardwareMonitor;

/// <summary>Control that can scroll itself when the mouse wheel turns over it.</summary>
internal interface IWheelScrollable
{
    bool HandleWheel(int delta);
}

/// <summary>Routes mouse wheel messages to the control under the cursor, not only to the focused control.</summary>
internal sealed class WheelRouter : IMessageFilter
{
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT p);

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg != 0x020A) return false;
        int delta = (short)((long)m.WParam >> 16);
        if (delta == 0) return false;
        Point pos = Cursor.Position;
        IntPtr hwnd = WindowFromPoint(new POINT { X = pos.X, Y = pos.Y });
        Control c = Control.FromHandle(hwnd) ?? Control.FromChildHandle(hwnd);
        if (c == null) return false;
        for (Control x = c; x != null; x = x.Parent)
        {
            if (x is IWheelScrollable ws && ws.HandleWheel(delta)) return true;
            if (x is ScrollableControl sc && sc.AutoScroll)
            {
                int cur = Math.Max(0, -sc.AutoScrollPosition.Y);
                int contentH = sc.AutoScrollMinSize.Height > 0 ? sc.AutoScrollMinSize.Height : sc.DisplayRectangle.Height;
                int max = Math.Max(0, contentH - sc.ClientSize.Height);
                if (max > 0)
                {
                    int next = Math.Clamp(cur - Math.Sign(delta) * Math.Max(64, sc.ClientSize.Height / 5), 0, max);
                    sc.AutoScrollPosition = new Point(0, next);
                    return true;
                }
            }
        }
        return false;
    }
}

/// <summary>Shared GDI font cache: views rebuild often, and a new Font per control leaks GDI handles.</summary>
internal static class UiFonts
{
    private static readonly Dictionary<(string fam, int half, bool bold), Font> Cache = new();

    public static Font Get(float sizePx, bool bold = false, string family = "Segoe UI")
    {
        int half = (int)MathF.Round(MathF.Max(1f, sizePx) * 2f);
        var key = (family, half, bold);
        if (Cache.TryGetValue(key, out Font f)) return f;
        f = new Font(family, MathF.Max(1f, half / 2f), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        Cache[key] = f;
        return f;
    }

    public static Font Mono(float sizePx, bool bold = true) => Get(sizePx, bold, "Consolas");
}

/// <summary>Google Fonts bundled with the app (SIL Open Font License). Loaded once from embedded TTF files.</summary>
internal static class GoogleFonts
{
    public sealed class Def
    {
        public string Name;
        public string Family;
        public string[] Files;
        public Def(string name, string family, params string[] files) { Name = name; Family = family; Files = files; }
    }

    private static readonly Def[] Defs =
    {
        new("Inter", "Inter", "Inter.ttf"),
        new("Roboto", "Roboto", "Roboto.ttf"),
        new("Montserrat", "Montserrat", "Montserrat.ttf"),
        new("Open Sans", "Open Sans", "OpenSans.ttf"),
        new("Poppins", "Poppins", "Poppins-Regular.ttf", "Poppins-Bold.ttf"),
        new("Lato", "Lato", "Lato-Regular.ttf", "Lato-Bold.ttf"),
        new("Barlow", "Barlow", "Barlow-Regular.ttf", "Barlow-Bold.ttf"),
        new("Barlow Condensed", "Barlow Condensed", "BarlowCondensed-Regular.ttf", "BarlowCondensed-Bold.ttf"),
        new("Fira Sans", "Fira Sans", "FiraSans-Regular.ttf", "FiraSans-Bold.ttf"),
        new("Rubik", "Rubik", "Rubik.ttf"),
        new("Quicksand", "Quicksand", "Quicksand.ttf"),
        new("Space Grotesk", "Space Grotesk", "SpaceGrotesk.ttf"),
        new("DM Sans", "DM Sans 14pt", "DMSans.ttf"),
        new("Outfit", "Outfit", "Outfit.ttf"),
        new("Sora", "Sora", "Sora.ttf"),
        new("Manrope", "Manrope", "Manrope.ttf"),
        new("Work Sans", "Work Sans", "WorkSans.ttf"),
        new("Oswald", "Oswald", "Oswald.ttf"),
        new("Rajdhani", "Rajdhani", "Rajdhani-Regular.ttf", "Rajdhani-Bold.ttf"),
        new("Chakra Petch", "Chakra Petch", "ChakraPetch-Regular.ttf", "ChakraPetch-Bold.ttf"),
        new("Exo 2", "Exo 2", "Exo2.ttf"),
        new("Orbitron", "Orbitron", "Orbitron.ttf"),
        new("Oxanium", "Oxanium", "Oxanium.ttf"),
        new("Teko", "Teko", "Teko.ttf"),
        new("JetBrains Mono", "JetBrains Mono", "JetBrainsMono.ttf"),
        new("Space Mono", "Space Mono", "SpaceMono-Regular.ttf", "SpaceMono-Bold.ttf"),
        new("IBM Plex Mono", "IBM Plex Mono", "IBMPlexMono-Regular.ttf", "IBMPlexMono-Bold.ttf"),
        new("Share Tech Mono", "Share Tech Mono", "ShareTechMono-Regular.ttf"),
        new("VT323", "VT323", "VT323-Regular.ttf"),
        new("Press Start 2P", "Press Start 2P", "PressStart2P-Regular.ttf"),
        new("Silkscreen", "Silkscreen", "Silkscreen-Regular.ttf", "Silkscreen-Bold.ttf"),
        new("Courier Prime", "Courier Prime", "CourierPrime-Regular.ttf", "CourierPrime-Bold.ttf"),
        new("Playfair Display", "Playfair Display", "PlayfairDisplay.ttf"),
        new("PT Sans", "PT Sans", "PT_Sans-Web-Regular.ttf", "PT_Sans-Web-Bold.ttf"),
        new("Kanit", "Kanit", "Kanit-Regular.ttf", "Kanit-Bold.ttf"),
        new("Prompt", "Prompt", "Prompt-Regular.ttf", "Prompt-Bold.ttf"),
        new("Mitr", "Mitr", "Mitr-Regular.ttf", "Mitr-Bold.ttf"),
        new("Hind", "Hind", "Hind-Regular.ttf", "Hind-Bold.ttf"),
        new("Mukta", "Mukta", "Mukta-Regular.ttf", "Mukta-Bold.ttf"),
        new("Bebas Neue", "Bebas Neue", "BebasNeue-Regular.ttf"),
        new("Anton", "Anton", "Anton-Regular.ttf"),
        new("Righteous", "Righteous", "Righteous-Regular.ttf"),
        new("Audiowide", "Audiowide", "Audiowide-Regular.ttf"),
        new("Pacifico", "Pacifico", "Pacifico-Regular.ttf"),
        new("Lobster", "Lobster", "Lobster-Regular.ttf"),
        new("Varela Round", "Varela Round", "VarelaRound-Regular.ttf"),
        new("Caveat", "Caveat", "Caveat.ttf"),
        new("Comfortaa", "Comfortaa", "Comfortaa.ttf"),
        new("Fredoka", "Fredoka", "Fredoka.ttf"),
        new("Baloo 2", "Baloo 2", "Baloo2.ttf"),
        new("Catamaran", "Catamaran", "Catamaran.ttf"),
        new("IBM Plex Sans", "IBM Plex Sans", "IBMPlexSans.ttf"),
    };

    private static readonly Dictionary<string, Def> ByName = BuildIndex();
    private static readonly Dictionary<(string name, int half, bool bold), Font> Cache = new();
    private static readonly object Sync = new();
    private static Dictionary<string, FontFamily> _families;
    private static PrivateFontCollection _pfc;

    private static Dictionary<string, Def> BuildIndex()
    {
        var d = new Dictionary<string, Def>(StringComparer.OrdinalIgnoreCase);
        foreach (Def x in Defs) { d[x.Name] = x; d[x.Family] = x; }
        return d;
    }

    public static string[] Names => Defs.Select(d => d.Name).ToArray();

    private static void Ensure()
    {
        if (_families != null) return;
        lock (Sync)
        {
            if (_families != null) return;
            var pfc = new PrivateFontCollection();
            var asm = typeof(GoogleFonts).Assembly;
            foreach (Def d in Defs)
            {
                foreach (string file in d.Files)
                {
                    using Stream s = asm.GetManifestResourceStream("fonts/" + file);
                    if (s == null) continue;
                    byte[] buf = new byte[s.Length];
                    int off = 0;
                    while (off < buf.Length)
                    {
                        int n = s.Read(buf, off, buf.Length - off);
                        if (n <= 0) break;
                        off += n;
                    }
                    IntPtr mem = Marshal.AllocHGlobal(buf.Length);
                    Marshal.Copy(buf, 0, mem, buf.Length);
                    try { pfc.AddMemoryFont(mem, buf.Length); } catch { }
                }
            }
            var map = new Dictionary<string, FontFamily>(StringComparer.OrdinalIgnoreCase);
            foreach (FontFamily ff in pfc.Families) map[ff.Name] = ff;
            _pfc = pfc;
            _families = map;
        }
    }

    public static string Normalize(string family)
    {
        string f = (family ?? "").Trim();
        if (f.Length == 0) return "Inter";
        string l = f.ToLowerInvariant();
        switch (l)
        {
            case "sans-serif": case "system-ui": case "segoe ui": case "arial": case "calibri": case "tahoma": case "verdana": case "helvetica": case "helvetica neue":
                return "Inter";
            case "monospace": case "consolas": case "courier new": case "courier":
                return "JetBrains Mono";
            case "serif": case "georgia": case "times new roman": case "times": case "cambria":
                return "Playfair Display";
        }
        if (ByName.TryGetValue(f, out Def d)) return d.Name;
        return "Inter";
    }

    public static string ResolveFamily(string family) => ByName.TryGetValue(Normalize(family), out Def d) ? d.Family : "Inter";

    public static bool TryGetFamily(string family, out FontFamily ff)
    {
        Ensure();
        string name = Normalize(family);
        Def d = ByName[name];
        return _families.TryGetValue(d.Family, out ff);
    }

    public static Font CreateFont(string family, float px, bool bold)
    {
        string name = Normalize(family);
        int half = (int)MathF.Round(MathF.Max(1f, px) * 2f);
        var key = (name, half, bold);
        lock (Cache) { if (Cache.TryGetValue(key, out Font f)) return f; }
        Font font;
        if (TryGetFamily(name, out FontFamily ff))
        {
            FontStyle style = bold && ff.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Regular;
            font = new Font(ff, MathF.Max(1f, half / 2f), style, GraphicsUnit.Pixel);
        }
        else
        {
            font = new Font("Segoe UI", MathF.Max(1f, half / 2f), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }
        lock (Cache) Cache[key] = font;
        return font;
    }
}

internal static class UiPaint
{
    public static Color ParentBg(Control c, Pal pal)
    {
        Control p = c?.Parent;
        if (p != null && p.BackColor.A == 255) return p.BackColor;
        return pal != null ? pal.Card : Color.FromArgb(18, 18, 18);
    }

    public static void FillRound(Graphics g, RectangleF r, float rad, Color c)
    {
        if (c.A == 0 || r.Width <= 0 || r.Height <= 0) return;
        if (rad <= 0.5f)
        {
            using var b = new SolidBrush(c);
            g.FillRectangle(b, r);
            return;
        }
        using var path = DashCanvas.RoundPath(r, rad);
        using var br = new SolidBrush(c);
        g.FillPath(br, path);
    }

    public static void StrokeRound(Graphics g, RectangleF r, float rad, Color c, float w)
    {
        if (c.A == 0 || r.Width <= 0 || r.Height <= 0) return;
        float ww = MathF.Max(1f, w);
        var rr = new RectangleF(r.X + ww / 2f, r.Y + ww / 2f, r.Width - ww, r.Height - ww);
        if (rr.Width <= 0 || rr.Height <= 0) return;
        using var path = DashCanvas.RoundPath(rr, MathF.Max(0, rad - ww / 2f));
        using var pen = new Pen(c, ww);
        g.DrawPath(pen, path);
    }

    public static void Text(Graphics g, RectangleF r, string text, Font f, Color c, StringAlignment align = StringAlignment.Near)
    {
        if (string.IsNullOrEmpty(text) || r.Width <= 0 || r.Height <= 0) return;
        var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
        sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        sf.Alignment = align;
        sf.LineAlignment = StringAlignment.Center;
        sf.Trimming = StringTrimming.EllipsisCharacter;
        sf.FormatFlags |= StringFormatFlags.NoClip;
        var clip = RectangleF.Intersect(g.ClipBounds, r);
        if (clip.Width < 0.5f || clip.Height < 0.5f) return;
        var state = g.Save();
        try
        {
            g.SetClip(clip, CombineMode.Intersect);
            using var br = new SolidBrush(c);
            g.DrawString(text, f, br, r, sf);
        }
        finally { g.Restore(state); }
    }

    public static void CheckMark(Graphics g, RectangleF box, bool on, Pal pal, Color fill, Color border)
    {
        FillRound(g, box, 5f, on ? fill : Theme.Over(pal.InputBg(), pal.Card));
        StrokeRound(g, box, 5f, on ? fill : border, 1f);
        if (!on) return;
        using var pen = new Pen(Theme.OnAccent(fill), 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float x = box.X, y = box.Y, w = box.Width, h = box.Height;
        g.DrawLines(pen, new[]
        {
            new PointF(x + w * 0.24f, y + h * 0.52f),
            new PointF(x + w * 0.43f, y + h * 0.71f),
            new PointF(x + w * 0.77f, y + h * 0.31f),
        });
    }
}

// ── Button ───────────────────────────────────────────────────────────────────

public sealed class UiButton : Control
{
    private Pal _pal;
    private string _kind;
    private bool _hover, _down;

    public UiButton(string text, Pal pal, string kind = "secondary")
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        Text = text ?? "";
        _pal = pal;
        _kind = kind ?? "secondary";
        Height = 32;
        TabStop = false;
        Cursor = Cursors.Hand;
        Font = UiFonts.Get(12f, true);
        BackColor = Color.Transparent;
    }

    public string Kind { get => _kind; set { _kind = value ?? "secondary"; Invalidate(); } }

    public void SetPal(Pal pal) { _pal = pal; Invalidate(); }

    public static int Measure(string text, Font f, int min = 34)
    {
        int w = TextRenderer.MeasureText(text ?? "", f, new Size(4000, 60), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        return Math.Max(min, w + 28);
    }

    private void Colors(out Color bg, out Color fg, out Color border)
    {
        Pal p = _pal;
        switch (_kind)
        {
            case "primary": bg = p.Accent; fg = p.OnAccent; border = p.Accent; break;
            case "tonal": bg = p.TonalBg(); fg = p.Text; border = p.TonalBorder(); break;
            case "danger":
                bg = Theme.Mix(p.Card, Color.FromArgb(244, 63, 94), 0.22f);
                fg = p.Text;
                border = Theme.Alpha(Color.FromArgb(244, 63, 94), 0.5f);
                break;
            default: bg = p.SoftChip(); fg = p.Text; border = p.SoftChipBorder(); break;
        }
    }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _down = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) { _down = true; Focus(); Invalidate(); }
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) { _down = false; Invalidate(); }
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space))
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiPaint.ParentBg(this, _pal));
        Colors(out Color bg, out Color fg, out Color border);
        if (!Enabled)
        {
            bg = Theme.Mix(bg, _pal.Card, 0.55f);
            fg = _pal.Muted;
            border = Theme.Mix(border, _pal.Card, 0.55f);
        }
        else if (_down) bg = Theme.Mix(bg, Color.Black, 0.12f);
        else if (_hover) bg = Theme.Mix(bg, Color.White, 0.10f);
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        float rad = MathF.Min(_pal.ButtonRadius(), Height / 2f);
        UiPaint.FillRound(g, r, rad, bg);
        UiPaint.StrokeRound(g, r, rad, border, 1f);
        UiPaint.Text(g, new RectangleF(4, 0, Width - 8, Height), Text, Font, fg, StringAlignment.Center);
    }
}

// ── Popup list (shared by Dropdown and the top bar preview selector) ─────────

internal sealed class PopupForm : Form
{
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
            return cp;
        }
    }
}

internal sealed class MenuListControl : Control, IWheelScrollable
{
    public string[] Items = Array.Empty<string>();
    public int Selected;
    public int Hover = -1;
    public int Scroll;
    public const int RowH = 32;
    public Pal Pal;
    public Color Back;
    public Action<int> Pick;
    public Action Cancel;
    public Func<int, Font> FontFor;
    public Func<int, Color[]> SwatchesFor;
    public string EmptyText = "";
    public bool FocusOnHover = true;
    private bool _drag;
    private int _dragOffset;

    public MenuListControl(Pal pal, Color back)
    {
        Pal = pal;
        Back = back;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Font = UiFonts.Get(12.5f);
        BackColor = back;
    }

    public int MaxScroll => Math.Max(0, Items.Length * RowH + 8 - Height);
    public void ClampScroll() { Scroll = Math.Clamp(Scroll, 0, MaxScroll); }
    public void ScrollByWheel(int delta)
    {
        if (MaxScroll <= 0 || delta == 0) return;
        Scroll = Math.Clamp(Scroll - Math.Sign(delta) * RowH * 2, 0, MaxScroll);
        Invalidate();
    }
    public bool HandleWheel(int delta)
    {
        if (MaxScroll <= 0) return false;
        ScrollByWheel(delta);
        return true;
    }
    private RectangleF TrackRect() => new(Width - 12f, 6f, 6f, Math.Max(1f, Height - 12f));
    private RectangleF ThumbRect()
    {
        if (MaxScroll <= 0) return RectangleF.Empty;
        RectangleF t = TrackRect();
        float contentH = Items.Length * RowH + 8f;
        float th = MathF.Max(28f, t.Height * Math.Clamp(Height / contentH, 0.08f, 1f));
        float ty = t.Y + (t.Height - th) * (Scroll / (float)Math.Max(1, MaxScroll));
        return new RectangleF(t.X, ty, t.Width, th);
    }
    private void SetScrollFromMouse(int y)
    {
        RectangleF t = TrackRect();
        RectangleF th = ThumbRect();
        float span = MathF.Max(1f, t.Height - th.Height);
        float frac = Math.Clamp((y - _dragOffset - t.Y) / span, 0f, 1f);
        Scroll = (int)MathF.Round(frac * MaxScroll);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Back);
        if (Items.Length == 0)
        {
            if (!string.IsNullOrEmpty(EmptyText))
                UiPaint.Text(g, new RectangleF(8, 0, Width - 16, Height), EmptyText, Font, Pal.Muted, StringAlignment.Center);
            return;
        }
        ClampScroll();
        for (int i = 0; i < Items.Length; i++)
        {
            int y = 4 + i * RowH - Scroll;
            if (y + RowH < 0 || y > Height) continue;
            var row = new RectangleF(4, y, Width - 8, RowH);
            bool sel = i == Selected;
            bool hov = i == Hover;
            if (sel) UiPaint.FillRound(g, row, 8f, Pal.TonalBg());
            else if (hov) UiPaint.FillRound(g, row, 8f, Theme.Mix(Back, Pal.Text, 0.07f));
            Color[] sw = SwatchesFor?.Invoke(i);
            float rightPad = sw != null && sw.Length > 0 ? 92f : 40f;
            var tr = new RectangleF(row.X + 12, row.Y, row.Width - rightPad, row.Height);
            UiPaint.Text(g, tr, Items[i], FontFor?.Invoke(i) ?? Font, sel ? Pal.Text : Pal.Text);
            if (sw != null && sw.Length > 0)
            {
                for (int k = 0; k < Math.Min(4, sw.Length); k++)
                {
                    var dot = new RectangleF(row.Right - 84 + k * 15f, row.Y + row.Height / 2f - 5f, 10f, 10f);
                    UiPaint.FillRound(g, dot, 5f, sw[k]);
                    UiPaint.StrokeRound(g, dot, 5f, Theme.Alpha(Pal.Text, 0.25f), 1f);
                }
            }
            if (sel)
            {
                using var pen = new Pen(Pal.Accent, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                float cx = row.Right - 20, cy = row.Y + row.Height / 2f;
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - 5, cy), new PointF(cx - 1.5f, cy + 3.6f), new PointF(cx + 5, cy - 3.6f),
                });
            }
        }
        if (MaxScroll > 0)
        {
            RectangleF tr = TrackRect();
            RectangleF th = ThumbRect();
            UiPaint.FillRound(g, tr, tr.Width / 2f, Theme.Alpha(Pal.Muted, 0.14f));
            UiPaint.FillRound(g, th, th.Width / 2f, Theme.Alpha(_drag ? Pal.Accent : Pal.Muted, _drag ? 0.85f : 0.55f));
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        if (FocusOnHover && CanFocus) Focus();
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag) { SetScrollFromMouse(e.Y); return; }
        int idx = (e.Y - 4 + Scroll) / RowH;
        int h = idx >= 0 && idx < Items.Length ? idx : -1;
        if (h != Hover) { Hover = h; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (Hover != -1) { Hover = -1; Invalidate(); } }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left && MaxScroll > 0 && e.X >= Width - 16)
        {
            RectangleF th = ThumbRect();
            _drag = true;
            _dragOffset = th.Contains(e.Location) ? (int)(e.Y - th.Y) : (int)(th.Height / 2f);
            if (!th.Contains(e.Location)) SetScrollFromMouse(e.Y);
            Capture = true;
            Invalidate();
            return;
        }
        int idx = (e.Y - 4 + Scroll) / RowH;
        if (e.Button == MouseButtons.Left && idx >= 0 && idx < Items.Length) Pick?.Invoke(idx);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag) { _drag = false; Capture = false; Invalidate(); }
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        ScrollByWheel(e.Delta);
    }
    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Enter || keyData == Keys.Escape || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) { Cancel?.Invoke(); e.Handled = true; return; }
        if (e.KeyCode == Keys.Enter) { if (Selected >= 0 && Selected < Items.Length) Pick?.Invoke(Selected); e.Handled = true; return; }
        if (e.KeyCode == Keys.Down && Items.Length > 0)
        {
            Selected = Math.Min(Items.Length - 1, Selected + 1);
            EnsureVisible(); Invalidate(); e.Handled = true;
        }
        else if (e.KeyCode == Keys.Up && Items.Length > 0)
        {
            Selected = Math.Max(0, Selected - 1);
            EnsureVisible(); Invalidate(); e.Handled = true;
        }
    }
    public void EnsureVisible()
    {
        int top = 4 + Selected * RowH;
        if (top - Scroll < 4) Scroll = Math.Max(0, top - 4);
        else if (top + RowH - Scroll > Height - 4) Scroll = Math.Min(MaxScroll, top + RowH - Height + 4);
    }
}

internal static class UiPopupList
{
    /// <summary>Shows a custom drop-down list under screenAnchor. Closes on outside click, Esc or pick.</summary>
    public static Form Show(Control owner, Rectangle screenAnchor, string[] items, int selected, Pal pal, Action<int> onPick, Action onClose = null, Func<int, Font> itemFont = null, Func<int, Color[]> swatches = null, bool searchable = false, string searchPlaceholder = "")
    {
        if (items == null || items.Length == 0) return null;
        Rectangle wa = Screen.FromControl(owner).WorkingArea;
        int width = Math.Min(Math.Max(screenAnchor.Width, 120), Math.Max(160, wa.Width - 8));
        int listH = Math.Min(items.Length * MenuListControl.RowH + 8, 330);
        int searchH = searchable ? 46 : 0;
        Color back = pal.Card;
        var popup = new PopupForm
        {
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            BackColor = back,
            AutoScaleMode = AutoScaleMode.None,
            Padding = new Padding(searchable ? 0 : 1),
            Width = width + 2,
            Height = searchH + listH + 2,
        };
        int[] shownMap = Enumerable.Range(0, items.Length).ToArray();
        var list = new MenuListControl(pal, back)
        {
            Items = items, Selected = Math.Clamp(selected, 0, items.Length - 1), Dock = searchable ? DockStyle.None : DockStyle.Fill,
            FontFor = itemFont, SwatchesFor = swatches, FocusOnHover = !searchable,
            EmptyText = searchable ? Loc.T("No matching sensors") : "",
        };
        if (searchable) list.Bounds = new Rectangle(1, searchH, width, listH);
        list.Pick = i =>
        {
            if (i < 0 || i >= shownMap.Length) return;
            int orig = shownMap[i];
            try { popup.Close(); } catch { }
            onPick?.Invoke(orig);
        };
        list.Cancel = () => { try { popup.Close(); } catch { } };
        popup.Controls.Add(list);
        InputBox searchBox = null;
        if (searchable)
        {
            searchBox = new InputBox("", pal, width - 16, searchPlaceholder)
            {
                Location = new Point(9, 7), Width = width - 16, Height = 32,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            searchBox.SetPal(pal, back);
            void MoveSel(int step)
            {
                if (shownMap.Length == 0) return;
                list.Selected = Math.Clamp(list.Selected + step, 0, shownMap.Length - 1);
                list.EnsureVisible();
                list.Invalidate();
            }
            void ApplyFilter(string text)
            {
                string[] terms = (text ?? "").Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                int oldOrig = list.Selected >= 0 && list.Selected < shownMap.Length ? shownMap[list.Selected] : -1;
                var map = new List<int>(items.Length);
                for (int i = 0; i < items.Length; i++)
                {
                    string item = items[i] ?? "";
                    bool match = true;
                    foreach (string term in terms)
                        if (item.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0) { match = false; break; }
                    if (match) map.Add(i);
                }
                int keepSel = map.IndexOf(oldOrig);
                shownMap = map.ToArray();
                list.Items = shownMap.Select(orig => items[orig]).ToArray();
                list.Selected = shownMap.Length == 0 ? 0 : (keepSel >= 0 ? keepSel : 0);
                list.Scroll = 0;
                list.Hover = -1;
                list.Invalidate();
                if (shownMap.Length > 0) list.EnsureVisible();
            }
            searchBox.TextChanged += (_, _) => ApplyFilter(searchBox.Text);
            searchBox.Inner.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Down) { MoveSel(1); e.Handled = true; e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Up) { MoveSel(-1); e.Handled = true; e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Enter)
                {
                    if (shownMap.Length > 0 && list.Selected >= 0 && list.Selected < shownMap.Length)
                        list.Pick?.Invoke(list.Selected);
                    e.Handled = true; e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Escape) { list.Cancel?.Invoke(); e.Handled = true; e.SuppressKeyPress = true; }
            };
            searchBox.Inner.MouseWheel += (_, e) => list.ScrollByWheel(e.Delta);
            popup.Controls.Add(searchBox);
        }
        popup.Paint += (_, e) =>
        {
            using var pen = new Pen(pal.SoftChipBorder(), 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, popup.Width - 1, popup.Height - 1);
        };
        popup.Deactivate += (_, _) => { try { popup.Close(); } catch { } };
        popup.FormClosed += (_, _) => { try { onClose?.Invoke(); } catch { } };
        popup.MouseWheel += (_, e) => list.ScrollByWheel(e.Delta);
        popup.Shown += (_, _) => { try { popup.Activate(); if (searchBox != null) searchBox.Focus(); else list.Focus(); } catch { } };
        // Position below the anchor, inside the working area of the screen.
        int x = Math.Clamp(screenAnchor.Left, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - popup.Width - 4));
        int y = screenAnchor.Bottom + 4;
        if (y + popup.Height > wa.Bottom - 4) y = Math.Max(wa.Top + 4, screenAnchor.Top - popup.Height - 4);
        popup.Location = new Point(x, y);
        Form ownerForm = owner.FindForm();
        if (ownerForm != null) popup.Show(ownerForm);
        else         popup.Show();
        popup.Activate();
        list.EnsureVisible();
        if (searchBox != null) searchBox.Focus(); else list.Focus();
        return popup;
    }
}

// ── Dropdown ─────────────────────────────────────────────────────────────────

public sealed class Dropdown : Control
{
    private Pal _pal;
    private string[] _items = Array.Empty<string>();
    private int _sel;
    private bool _hover;
    private int _closedTick;

    public Func<int, Font> ItemFont;
    public Func<int, Color[]> SwatchesFor;
    public bool Searchable;
    public int PopupMinWidth;
    public string SearchPlaceholder = "";
    public event EventHandler SelectedIndexChanged;

    public Dropdown(string[] items, int selected, Pal pal, int width)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        _pal = pal;
        SetItems(items, selected);
        Width = Math.Max(80, width);
        Height = 32;
        TabStop = true;
        Cursor = Cursors.Hand;
        Font = UiFonts.Get(12.5f);
        BackColor = Color.Transparent;
    }

    public string[] Items => _items;
    public int SelectedIndex
    {
        get => _sel;
        set
        {
            int v = _items.Length == 0 ? 0 : Math.Clamp(value, 0, _items.Length - 1);
            if (v == _sel) return;
            _sel = v;
            Invalidate();
        }
    }

    public void SetItems(string[] items, int selected)
    {
        _items = items ?? Array.Empty<string>();
        _sel = _items.Length == 0 ? 0 : Math.Clamp(selected, 0, _items.Length - 1);
        Invalidate();
    }

    public void SetPal(Pal pal) { _pal = pal; Invalidate(); }

    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) { Focus(); OpenPopup(); }
    }
    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Down || keyData == Keys.Up || keyData == Keys.Enter || keyData == Keys.Space || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
        {
            if (_items.Length > 0)
            {
                int before = _sel;
                _sel = Math.Clamp(_sel + (e.KeyCode == Keys.Down ? 1 : -1), 0, _items.Length - 1);
                Invalidate();
                if (_sel != before) SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { OpenPopup(); e.Handled = true; }
    }

    public void OpenPopup()
    {
        if (!Enabled || _items.Length == 0) return;
        if (_closedTick != 0 && Environment.TickCount - _closedTick < 180) return;
        Point screen = PointToScreen(new Point(0, Height + 3));
        int minW = Math.Max(Width, 160);
        if (PopupMinWidth > minW) minW = PopupMinWidth;
        UiPopupList.Show(this, new Rectangle(screen, new Size(minW, 0)), _items, _sel, _pal, i =>
        {
            if (i == _sel) return;
            _sel = i;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }, () =>
        {
            _closedTick = Environment.TickCount;
            Invalidate();
        }, ItemFont, SwatchesFor, Searchable, SearchPlaceholder);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiPaint.ParentBg(this, _pal));
        Pal p = _pal;
        Color inBg = Theme.Over(p.InputBg(), p.Card);
        if (_hover && Enabled) inBg = Theme.Mix(inBg, p.Text, 0.04f);
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        float rad = MathF.Min(10f, p.InputRadius());
        UiPaint.FillRound(g, r, rad, inBg);
        Color border = !Enabled ? Theme.Mix(p.InputBorder(), p.Card, 0.4f) : (Focused || _hover ? Theme.Mix(p.InputBorder(), p.Accent, Focused ? 0.75f : 0.4f) : p.InputBorder());
        UiPaint.StrokeRound(g, r, rad, border, Focused ? 1.4f : 1f);
        string text = _items.Length == 0 ? "" : _items[Math.Clamp(_sel, 0, _items.Length - 1)];
        UiPaint.Text(g, new RectangleF(11, 0, Width - 36, Height), text, Font, Enabled ? p.Text : p.Muted, StringAlignment.Near);
        // Chevron
        float cx = Width - 17f, cy = Height / 2f;
        using var pen = new Pen(Enabled ? p.Muted : Theme.Mix(p.Muted, p.Card, 0.4f), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, new[] { new PointF(cx - 4.5f, cy - 2.2f), new PointF(cx, cy + 2.6f), new PointF(cx + 4.5f, cy - 2.2f) });
    }
}

// ── Toggle (checkbox) ────────────────────────────────────────────────────────

public sealed class Toggle : Control
{
    private Pal _pal;
    private bool _checked;
    private bool _hover;

    public event EventHandler CheckedChanged;

    public Toggle(string text, bool val, Pal pal)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        _pal = pal;
        _checked = val;
        Text = text ?? "";
        Height = 24;
        TabStop = true;
        Cursor = Cursors.Hand;
        Font = UiFonts.Get(12.5f);
        BackColor = Color.Transparent;
        AutoWidth();
    }

    public bool Checked
    {
        get => _checked;
        set { if (_checked == value) return; _checked = value; Invalidate(); }
    }

    public void SetPal(Pal pal) { _pal = pal; Invalidate(); }

    private void AutoWidth()
    {
        int tw = TextRenderer.MeasureText(Text, Font, new Size(4000, 60), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        Width = 18 + 8 + tw + 6;
    }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); AutoWidth(); Invalidate(); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); AutoWidth(); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) { Focus(); ToggleNow(); }
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && e.KeyCode == Keys.Space) { ToggleNow(); e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    private void ToggleNow()
    {
        if (!Enabled) return;
        _checked = !_checked;
        Invalidate();
        CheckedChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiPaint.ParentBg(this, _pal));
        Pal p = _pal;
        var box = new RectangleF(1f, (Height - 17f) / 2f, 17f, 17f);
        Color border = _hover && Enabled ? Theme.Mix(p.InputBorder(), p.Accent, 0.55f) : p.InputBorder();
        UiPaint.CheckMark(g, box, _checked && Enabled, p, Enabled ? p.Accent : Theme.Mix(p.Accent, p.Card, 0.5f), border);
        UiPaint.Text(g, new RectangleF(27, 0, Width - 28, Height), Text, Font, Enabled ? p.Text : p.Muted, StringAlignment.Near);
    }
}

// ── Input box (rounded border around a borderless TextBox) ───────────────────

public sealed class InputBox : Control
{
    private readonly TextBox _inner;
    private Pal _pal;
    private bool _hover;

    public new event EventHandler TextChanged;

    public InputBox(string value, Pal pal, int width, string placeholder = "")
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        _pal = pal;
        Width = Math.Max(40, width);
        Height = 32;
        BackColor = Color.Transparent;
        Cursor = Cursors.IBeam;
        _inner = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Over(pal.InputBg(), pal.Card),
            ForeColor = pal.Text,
            Font = UiFonts.Get(12.5f),
            PlaceholderText = placeholder ?? "",
            Text = value ?? "",
            TabIndex = 0,
        };
        _inner.TextChanged += (_, e) => TextChanged?.Invoke(this, e);
        _inner.Enter += (_, _) => Invalidate();
        _inner.Leave += (_, _) => Invalidate();
        _inner.MouseEnter += (_, _) => { _hover = true; Invalidate(); };
        _inner.MouseLeave += (_, _) => { _hover = false; Invalidate(); };
        Controls.Add(_inner);
        LayoutInner();
    }

    public new string Text { get => _inner.Text; set => _inner.Text = value ?? ""; }
    public int MaxLength { get => _inner.MaxLength; set => _inner.MaxLength = value; }
    public new bool Focused => _inner.Focused;
    public new bool Focus() => _inner.Focus();
    public void SelectAll() => _inner.SelectAll();
    public TextBox Inner => _inner;

    public void SetPal(Pal pal, Color sectionBg)
    {
        _pal = pal;
        _inner.BackColor = Theme.Over(pal.InputBg(), sectionBg);
        _inner.ForeColor = pal.Text;
        Invalidate();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutInner(); }
    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); LayoutInner(); }

    private void LayoutInner()
    {
        if (_inner == null) return;
        int h = _inner.PreferredHeight;
        _inner.SetBounds(10, Math.Max(1, (Height - h) / 2), Math.Max(8, Width - 20), h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiPaint.ParentBg(this, _pal));
        Pal p = _pal;
        Color fill = _inner.BackColor;
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        UiPaint.FillRound(g, r, 9f, fill);
        Color border = !Enabled ? Theme.Mix(p.InputBorder(), p.Card, 0.4f) : (Focused ? p.Accent : (_hover ? Theme.Mix(p.InputBorder(), p.Accent, 0.4f) : p.InputBorder()));
        UiPaint.StrokeRound(g, r, 9f, border, Focused ? 1.4f : 1f);
    }
}

// ── Number box (rounded field with − / + buttons) ────────────────────────────

public sealed class NumberBox : Control, IWheelScrollable
{
    private readonly TextBox _edit;
    private Pal _pal;
    private decimal _value, _min, _max, _step;
    private int _decimals;
    private bool _hoverMinus, _hoverPlus, _silent;
    private const int BtnW = 26;

    public event EventHandler ValueChanged;

    public NumberBox(decimal val, decimal min, decimal max, decimal step, Pal pal, int width)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        _pal = pal;
        _min = min;
        _max = max;
        _step = step == 0 ? 1 : Math.Abs(step);
        _value = Math.Clamp(val, min, max);
        Width = Math.Max(80, width);
        Height = 32;
        BackColor = Color.Transparent;
        _edit = new TextBox
        {
            BorderStyle = BorderStyle.None,
            TextAlign = HorizontalAlignment.Center,
            Font = UiFonts.Get(12.5f),
            BackColor = Fill(),
            ForeColor = pal.Text,
            Text = Fmt(_value),
        };
        _edit.TextChanged += (_, _) =>
        {
            if (_silent) return;
            string t = _edit.Text.Trim().Replace(',', '.');
            if (decimal.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal d))
            {
                decimal c = Math.Clamp(d, _min, _max);
                if (c != _value)
                {
                    _value = c;
                    ValueChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        };
        _edit.Leave += (_, _) => NormalizeText();
        _edit.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { NormalizeText(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Up) { Step(+1); e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { Step(-1); e.Handled = true; }
        };
        _edit.MouseWheel += (_, e) => HandleWheel(e.Delta);
        _edit.Enter += (_, _) => HandleInvalidate();
        _edit.Leave += (_, _) => HandleInvalidate();
        Controls.Add(_edit);
        LayoutEdit();
    }

    public bool HandleWheel(int delta)
    {
        if (!Enabled || delta == 0 || !(_edit.Focused || Focused)) return false;
        Step(Math.Sign(delta));
        return true;
    }

    public decimal Value
    {
        get => _value;
        set
        {
            decimal c = Math.Clamp(value, _min, _max);
            if (c == _value) return;
            _value = c;
            NormalizeText();
            Invalidate();
        }
    }
    public decimal Minimum { get => _min; set { _min = value; _value = Math.Clamp(_value, _min, _max); NormalizeText(); } }
    public decimal Maximum { get => _max; set { _max = value; _value = Math.Clamp(_value, _min, _max); NormalizeText(); } }
    public decimal Increment { get => _step; set => _step = value == 0 ? 1 : Math.Abs(value); }
    public int DecimalPlaces
    {
        get => _decimals;
        set { _decimals = Math.Clamp(value, 0, 6); NormalizeText(); Invalidate(); }
    }
    public TextBox Inner => _edit;

    private Color Fill() => Theme.Over(_pal.InputBg(), _pal.Card);

    private string Fmt(decimal v) => v.ToString(_decimals > 0 ? "F" + _decimals : "0", CultureInfo.InvariantCulture);

    private void NormalizeText()
    {
        _silent = true;
        try { if (_edit.Text != Fmt(_value)) _edit.Text = Fmt(_value); }
        finally { _silent = false; }
    }

    private void HandleInvalidate() => Invalidate();

    public void SetPal(Pal pal, Color sectionBg)
    {
        _pal = pal;
        _edit.BackColor = Fill();
        _edit.ForeColor = pal.Text;
        Invalidate();
    }

    private void Step(int dir)
    {
        decimal next = Math.Clamp(_value + dir * _step, _min, _max);
        if (next == _value) return;
        _value = next;
        NormalizeText();
        Invalidate();
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutEdit(); }
    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); LayoutEdit(); }

    private void LayoutEdit()
    {
        if (_edit == null) return;
        int h = _edit.PreferredHeight;
        _edit.SetBounds(BtnW, Math.Max(1, (Height - h) / 2), Math.Max(8, Width - BtnW * 2), h);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool m = e.X >= 0 && e.X < BtnW;
        bool pl = e.X >= Width - BtnW && e.X < Width;
        if (m != _hoverMinus || pl != _hoverPlus)
        {
            _hoverMinus = m; _hoverPlus = pl;
            Cursor = (m || pl) ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }
    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverMinus || _hoverPlus) { _hoverMinus = false; _hoverPlus = false; Cursor = Cursors.Default; Invalidate(); }
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (e.X < BtnW) Step(-1);
        else if (e.X >= Width - BtnW) Step(+1);
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Step(Math.Sign(e.Delta));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiPaint.ParentBg(this, _pal));
        Pal p = _pal;
        Color fill = Fill();
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        UiPaint.FillRound(g, r, 9f, fill);
        if (_hoverMinus) UiPaint.FillRound(g, new RectangleF(2.5f, 2.5f, BtnW - 4f, Height - 5f), 7f, Theme.Mix(fill, p.Text, 0.08f));
        if (_hoverPlus) UiPaint.FillRound(g, new RectangleF(Width - BtnW + 1.5f, 2.5f, BtnW - 4f, Height - 5f), 7f, Theme.Mix(fill, p.Text, 0.08f));
        Color border = _edit.Focused ? p.Accent : p.InputBorder();
        UiPaint.StrokeRound(g, r, 9f, border, _edit.Focused ? 1.4f : 1f);
        float cy = Height / 2f;
        using var pen = new Pen(p.Muted, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, BtnW / 2f - 4f, cy, BtnW / 2f + 4f, cy);
        float px = Width - BtnW / 2f;
        g.DrawLine(pen, px - 4f, cy, px + 4f, cy);
        g.DrawLine(pen, px, cy - 4f, px, cy + 4f);
        using var sep = new Pen(Theme.Alpha(p.InputBorder(), 0.55f), 1f);
        g.DrawLine(sep, BtnW - 2f, 8f, BtnW - 2f, Height - 8f);
        g.DrawLine(sep, Width - BtnW + 2f, 8f, Width - BtnW + 2f, Height - 8f);
    }
}

// ── Color chip ───────────────────────────────────────────────────────────────

public sealed class ColorChip : Control
{
    private Pal _pal;
    private string _hex;
    private bool _hover;
    private readonly Action<string> _changed;

    public ColorChip(string hex, Pal pal, Action<string> changed)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        _pal = pal;
        _changed = changed;
        _hex = hex ?? "#000000";
        Width = 96;
        Height = 30;
        TabStop = false;
        Cursor = Cursors.Hand;
        Font = UiFonts.Mono(11.5f, true);
        BackColor = Color.Transparent;
    }

    public void SetPal(Pal pal) { _pal = pal; Invalidate(); }
    public void SetHex(string hex)
    {
        string h = string.IsNullOrEmpty(hex) ? "#000000" : hex;
        if (h == _hex) return;
        _hex = h;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Color c = Theme.ParseHex(_hex, _pal.Accent);
        using var dlg = new ColorDialog { Color = c, FullOpen = true, AnyColor = true };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        _hex = Theme.HexOf(dlg.Color);
        Invalidate();
        _changed?.Invoke(_hex);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiPaint.ParentBg(this, _pal));
        Color c = Theme.ParseHex(_hex, _pal.Accent);
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        UiPaint.FillRound(g, r, 8f, c);
        Color bc = _hover ? Theme.Mix(_pal.SoftChipBorder(), _pal.Accent, 0.6f) : _pal.SoftChipBorder();
        UiPaint.StrokeRound(g, r, 8f, bc, _hover ? 1.4f : 1f);
        Color fg = Theme.Luminance(c) > 0.55f ? Color.FromArgb(11, 18, 32) : Color.White;
        UiPaint.Text(g, new RectangleF(2, 0, Width - 4, Height), Theme.HexOf(c).ToUpperInvariant(), Font, fg, StringAlignment.Center);
    }
}

// ── Theme color swatches (preview row) ───────────────────────────────────────

public sealed class ThemeSwatches : Control
{
    private readonly LayoutModel _layout;
    private int? _pid;
    private Pal _pal;

    public ThemeSwatches(LayoutModel layout, int? pid, Pal pal)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        _layout = layout;
        _pid = pid;
        _pal = pal;
        Width = Model.THEME_KEYS.Length * 30 + 8;
        Height = 30;
        BackColor = Color.Transparent;
    }

    public void SetPal(Pal pal) { _pal = pal; Invalidate(); }
    public void SetPid(int? pid) { _pid = pid; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiPaint.ParentBg(this, _pal));
        string[] defaults = Model.PresetColors(Model.PRESETS[0]);
        for (int i = 0; i < Model.THEME_KEYS.Length; i++)
        {
            string hex = _layout.ThemeColor(_pid, Model.THEME_KEYS[i], defaults[i]);
            Color c = Theme.ParseHex(hex, Theme.ParseHex(defaults[i], Color.Black));
            var r = new RectangleF(4 + i * 30f, 3f, 24f, 24f);
            UiPaint.FillRound(g, r, 7f, c);
            UiPaint.StrokeRound(g, r, 7f, Theme.Alpha(_pal.Text, 0.22f), 1f);
        }
    }
}

// ── Hidden sensor check list (custom scrollable checklist) ───────────────────

public sealed class CheckList : Control, IWheelScrollable
{
    private readonly List<(string text, bool on)> _rows = new();
    private Pal _pal;
    private int _scroll, _hover = -1;
    private const int RowH = 28, PadY = 4, Box = 16;
    private bool _update, _drag;
    private int _dragOffset;

    /// <summary>Raised with (rowIndex, newChecked).</summary>
    public event Action<int, bool> ItemToggled;

    public CheckList(Pal pal, int width, int height)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        _pal = pal;
        Width = Math.Max(120, width);
        Height = height;
        Font = UiFonts.Get(12f);
        BackColor = Theme.Over(pal.InputBg(), pal.Card);
        TabStop = true;
    }

    public int Count => _rows.Count;
    public int MaxScroll => Math.Max(0, _rows.Count * RowH + PadY * 2 - Height);
    private RectangleF TrackRect() => new(Width - 12f, 6f, 6f, Math.Max(1f, Height - 12f));
    private RectangleF ThumbRect()
    {
        if (MaxScroll <= 0) return RectangleF.Empty;
        RectangleF t = TrackRect();
        float contentH = _rows.Count * RowH + PadY * 2f;
        float th = MathF.Max(28f, t.Height * Math.Clamp(Height / Math.Max(1f, contentH), 0.08f, 1f));
        float ty = t.Y + (t.Height - th) * (_scroll / (float)Math.Max(1, MaxScroll));
        return new RectangleF(t.X, ty, t.Width, th);
    }
    private void SetScrollFromMouse(int y)
    {
        RectangleF t = TrackRect();
        RectangleF th = ThumbRect();
        float span = MathF.Max(1f, t.Height - th.Height);
        float frac = Math.Clamp((y - _dragOffset - t.Y) / span, 0f, 1f);
        _scroll = (int)MathF.Round(frac * MaxScroll);
        Invalidate();
    }
    public bool HandleWheel(int delta)
    {
        if (MaxScroll <= 0 || delta == 0) return false;
        _scroll = Math.Clamp(_scroll - Math.Sign(delta) * RowH * 3, 0, MaxScroll);
        UpdateHover(PointToClient(Cursor.Position));
        Invalidate();
        return true;
    }
    public void BeginUpdate() { _update = true; }
    public void EndUpdate() { _update = false; Invalidate(); }
    public void Clear() { _rows.Clear(); _scroll = 0; Invalidate(); }
    public void Add(string text, bool on) { _rows.Add((text ?? "", on)); }
    public void SetCheckedAt(int i, bool on) { if (i >= 0 && i < _rows.Count) { _rows[i] = (_rows[i].text, on); Invalidate(); } }
    public void SetPal(Pal pal) { _pal = pal; BackColor = Theme.Over(pal.InputBg(), pal.Card); Invalidate(); }

    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.PageUp || keyData == Keys.PageDown || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Down) { _scroll = Math.Min(MaxScroll, _scroll + RowH); Invalidate(); }
        else if (e.KeyCode == Keys.Up) { _scroll = Math.Max(0, _scroll - RowH); Invalidate(); }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        HandleWheel(e.Delta);
    }

    private int IndexAt(int y)
    {
        int idx = (y - PadY + _scroll) / RowH;
        return idx >= 0 && idx < _rows.Count ? idx : -1;
    }

    private void UpdateHover(Point p)
    {
        int h = ClientRectangle.Contains(p) ? IndexAt(p.Y) : -1;
        if (h != _hover) { _hover = h; Invalidate(); }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag) { SetScrollFromMouse(e.Y); return; }
        UpdateHover(e.Location);
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_hover != -1) { _hover = -1; Invalidate(); } }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left && MaxScroll > 0 && e.X >= Width - 16)
        {
            RectangleF th = ThumbRect();
            _drag = true;
            _dragOffset = th.Contains(e.Location) ? (int)(e.Y - th.Y) : (int)(th.Height / 2f);
            if (!th.Contains(e.Location)) SetScrollFromMouse(e.Y);
            Capture = true;
            Invalidate();
            return;
        }
        int idx = IndexAt(e.Y);
        if (idx < 0 || e.Button != MouseButtons.Left) return;
        bool on = !_rows[idx].on;
        _rows[idx] = (_rows[idx].text, on);
        Invalidate();
        ItemToggled?.Invoke(idx, on);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag) { _drag = false; Capture = false; Invalidate(); }
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); _scroll = Math.Clamp(_scroll, 0, MaxScroll); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Pal p = _pal;
        g.Clear(UiPaint.ParentBg(this, p));
        var outer = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        Color fill = Theme.Over(p.InputBg(), p.Card);
        UiPaint.FillRound(g, outer, 10f, fill);
        if (_rows.Count == 0)
        {
            UiPaint.Text(g, new RectangleF(0, 0, Width, Height), Loc.T("No sensors yet"), Font, p.Muted, StringAlignment.Center);
            UiPaint.StrokeRound(g, outer, 10f, p.InputBorder(), 1f);
            return;
        }
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);
        var state = g.Save();
        try
        {
            using var clip = new GraphicsPath();
            clip.AddRectangle(new RectangleF(2, 2, Width - 4, Height - 4));
            g.SetClip(clip, CombineMode.Intersect);
            for (int i = 0; i < _rows.Count; i++)
            {
                int y = PadY + i * RowH - _scroll;
                if (y + RowH < 2 || y > Height - 2) continue;
                if (i == _hover)
                {
                    UiPaint.FillRound(g, new RectangleF(4, y + 1, Width - 8 - (MaxScroll > 0 ? 8 : 0), RowH - 2), 7f, Theme.Mix(fill, p.Text, 0.06f));
                }
                var box = new RectangleF(11, y + (RowH - Box) / 2f, Box, Box);
                UiPaint.CheckMark(g, box, _rows[i].on, p, p.Accent, Theme.Mix(p.InputBorder(), p.Accent, i == _hover ? 0.5f : 0f));
                UiPaint.Text(g, new RectangleF(36, y, Width - 36 - (MaxScroll > 0 ? 14 : 8), RowH), _rows[i].text, Font, _rows[i].on ? p.Text : p.Muted, StringAlignment.Near);
            }
            if (MaxScroll > 0)
            {
                RectangleF tr = TrackRect();
                RectangleF th = ThumbRect();
                UiPaint.FillRound(g, tr, tr.Width / 2f, Theme.Alpha(p.Muted, 0.14f));
                UiPaint.FillRound(g, th, th.Width / 2f, Theme.Alpha(_drag ? p.Accent : p.Muted, _drag ? 0.85f : 0.55f));
            }
        }
        finally { g.Restore(state); }
        UiPaint.StrokeRound(g, outer, 10f, Focused ? Theme.Mix(p.InputBorder(), p.Accent, 0.6f) : p.InputBorder(), 1f);
    }
}


// ── Theme preview (mini dashboard mockup for the selected theme preset) ──────

public sealed class ThemePreview : Control
{
    private Pal _pal;
    private Color _bg, _card, _cardSub, _accent, _text, _muted, _border;
    private bool _glass;

    public ThemePreview(Preset preset, LayoutModel layout, int? pid, Pal pal)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        _pal = pal;
        Width = 600;
        Height = 150;
        BackColor = Color.Transparent;
        Update(preset, layout, pid);
    }

    public void SetPal(Pal pal) { _pal = pal; Invalidate(); }

    public void Update(Preset preset, LayoutModel layout, int? pid)
    {
        string[] c;
        if (preset != null)
        {
            c = Model.PresetColors(preset);
            string key = preset.Key ?? "";
            string nm = preset.Name ?? "";
            _glass = key.StartsWith("glass", StringComparison.OrdinalIgnoreCase) || nm.Contains("Glass", StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            string[] def = Model.PresetColors(Model.PRESETS[0]);
            c = new string[Model.THEME_KEYS.Length];
            for (int i = 0; i < c.Length; i++) c[i] = layout.ThemeColor(pid, Model.THEME_KEYS[i], def[i]);
            string cs = layout.GetCardStyle(pid) ?? "";
            _glass = cs == "glass" || cs == "liquid";
        }
        _bg = Theme.ParseHex(c[0], Color.Black);
        _card = Theme.ParseHex(c[1], Color.FromArgb(18, 18, 18));
        _cardSub = Theme.ParseHex(c[2], Color.FromArgb(26, 26, 26));
        _accent = Theme.ParseHex(c[3], Color.FromArgb(56, 189, 248));
        _text = Theme.ParseHex(c[4], Color.White);
        _muted = Theme.ParseHex(c[5], Color.Gray);
        _border = Theme.ParseHex(c[6], Color.FromArgb(60, 60, 60));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiPaint.ParentBg(this, _pal));
        if (Width < 40 || Height < 40) return;
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var path = DashCanvas.RoundPath(r, 12f);
        var state = g.Save();
        try
        {
            g.SetClip(path, CombineMode.Intersect);
            using (var lg = new LinearGradientBrush(new RectangleF(0, 0, Width, Height), _bg, Theme.Mix(_bg, _accent, _glass ? 0.30f : 0.10f), 35f))
                g.FillRectangle(lg, 0, 0, Width, Height);
            if (_glass)
            {
                using var glow = new SolidBrush(Theme.Alpha(_accent, 0.16f));
                g.FillEllipse(glow, Width * 0.52f, -Height * 0.55f, Width * 0.72f, Height * 1.7f);
            }
            Font fTitle = GoogleFonts.CreateFont("Inter", 12f, true);
            Font fClock = GoogleFonts.CreateFont("Inter", 10.5f, false);
            Font fSmall = GoogleFonts.CreateFont("Inter", 8.5f, true);
            Font fBig = GoogleFonts.CreateFont("Inter", 22f, true);
            Font fGauge = GoogleFonts.CreateFont("Inter", 15f, true);
            UiPaint.Text(g, new RectangleF(14, 7, Width * 0.6f, 20), "Hardware Monitor", fTitle, _text);
            UiPaint.Text(g, new RectangleF(Width - 84, 7, 70, 20), "14:05", fClock, _muted, StringAlignment.Far);
            float top = 34f, bottom = Height - 12f;
            float cw = (Width - 28f - 10f) * 0.56f;
            float ch = bottom - top;
            var c1 = new RectangleF(14f, top, cw, ch);
            var c2 = new RectangleF(14f + cw + 10f, top, Width - 28f - cw - 10f, ch);
            Color cardFill = _glass ? Theme.Alpha(_card, 215) : _card;
            UiPaint.FillRound(g, c1, 9f, cardFill);
            UiPaint.StrokeRound(g, c1, 9f, Theme.Alpha(_border, 0.9f), 1f);
            UiPaint.FillRound(g, c2, 9f, cardFill);
            UiPaint.StrokeRound(g, c2, 9f, Theme.Alpha(_border, 0.9f), 1f);
            UiPaint.Text(g, new RectangleF(c1.X + 10, c1.Y + 5, c1.Width - 20, 15), Loc.T("CPU TEMPERATURE"), fSmall, _muted);
            UiPaint.Text(g, new RectangleF(c1.X + 10, c1.Y + 19, c1.Width - 20, 28), "54°C", fBig, _accent);
            float gx = c1.X + 10, gy = c1.Y + 52, gw = c1.Width - 20, gh = c1.Height - 62;
            if (gh > 10)
            {
                var pts = new[]
                {
                    new PointF(gx, gy + gh * 0.72f), new PointF(gx + gw * 0.18f, gy + gh * 0.34f),
                    new PointF(gx + gw * 0.36f, gy + gh * 0.56f), new PointF(gx + gw * 0.55f, gy + gh * 0.20f),
                    new PointF(gx + gw * 0.74f, gy + gh * 0.46f), new PointF(gx + gw, gy + gh * 0.14f),
                };
                using var fp = new GraphicsPath();
                fp.AddLines(pts);
                fp.AddLine(pts[pts.Length - 1].X, gy + gh, pts[0].X, gy + gh);
                fp.CloseFigure();
                using var fb = new SolidBrush(Theme.Alpha(_accent, 0.18f));
                g.FillPath(fb, fp);
                using var pen = new Pen(_accent, 2f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLines(pen, pts);
            }
            float cx = c2.X + c2.Width / 2f, cy = c2.Y + c2.Height * 0.50f;
            float rad = MathF.Min(c2.Width, c2.Height) * 0.27f;
            using (var track = new Pen(Theme.Alpha(_muted, 0.25f), 6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(track, cx - rad, cy - rad, rad * 2, rad * 2, 135f, 270f);
            using (var arc = new Pen(_accent, 6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(arc, cx - rad, cy - rad, rad * 2, rad * 2, 135f, 190f);
            UiPaint.Text(g, new RectangleF(c2.X, cy - 12, c2.Width, 24), "68%", fGauge, _text, StringAlignment.Center);
            UiPaint.Text(g, new RectangleF(c2.X, c2.Y + 5, c2.Width, 15), Loc.T("GPU LOAD"), fSmall, _muted, StringAlignment.Center);
            float barY = c2.Y + c2.Height - 22f;
            for (int i = 0; i < 3; i++)
            {
                float bx = c2.X + 10 + i * ((c2.Width - 20) / 3f);
                float bw = (c2.Width - 20) / 3f - 6f;
                UiPaint.FillRound(g, new RectangleF(bx, barY, MathF.Max(4, bw), 5f), 2.5f, Theme.Alpha(_muted, 0.25f));
                UiPaint.FillRound(g, new RectangleF(bx, barY, MathF.Max(4, bw) * (0.45f + i * 0.2f), 5f), 2.5f, _accent);
            }
        }
        finally { g.Restore(state); }
        UiPaint.StrokeRound(g, r, 12f, Theme.Alpha(_border, 0.9f), 1f);
    }
}

// ── Font preview (sample text in the selected Google font) ───────────────────

public sealed class FontPreview : Control
{
    private string _family;
    private Pal _pal;

    public FontPreview(string family, Pal pal)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        _family = family ?? "Inter";
        _pal = pal;
        Width = 500;
        Height = 96;
        BackColor = Color.Transparent;
    }

    public void SetFamily(string family)
    {
        string f = string.IsNullOrEmpty(family) ? "Inter" : family;
        if (f == _family) return;
        _family = f;
        Invalidate();
    }
    public void SetPal(Pal pal) { _pal = pal; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiPaint.ParentBg(this, _pal));
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        UiPaint.FillRound(g, r, 10f, Theme.Over(_pal.InputBg(), _pal.Card));
        UiPaint.StrokeRound(g, r, 10f, _pal.InputBorder(), 1f);
        Font big = GoogleFonts.CreateFont(_family, 30f, true);
        Font mid = GoogleFonts.CreateFont(_family, 15f, false);
        Font small = GoogleFonts.CreateFont(_family, 12f, false);
        UiPaint.Text(g, new RectangleF(14, 6, Width - 28, 40), "Aa 0123456789", big, _pal.Text);
        UiPaint.Text(g, new RectangleF(14, 46, Width - 28, 24), "CPU 54°C · GPU 68% · 1920×1080 · Fan 1200 RPM", mid, _pal.Text);
        UiPaint.Text(g, new RectangleF(14, 70, Width - 28, 20), "The quick brown fox jumps over the lazy dog", small, _pal.Muted);
    }
}

// ── Vertical scroll bar (themed, used by the card editor) ────────────────────

public sealed class UiScrollBar : Control, IWheelScrollable
{
    private Pal _pal;
    private int _value, _max, _large = 1;
    private bool _drag, _hover;
    private int _dragOffset;

    public event EventHandler ValueChanged;

    public UiScrollBar(Pal pal)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        _pal = pal;
        Width = 14;
        TabStop = false;
        BackColor = Color.Transparent;
    }

    public int Value
    {
        get => _value;
        set
        {
            int v = Math.Clamp(value, 0, MaxValue);
            if (v == _value) return;
            _value = v;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public int MaxValue => Math.Max(0, _max - _large);

    public void Configure(int contentHeight, int viewportHeight)
    {
        _max = Math.Max(0, contentHeight);
        _large = Math.Max(1, viewportHeight);
        _value = Math.Clamp(_value, 0, MaxValue);
        Invalidate();
    }

    public void SetPal(Pal pal) { _pal = pal; Invalidate(); }

    private RectangleF Track() => new(4f, 4f, Math.Max(2f, Width - 8f), Math.Max(1f, Height - 8f));

    private RectangleF Thumb()
    {
        RectangleF t = Track();
        int mv = MaxValue;
        if (mv <= 0) return RectangleF.Empty;
        float th = MathF.Max(28f, t.Height * Math.Clamp(_large / (float)Math.Max(1, _max), 0.05f, 1f));
        float ty = t.Y + (t.Height - th) * (_value / (float)mv);
        return new RectangleF(t.X, ty, t.Width, th);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiPaint.ParentBg(this, _pal));
        if (MaxValue <= 0) return;
        RectangleF t = Track();
        RectangleF th = Thumb();
        UiPaint.FillRound(g, t, t.Width / 2f, Theme.Alpha(_pal.Muted, 0.14f));
        UiPaint.FillRound(g, th, th.Width / 2f, Theme.Alpha(_drag || _hover ? _pal.Accent : _pal.Muted, _drag || _hover ? 0.85f : 0.55f));
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || MaxValue <= 0) return;
        RectangleF th = Thumb();
        if (th.Contains(e.Location)) { _drag = true; _dragOffset = (int)(e.Y - th.Y); }
        else { _drag = true; _dragOffset = (int)(th.Height / 2f); SetFromMouse(e.Y); }
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag) SetFromMouse(e.Y);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag) { _drag = false; Capture = false; Invalidate(); }
    }

    private void SetFromMouse(int y)
    {
        RectangleF t = Track();
        RectangleF th = Thumb();
        float span = MathF.Max(1f, t.Height - th.Height);
        float frac = Math.Clamp((y - _dragOffset - t.Y) / span, 0f, 1f);
        Value = (int)MathF.Round(frac * MaxValue);
    }

    public bool HandleWheel(int delta)
    {
        if (MaxValue <= 0 || delta == 0) return false;
        Value -= Math.Sign(delta) * Math.Max(48, _large / 4);
        return true;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        HandleWheel(e.Delta);
    }
}

/// <summary>Small live preview of the header clock, weather and battery styles in Settings.</summary>
public sealed class HeaderStylePreview : Control
{
    public LayoutModel Layout = Model.Defaults();
    public Pal Palette = Theme.BuildPalette(Model.Defaults(), null, false);
    public DashSnapshot Sensors;
    public int BatteryLevel = 82;
    public bool BatteryCharging = false;
    private readonly System.Windows.Forms.Timer _timer;

    public HeaderStylePreview()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Height = 88;
        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => Invalidate();
        _timer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Palette.Card);
        using var ctx = new DashCanvas(g, new PointF(0, 0), 1f, 1f, Layout.GetFontFamily(null));
        var bg = ctx.VR(0, 0, Width, Height);
        ctx.FillRound(bg, 10f, Palette.Bg);
        ctx.StrokeRound(bg, 10f, Theme.Alpha(Palette.Border, 0.9f), 1f);
        var (timeTxt, dateTxt) = ThemeExtra.ClockParts(Layout);
        WeatherData w = Sensors != null && Sensors.Weather != null && Sensors.Weather.Valid
            ? Sensors.Weather
            : new WeatherData { Valid = true, Temp = 21, Code = 2, Day = true, City = "Helsinki" };
        string game = Sensors != null && !string.IsNullOrEmpty(Sensors.Game) ? Sensors.Game : "Demo Game";
        LayoutModel drawLayout = Layout;
        float need = HeaderDraw.MeasureTopBar(ctx, Layout, timeTxt, dateTxt, w, game, "Demo", BatteryLevel);
        if (need > Width + 1f)
        {
            drawLayout = Layout.CloneShallow();
            for (int pass = 0; pass < 5 && need > Width + 1f; pass++)
            {
                float f = Math.Clamp(Width / need, 0.5f, 1f);
                drawLayout.TopBarClockScale = Math.Max(70, (int)MathF.Round(drawLayout.TopBarClockScale * f));
                drawLayout.TopBarWeatherScale = Math.Max(70, (int)MathF.Round(drawLayout.TopBarWeatherScale * f));
                drawLayout.TopBarBatteryScale = Math.Max(70, (int)MathF.Round(drawLayout.TopBarBatteryScale * f));
                drawLayout.TopBarGap = Math.Max(4, (int)MathF.Round(drawLayout.TopBarGap * f));
                drawLayout.TopBarBrandSize = Math.Max(10, (int)MathF.Round(drawLayout.TopBarBrandSize * f));
                drawLayout.TopBarPadding = Math.Max(8, (int)MathF.Round(drawLayout.TopBarPadding * f));
                need = HeaderDraw.MeasureTopBar(ctx, drawLayout, timeTxt, dateTxt, w, game, "Demo", BatteryLevel);
            }
        }
        HeaderDraw.DrawTopBar(ctx, Palette, drawLayout, Width, false, timeTxt, dateTxt, w, game, "Demo", BatteryLevel, BatteryCharging);
    }
}
