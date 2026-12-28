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
    public event Action<CardSpec, SensorSpec, BlockHit> SensorOptionsRequested;
    public event Action<CardSpec, ChartSpec> ChartOptionsRequested;

    private sealed class CardHit
    {
        public string CardId = "";
        public CardSpec Card;
        public RectangleF Rect;              // control pixels
        public RectangleF VRect;             // virtual canvas pixels
        public RectangleF ContentRect;       // control pixels of the card content box
        public RectangleF HandleRect;
        public RectangleF AddRect;
        public RectangleF AddChartRect;
        public RectangleF ResizeRect;
        public int CardIndex;
        public List<MetricHit> Hits = new();
        public List<BlockHit> Blocks = new();
    }

    private readonly List<CardHit> _cards = new();
    private readonly Dictionary<string, RectangleF> _pageChips = new();
    private RectangleF _canvasRect, _emptyButton;
    private int _hover = -1;
    private bool _hoverEdit;
    private string _selectedCard = "";
    private bool _dragPending;
    private bool _dragging;
    private string _dragCardId = "";
    private string _dragPageId = "";
    private int _dragFromPos = -1;
    private int _dragTargetCardIndex = -1;
    private Point _dragStart;
    private Bitmap _bgBmp;
    private string _bgKey = "";

    // ── Free layout edit mode ────────────────────────────────────────────────
    public bool EditMode;
    private RectangleF _editChip = RectangleF.Empty;
    private float _scale = 1f;
    private PointF _origin;
    private float _vw = 1920f, _vh = 1200f, _topBarH = 68f, _pageBarH = 0f;
    private enum EditDrag { None, MoveCard, ResizeCard, MoveBlock, ResizeBlock }
    private EditDrag _editDrag = EditDrag.None;
    private bool _editDragMoved, _editDragPendingFreeze;
    private Point _editDragStartPx;
    private PointF _editDragStartV;
    private string _editDragCardId = "", _editDragBlockKind = "", _editDragBlockId = "";
    private RectangleF _editDragCardRect, _editDragBlockRect;
    private CardHit _editDragHit;
    private CardSpec _editDragCard;
    private ChartSpec _editDragChart;
    private SensorSpec _editDragSensor;
    private float _editContentVW = 1f, _editContentVH = 1f;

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
        _scale = s;
        _origin = origin;
        _vw = vw;
        _vh = vh;
        _topBarH = topBarH;
        _pageBarH = pageBarH;
        _editChip = RectangleF.Empty;

        if (!empty)
        {
            var pageCards = new List<CardSpec>(cardIdx.Count);
            foreach (int ci in cardIdx) pageCards.Add(Layout.CardsOf(pid)[ci]);
            List<CardRect> placeRects = CardGrid.PlaceRects(pageCards, vw, vh, topBarH, pageBarH);
            for (int k = 0; k < cardIdx.Count; k++)
            {
                int ci = cardIdx[k];
                CardSpec card = pageCards[k];
                CardRect cr = placeRects[k];
                if (cr.W < 20f || cr.H < 20f) continue;
                RectangleF vr = new RectangleF(cr.X, cr.Y, cr.W, cr.H);
                RectangleF rect = ctx.VR(vr.X, vr.Y, vr.Width, vr.Height);
                var hits = new List<MetricHit>();
                RectangleF handleRect, addRect, addChartRect, resizeRect;
                RectangleF contentRect = RectangleF.Empty;
                var blocks = new List<BlockHit>();
                using (var canvasCard = new DashCanvas(g, rect.Location, s, fontScale, Layout.GetFontFamily(pid)))
                {
                    var renderer = new CardRenderer(canvasCard, pal, Layout, Sensors ?? new DashSnapshot(), Data, false, rect);
                    renderer.DrawCard(rect, card, false, hits);
                    blocks = new List<BlockHit>(renderer.Blocks);
                    contentRect = renderer.ContentRectPx;
                    float padH = pal.Hud ? 14f : 12f, padT = pal.Hud ? 12f : 10f;
                    float titleDp = pal.Hud ? 11.5f : 14.5f;
                    float titleH = canvasCard.VRow(true, titleDp) + 2f;
                    string handleText = pal.Hud ? "≡" : Loc.T("≡ Drag");
                    float handleDp = pal.Hud ? 9.5f : 10f;
                    float handleW = MathF.Max(canvasCard.VWidth(handleText, false, handleDp) + 10f, 64f);
                    float contentW = MathF.Max(rect.Width / s - padH * 2f, 10f);
                    handleRect = canvasCard.VR(padH + contentW - handleW, padT, handleW, titleH);
                    float addDp = 9.5f;
                    float addH = titleH + 4f;
                    float sensW = MathF.Max(30f, canvasCard.VWidth(Loc.T("+ Sensor"), true, addDp) + 14f);
                    float chartW = MathF.Max(30f, canvasCard.VWidth(Loc.T("+ Chart"), true, addDp) + 14f);
                    float addRight = padH + contentW - handleW - 4f;
                    float chartX = MathF.Max(2f, addRight - chartW);
                    float sensX = MathF.Max(2f, chartX - 4f - sensW);
                    addChartRect = canvasCard.VR(chartX, padT - 2f, chartW, addH);
                    addRect = canvasCard.VR(sensX, padT - 2f, sensW, addH);
                }
                float grip = MathF.Max(14f, 14f * s);
                resizeRect = new RectangleF(rect.Right - grip, rect.Bottom - grip, grip, grip);
                _cards.Add(new CardHit
                {
                    CardId = card.Id, Card = card, Rect = rect, VRect = vr, ContentRect = contentRect,
                    HandleRect = handleRect, AddRect = addRect, AddChartRect = addChartRect, ResizeRect = resizeRect,
                    CardIndex = ci, Hits = hits, Blocks = blocks,
                });
            }
            if (EditMode)
            {
                foreach (CardHit ch in _cards)
                {
                    ctx.StrokeRound(ch.Rect, pal.CardRadius() * s, Theme.Alpha(pal.Accent, 0.92f), MathF.Max(2f, 2f * s));
                    ctx.FillRound(ch.AddRect, 8f, Theme.Over(pal.Accent, pal.Card));
                    ctx.Text(ch.AddRect, "center", Loc.T("+ Sensor"), 9.5f, true, Color.White);
                    ctx.FillRound(ch.AddChartRect, 8f, Theme.Over(pal.Accent, pal.Card));
                    ctx.Text(ch.AddChartRect, "center", Loc.T("+ Chart"), 9.5f, true, Color.White);
                    DrawResizeGrip(ctx, ch.ResizeRect, pal);
                    foreach (BlockHit b in ch.Blocks)
                    {
                        bool draggable = b.Kind == "chart" || !b.Linked;
                        Color bc = b.Kind == "chart" ? Theme.Alpha(pal.Accent, 0.90f) : Theme.Alpha(pal.Warning, 0.90f);
                        ctx.StrokeRound(b.Rect, 8f * s, bc, MathF.Max(1.5f, 1.5f * s));
                        if (draggable) DrawResizeGrip(ctx, BlockGripRect(b.Rect, s), pal);
                    }
                }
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
        if (!EditMode && hoverIdx >= 0 && hoverIdx < _cards.Count)
        {
            CardHit ch = _cards[hoverIdx];
            Color hb = pal.Hud ? Theme.Alpha(pal.Accent, 0.70f) : pal.Accent;
            ctx.StrokeRound(ch.Rect, pal.CardRadius() * s, hb, MathF.Max(2f, 2f * s));
            RectangleF editRect = EditChipRect(ch.Rect);
            Color selBg = Theme.Over(pal.Accent, pal.Card);
            Color cbg = _hoverEdit ? Mix(selBg, Color.White, 0.14f) : selBg;
            ctx.FillRound(editRect, 8f, cbg);
            ctx.Text(editRect, "center", Loc.T("Edit"), 12f, true, Color.White);
        }
        if (!EditMode && _dragging)
        {
            CardHit src = _cards.FirstOrDefault(c => c.CardId == _dragCardId);
            if (src != null)
                ctx.StrokeRound(src.Rect, pal.CardRadius() * s, Theme.Alpha(pal.Accent, 0.55f), MathF.Max(2f, 2f * s));
            CardHit tgt = _dragTargetCardIndex >= 0 ? _cards.FirstOrDefault(c => c.CardIndex == _dragTargetCardIndex) : null;
            if (tgt != null)
                ctx.StrokeRound(tgt.Rect, pal.CardRadius() * s, pal.Accent, MathF.Max(3f, 3f * s));
        }

        // ── Edit layout toggle ─────────────────────────────────────────────
        string editLabel = Loc.T(EditMode ? "Done" : "Edit layout");
        float chipW = MathF.Max(ctx.VWidth(editLabel, true, 12f) + 30f, 104f);
        float chipH = 32f;
        float ex = MathF.Max(8f, vw - 12f - chipW);
        float ey = MathF.Max(topBarH + 6f, vh - pageBarH - chipH - 8f);
        _editChip = ctx.VR(ex, ey, chipW, chipH);
        Color ecBg = EditMode ? pal.Accent : Theme.Over(pal.SoftChip(), pal.Card);
        Color ecBd = EditMode ? pal.Accent : pal.SoftChipBorder();
        Color ecFg = EditMode ? pal.OnAccent : pal.Text;
        ctx.FillRound(_editChip, pal.ButtonRadius() * s, ecBg);
        ctx.StrokeRound(_editChip, pal.ButtonRadius() * s, ecBd, 1f);
        ctx.Text(_editChip, "center", editLabel, 12f, true, ecFg);
    }

    private static RectangleF BlockGripRect(RectangleF r, float s)
    {
        float g = MathF.Max(12f, 12f * s);
        g = MathF.Min(g, MathF.Max(6f, MathF.Min(r.Width, r.Height) * 0.45f));
        return new RectangleF(r.Right - g, r.Bottom - g, g, g);
    }

    private static void DrawResizeGrip(DashCanvas ctx, RectangleF r, Pal pal)
    {
        if (r.Width < 4f || r.Height < 4f) return;
        ctx.FillRound(r, MathF.Min(4f, r.Width / 3f), pal.Accent);
        float a = r.Width * 0.28f, b = r.Width * 0.72f, mid = (a + b) / 2f;
        using var pen = new Pen(Color.FromArgb(235, 255, 255, 255), MathF.Max(1f, r.Width * 0.09f))
        {
            StartCap = LineCap.Round, EndCap = LineCap.Round,
        };
        ctx.G.DrawLine(pen, r.X + b, r.Y + a, r.X + a, r.Y + b);
        ctx.G.DrawLine(pen, r.X + b, r.Y + mid, r.X + mid, r.Y + b);
    }

    private const float ChipW = 64f, ChipH = 26f;

    private static RectangleF EditChipRect(RectangleF cardRect) =>
        new RectangleF(cardRect.X + (cardRect.Width - ChipW) / 2f, cardRect.Bottom - 36f, ChipW, ChipH);

    private int CardAt(Point p)
    {
        for (int i = _cards.Count - 1; i >= 0; i--)
            if (_cards[i].Rect.Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_editDrag != EditDrag.None)
        {
            if ((e.Button & MouseButtons.Left) == 0) { FinishEditDrag(true); return; }
            if (!_editDragMoved)
            {
                if (Math.Abs(e.X - _editDragStartPx.X) <= 3 && Math.Abs(e.Y - _editDragStartPx.Y) <= 3) return;
                if (_editDragCard == null) { ResetEditDrag(); return; }
                _editDragMoved = true;
                if (_editDragPendingFreeze)
                {
                    _editDragPendingFreeze = false;
                    if (_editDrag == EditDrag.MoveCard || _editDrag == EditDrag.ResizeCard) MaterializePageRects();
                    else FreezeBlocks(_editDragCard, _editDragHit);
                }
            }
            CardSpec card = _editDragCard;
            if (card == null) { ResetEditDrag(); return; }
            PointF v = ToVirtual(e.Location);
            float dx = v.X - _editDragStartV.X, dy = v.Y - _editDragStartV.Y;
            switch (_editDrag)
            {
                case EditDrag.MoveCard:
                {
                    card.W = Math.Round(Math.Clamp((double)card.W, 160, Math.Max(640, _vw)), 1, MidpointRounding.AwayFromZero);
                    card.H = Math.Round(Math.Clamp((double)card.H, 100, Math.Max(400, _vh)), 1, MidpointRounding.AwayFromZero);
                    card.X = Math.Round(Math.Clamp(_editDragCardRect.X + dx, 0f, MathF.Max(0f, _vw - (float)card.W)), 1, MidpointRounding.AwayFromZero);
                    card.Y = Math.Round(Math.Clamp(_editDragCardRect.Y + dy, 0f, MathF.Max(0f, _vh - (float)card.H)), 1, MidpointRounding.AwayFromZero);
                    break;
                }
                case EditDrag.ResizeCard:
                {
                    float maxW = MathF.Max(160f, _vw - _editDragCardRect.X);
                    float maxH = MathF.Max(100f, _vh - _editDragCardRect.Y);
                    float nw = (float)Math.Round(Math.Clamp(_editDragCardRect.Width + dx, 160f, maxW), 1, MidpointRounding.AwayFromZero);
                    float nh = (float)Math.Round(Math.Clamp(_editDragCardRect.Height + dy, 100f, maxH), 1, MidpointRounding.AwayFromZero);
                    card.X = Math.Round(Math.Clamp(_editDragCardRect.X, 0f, MathF.Max(0f, _vw - nw)), 1, MidpointRounding.AwayFromZero);
                    card.Y = Math.Round(Math.Clamp(_editDragCardRect.Y, 0f, MathF.Max(0f, _vh - nh)), 1, MidpointRounding.AwayFromZero);
                    card.W = nw;
                    card.H = nh;
                    break;
                }
                case EditDrag.MoveBlock:
                case EditDrag.ResizeBlock:
                    ApplyBlockEditDrag(dx / _editContentVW, dy / _editContentVH);
                    break;
            }
            Invalidate();
            return;
        }
        if (EditMode)
        {
            Cursor = Cursors.Default;
            if (!_editChip.IsEmpty && _editChip.Contains(e.Location)) { Cursor = Cursors.Hand; return; }
            int ei = CardAt(e.Location);
            if (ei >= 0)
            {
                CardHit ch = _cards[ei];
                Cursor = ch.Rect.Contains(e.Location) ? Cursors.SizeAll : Cursors.Default;
                for (int bi = ch.Blocks.Count - 1; bi >= 0; bi--)
                {
                    BlockHit bh = ch.Blocks[bi];
                    if (!bh.Rect.Contains(e.Location)) continue;
                    if (bh.Kind == "sensor" && bh.Linked) Cursor = Cursors.Hand;
                    else if (BlockGripRect(bh.Rect, _scale).Contains(e.Location)) Cursor = Cursors.SizeNWSE;
                    else Cursor = Cursors.SizeAll;
                    break;
                }
                if (Cursor == Cursors.SizeAll && ch.ResizeRect.Contains(e.Location)) Cursor = Cursors.SizeNWSE;
                if (ch.AddRect.Contains(e.Location) || ch.AddChartRect.Contains(e.Location)) Cursor = Cursors.Hand;
            }
            return;
        }
        if (_dragPending && (e.Button & MouseButtons.Left) != 0)
        {
            if (!_dragging && (Math.Abs(e.X - _dragStart.X) > 4 || Math.Abs(e.Y - _dragStart.Y) > 4))
            {
                _dragging = true;
                _hover = -1;
                _hoverEdit = false;
                Cursor = Cursors.SizeAll;
                Invalidate();
            }
            if (_dragging)
            {
                int target = -1;
                for (int i = 0; i < _cards.Count; i++)
                {
                    if (_cards[i].CardId == _dragCardId) continue;
                    if (_cards[i].Rect.Contains(e.Location)) { target = _cards[i].CardIndex; break; }
                }
                if (target != _dragTargetCardIndex)
                {
                    _dragTargetCardIndex = target;
                    Invalidate();
                }
                return;
            }
        }
        int h = CardAt(e.Location);
        bool edit = h >= 0 && EditChipRect(_cards[h].Rect).Contains(e.Location);
        bool overHandle = h >= 0 && _cards[h].HandleRect.Contains(e.Location);
        if (h != _hover || edit != _hoverEdit)
        {
            _hover = h;
            _hoverEdit = edit;
            Invalidate();
        }
        Cursor = overHandle ? Cursors.SizeAll : h >= 0 ? Cursors.Hand : Cursors.Default;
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

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _editDrag != EditDrag.None) FinishEditDrag(true);
        if (!Capture && _dragPending)
        {
            _dragPending = false;
            _dragging = false;
            _dragCardId = "";
            _dragPageId = "";
            _dragFromPos = -1;
            _dragTargetCardIndex = -1;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_editDrag != EditDrag.None)
        {
            if (e.Button == MouseButtons.Left) FinishEditDrag(true);
            return;
        }
        if (e.Button != MouseButtons.Left || !_dragPending) return;
        bool wasDragging = _dragging;
        string pageId = _dragPageId;
        int from = _dragFromPos;
        int targetIdx = _dragTargetCardIndex;
        _dragPending = false;
        _dragging = false;
        _dragCardId = "";
        _dragPageId = "";
        _dragFromPos = -1;
        _dragTargetCardIndex = -1;
        Capture = false;
        _hover = -1;
        _hoverEdit = false;
        Cursor = Cursors.Default;
        if (wasDragging && from >= 0 && targetIdx >= 0)
        {
            List<int> pageCards = Layout.CardsForPage(Pid(), pageId);
            int to = pageCards.IndexOf(targetIdx);
            if (to >= 0 && to != from) ReorderCard?.Invoke(pageId, from, to);
        }
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left)
        {
            if (!_editChip.IsEmpty && _editChip.Contains(e.Location))
            {
                EditMode = !EditMode;
                ResetEditDrag();
                _hover = -1;
                _hoverEdit = false;
                _selectedCard = "";
                Cursor = Cursors.Default;
                Invalidate();
                return;
            }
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
            if (EditMode)
            {
                HandleEditMouseDown(e);
                return;
            }
            int hi = CardAt(e.Location);
            if (hi >= 0)
            {
                CardHit ch = _cards[hi];
                if (EditChipRect(ch.Rect).Contains(e.Location))
                {
                    CardEditRequested?.Invoke(ch.CardId);
                    return;
                }
                if (ch.HandleRect.Contains(e.Location))
                {
                    int? pid = Pid();
                    string pageId = CurrentPageId(pid);
                    List<int> pageCards = Layout.CardsForPage(pid, pageId);
                    _dragFromPos = pageCards.IndexOf(ch.CardIndex);
                    if (_dragFromPos >= 0)
                    {
                        _dragPending = true;
                        _dragging = false;
                        _dragCardId = ch.CardId;
                        _dragPageId = pageId;
                        _dragTargetCardIndex = -1;
                        _dragStart = e.Location;
                        _hoverEdit = false;
                        Capture = true;
                        Cursor = Cursors.SizeAll;
                        return;
                    }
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

    // ── Free layout edit mode ────────────────────────────────────────────────

    private PointF ToVirtual(Point p) => new(
        (p.X - _origin.X) / MathF.Max(_scale, 0.0001f),
        (p.Y - _origin.Y) / MathF.Max(_scale, 0.0001f));

    private List<CardSpec> PageCards()
    {
        int? pid = Pid();
        string pageId = CurrentPageId(pid);
        List<CardSpec> all = Layout.CardsOf(pid);
        List<int> idxs = Layout.CardsForPage(pid, pageId);
        var list = new List<CardSpec>(idxs.Count);
        foreach (int i in idxs) if (i >= 0 && i < all.Count) list.Add(all[i]);
        return list;
    }

    private void MaterializePageRects()
    {
        CardGrid.MaterializeRects(PageCards(), _vw, _vh, _topBarH, _pageBarH);
    }

    private static bool IsLinkedSensor(CardSpec card, SensorSpec s)
    {
        if (card == null || s == null || string.IsNullOrEmpty(s.ChartId)) return false;
        foreach (ChartSpec c in card.Charts) if (c.Id == s.ChartId) return true;
        return false;
    }

    private void FreezeBlocks(CardSpec card, CardHit ch)
    {
        if (card == null || ch == null) return;
        bool anyChartAuto = false;
        foreach (ChartSpec c in card.Charts) if (!c.HasBlock) { anyChartAuto = true; break; }
        if (anyChartAuto)
        {
            foreach (ChartSpec c in card.Charts)
            {
                BlockHit b = ch.Blocks.FirstOrDefault(x => x.Kind == "chart" && x.Id == c.Id);
                if (b != null) c.SetBlock(Math.Round(b.Fx, 4, MidpointRounding.AwayFromZero), Math.Round(b.Fy, 4, MidpointRounding.AwayFromZero), Math.Round(b.Fw, 4, MidpointRounding.AwayFromZero), Math.Round(b.Fh, 4, MidpointRounding.AwayFromZero));
            }
        }
        bool anySensorAuto = false;
        foreach (SensorSpec s in card.Sensors)
        {
            if (IsLinkedSensor(card, s)) continue;
            if (!s.HasBlock) { anySensorAuto = true; break; }
        }
        if (anySensorAuto)
        {
            foreach (SensorSpec s in card.Sensors)
            {
                if (IsLinkedSensor(card, s)) continue;
                BlockHit b = ch.Blocks.FirstOrDefault(x => x.Kind == "sensor" && x.Id == s.Id && !x.Linked);
                if (b != null) s.SetBlock(Math.Round(b.Fx, 4, MidpointRounding.AwayFromZero), Math.Round(b.Fy, 4, MidpointRounding.AwayFromZero), Math.Round(b.Fw, 4, MidpointRounding.AwayFromZero), Math.Round(b.Fh, 4, MidpointRounding.AwayFromZero));
            }
        }
        foreach (ChartSpec c in card.Charts) Model.ClampBlock(c);
        foreach (SensorSpec s in card.Sensors) Model.ClampBlock(s);
    }

    private void HandleEditMouseDown(MouseEventArgs e)
    {
        int chi = CardAt(e.Location);
        if (chi < 0) return;
        CardHit ch = _cards[chi];
        CardSpec card = ch.Card;
        if (card == null) return;
        if (ch.AddRect.Contains(e.Location))
        {
            AddSensorToCard(card, ch);
            return;
        }
        if (ch.AddChartRect.Contains(e.Location))
        {
            AddChartToCard(card, ch);
            return;
        }
        for (int bi = ch.Blocks.Count - 1; bi >= 0; bi--)
        {
            BlockHit bh = ch.Blocks[bi];
            if (!bh.Rect.Contains(e.Location)) continue;
            if (bh.Kind == "sensor" && bh.Linked)
            {
                SensorSpec ls = card.Sensors.FirstOrDefault(s => s.Id == bh.Id);
                if (ls != null) OpenSensorOptions(card, ls, ch);
                return;
            }
            if (bh.Kind == "chart")
            {
                ChartSpec cs = card.Charts.FirstOrDefault(c => c.Id == bh.Id);
                if (cs == null) continue;
                bool resize = BlockGripRect(bh.Rect, _scale).Contains(e.Location);
                RectangleF start = cs.HasBlock
                    ? new RectangleF((float)cs.BlockX, (float)cs.BlockY, (float)cs.BlockW, (float)cs.BlockH)
                    : new RectangleF(bh.Fx, bh.Fy, bh.Fw, bh.Fh);
                BeginBlockDrag(ch, card, "chart", cs.Id, start, resize, e.Location);
                return;
            }
            if (bh.Kind == "sensor")
            {
                SensorSpec ss = card.Sensors.FirstOrDefault(s => s.Id == bh.Id);
                if (ss == null) continue;
                bool resize = BlockGripRect(bh.Rect, _scale).Contains(e.Location);
                RectangleF start = ss.HasBlock
                    ? new RectangleF((float)ss.BlockX, (float)ss.BlockY, (float)ss.BlockW, (float)ss.BlockH)
                    : new RectangleF(bh.Fx, bh.Fy, bh.Fw, bh.Fh);
                BeginBlockDrag(ch, card, "sensor", ss.Id, start, resize, e.Location);
                return;
            }
        }
        if (ch.ResizeRect.Contains(e.Location))
        {
            BeginCardDrag(ch, card, true, e.Location);
            return;
        }
        if (ch.Rect.Contains(e.Location)) BeginCardDrag(ch, card, false, e.Location);
    }

    private void BeginCardDrag(CardHit ch, CardSpec card, bool resize, Point px)
    {
        _editDrag = resize ? EditDrag.ResizeCard : EditDrag.MoveCard;
        _editDragMoved = false;
        _editDragPendingFreeze = true;
        _editDragStartPx = px;
        _editDragStartV = ToVirtual(px);
        _editDragCardId = card.Id;
        _editDragCard = card;
        _editDragChart = null;
        _editDragSensor = null;
        _editDragHit = ch;
        _editDragCardRect = ch.VRect;
        Capture = true;
        Cursor = resize ? Cursors.SizeNWSE : Cursors.SizeAll;
    }

    private void BeginBlockDrag(CardHit ch, CardSpec card, string kind, string id, RectangleF startFrac, bool resize, Point px)
    {
        _editDrag = resize ? EditDrag.ResizeBlock : EditDrag.MoveBlock;
        _editDragMoved = false;
        _editDragPendingFreeze = true;
        _editDragStartPx = px;
        _editDragStartV = ToVirtual(px);
        _editDragCardId = card.Id;
        _editDragCard = card;
        _editDragHit = ch;
        _editDragBlockKind = kind;
        _editDragBlockId = id;
        _editDragBlockRect = startFrac;
        _editDragChart = kind == "chart" ? card.Charts.FirstOrDefault(c => c.Id == id) : null;
        _editDragSensor = kind == "sensor" ? card.Sensors.FirstOrDefault(s => s.Id == id) : null;
        _editContentVW = MathF.Max(ch.ContentRect.Width / MathF.Max(_scale, 0.0001f), 1f);
        _editContentVH = MathF.Max(ch.ContentRect.Height / MathF.Max(_scale, 0.0001f), 1f);
        Capture = true;
        Cursor = resize ? Cursors.SizeNWSE : Cursors.SizeAll;
    }

    private void ApplyBlockEditDrag(float fdx, float fdy)
    {
        double x = _editDragBlockRect.X, y = _editDragBlockRect.Y, w = _editDragBlockRect.Width, h = _editDragBlockRect.Height;
        if (_editDrag == EditDrag.MoveBlock)
        {
            x = Math.Clamp(x + fdx, 0.0, Math.Max(0.0, 1.0 - w));
            y = Math.Clamp(y + fdy, 0.0, Math.Max(0.0, 1.0 - h));
        }
        else
        {
            w = Math.Clamp(w + fdx, 0.06, Math.Max(0.06, 1.0 - x));
            h = Math.Clamp(h + fdy, 0.06, Math.Max(0.06, 1.0 - y));
        }
        x = Math.Round(x, 4, MidpointRounding.AwayFromZero);
        y = Math.Round(y, 4, MidpointRounding.AwayFromZero);
        w = Math.Round(w, 4, MidpointRounding.AwayFromZero);
        h = Math.Round(h, 4, MidpointRounding.AwayFromZero);
        if (_editDragChart != null) { _editDragChart.SetBlock(x, y, w, h); Model.ClampBlock(_editDragChart); }
        else if (_editDragSensor != null) { _editDragSensor.SetBlock(x, y, w, h); Model.ClampBlock(_editDragSensor); }
    }

    private void ResetEditDrag()
    {
        bool hadCapture = Capture;
        _editDrag = EditDrag.None;
        _editDragMoved = false;
        _editDragPendingFreeze = false;
        _editDragCardId = "";
        _editDragBlockKind = "";
        _editDragBlockId = "";
        _editDragCard = null;
        _editDragChart = null;
        _editDragSensor = null;
        _editDragHit = null;
        if (hadCapture) Capture = false;
    }

    private void FinishEditDrag(bool allowOpen)
    {
        if (_editDrag == EditDrag.None) return;
        EditDrag kind = _editDrag;
        bool moved = _editDragMoved;
        CardSpec card = _editDragCard;
        ChartSpec draggedChart = _editDragChart;
        SensorSpec draggedSensor = _editDragSensor;
        CardHit hit = _editDragHit;
        string bkind = _editDragBlockKind;
        ResetEditDrag();
        Cursor = Cursors.Default;
        if (moved)
        {
            LayoutEdited?.Invoke();
        }
        else if (allowOpen && kind == EditDrag.MoveBlock && card != null)
        {
            if (bkind == "chart" && draggedChart != null)
            {
                if (!draggedChart.HasBlock && hit != null)
                {
                    BlockHit cb = hit.Blocks.FirstOrDefault(x => x.Kind == "chart" && x.Id == draggedChart.Id);
                    if (cb != null) { draggedChart.SetBlock(cb.Fx, cb.Fy, cb.Fw, cb.Fh); Model.ClampBlock(draggedChart); }
                }
                OpenChartOptions(card, draggedChart);
            }
            else if (bkind == "sensor" && draggedSensor != null) OpenSensorOptions(card, draggedSensor, hit);
        }
        Invalidate();
    }

    private const double NewBlockW = 0.48, NewBlockH = 0.14;

    private static void CollectBlocks(CardSpec card, List<(double X, double Y, double W, double H)> blocks)
    {
        foreach (ChartSpec c in card.Charts)
            if (c.HasBlock) blocks.Add((c.BlockX, c.BlockY, c.BlockW, c.BlockH));
        foreach (SensorSpec s in card.Sensors)
            if (!IsLinkedSensor(card, s) && s.HasBlock) blocks.Add((s.BlockX, s.BlockY, s.BlockW, s.BlockH));
    }

    /// <summary>First free spot for a new block, scanning from the top-left in 1 % steps.</summary>
    private static bool FindFreeBlock(CardSpec card, double w, double h, out double fx, out double fy)
    {
        var blocks = new List<(double X, double Y, double W, double H)>();
        CollectBlocks(card, blocks);
        const double eps = 0.004;
        int maxX = (int)Math.Round((1.0 - w) * 100.0), maxY = (int)Math.Round((1.0 - h) * 100.0);
        for (int yi = 0; yi <= maxY; yi++)
        {
            double y = yi / 100.0;
            for (int xi = 0; xi <= maxX; xi++)
            {
                double x = xi / 100.0;
                bool hit = false;
                foreach (var b in blocks)
                {
                    if (x < b.X + b.W + eps && x + w > b.X - eps && y < b.Y + b.H + eps && y + h > b.Y - eps) { hit = true; break; }
                }
                if (!hit) { fx = Math.Round(x, 2); fy = Math.Round(y, 2); return true; }
            }
        }
        fx = fy = 0;
        return false;
    }

    /// <summary>Grows the card when it is full: existing blocks keep their pixel size and the
    /// new block gets a free strip at the bottom.</summary>
    private void GrowCardForBlock(CardSpec card, CardHit ch, double hNew, out double fy)
    {
        fy = Math.Round(1.0 - hNew, 4);
        var blocks = new List<(double X, double Y, double W, double H)>();
        CollectBlocks(card, blocks);
        double maxBottom = 0;
        foreach (var b in blocks) maxBottom = Math.Max(maxBottom, b.Y + b.H);
        double target = 1.0 - hNew - 0.002;
        if (target <= 0.05) target = 1.0 - hNew;
        double k = Math.Max(1.0, maxBottom > 0 ? maxBottom / target : 1.0);
        if (k > 1.0001)
        {
            foreach (ChartSpec c in card.Charts) if (c.HasBlock) { c.BlockY /= k; c.BlockH /= k; Model.ClampBlock(c); }
            foreach (SensorSpec s in card.Sensors) if (!IsLinkedSensor(card, s) && s.HasBlock) { s.BlockY /= k; s.BlockH /= k; Model.ClampBlock(s); }
        }
        // Do not grow over another card: stop 10 px above the nearest card below.
        List<CardSpec> pageCards = PageCards();
        List<CardRect> allRects = CardGrid.PlaceRects(pageCards, _vw, _vh, _topBarH, _pageBarH);
        double limitH = _vh - ch.VRect.Y;
        for (int i = 0; i < pageCards.Count; i++)
        {
            if (ReferenceEquals(pageCards[i], card)) continue;
            CardRect o = allRects[i];
            if (o.Y >= ch.VRect.Y + ch.VRect.Height - 1f && o.X < ch.VRect.X + ch.VRect.Width - 1f && o.X + o.W > ch.VRect.X + 1f)
                limitH = Math.Min(limitH, o.Y - ch.VRect.Y - 10.0);
        }
        MaterializePageRects();
        double contentVH = Math.Max(ch.ContentRect.Height / MathF.Max(_scale, 0.0001f), 1f);
        double grownH = ch.VRect.Height + (k - 1.0) * contentVH;
        double newH = Math.Max(ch.VRect.Height, Math.Min(grownH, Math.Max(100.0, limitH)));
        card.SetRect(
            Math.Round((double)ch.VRect.X, 1, MidpointRounding.AwayFromZero),
            Math.Round((double)ch.VRect.Y, 1, MidpointRounding.AwayFromZero),
            Math.Round((double)ch.VRect.Width, 1, MidpointRounding.AwayFromZero),
            Math.Round(newH, 1, MidpointRounding.AwayFromZero));
    }

    private void AddSensorToCard(CardSpec card, CardHit ch)
    {
        if (card == null) return;
        FreezeBlocks(card, ch);
        double sx, sy;
        if (!FindFreeBlock(card, NewBlockW, NewBlockH, out sx, out sy))
        {
            GrowCardForBlock(card, ch, NewBlockH, out sy);
            sx = 0.02;
        }
        SensorSpec s = SensorSpec.NewAdded();
        s.Label = Loc.T("Sensor");
        s.SetBlock(sx, sy, NewBlockW, NewBlockH);
        Model.ClampBlock(s);
        card.Sensors.Add(s);
        LayoutEdited?.Invoke();
        SensorOptionsRequested?.Invoke(card, s, null);
        Invalidate();
    }

    private const double NewChartW = 0.48, NewChartH = 0.34;

    private void AddChartToCard(CardSpec card, CardHit ch)
    {
        if (card == null) return;
        FreezeBlocks(card, ch);
        double sx, sy;
        if (!FindFreeBlock(card, NewChartW, NewChartH, out sx, out sy))
        {
            GrowCardForBlock(card, ch, NewChartH, out sy);
            sx = 0.02;
        }
        ChartSpec c = ChartSpec.NewAdded();
        c.Title = Loc.T("Chart");
        c.SetBlock(sx, sy, NewChartW, NewChartH);
        Model.ClampBlock(c);
        card.Charts.Add(c);
        LayoutEdited?.Invoke();
        ChartOptionsRequested?.Invoke(card, c);
        Invalidate();
    }

    private void OpenSensorOptions(CardSpec card, SensorSpec sensor, CardHit hit)
    {
        if (card == null || sensor == null) return;
        if (!sensor.HasBlock && hit != null)
        {
            BlockHit b = hit.Blocks.FirstOrDefault(x => x.Kind == "sensor" && x.Id == sensor.Id && !x.Linked);
            if (b != null) { sensor.SetBlock(b.Fx, b.Fy, b.Fw, b.Fh); Model.ClampBlock(sensor); }
        }
        SensorOptionsRequested?.Invoke(card, sensor, null);
    }

    private void OpenChartOptions(CardSpec card, ChartSpec chart)
    {
        if (card == null || chart == null) return;
        ChartOptionsRequested?.Invoke(card, chart);
    }
}


/// <summary>Shared drawing for the dashboard top bar: background, brand, profile pill,
/// clock, weather, battery and game pill. Used by the live dashboard and the Settings preview.</summary>
public static class HeaderDraw
{
    private static float ClampScale(int v) => Math.Clamp(v, 70, 160) / 100f;

    public static void DrawTopBar(DashCanvas ctx, Pal pal, LayoutModel layout, float vw, bool strokeOn,
        string timeTxt, string dateTxt, WeatherData weather, string game, string profileName,
        int batteryLevel = -1, bool batteryCharging = false)
    {
        if (layout == null) return;
        float h = Math.Clamp(layout.TopBarHeight, 48, 120);
        float pad = Math.Clamp(layout.TopBarPadding, 8, 56);
        float gap = Math.Clamp(layout.TopBarGap, 4, 40);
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
                float barH = MathF.Min(h - 10f, bs * 1.3f);
                ctx.FillRound(ctx.VR(pad, cy - barH / 2f, barW, barH), barW / 2f * ctx.S, pal.Accent);
                float tx = pad + barW + 10f;
                if (layout.TopBarBrandAccent)
                {
                    int sp = brand.LastIndexOf(' ');
                    string first = sp > 0 ? brand[..(sp + 1)] : brand;
                    string last = sp > 0 ? brand[(sp + 1)..] : "";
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
            float hk = Math.Clamp(h / 68f, 0.75f, 1.5f);
            float pSize = MathF.Min(14f, 11.5f * hk);
            float pillH = MathF.Min(28f, 24f * hk);
            float pw = ctx.VWidth(pn, true, pSize) + 26f;
            var pr = ctx.VR(leftCursor, cy - pillH / 2f, pw, pillH);
            ctx.FillRound(pr, pillH / 2f * ctx.S, Theme.Alpha(pal.Accent, 0.16f));
            ctx.StrokeRound(pr, pillH / 2f * ctx.S, Theme.Alpha(pal.Accent, 0.42f), 1f);
            ctx.Text(pr, "center", pn, pSize, true, pal.Accent, strokeOn);
            leftCursor += pw + gap;
        }

        var order = layout.TopBarOrderList();
        var items = new List<(string token, float w)>();
        foreach (string token in order)
        {
            float w = 0f;
            if (token == "clock" && layout.TopBarShowClock) w = MeasureClock(ctx, layout, timeTxt, dateTxt);
            else if (token == "weather" && layout.WeatherEnabled && weather != null && weather.Valid) w = MeasureWeather(ctx, layout, weather);
            else if (token == "battery" && layout.BatteryEnabled && batteryLevel >= 0) w = MeasureBattery(ctx, layout, batteryLevel);
            else if (token == "game" && layout.TopBarShowGame && !string.IsNullOrWhiteSpace(game)) w = MeasureGame(ctx, layout, game.Trim());
            if (w > 0f) items.Add((token, w));
        }
        if (items.Count == 0) return;
        float sum = 0f;
        foreach (var it in items) sum += it.w;
        float avail = MathF.Max(0f, vw - pad - leftCursor - gap);
        if (items.Count > 1 && sum + gap * (items.Count - 1) > avail)
        {
            float fitGap = (avail - sum) / (items.Count - 1);
            gap = Math.Clamp(fitGap, 2f, gap);
        }
        float total = sum + gap * (items.Count - 1);
        float x = vw - pad - total;
        if (x < leftCursor + gap) x = leftCursor + gap;
        foreach (var it in items)
        {
            switch (it.token)
            {
                case "clock": DrawClock(ctx, pal, layout, x, it.w, strokeOn, timeTxt, dateTxt); break;
                case "weather": DrawWeather(ctx, pal, layout, weather, x, it.w, strokeOn); break;
                case "battery": DrawBattery(ctx, pal, layout, batteryLevel, batteryCharging, x, it.w, strokeOn); break;
                case "game": DrawGame(ctx, pal, layout, x, it.w, game.Trim(), strokeOn); break;
            }
            x += it.w + gap;
        }
    }

    public static float MeasureTopBar(DashCanvas ctx, LayoutModel layout, string timeTxt, string dateTxt,
        WeatherData weather, string game, string profileName, int batteryLevel = -1)
    {
        if (layout == null) return 0f;
        float h = Math.Clamp(layout.TopBarHeight, 48, 120);
        float pad = Math.Clamp(layout.TopBarPadding, 8, 56);
        float gap = Math.Clamp(layout.TopBarGap, 4, 40);
        float left = pad;
        if (layout.TopBarShowBrand)
        {
            string brand = (layout.TopBarBrandText ?? "").Trim();
            if (brand.Length > 0)
            {
                float bs = Math.Clamp(layout.TopBarBrandSize, 10, 40);
                float barW = MathF.Max(3f, bs * 0.22f);
                float tx = pad + barW + 10f;
                left = tx + ctx.VWidth(brand, true, bs) + 16f;
            }
        }
        if (layout.TopBarShowProfile && !string.IsNullOrWhiteSpace(profileName))
        {
            string prefix = layout.TopBarProfilePrefix ?? "";
            if (prefix == "Profile · ") prefix = Loc.T(prefix);
            string pn = prefix + profileName;
            float hk = Math.Clamp(h / 68f, 0.75f, 1.5f);
            float pSize = MathF.Min(14f, 11.5f * hk);
            left += ctx.VWidth(pn, true, pSize) + 26f + gap;
        }
        float sum = 0f;
        int n = 0;
        foreach (string token in layout.TopBarOrderList())
        {
            float w = 0f;
            if (token == "clock" && layout.TopBarShowClock) w = MeasureClock(ctx, layout, timeTxt, dateTxt);
            else if (token == "weather" && layout.WeatherEnabled && weather != null && weather.Valid) w = MeasureWeather(ctx, layout, weather);
            else if (token == "battery" && layout.BatteryEnabled && batteryLevel >= 0) w = MeasureBattery(ctx, layout, batteryLevel);
            else if (token == "game" && layout.TopBarShowGame && !string.IsNullOrWhiteSpace(game)) w = MeasureGame(ctx, layout, game.Trim());
            if (w > 0f) { sum += w; n++; }
        }
        return left + sum + gap * Math.Max(0, n - 1) + pad;
    }

    // ── Clock ────────────────────────────────────────────────────────────────

    private static void ClockSizes(LayoutModel l, out float time, out float date, out float boxH)
    {
        float h = Math.Clamp(l.TopBarHeight, 48, 120);
        float k = ClampScale(l.TopBarClockScale) * Math.Clamp(h / 68f, 0.75f, 1.5f);
        string style = l.ClockStyle ?? "classic";
        float maxH = h - 8f;
        float baseH = style switch
        {
            "card" or "badge" => 54f,
            "pill" => 32f,
            "stacked" => 40f,
            "minimal" => 36f,
            "bold" => 58f,
            "neon" => 56f,
            _ => 52f,
        };
        boxH = MathF.Min(maxH, baseH * k);
        float fit = MathF.Min(1f, boxH / (baseH * k));
        float s = k * MathF.Max(0.55f, fit);
        switch (style)
        {
            case "card": case "badge": time = 26f * s; date = 11f * s; break;
            case "pill": time = 18f * s; date = 11f * s; break;
            case "stacked": time = 24f * s; date = 11f * s; break;
            case "minimal": time = 28f * s; date = 0f; break;
            case "bold": time = 34f * s; date = 12f * s; break;
            case "neon": time = 28f * s; date = 11.5f * s; break;
            default: time = 28f * s; date = 11.5f * s; break;
        }
    }

    private static float MeasureClock(DashCanvas ctx, LayoutModel l, string time, string date)
    {
        ClockSizes(l, out float ts, out float ds, out _);
        string style = l.ClockStyle ?? "classic";
        float tw = ctx.VWidth(time, true, ts);
        float dw = string.IsNullOrEmpty(date) ? 0f : ctx.VWidth(date, false, ds);
        if (style == "minimal") return tw + 4f;
        if (style == "card" || style == "badge") return MathF.Max(tw, dw) + 28f;
        if (style == "pill") return tw + (dw > 0 ? 8f + dw : 0f) + 24f;
        if (style == "stacked") return 12f + MathF.Max(tw, dw);
        return MathF.Max(tw, dw) + 4f;
    }

    private static void DrawClock(DashCanvas ctx, Pal pal, LayoutModel l, float x, float w, bool strokeOn, string time, string date)
    {
        float h = Math.Clamp(l.TopBarHeight, 48, 120);
        float cy = h / 2f;
        ClockSizes(l, out float ts, out float ds, out float boxH);
        string style = l.ClockStyle ?? "classic";
        float top = cy - boxH / 2f;
        if (style == "minimal")
        {
            ctx.Text(ctx.VR(x, cy - ts * 0.65f, w, ts * 1.3f), "right", time, ts, true, pal.Text, strokeOn);
            return;
        }
        if (style == "card")
        {
            var r = ctx.VR(x, top, w, boxH);
            ctx.FillRound(r, 12f * ctx.S, Theme.Alpha(pal.Card, 0.78f));
            ctx.StrokeRound(r, 12f * ctx.S, Theme.Alpha(pal.Border, 0.9f), 1f);
            ctx.Text(ctx.VR(x + 12f, top + 4f, w - 24f, boxH * 0.55f), "right", time, ts, true, pal.Text, strokeOn);
            if (!string.IsNullOrEmpty(date))
                ctx.Text(ctx.VR(x + 12f, top + boxH * 0.52f, w - 24f, boxH * 0.38f), "right", date, ds, false, pal.Muted, strokeOn);
            return;
        }
        if (style == "badge")
        {
            var r = ctx.VR(x, top, w, boxH);
            ctx.FillRound(r, 12f * ctx.S, pal.Accent);
            ctx.Text(ctx.VR(x + 10f, top + 4f, w - 20f, boxH * 0.55f), "center", time, ts, true, pal.OnAccent, strokeOn);
            if (!string.IsNullOrEmpty(date))
                ctx.Text(ctx.VR(x + 10f, top + boxH * 0.52f, w - 20f, boxH * 0.38f), "center", date, ds, false, Theme.Alpha(pal.OnAccent, 0.85f), strokeOn);
            return;
        }
        if (style == "pill")
        {
            var r = ctx.VR(x, top, w, boxH);
            ctx.FillRound(r, boxH / 2f * ctx.S, Theme.Alpha(pal.Card, 0.78f));
            ctx.StrokeRound(r, boxH / 2f * ctx.S, Theme.Alpha(pal.Border, 0.9f), 1f);
            float tw = ctx.VWidth(time, true, ts);
            float dw = string.IsNullOrEmpty(date) ? 0f : ctx.VWidth(date, false, ds);
            float content = tw + (dw > 0 ? 8f + dw : 0f);
            float cx = x + (w - content) / 2f;
            ctx.Text(ctx.VR(cx, top, tw + 4f, boxH), "left", time, ts, true, pal.Text, strokeOn);
            if (dw > 0)
                ctx.Text(ctx.VR(cx + tw + 8f, top, dw + 4f, boxH), "left", date, ds, false, pal.Muted, strokeOn);
            return;
        }
        if (style == "stacked")
        {
            float barW = 3f;
            ctx.FillRound(ctx.VR(x, cy - boxH / 2f, barW, boxH), barW / 2f * ctx.S, pal.Accent);
            float tx = x + barW + 8f;
            float tw = w - barW - 8f;
            ctx.Text(ctx.VR(tx, top, tw, boxH * 0.55f), "left", time, ts, true, pal.Text, strokeOn);
            if (!string.IsNullOrEmpty(date))
                ctx.Text(ctx.VR(tx, top + boxH * 0.52f, tw, boxH * 0.38f), "left", date, ds, false, pal.Muted, strokeOn);
            return;
        }
        if (style == "bold")
        {
            ctx.Text(ctx.VR(x, top, w, boxH * 0.62f), "right", time, ts, true, pal.Accent, strokeOn);
            if (!string.IsNullOrEmpty(date))
                ctx.Text(ctx.VR(x, top + boxH * 0.58f, w, boxH * 0.34f), "right", date, ds, false, pal.Muted, strokeOn);
            return;
        }
        if (style == "neon")
        {
            ctx.Text(ctx.VR(x, top, w, boxH * 0.62f), "right", time, ts, true, pal.Accent, strokeOn);
            if (!string.IsNullOrEmpty(date))
                ctx.Text(ctx.VR(x, top + boxH * 0.58f, w, boxH * 0.30f), "right", date, ds, false, pal.Muted, strokeOn);
            ctx.FillRound(ctx.VR(x + w - 96f, top + boxH - 2f, 96f, 2f), 1f * ctx.S, Theme.Alpha(pal.Accent, 0.85f));
            return;
        }
        ctx.Text(ctx.VR(x, top, w, boxH * 0.62f), "right", time, ts, true, pal.Text, strokeOn);
        if (!string.IsNullOrEmpty(date))
            ctx.Text(ctx.VR(x, top + boxH * 0.58f, w, boxH * 0.34f), "right", date, ds, false, pal.Muted, strokeOn);
    }

    // ── Weather ──────────────────────────────────────────────────────────────

    private static void WeatherSizes(LayoutModel l, out float icon, out float temp, out float desc, out float city, out float boxH)
    {
        float h = Math.Clamp(l.TopBarHeight, 48, 120);
        float k = ClampScale(l.TopBarWeatherScale) * Math.Clamp(h / 68f, 0.75f, 1.5f);
        string style = l.WeatherStyle ?? "inline";
        float baseH = style == "pill" ? 30f : (style == "card" || style == "banner") ? 54f : 52f;
        boxH = MathF.Min(h - 8f, baseH * k);
        float fit = MathF.Min(1f, boxH / (baseH * k));
        float s = k * MathF.Max(0.55f, fit);
        icon = 30f * s; temp = 22f * s; desc = 14f * s; city = 12.5f * s;
        if (style == "pill") { icon *= 0.8f; temp *= 0.82f; desc *= 0.85f; }
        if (style == "stacked") { icon = 22f * s; temp = 19f * s; desc = 13.5f * s; city = 12.5f * s; }
    }

    private static float MeasureWeather(DashCanvas ctx, LayoutModel l, WeatherData w)
    {
        WeatherSizes(l, out float icon, out float temp, out float desc, out float city, out _);
        string style = l.WeatherStyle ?? "inline";
        string tempTxt = Model.TempText(w.Temp) + "°C";
        string descTxt = Model.WeatherText(w.Code);
        string cityTxt = (w.City ?? "").Trim();
        float tw = ctx.VWidth(tempTxt, true, temp);
        float dw = ctx.VWidth(descTxt, false, desc);
        float cw = string.IsNullOrEmpty(cityTxt) ? 0f : ctx.VWidth(cityTxt, false, city);
        float iw = icon * 0.95f;
        if (style == "minimal") return iw + 6f + tw;
        if (style == "compact") return iw + 6f + tw + 8f + dw;
        if (style == "text") return MathF.Max(tw + 8f + dw, cw);
        if (style == "card") return 12f + iw + 8f + MathF.Max(tw + 8f + dw, cw) + 12f;
        if (style == "banner") return 10f + 4f + 10f + iw + 8f + MathF.Max(tw + 8f + dw, cw) + 12f;
        if (style == "pill") return 12f + iw + 6f + tw + 8f + dw + 12f;
        if (style == "stacked") return MathF.Max(MathF.Max(iw, tw), MathF.Max(dw, cw)) + 10f;
        return iw + 6f + MathF.Max(tw + 8f + dw, cw);
    }

    private static void DrawWeather(DashCanvas ctx, Pal pal, LayoutModel l, WeatherData w, float x, float wd, bool strokeOn)
    {
        if (l == null || !l.WeatherEnabled || w == null || !w.Valid) return;
        float h = Math.Clamp(l.TopBarHeight, 48, 120);
        float cy = h / 2f;
        WeatherSizes(l, out float icon, out float temp, out float desc, out float city, out float boxH);
        string style = l.WeatherStyle ?? "inline";
        string iconTxt = Model.WeatherIcon(w.Code, w.Day);
        string tempTxt = Model.TempText(w.Temp) + "°C";
        string descTxt = Model.WeatherText(w.Code);
        string cityTxt = (w.City ?? "").Trim();
        float tw = ctx.VWidth(tempTxt, true, temp);
        float dw = ctx.VWidth(descTxt, false, desc);
        float cw = string.IsNullOrEmpty(cityTxt) ? 0f : ctx.VWidth(cityTxt, false, city);
        float iw = icon * 0.95f;
        float top = cy - boxH / 2f;
        float lineTop = top + boxH * 0.06f;
        float lineH = boxH * 0.52f;
        float subTop = top + boxH * 0.56f;
        float subH = boxH * 0.38f;
        if (style == "minimal")
        {
            ctx.Text(ctx.VR(x, cy - temp * 0.7f, iw, temp * 1.4f), "center", iconTxt, icon, false, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x + iw + 6f, cy - temp * 0.7f, tw + 4f, temp * 1.4f), "left", tempTxt, temp, true, pal.Text, strokeOn);
            return;
        }
        if (style == "compact")
        {
            ctx.Text(ctx.VR(x, cy - temp * 0.7f, iw, temp * 1.4f), "center", iconTxt, icon, false, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x + iw + 6f, cy - temp * 0.7f, tw + 4f, temp * 1.4f), "left", tempTxt, temp, true, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x + iw + 6f + tw + 8f, cy - desc * 0.7f, dw + 4f, desc * 1.4f), "left", descTxt, desc, false, pal.Muted, strokeOn);
            return;
        }
        if (style == "text")
        {
            ctx.Text(ctx.VR(x, lineTop, tw + 4f, lineH), "left", tempTxt, temp, true, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x + tw + 8f, lineTop, dw + 4f, lineH), "left", descTxt, desc, false, pal.Muted, strokeOn);
            if (!string.IsNullOrEmpty(cityTxt))
                ctx.Text(ctx.VR(x, subTop, wd, subH), "left", cityTxt, city, false, pal.Muted, strokeOn);
            return;
        }
        if (style == "card" || style == "banner")
        {
            var r = ctx.VR(x, top, wd, boxH);
            if (style == "banner")
            {
                ctx.FillRound(r, 12f * ctx.S, Theme.Alpha(pal.Accent, 0.18f));
                ctx.StrokeRound(r, 12f * ctx.S, Theme.Alpha(pal.Accent, 0.45f), 1f);
                ctx.FillRound(ctx.VR(x + 10f, top + 8f, 4f, boxH - 16f), 2f * ctx.S, pal.Accent);
            }
            else
            {
                ctx.FillRound(r, 12f * ctx.S, Theme.Alpha(pal.Card, 0.78f));
                ctx.StrokeRound(r, 12f * ctx.S, Theme.Alpha(pal.Border, 0.9f), 1f);
            }
            float ix = style == "banner" ? x + 24f : x + 12f;
            float tx = ix + iw + 8f;
            ctx.Text(ctx.VR(ix, top + boxH * 0.16f, iw, boxH * 0.68f), "center", iconTxt, icon, false, pal.Text, strokeOn);
            ctx.Text(ctx.VR(tx, lineTop, tw + 4f, lineH), "left", tempTxt, temp, true, pal.Text, strokeOn);
            ctx.Text(ctx.VR(tx + tw + 8f, lineTop, dw + 4f, lineH), "left", descTxt, desc, false, pal.Muted, strokeOn);
            if (!string.IsNullOrEmpty(cityTxt))
                ctx.Text(ctx.VR(tx, subTop, wd - (tx - x) - 8f, subH), "left", cityTxt, city, false, pal.Muted, strokeOn);
            return;
        }
        if (style == "pill")
        {
            var r = ctx.VR(x, top, wd, boxH);
            ctx.FillRound(r, boxH / 2f * ctx.S, Theme.Alpha(pal.Card, 0.78f));
            ctx.StrokeRound(r, boxH / 2f * ctx.S, Theme.Alpha(pal.Border, 0.9f), 1f);
            float ix = x + 12f;
            ctx.Text(ctx.VR(ix, top, iw, boxH), "center", iconTxt, icon, false, pal.Text, strokeOn);
            ctx.Text(ctx.VR(ix + iw + 6f, top, tw + 4f, boxH), "left", tempTxt, temp, true, pal.Text, strokeOn);
            ctx.Text(ctx.VR(ix + iw + 6f + tw + 8f, top, dw + 4f, boxH), "left", descTxt, desc, false, pal.Muted, strokeOn);
            return;
        }
        if (style == "stacked")
        {
            float colW = wd;
            ctx.Text(ctx.VR(x, top, colW, boxH * 0.30f), "center", iconTxt, icon, false, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x, top + boxH * 0.27f, colW, boxH * 0.28f), "center", tempTxt, temp, true, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x, top + boxH * 0.53f, colW, boxH * 0.22f), "center", descTxt, desc, false, pal.Muted, strokeOn);
            if (!string.IsNullOrEmpty(cityTxt))
                ctx.Text(ctx.VR(x, top + boxH * 0.74f, colW, boxH * 0.20f), "center", cityTxt, city, false, pal.Muted, strokeOn);
            return;
        }
        // inline
        ctx.Text(ctx.VR(x, top + boxH * 0.16f, iw, boxH * 0.68f), "center", iconTxt, icon, false, pal.Text, strokeOn);
        float tx2 = x + iw + 6f;
        ctx.Text(ctx.VR(tx2, lineTop, tw + 4f, lineH), "left", tempTxt, temp, true, pal.Text, strokeOn);
        ctx.Text(ctx.VR(tx2 + tw + 8f, lineTop, dw + 4f, lineH), "left", descTxt, desc, false, pal.Muted, strokeOn);
        if (!string.IsNullOrEmpty(cityTxt))
            ctx.Text(ctx.VR(tx2, subTop, wd - (tx2 - x), subH), "left", cityTxt, city, false, pal.Muted, strokeOn);
    }

    // ── Battery ──────────────────────────────────────────────────────────────

    private static void BatterySizes(LayoutModel l, out float pctSize, out float batW, out float batH, out float boxH, out float s)
    {
        float h = Math.Clamp(l.TopBarHeight, 48, 120);
        float k = ClampScale(l.TopBarBatteryScale) * Math.Clamp(h / 68f, 0.75f, 1.5f);
        string style = l.BatteryStyle ?? "icon";
        float baseH = style == "ring" || style == "stacked" ? 34f : style == "bar" ? 30f : style == "pill" ? 24f : 24f;
        boxH = MathF.Min(h - 8f, baseH * k);
        float fit = MathF.Min(1f, boxH / (baseH * k));
        s = k * MathF.Max(0.55f, fit);
        pctSize = 13f * s;
        batH = 14f * s;
        batW = 28f * s;
        if (style == "ring") pctSize = 12f * s;
        else if (style == "bar" || style == "pill" || style == "segments") pctSize = 12.5f * s;
        else if (style == "stacked") pctSize = 12f * s;
    }

    private static float MeasureBattery(DashCanvas ctx, LayoutModel l, int level)
    {
        BatterySizes(l, out float ps, out float bw, out _, out _, out float s);
        string style = l.BatteryStyle ?? "icon";
        string pct = Math.Clamp(level, 0, 100) + "%";
        float tw = ctx.VWidth(pct, true, ps);
        if (style == "text") return tw + 4f;
        if (style == "pill") return MathF.Max(64f * s, tw + 24f * s);
        if (style == "bar") return MathF.Max(84f * s, tw + 4f);
        if (style == "segments") return 4f * 13f * s + 3f * 3f * s + 7f * s + tw + 4f * s;
        if (style == "ring") return MathF.Min(Math.Clamp(l.TopBarHeight, 48, 120) - 10f, 34f * s);
        if (style == "dot") return 8f * s + 6f * s + tw + 4f;
        if (style == "stacked") return MathF.Max(bw + 3f * s, tw + 4f);
        return bw + 3f * s + 6f * s + tw + 4f;
    }

    private static void DrawBattery(DashCanvas ctx, Pal pal, LayoutModel l, int level, bool charging, float x, float w, bool strokeOn)
    {
        if (l == null || !l.BatteryEnabled || level < 0) return;
        level = Math.Clamp(level, 0, 100);
        float h = Math.Clamp(l.TopBarHeight, 48, 120);
        float cy = h / 2f;
        BatterySizes(l, out float ps, out float bw, out float bh, out float boxH, out float s);
        string style = l.BatteryStyle ?? "icon";
        Color col = level <= 15 && !charging ? pal.Danger : charging ? pal.Success : pal.Accent;
        string pct = level + "%";
        float top = cy - boxH / 2f;
        if (style == "pill")
        {
            var r = ctx.VR(x, top, w, boxH);
            ctx.FillRound(r, boxH / 2f * ctx.S, Theme.Alpha(pal.Card, 0.78f));
            ctx.StrokeRound(r, boxH / 2f * ctx.S, Theme.Alpha(pal.Border, 0.9f), 1f);
            float innerW = MathF.Max(0f, (w - 4f * s) * level / 100f);
            if (innerW > 0.5f)
                ctx.FillRound(ctx.VR(x + 2f * s, top + 2f * s, innerW, boxH - 4f * s), (boxH - 4f * s) / 2f * ctx.S, Theme.Alpha(col, 0.55f));
            ctx.Text(ctx.VR(x, top, w, boxH), "center", pct, ps, true, pal.Text, strokeOn);
            return;
        }
        if (style == "bar")
        {
            ctx.Text(ctx.VR(x, top, w, boxH * 0.55f), "left", pct, ps, true, pal.Text, strokeOn);
            float barH = 7f * s;
            float barY = top + boxH * 0.62f;
            ctx.FillRound(ctx.VR(x, barY, w, barH), barH / 2f * ctx.S, Theme.Alpha(pal.Border, 0.65f));
            float fw = MathF.Max(0f, w * level / 100f);
            if (fw > 0.5f) ctx.FillRound(ctx.VR(x, barY, fw, barH), barH / 2f * ctx.S, col);
            return;
        }
        if (style == "text")
        {
            ctx.Text(ctx.VR(x, cy - ps * 0.8f, w, ps * 1.6f), "right", pct, ps, true, col, strokeOn);
            return;
        }
        if (style == "segments")
        {
            float segW = 13f * s, segH = 13f * s, gap = 3f * s;
            int lit = (int)MathF.Ceiling(level / 25f);
            for (int i = 0; i < 4; i++)
            {
                var sr = ctx.VR(x + i * (segW + gap), cy - segH / 2f, segW, segH);
                ctx.FillRound(sr, 3f * s * ctx.S, i < lit ? col : Theme.Alpha(pal.Border, 0.55f));
            }
            float tx = x + 4f * segW + 3f * gap + 7f * s;
            ctx.Text(ctx.VR(tx, cy - ps * 0.8f, w - (tx - x), ps * 1.6f), "left", pct, ps, true, pal.Text, strokeOn);
            return;
        }
        if (style == "ring")
        {
            float d = MathF.Min(h - 10f, 34f * s);
            var rect = ctx.VR(x, cy - d / 2f, d, d);
            float stroke = MathF.Max(2f, 3f * s) * ctx.S;
            using (var bgPen = new Pen(Theme.Alpha(pal.Border, 0.55f), stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                ctx.G.DrawArc(bgPen, rect, -90f, 360f);
            if (level > 0)
            {
                using var pen = new Pen(col, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                ctx.G.DrawArc(pen, rect, -90f, 360f * level / 100f);
            }
            ctx.Text(ctx.VR(x, cy - ps * 0.8f, d, ps * 1.6f), "center", pct, ps, true, pal.Text, strokeOn);
            return;
        }
        if (style == "dot")
        {
            float dotD = 8f * s;
            ctx.FillCircle(ctx.O.X + (x + dotD / 2f) * ctx.S, ctx.O.Y + cy * ctx.S, dotD / 2f * ctx.S, col);
            ctx.Text(ctx.VR(x + dotD + 6f * s, cy - ps * 0.8f, w - dotD - 6f * s, ps * 1.6f), "left", pct, ps, true, pal.Text, strokeOn);
            return;
        }
        if (style == "stacked")
        {
            float ix = x + (w - (bw + 3f * s)) / 2f;
            float by = top + boxH * 0.04f;
            DrawBatteryIcon(ctx, pal, ix, by, bw, bh, s, level, charging, col);
            ctx.Text(ctx.VR(x, top + boxH * 0.54f, w, boxH * 0.42f), "center", pct, ps, true, col, strokeOn);
            return;
        }
        // icon
        DrawBatteryIcon(ctx, pal, x, cy - bh / 2f, bw, bh, s, level, charging, col);
        float tx2 = x + bw + 3f * s + 6f * s;
        ctx.Text(ctx.VR(tx2, cy - ps * 0.8f, w - (tx2 - x), ps * 1.6f), "left", pct, ps, true, col, strokeOn);
    }

    private static void DrawBatteryIcon(DashCanvas ctx, Pal pal, float x, float y, float bw, float bh, float s, int level, bool charging, Color col)
    {
        Color icol = level <= 15 && !charging ? pal.Danger : pal.Muted;
        ctx.StrokeRound(ctx.VR(x, y, bw, bh), 4f * s * ctx.S, icol, MathF.Max(1f, 1.4f * s * ctx.S));
        ctx.FillRound(ctx.VR(x + bw + 0.5f * s, y + bh * 0.3f, 3f * s, bh * 0.4f), 1.5f * s * ctx.S, icol);
        float inner = MathF.Max(0f, (bw - 5f * s) * level / 100f);
        if (inner > 0.5f)
            ctx.FillRound(ctx.VR(x + 2.5f * s, y + 2.5f * s, inner, bh - 5f * s), 1.5f * s * ctx.S, charging ? pal.Success : icol);
    }

    // ── Game pill ────────────────────────────────────────────────────────────

    private static float GameFont(LayoutModel l)
    {
        float h = Math.Clamp(l.TopBarHeight, 48, 120);
        float hk = Math.Clamp(h / 68f, 0.75f, 1.5f);
        return MathF.Min(14f, 11.5f * hk);
    }

    private static float MeasureGame(DashCanvas ctx, LayoutModel l, string game)
    {
        float fs = GameFont(l);
        float tw = ctx.VWidth(game, true, fs);
        string style = l.TopBarGameStyle ?? "pill";
        if (style == "text") return 7f * (fs / 12f) + 6f * (fs / 12f) + tw + 4f;
        return tw + 34f * (fs / 12f);
    }

    private static void DrawGame(DashCanvas ctx, Pal pal, LayoutModel l, float x, float w, string game, bool strokeOn)
    {
        float h = Math.Clamp(l.TopBarHeight, 48, 120);
        float cy = h / 2f;
        float fs = GameFont(l);
        float u = fs / 12f;
        string style = l.TopBarGameStyle ?? "pill";
        float pillH = MathF.Min(h - 8f, 26f * u);
        var gr = ctx.VR(x, cy - pillH / 2f, w, pillH);
        if (style == "pill")
        {
            ctx.FillRound(gr, pillH / 2f * ctx.S, Theme.Alpha(pal.Card, 0.55f));
            ctx.StrokeRound(gr, pillH / 2f * ctx.S, Theme.Alpha(pal.Text, 0.12f), 1f);
        }
        else if (style == "outline")
        {
            ctx.StrokeRound(gr, pillH / 2f * ctx.S, Theme.Alpha(pal.Accent, 0.55f), 1f);
        }
        float dotR = 3.5f * u;
        float dotX = x + (style == "text" ? dotR : 13f * u);
        ctx.FillCircle(ctx.O.X + dotX * ctx.S, ctx.O.Y + cy * ctx.S, dotR * ctx.S, pal.Success);
        float tx = style == "text" ? dotX + dotR + 6f * u : x + 21f * u;
        ctx.Text(ctx.VR(tx, cy - fs * 0.75f, w - (tx - x) - 2f * u, fs * 1.5f), "left", game, fs, true, pal.Text, strokeOn);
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
        // Size the preview card from its free rect when it has one, else from its legacy grid cell.
        float padVirtual = 16f;
        float w, h;
        if (card.HasRect)
        {
            w = MathF.Max((float)card.W, 160f);
            h = MathF.Max((float)card.H, 100f);
        }
        else
        {
            float colW = (lw - 24f - 10f * 11) / 12f;
            float rowH = (lw - 24f) / 12f * 0.5625f;
            int cs = Math.Max(1, card.ColSpan), rs = Math.Max(1, card.RowSpan);
            w = cs * colW + (cs - 1) * 10f;
            h = rs * rowH + (rs - 1) * 10f;
        }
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
