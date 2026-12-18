// Custom owner-drawn UI controls: rounded buttons, dropdowns, check toggles, inputs, number boxes,
// color chips, theme swatches and the hidden-sensor checklist. One visual language on every theme.

using System.Globalization;
using System.Drawing.Drawing2D;

namespace HardwareMonitor;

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

internal sealed class MenuListControl : Control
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

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Back);
        if (Items.Length == 0) return;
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
            var tr = new RectangleF(row.X + 12, row.Y, row.Width - 40, row.Height);
            UiPaint.Text(g, tr, Items[i], Font, sel ? Pal.Text : Pal.Text);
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
            float trackH = Height - 16f;
            float thumbH = MathF.Max(24f, trackH * Height / (Items.Length * RowH + 8f));
            float thumbY = 8f + (trackH - thumbH) * (Scroll / (float)Math.Max(1, MaxScroll));
            UiPaint.FillRound(g, new RectangleF(Width - 7, thumbY, 3.5f, thumbH), 1.75f, Theme.Alpha(Pal.Muted, 0.55f));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = (e.Y - 4 + Scroll) / RowH;
        int h = idx >= 0 && idx < Items.Length ? idx : -1;
        if (h != Hover) { Hover = h; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (Hover != -1) { Hover = -1; Invalidate(); } }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        int idx = (e.Y - 4 + Scroll) / RowH;
        if (e.Button == MouseButtons.Left && idx >= 0 && idx < Items.Length) Pick?.Invoke(idx);
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Scroll = Math.Clamp(Scroll - Math.Sign(e.Delta) * RowH * 2, 0, MaxScroll);
        Invalidate();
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
    private void EnsureVisible()
    {
        int top = 4 + Selected * RowH;
        if (top - Scroll < 4) Scroll = Math.Max(0, top - 4);
        else if (top + RowH - Scroll > Height - 4) Scroll = Math.Min(MaxScroll, top + RowH - Height + 4);
    }
}

internal static class UiPopupList
{
    /// <summary>Shows a custom drop-down list under screenAnchor. Closes on outside click, Esc or pick.</summary>
    public static Form Show(Control owner, Rectangle screenAnchor, string[] items, int selected, Pal pal, Action<int> onPick, Action onClose = null)
    {
        if (items == null || items.Length == 0) return null;
        int width = Math.Max(screenAnchor.Width, 120);
        int listH = Math.Min(items.Length * MenuListControl.RowH + 8, 330);
        Color back = pal.Card;
        var popup = new PopupForm
        {
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            BackColor = back,
            AutoScaleMode = AutoScaleMode.None,
            Padding = new Padding(1),
            Width = width + 2,
            Height = listH + 2,
        };
        var list = new MenuListControl(pal, back)
        {
            Items = items, Selected = Math.Clamp(selected, 0, items.Length - 1), Dock = DockStyle.Fill,
        };
        list.Pick = i =>
        {
            try { popup.Close(); } catch { }
            onPick?.Invoke(i);
        };
        list.Cancel = () => { try { popup.Close(); } catch { } };
        popup.Controls.Add(list);
        popup.Paint += (_, e) =>
        {
            using var pen = new Pen(pal.SoftChipBorder(), 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, popup.Width - 1, popup.Height - 1);
        };
        popup.Deactivate += (_, _) => { try { popup.Close(); } catch { } };
        popup.FormClosed += (_, _) => { try { onClose?.Invoke(); } catch { } };
        // Position below the anchor, inside the working area of the screen.
        Rectangle wa = Screen.FromControl(owner).WorkingArea;
        int x = Math.Clamp(screenAnchor.Left, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - popup.Width - 4));
        int y = screenAnchor.Bottom + 4;
        if (y + popup.Height > wa.Bottom - 4) y = Math.Max(wa.Top + 4, screenAnchor.Top - popup.Height - 4);
        popup.Location = new Point(x, y);
        Form ownerForm = owner.FindForm();
        if (ownerForm != null) popup.Show(ownerForm);
        else popup.Show();
        popup.Activate();
        list.Focus();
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
        });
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

public sealed class NumberBox : Control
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
        _edit.MouseWheel += (_, e) => Step(Math.Sign(e.Delta));
        _edit.Enter += (_, _) => HandleInvalidate();
        _edit.Leave += (_, _) => HandleInvalidate();
        Controls.Add(_edit);
        LayoutEdit();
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
    private readonly int? _pid;
    private readonly Pal _pal;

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

public sealed class CheckList : Control
{
    private readonly List<(string text, bool on)> _rows = new();
    private Pal _pal;
    private int _scroll, _hover = -1;
    private const int RowH = 28, PadY = 4, Box = 16;
    private bool _update;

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
    public void BeginUpdate() { _update = true; }
    public void EndUpdate() { _update = false; Invalidate(); }
    public void Clear() { _rows.Clear(); _scroll = 0; Invalidate(); }
    public void Add(string text, bool on) { _rows.Add((text ?? "", on)); }
    public void SetCheckedAt(int i, bool on) { if (i >= 0 && i < _rows.Count) { _rows[i] = (_rows[i].text, on); Invalidate(); } }
    public void SetPal(Pal pal) { _pal = pal; Invalidate(); }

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
        int step = Math.Max(RowH, RowH * 3);
        _scroll = Math.Clamp(_scroll - Math.Sign(e.Delta) * step, 0, MaxScroll);
        UpdateHover(PointToClient(Cursor.Position));
        Invalidate();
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

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); UpdateHover(e.Location); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_hover != -1) { _hover = -1; Invalidate(); } }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        int idx = IndexAt(e.Y);
        if (idx < 0 || e.Button != MouseButtons.Left) return;
        bool on = !_rows[idx].on;
        _rows[idx] = (_rows[idx].text, on);
        Invalidate();
        ItemToggled?.Invoke(idx, on);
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
            UiPaint.Text(g, new RectangleF(0, 0, Width, Height), "No sensors yet", Font, p.Muted, StringAlignment.Center);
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
                float trackH = Height - 16f;
                float thumbH = MathF.Max(28f, trackH * Height / Math.Max(1f, _rows.Count * RowH + PadY * 2f));
                float thumbY = 8f + (trackH - thumbH) * (_scroll / (float)Math.Max(1, MaxScroll));
                UiPaint.FillRound(g, new RectangleF(Width - 8, thumbY, 4, thumbH), 2f, Theme.Alpha(p.Muted, 0.55f));
            }
        }
        finally { g.Restore(state); }
        UiPaint.StrokeRound(g, outer, 10f, Focused ? Theme.Mix(p.InputBorder(), p.Accent, 0.6f) : p.InputBorder(), 1f);
    }
}
