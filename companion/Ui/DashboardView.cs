// Dashboard preview control: paints the live dashboard and handles card/page interactions.

using System.Drawing.Drawing2D;

namespace HardwareMonitor;

public sealed class DashboardView : Control
{
    public LayoutModel Layout = Model.Defaults();
    public DashSnapshot Sensors = new();
    public DataCache Data = new();
    public string PreviewPid = "auto";
    public string PreviewPageId = "";
    public Image Wallpaper;
    public bool MaterialDark;

    public event Action<string> CardEditRequested;
    public event Action OpenSettingsRequested;
    public event Action<string> ToggleMinMax;
    public event Action<string, int, int> ReorderCard;
    public event Action<string> RemoveCard;
    public event Action LayoutEdited;
    public event Action PreviewChanged;

    private sealed class CardHit
    {
        public string CardId = "";
        public RectangleF Rect;
        public int CardIndex;
        public List<MetricHit> Hits = new();
    }

    private readonly List<CardHit> _cards = new();
    private readonly Dictionary<string, RectangleF> _pageChips = new();
    private RectangleF _canvasRect, _emptyButton;
    private int _hover = -1;
    private bool _hoverEdit;
    private RectangleF _editChipRect;
    private string _selectedCard = "";
    private Bitmap _bgBmp;
    private string _bgKey = "";

    protected override void Dispose(bool disposing)
    {
        if (disposing) { try { _bgBmp?.Dispose(); } catch { } _bgBmp = null; }
        base.Dispose(disposing);
    }

    /// <summary>Paints the background once into a cached bitmap; gradients and the wallpaper photo
    /// are then blitted, which cuts paint time a lot on animated dashboards.</summary>
    private void PaintBgCached(Graphics g, RectangleF rect, string style, Pal pal, float fontScale)
    {
        int w = Math.Max(1, (int)MathF.Round(rect.Width)), h = Math.Max(1, (int)MathF.Round(rect.Height));
        string key = $"{w}x{h}|{style}|{pal.Bg.ToArgb()}|{pal.Accent.ToArgb()}|{pal.Light}|{(Wallpaper == null ? 0 : Wallpaper.GetHashCode())}";
        if (_bgBmp == null || _bgBmp.Width != w || _bgBmp.Height != h || _bgKey != key)
        {
            try { _bgBmp?.Dispose(); } catch { }
            _bgBmp = null;
            var bmp = new Bitmap(w, h);
            using (Graphics bg = Graphics.FromImage(bmp))
            using (var ctx = new DashCanvas(bg, new PointF(0, 0), 1f, fontScale, "sans-serif"))
                ctx.PaintBg(new RectangleF(0, 0, w, h), style, pal, Wallpaper);
            _bgBmp = bmp;
            _bgKey = key;
        }
        g.DrawImage(_bgBmp, new RectangleF(rect.X, rect.Y, w, h), new RectangleF(0, 0, w, h), GraphicsUnit.Pixel);
    }

    public DashboardView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.FromArgb(8, 14, 26);
    }

    public int? Pid()
    {
        if (PreviewPid == "") return null;
        if (PreviewPid == "auto")
        {
            Profile m = Layout.MatchProfile(Sensors != null ? Sensors.Game : "");
            if (m == null) return null;
            return Layout.ProfileIndex(m.Id);
        }
        return Layout.ProfileIndex(PreviewPid);
    }

    public string CurrentPageId(int? pid)
    {
        List<PageDef> pages = Layout.PagesOf(pid);
        if (pages.Count == 0) return "";
        if (!string.IsNullOrEmpty(PreviewPageId) && pages.Any(p => p.Id == PreviewPageId)) return PreviewPageId;
        string def = Layout.GetDefaultPageId(pid);
        if (!string.IsNullOrEmpty(def) && pages.Any(p => p.Id == def)) return def;
        return pages[0].Id;
    }

    public void ResetPreview()
    {
        PreviewPageId = "";
        _selectedCard = "";
    }

    private static Color Mix(Color a, Color b, float t) => Theme.Mix(a, b, t);

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        _cards.Clear();
        _pageChips.Clear();
        _canvasRect = RectangleF.Empty;
        _emptyButton = RectangleF.Empty;
        if (Layout == null || Width < 50 || Height < 50)
        {
            using var b = new SolidBrush(Color.FromArgb(8, 14, 26));
            g.FillRectangle(b, ClientRectangle);
            return;
        }
        int? pid = Pid();
        Pal pal = Theme.BuildPalette(Layout, pid, MaterialDark);
        float fontScale = Math.Clamp(Layout.GetSettingsFontSize(pid) / 100f, 0.5f, 2.0f);
        string bgStyle = Layout.GetBgStyle(pid);
        var area = new RectangleF(0, 0, Width, Height);

        float vw = Math.Max(Layout.Width, 640);
        float vh = Math.Max(Layout.Height, 400);
        float s = MathF.Min(area.Width / vw, area.Height / vh);
        var origin = new PointF(area.X + (area.Width - vw * s) / 2f, area.Y + (area.Height - vh * s) / 2f);
        _canvasRect = new RectangleF(origin.X, origin.Y, vw * s, vh * s);

        using var ctx = new DashCanvas(g, origin, s, fontScale, Layout.GetFontFamily(pid));
        PaintBgCached(g, area, bgStyle, pal, fontScale);

        bool strokeOn = pal.Transparency >= 50;
        Color strokeCol = strokeOn ? (pal.Light ? Color.White : Color.Black) : Color.Empty;

        // ── Header / top bar ────────────────────────────────────────────────
        var (timeTxt, dateTxt) = ThemeExtra.ClockParts(Layout);
        string profileName = pid.HasValue && pid.Value >= 0 && pid.Value < Layout.Profiles.Count ? Layout.Profiles[pid.Value].Name : "";
        HeaderDraw.DrawTopBar(ctx, pal, Layout, vw, strokeOn, timeTxt, dateTxt,
            Sensors != null ? Sensors.Weather : null, Sensors != null ? Sensors.Game : "", profileName);

        // ── Cards ───────────────────────────────────────────────────────────
        List<PageDef> pages = Layout.PagesOf(pid);
        string pageId = CurrentPageId(pid);
        List<int> cardIdx = Layout.CardsForPage(pid, pageId);
        float pageBarH = pages.Count > 1 ? 42f : 0f;
        float topBarH = Layout.TopBarHeight;
        var cardsArea = ctx.VR(0, topBarH, vw, vh - topBarH - pageBarH);
        bool empty = cardIdx.Count == 0;

        if (!empty)
        {
            const int COLS = 12;
            const int PAD = 12;
            const int GAP = 10;
            // One 12-bit mask per grid row (no big bool[,] allocation on every paint).
            var occ = new int[1025];
            var slots = new List<(int r, int c, int cs, int rs)>();
            int cursorRow = 0, cursorCol = 0;
            foreach (int ci in cardIdx)
            {
                CardSpec card = Layout.CardsOf(pid)[ci];
                int cs = Math.Clamp(card.ColSpan, 1, 12);
                int rs = Math.Clamp(card.RowSpan, 1, 1024);
                int r = cursorRow, c = cursorCol;
                while (true)
                {
                    if (c + cs > COLS) { r++; c = 0; continue; }
                    if (r + rs > 1024) { r = Math.Max(0, 1024 - rs); c = 0; break; }
                    int mask = ((1 << cs) - 1) << c;
                    bool fits = true;
                    for (int rr = r; rr < r + rs && fits; rr++)
                        if ((occ[rr] & mask) != 0) fits = false;
                    if (fits) break;
                    c++;
                }
                int placed = ((1 << cs) - 1) << c;
                for (int rr = r; rr < Math.Min(r + rs, 1024); rr++) occ[rr] |= placed;
                slots.Add((r, c, cs, rs));
                cursorRow = r; cursorCol = c + cs;
                if (cursorCol >= COLS) { cursorRow++; cursorCol = 0; }
            }
            int totalRows = Math.Max(1, slots.Max(sl => sl.r + sl.rs));
            float usableW = MathF.Max(vw - PAD * 2f, 20f);
            float usableH = MathF.Max(vh - topBarH - pageBarH - PAD * 2f, 20f);
            float colW = MathF.Max((usableW - GAP * (COLS - 1f)) / COLS, 1f);
            float rowH = MathF.Max((usableH - GAP * (totalRows - 1f)) / totalRows, 1f);
            for (int k = 0; k < cardIdx.Count; k++)
            {
                int ci = cardIdx[k];
                var (r, c, cs, rs) = slots[k];
                float x = PAD + c * (colW + GAP);
                float y = topBarH + PAD + r * (rowH + GAP);
                float w = cs * colW + (cs - 1f) * GAP;
                float h = rs * rowH + (rs - 1f) * GAP;
                RectangleF rect = ctx.VR(x, y, w, h);
                CardSpec card = Layout.CardsOf(pid)[ci];
                var hits = new List<MetricHit>();
                using (var canvasCard = new DashCanvas(g, rect.Location, s, fontScale, Layout.GetFontFamily(pid)))
                {
                    var renderer = new CardRenderer(canvasCard, pal, Layout, Sensors ?? new DashSnapshot(), Data, false, rect);
                    renderer.DrawCard(rect, card, false, hits);
                }
                _cards.Add(new CardHit { CardId = card.Id, Rect = rect, CardIndex = ci, Hits = hits });
            }
        }

        // ── Page bar ────────────────────────────────────────────────────────
        if (pages.Count > 1)
        {
            float barH = 42f;
            RectangleF bar = ctx.VR(0, vh - barH, vw, barH);
            ctx.GradientV(bar, Theme.Alpha(pal.Bg, 0f), Theme.Alpha(pal.Bg, 0.72f), Theme.Alpha(pal.Bg, 0.90f));
            float x = 12f;
            foreach (PageDef pg in pages)
            {
                string name = DashCanvas.CleanText(pg.Name);
                float tw = ctx.VWidth(name, true, 12f) + 28f;
                RectangleF r = ctx.VR(x, vh - barH + 4f, tw, 32f);
                _pageChips[pg.Id] = r;
                bool active = pg.Id == pageId;
                Color bg = active ? pal.Accent : Mix(pal.Card, pal.Text, 0.06f);
                Color bd = active ? pal.Accent : Mix(pal.Card, pal.Text, 0.14f);
                ctx.FillRound(r, pal.ButtonRadius() * s, bg);
                ctx.StrokeRound(r, pal.ButtonRadius() * s, bd, 1f);
                ctx.Text(r, "center", name, 12f, true, active ? pal.OnAccent : pal.Text);
                x += tw + 6f;
            }
        }

        // ── Empty state ─────────────────────────────────────────────────────
        if (empty)
        {
            float cx = origin.X + vw * 0.5f * s;
            float cy = cardsArea.Y + cardsArea.Height / 2f - 14f * s;
            ctx.Text(new RectangleF(cx - 80 * s, cy - 118 * s, 160 * s, 64 * s), "center", "▦", 46f, true, pal.Accent, strokeOn);
            bool multi = pages.Count > 1;
            ctx.Text(new RectangleF(cx - 280 * s, cy - 44 * s, 560 * s, 32 * s), "center", Loc.T(multi ? "No cards on this page" : "No cards yet"), 19f, true, pal.Text, strokeOn);
            string hint = Loc.T("Add a card in Settings to show your sensors here.");
            ctx.Text(new RectangleF(cx - 320 * s, cy + 2 * s, 640 * s, 26 * s), "center", hint, 13f, false, pal.Muted, strokeOn);
            if (!Layout.KioskMode)
            {
                var br = new RectangleF(cx - 90 * s, cy + 44 * s, 180 * s, 42 * s);
                _emptyButton = br;
                ctx.FillRound(br, 12f * s, pal.Accent);
                ctx.Text(br, "center", Loc.T("Open Settings"), 12.5f, true, pal.OnAccent);
            }
        }

        // ── Hover highlight + edit chip ────────────────────────────────────
        int hoverIdx = _hover;
        if (hoverIdx >= 0 && hoverIdx < _cards.Count)
        {
            CardHit ch = _cards[hoverIdx];
            Color hb = pal.Hud ? Theme.Alpha(pal.Accent, 0.70f) : pal.Accent;
            ctx.StrokeRound(ch.Rect, pal.CardRadius() * s, hb, MathF.Max(2f, 2f * s));
            _editChipRect = new RectangleF(ch.Rect.Right - 74f, ch.Rect.Top + 10f, 64f, 26f);
            Color selBg = Theme.Over(pal.Accent, pal.Card);
            Color cbg = _hoverEdit ? Mix(selBg, Color.White, 0.14f) : selBg;
            ctx.FillRound(_editChipRect, 8f, cbg);
            ctx.Text(_editChipRect, "center", Loc.T("Edit"), 12f, true, Color.White);
        }
        else
        {
            _editChipRect = RectangleF.Empty;
        }
    }

    private int CardAt(Point p)
    {
        for (int i = 0; i < _cards.Count; i++)
            if (_cards[i].Rect.Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = CardAt(e.Location);
        bool edit = h >= 0 && _hover == h && _editChipRect.Contains(e.Location);
        if (h != _hover || edit != _hoverEdit)
        {
            _hover = h;
            _hoverEdit = edit;
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != -1 || _hoverEdit)
        {
            _hover = -1;
            _hoverEdit = false;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left)
        {
            foreach (var kv in _pageChips)
            {
                if (kv.Value.Contains(e.Location))
                {
                    PreviewPageId = kv.Key;
                    _selectedCard = "";
                    PreviewChanged?.Invoke();
                    Invalidate();
                    return;
                }
            }
            if (!_emptyButton.IsEmpty && _emptyButton.Contains(e.Location))
            {
                OpenSettingsRequested?.Invoke();
                return;
            }
            int hi = CardAt(e.Location);
            if (hi >= 0)
            {
                CardHit ch = _cards[hi];
                if (_hoverEdit && _editChipRect.Contains(e.Location))
                {
                    CardEditRequested?.Invoke(ch.CardId);
                    return;
                }
                foreach (MetricHit mh in ch.Hits)
                {
                    if (mh.Rect.Contains(e.Location))
                    {
                        ToggleMinMax?.Invoke(mh.SensorId);
                        LayoutEdited?.Invoke();
                        return;
                    }
                }
                if (e.Clicks >= 2)
                {
                    CardEditRequested?.Invoke(ch.CardId);
                    return;
                }
                _selectedCard = ch.CardId;
                return;
            }
        }
        else if (e.Button == MouseButtons.Right)
        {
            int hi = CardAt(e.Location);
            if (hi >= 0)
            {
                CardHit ch = _cards[hi];
                int? pid = Pid();
                string pageId = CurrentPageId(pid);
                List<int> pageCards = Layout.CardsForPage(pid, pageId);
                int pos = pageCards.IndexOf(ch.CardIndex);
                var menu = new ContextMenuStrip();
                menu.Items.Add(Loc.T("Edit card"), null, (_, _) => CardEditRequested?.Invoke(ch.CardId));
                if (pos > 0) menu.Items.Add(Loc.T("Move earlier"), null, (_, _) => ReorderCard?.Invoke(pageId, pos, pos - 1));
                if (pos >= 0 && pos + 1 < pageCards.Count) menu.Items.Add(Loc.T("Move later"), null, (_, _) => ReorderCard?.Invoke(pageId, pos, pos + 1));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(Loc.T("Remove card"), null, (_, _) => RemoveCard?.Invoke(ch.CardId));
                menu.Show(this, e.Location);
            }
        }
    }
}


/// <summary>Shared drawing for the dashboard top bar: background, brand, profile pill,
/// clock, weather, battery and game pill. Used by the live dashboard and the Settings preview.</summary>
public static class HeaderDraw
{
    public static void DrawTopBar(DashCanvas ctx, Pal pal, LayoutModel layout, float vw, bool strokeOn,
        string timeTxt, string dateTxt, WeatherData weather, string game, string profileName,
        int batteryLevel = -1, bool batteryCharging = false)
    {
        if (layout == null) return;
        float h = layout.TopBarHeight;
        float pad = layout.TopBarPadding;
        float cy = h / 2f;
        if (layout.TopBarBackground)
        {
            float a = Math.Clamp(layout.TopBarBackgroundAlpha, 0, 100) / 100f;
            ctx.FillRound(ctx.VR(0, 0, vw, h), 0f, Theme.Alpha(pal.Card, a));
            if (layout.TopBarBorder)
                ctx.FillRound(ctx.VR(0, h - 1f, vw, 1f), 0f, Theme.Alpha(pal.Border, 0.9f));
        }

        float leftCursor = pad;
        if (layout.TopBarShowBrand)
        {
            string brand = (layout.TopBarBrandText ?? "").Trim();
            if (brand.Length > 0)
            {
                float bs = Math.Clamp(layout.TopBarBrandSize, 10, 40);
                float barW = MathF.Max(3f, bs * 0.22f);
                float barH = bs * 1.35f;
                ctx.FillRound(ctx.VR(pad, cy - barH / 2f, barW, barH), barW / 2f, pal.Accent);
                float tx = pad + barW + 10f;
                if (layout.TopBarBrandAccent)
                {
                    int sp = brand.LastIndexOf(' ');
                    string first = sp > 0 ? brand.Substring(0, sp + 1) : brand;
                    string last = sp > 0 ? brand.Substring(sp + 1) : "";
                    float fw = ctx.VWidth(first, true, bs);
                    ctx.Text(ctx.VR(tx, cy - bs * 0.85f, fw + 6f, bs * 1.7f), "left", first, bs, true, pal.Text, strokeOn);
                    if (last.Length > 0)
                        ctx.Text(ctx.VR(tx + fw, cy - bs * 0.85f, 360f, bs * 1.7f), "left", last, bs, true, pal.Accent, strokeOn);
                    leftCursor = tx + fw + ctx.VWidth(last, true, bs) + 16f;
                }
                else
                {
                    float bw = ctx.VWidth(brand, true, bs);
                    ctx.Text(ctx.VR(tx, cy - bs * 0.85f, bw + 6f, bs * 1.7f), "left", brand, bs, true, pal.Text, strokeOn);
                    leftCursor = tx + bw + 16f;
                }
            }
        }
        if (layout.TopBarShowProfile && !string.IsNullOrWhiteSpace(profileName))
        {
            string prefix = layout.TopBarProfilePrefix ?? "";
            if (prefix == "Profile · ") prefix = Loc.T(prefix);
            string pn = prefix + profileName;
            float pSize = 11.5f;
            float pw = ctx.VWidth(pn, true, pSize) + 26f;
            var pr = ctx.VR(leftCursor, cy - 12f, pw, 24f);
            ctx.FillRound(pr, 12f * ctx.S, Theme.Alpha(pal.Accent, 0.16f));
            ctx.StrokeRound(pr, 12f * ctx.S, Theme.Alpha(pal.Accent, 0.42f), 1f);
            ctx.Text(pr, "center", pn, pSize, true, pal.Accent, strokeOn);
        }

        float rightEdge = vw - pad;
        if (layout.TopBarShowClock)
        {
            float clockLeft = DrawClock(ctx, pal, layout, vw, strokeOn, timeTxt, dateTxt);
            rightEdge = clockLeft - 18f;
        }
        float batteryLeft = DrawBattery(ctx, pal, layout, batteryLevel, batteryCharging, rightEdge, strokeOn);
        if (batteryLeft < rightEdge) rightEdge = batteryLeft - 14f;
        float weatherLeft = DrawWeather(ctx, pal, layout, weather, rightEdge, strokeOn);
        if (weatherLeft < rightEdge) rightEdge = weatherLeft - 22f;
        if (layout.TopBarShowGame && !string.IsNullOrWhiteSpace(game))
            DrawGame(ctx, pal, layout, rightEdge, game.Trim(), strokeOn);
    }

    public static float DrawClock(DashCanvas ctx, Pal pal, LayoutModel layout, float vw, bool strokeOn, string timeTxt, string dateTxt)
    {
        string style = layout != null ? (layout.ClockStyle ?? "classic") : "classic";
        float k = layout != null ? Math.Clamp(layout.TopBarClockScale, 70, 160) / 100f : 1f;
        float h = layout != null ? layout.TopBarHeight : 68f;
        float pad = layout != null ? layout.TopBarPadding : 24f;
        float right = vw - pad;
        float cy = h / 2f;
        if (style == "minimal")
        {
            float dp = 28f * k;
            float w = ctx.VWidth(timeTxt, true, dp) + 4f * k;
            float x = right - w;
            ctx.Text(ctx.VR(x, cy - 18f * k, w, 36f * k), "right", timeTxt, dp, true, pal.Text, strokeOn);
            return x;
        }
        if (style == "card")
        {
            float timeDp = 26f * k, dateDp = 11f * k;
            float tw = ctx.VWidth(timeTxt, true, timeDp);
            float dw = ctx.VWidth(dateTxt, false, dateDp);
            float w = MathF.Max(tw, dw) + 32f * k;
            float x = right - w;
            float top = cy - 27f * k;
            var r = ctx.VR(x, top, w, 54f * k);
            ctx.FillRound(r, 12f * k * ctx.S, Theme.Alpha(pal.Card, 0.78f));
            ctx.StrokeRound(r, 12f * k * ctx.S, Theme.Alpha(pal.Border, 0.9f), 1f);
            ctx.Text(ctx.VR(x + 16f * k, top + 4f * k, w - 32f * k, 32f * k), "right", timeTxt, timeDp, true, pal.Text, strokeOn);
            if (!string.IsNullOrEmpty(dateTxt))
                ctx.Text(ctx.VR(x + 16f * k, top + 34f * k, w - 32f * k, 16f * k), "right", dateTxt, dateDp, false, pal.Muted, strokeOn);
            return x;
        }
        if (style == "bold")
        {
            float timeDp = 34f * k, dateDp = 12f * k;
            float tw = ctx.VWidth(timeTxt, true, timeDp);
            float dw = ctx.VWidth(dateTxt, false, dateDp);
            float w = MathF.Max(tw, dw) + 4f * k;
            float x = right - w;
            float top = cy - 29f * k;
            ctx.Text(ctx.VR(x, top, w, 42f * k), "right", timeTxt, timeDp, true, pal.Accent, strokeOn);
            if (!string.IsNullOrEmpty(dateTxt))
                ctx.Text(ctx.VR(x, top + 40f * k, w, 18f * k), "right", dateTxt, dateDp, false, pal.Muted, strokeOn);
            return x;
        }
        if (style == "neon")
        {
            float w = 190f * k;
            float x = right - w;
            float top = cy - 27f * k;
            ctx.Text(ctx.VR(x, top, w, 36f * k), "right", timeTxt, 28f * k, true, pal.Accent, strokeOn);
            if (!string.IsNullOrEmpty(dateTxt))
                ctx.Text(ctx.VR(x, top + 34f * k, w, 20f * k), "right", dateTxt, 11.5f * k, false, pal.Muted, strokeOn);
            ctx.FillRound(ctx.VR(x + w - 96f * k, top + 54f * k, 96f * k, 2f * k), 1f * k * ctx.S, Theme.Alpha(pal.Accent, 0.85f));
            return x;
        }
        float cw = 190f * k;
        float cx = right - cw;
        float ctop = cy - 27f * k;
        ctx.Text(ctx.VR(cx, ctop, cw, 36f * k), "right", timeTxt, 28f * k, true, pal.Text, strokeOn);
        if (!string.IsNullOrEmpty(dateTxt))
            ctx.Text(ctx.VR(cx, ctop + 34f * k, cw, 20f * k), "right", dateTxt, 11.5f * k, false, pal.Muted, strokeOn);
        return cx;
    }

    public static float DrawWeather(DashCanvas ctx, Pal pal, LayoutModel layout, WeatherData w, float rightEdge, bool strokeOn)
    {
        if (layout == null || !layout.WeatherEnabled || w == null || !w.Valid) return rightEdge;
        float k = Math.Clamp(layout.TopBarWeatherScale, 70, 160) / 100f;
        float h = layout.TopBarHeight;
        float cy = h / 2f;
        string icon = Model.WeatherIcon(w.Code, w.Day);
        string temp = Model.TempText(w.Temp) + "°C";
        string desc = Model.WeatherText(w.Code);
        string city = (w.City ?? "").Trim();
        string style = layout.WeatherStyle ?? "inline";
        float iconDp = 30f * k, tempDp = 22f * k, descDp = 15f * k, cityDp = 14f * k;
        float cwTemp = ctx.VWidth(temp, true, tempDp);
        float cwDesc = ctx.VWidth(desc, false, descDp);
        float cwCity = string.IsNullOrEmpty(city) ? 0 : ctx.VWidth(city, false, cityDp);
        float top = cy - 27f * k;
        if (style == "compact")
        {
            float total = 34f * k + 6f * k + cwTemp;
            float x0 = rightEdge - total;
            ctx.Text(ctx.VR(x0, top + 4f * k, 34f * k, 38f * k), "center", icon, iconDp, false, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x0 + 40f * k, top + 2f * k, cwTemp + 4f, 32f * k), "left", temp, tempDp, true, pal.Text, strokeOn);
            return x0;
        }
        if (style == "text")
        {
            float total = MathF.Max(cwTemp + 10f * k + cwDesc, cwCity);
            float x0 = rightEdge - total;
            ctx.Text(ctx.VR(x0, top + 2f * k, cwTemp + 4f, 32f * k), "left", temp, tempDp, true, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x0 + cwTemp + 9f * k, top + 6f * k, cwDesc + 4f, 28f * k), "left", desc, descDp, false, pal.Muted, strokeOn);
            if (!string.IsNullOrEmpty(city))
                ctx.Text(ctx.VR(x0, top + 28f * k, MathF.Max(160f * k, cwCity + 4f), 22f * k), "left", city, cityDp, false, pal.Muted, strokeOn);
            return x0;
        }
        if (style == "card")
        {
            float content = MathF.Max(34f * k + 6f * k + cwTemp + 10f * k + cwDesc, 42f * k + cwCity);
            float boxW = content + 28f * k;
            float x0 = rightEdge - boxW;
            var r = ctx.VR(x0, top, boxW, 54f * k);
            ctx.FillRound(r, 12f * k * ctx.S, Theme.Alpha(pal.Card, 0.78f));
            ctx.StrokeRound(r, 12f * k * ctx.S, Theme.Alpha(pal.Border, 0.9f), 1f);
            ctx.Text(ctx.VR(x0 + 14f * k, top + 4f * k, 34f * k, 38f * k), "center", icon, iconDp, false, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x0 + 50f * k, top + 2f * k, cwTemp + 4f, 32f * k), "left", temp, tempDp, true, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x0 + 50f * k + cwTemp + 9f * k, top + 6f * k, cwDesc + 4f, 28f * k), "left", desc, descDp, false, pal.Muted, strokeOn);
            if (!string.IsNullOrEmpty(city))
                ctx.Text(ctx.VR(x0 + 50f * k, top + 28f * k, MathF.Max(160f * k, cwCity + 4f), 22f * k), "left", city, cityDp, false, pal.Muted, strokeOn);
            return x0;
        }
        if (style == "stacked")
        {
            float sIcon = 22f * k, sTemp = 19f * k, sDesc = 13.5f * k, sCity = 13f * k;
            float sTempW = ctx.VWidth(temp, true, sTemp);
            float sDescW = ctx.VWidth(desc, false, sDesc);
            float sCityW = string.IsNullOrEmpty(city) ? 0 : ctx.VWidth(city, false, sCity);
            float boxW = MathF.Max(34f * k, MathF.Max(sTempW, MathF.Max(sDescW, sCityW))) + 10f * k;
            float x0 = rightEdge - boxW;
            float st = cy - 34f * k;
            ctx.Text(ctx.VR(x0, st, boxW, 24f * k), "center", icon, sIcon, false, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x0, st + 20f * k, boxW, 24f * k), "center", temp, sTemp, true, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x0, st + 38f * k, boxW, 18f * k), "center", desc, sDesc, false, pal.Muted, strokeOn);
            if (!string.IsNullOrEmpty(city))
                ctx.Text(ctx.VR(x0, st + 52f * k, boxW, 16f * k), "center", city, sCity, false, pal.Muted, strokeOn);
            return x0;
        }
        float totalV = 34f * k + 6f * k + cwTemp + 10f * k + cwDesc;
        float ix = rightEdge - totalV;
        ctx.Text(ctx.VR(ix, top + 4f * k, 34f * k, 38f * k), "center", icon, iconDp, false, pal.Text, strokeOn);
        ctx.Text(ctx.VR(ix + 40f * k, top + 2f * k, cwTemp + 4f, 32f * k), "left", temp, tempDp, true, pal.Text, strokeOn);
        ctx.Text(ctx.VR(ix + 40f * k + cwTemp + 9f * k, top + 6f * k, cwDesc + 4f, 28f * k), "left", desc, descDp, false, pal.Muted, strokeOn);
        if (!string.IsNullOrEmpty(city))
            ctx.Text(ctx.VR(ix + 40f * k, top + 28f * k, 180f * k, 22f * k), "left", city, cityDp, false, pal.Muted, strokeOn);
        return ix;
    }

    public static float DrawBattery(DashCanvas ctx, Pal pal, LayoutModel layout, int level, bool charging, float rightEdge, bool strokeOn)
    {
        if (layout == null || !layout.BatteryEnabled || level < 0) return rightEdge;
        level = Math.Clamp(level, 0, 100);
        string style = layout.BatteryStyle ?? "icon";
        float cy = layout.TopBarHeight / 2f;
        Color col = level <= 15 && !charging ? pal.Danger : charging ? pal.Success : pal.Accent;
        string pct = level + "%";
        if (style == "pill")
        {
            float w = 72f, h = 24f;
            float x = rightEdge - w;
            float y = cy - h / 2f;
            var r = ctx.VR(x, y, w, h);
            ctx.FillRound(r, 12f * ctx.S, Theme.Alpha(pal.Card, 0.78f));
            ctx.StrokeRound(r, 12f * ctx.S, Theme.Alpha(pal.Border, 0.9f), 1f);
            float innerW = MathF.Max(0f, (w - 4f) * level / 100f);
            if (innerW > 0.5f) ctx.FillRound(ctx.VR(x + 2f, y + 2f, innerW, h - 4f), 10f * ctx.S, Theme.Alpha(col, 0.55f));
            ctx.Text(ctx.VR(x, y, w, h), "center", pct, 12.5f, true, pal.Text, strokeOn);
            return x;
        }
        if (style == "bar")
        {
            float w = 88f;
            float x = rightEdge - w;
            ctx.Text(ctx.VR(x, cy - 21f, w, 16f), "left", pct, 12.5f, true, pal.Text, strokeOn);
            ctx.FillRound(ctx.VR(x, cy - 3.5f, w, 7f), 3.5f * ctx.S, Theme.Alpha(pal.Border, 0.65f));
            float fw = MathF.Max(0f, w * level / 100f);
            if (fw > 0.5f) ctx.FillRound(ctx.VR(x, cy - 3.5f, fw, 7f), 3.5f * ctx.S, col);
            return x;
        }
        if (style == "text")
        {
            float w = ctx.VWidth(pct, true, 14f) + 4f;
            float x = rightEdge - w;
            ctx.Text(ctx.VR(x, cy - 10f, w, 20f), "right", pct, 14f, true, col, strokeOn);
            return x;
        }
        if (style == "segments")
        {
            float segW = 13f, segH = 13f, gap = 3f;
            float segTotal = segW * 4 + gap * 3;
            float tw = ctx.VWidth(pct, true, 12.5f);
            float w = segTotal + 7f + tw + 4f;
            float x = rightEdge - w;
            int lit = (int)MathF.Ceiling(level / 25f);
            for (int i = 0; i < 4; i++)
            {
                var sr = ctx.VR(x + i * (segW + gap), cy - 6.5f, segW, segH);
                ctx.FillRound(sr, 3f * ctx.S, i < lit ? col : Theme.Alpha(pal.Border, 0.55f));
            }
            ctx.Text(ctx.VR(x + segTotal + 7, cy - 10f, tw + 4, 20f), "left", pct, 12.5f, true, pal.Text, strokeOn);
            return x;
        }
        float iw = 78f;
        float ix = rightEdge - iw;
        float batW = 28f, batH = 13f;
        float by = cy - batH / 2f;
        Color icol = level <= 15 && !charging ? pal.Danger : pal.Muted;
        ctx.StrokeRound(ctx.VR(ix, by, batW, batH), 4f * ctx.S, icol, 1.4f);
        ctx.FillRound(ctx.VR(ix + batW + 0.5f, by + 4f, 3f, batH - 8f), 1.5f * ctx.S, icol);
        float inner = MathF.Max(0f, (batW - 5f) * level / 100f);
        if (inner > 0.5f) ctx.FillRound(ctx.VR(ix + 2.5f, by + 2.5f, inner, batH - 5f), 1.5f * ctx.S, charging ? pal.Success : icol);
        ctx.Text(ctx.VR(ix + batW + 7f, cy - 10f, 44f, 20f), "left", pct, 12.5f, true, icol, strokeOn);
        return ix;
    }

    public static float DrawGame(DashCanvas ctx, Pal pal, LayoutModel layout, float rightEdge, string game, bool strokeOn)
    {
        string style = layout != null ? (layout.TopBarGameStyle ?? "pill") : "pill";
        float cy = (layout != null ? layout.TopBarHeight : 68f) / 2f;
        float gw = ctx.VWidth(game, true, 11.5f) + 34f;
        float x = rightEdge - gw;
        var gr = ctx.VR(x, cy - 13f, gw, 26f);
        if (style == "pill")
        {
            ctx.FillRound(gr, 13f * ctx.S, Theme.Alpha(pal.Card, 0.55f));
            ctx.StrokeRound(gr, 13f * ctx.S, Theme.Alpha(pal.Text, 0.12f), 1f);
        }
        else if (style == "outline")
        {
            ctx.StrokeRound(gr, 13f * ctx.S, Theme.Alpha(pal.Accent, 0.55f), 1f);
        }
        ctx.FillCircle(gr.X + 13f * ctx.S, gr.Y + gr.Height / 2f, 3.5f * ctx.S, pal.Success);
        ctx.Text(new RectangleF(gr.X + 21f * ctx.S, gr.Y, gr.Width - 24f * ctx.S, gr.Height), "left", game, 11.5f, true, pal.Text, strokeOn);
        return x;
    }
}

/// Small live preview of a single card (used in the card editor).
public sealed class CardPreviewControl : Control
{
    public LayoutModel Layout = Model.Defaults();
    public DashSnapshot Sensors = new();
    public DataCache Data = new();
    public string CardId = "";
    public string ProfileId = "";
    public Image Wallpaper;

    public CardPreviewControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(8, 14, 26);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        int? pid = string.IsNullOrEmpty(ProfileId) ? null : Layout.ProfileIndex(ProfileId);
        Pal pal = Theme.BuildPalette(Layout, pid, false);
        var area = new RectangleF(0, 0, Width, Height);
        using var ctx = new DashCanvas(g, new PointF(0, 0), 1f, 1f, Layout.GetFontFamily(pid));
        ctx.PaintBg(area, Layout.GetBgStyle(pid), pal, Wallpaper);
        CardSpec card = Layout.CardsOf(pid).FirstOrDefault(c => c.Id == CardId);
        if (card == null) return;
        float lw = Math.Max(Layout.Width, 640), lh = Math.Max(Layout.Height, 400);
        // Size the preview card from its grid cell: 12 columns, row height from layout width.
        float padVirtual = 16f;
        float colW = (lw - 24f - 10f * 11) / 12f;
        float rowH = (lw - 24f) / 12f * 0.5625f;
        int cs = Math.Clamp(card.ColSpan, 1, 12), rs = Math.Clamp(card.RowSpan, 1, 24);
        float w = cs * colW + (cs - 1) * 10f;
        float h = rs * rowH + (rs - 1) * 10f;
        float vw = w + padVirtual * 2f, vh = h + padVirtual * 2f;
        float s = MathF.Min(Width / vw, Height / vh) * 0.94f;
        var origin = new PointF((Width - vw * s) / 2f, (Height - vh * s) / 2f);
        using var cc = new DashCanvas(g, origin, s, Math.Clamp(Layout.GetSettingsFontSize(pid) / 100f, 0.5f, 2f), Layout.GetFontFamily(pid));
        RectangleF rect = cc.VR(padVirtual, padVirtual, w, h);
        using var cardCanvas = new DashCanvas(g, rect.Location, s, Math.Clamp(Layout.GetSettingsFontSize(pid) / 100f, 0.5f, 2f), Layout.GetFontFamily(pid));
        var renderer = new CardRenderer(cardCanvas, pal, Layout, Sensors ?? new DashSnapshot(), Data, false, rect);
        renderer.DrawCard(rect, card, true, new List<MetricHit>());
    }
}
