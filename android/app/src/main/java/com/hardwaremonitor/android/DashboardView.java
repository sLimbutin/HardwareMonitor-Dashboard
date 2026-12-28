package com.hardwaremonitor.android;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RadialGradient;
import android.graphics.Rect;
import android.graphics.RectF;
import android.graphics.Shader;
import android.graphics.Typeface;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.View;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;
import java.util.Locale;

/** Draws the dashboard layout with Canvas and handles page chips + the connection status pill. */
final class DashboardView extends View {
    interface Listener {
        void onConnectionTap();
        void onWeatherTap();
        void onEditSensor(Layout.Card card, Layout.SensorSpec sensor);
        void onEditChart(Layout.Card card, Layout.Chart chart);
        void onLayoutEdited();
        void onUndo();
        void onRedo();
    }

    static final int PILL_SEARCHING = 0;
    static final int PILL_CONNECTING = 1;
    static final int PILL_CONNECTED = 2;
    static final int PILL_OFFLINE = 3;

    private static final class Pal {
        int bg, card, cardSub, accent, text, muted, border, onAccent, danger, warning, success;
        int cardFill, cardBorder, insetFill, insetBorder;
        boolean hud, glass, liquid, outline, material, light;
        float radius;
        double fontScale;
    }

    /** Hit box of one chart or sensor block inside a card (virtual canvas coordinates). */
    private static final class BlockHit {
        final boolean isChart;
        final Layout.Chart chart;
        final Layout.SensorSpec sensor;
        final boolean linked;
        final RectF rect = new RectF();
        final RectF handle = new RectF();
        BlockHit(Layout.Chart ch) { isChart = true; chart = ch; sensor = null; linked = false; }
        BlockHit(Layout.SensorSpec s, boolean linked) { isChart = false; chart = null; sensor = s; this.linked = linked; }
    }

    /** Hit boxes of one card drawn in the last frame (virtual canvas coordinates). */
    private static final class CardHit {
        final Layout.Card card;
        final RectF rect = new RectF();
        final RectF content = new RectF();
        final RectF addRect = new RectF();
        final RectF addChartRect = new RectF();
        final RectF resizeRect = new RectF();
        final List<BlockHit> blocks = new ArrayList<>();
        CardHit(Layout.Card c) { card = c; }
    }

    private Layout layout = new Layout();
    private Snapshot snapshot = new Snapshot();
    private final DashboardData data = new DashboardData();
    private Listener listener;
    private String pageId = "";
    private String linkHint = "Tap the connection pill to set the PC bridge IP address.";
    private long lastSampleTick = 0;

    private float scale = 1f;
    private float offX = 0f;
    private float offY = 0f;
    private int pillState = PILL_SEARCHING;
    private int pillSensors = 0;
    private final RectF pillRect = new RectF();
    private final RectF pillHitRect = new RectF();
    private final RectF weatherHitRect = new RectF();
    private final List<Object[]> pageHits = new ArrayList<>();

    // ── Edit mode (drag / resize cards and blocks, + button) ──
    private boolean editMode = false;
    private final List<CardHit> cardHits = new ArrayList<>();
    private final List<Layout.Card> legacyCardsBuf = new ArrayList<>();
    private final RectF editToggleRect = new RectF();
    private final RectF undoRect = new RectF();
    private final RectF redoRect = new RectF();
    private boolean canUndo = false, canRedo = false;
    private Layout pendingLayout = null;
    private static final int PEND_NONE = 0, PEND_TOGGLE = 1, PEND_ADD = 2, PEND_CARD_MOVE = 3, PEND_CARD_RESIZE = 4,
            PEND_BLOCK_MOVE = 5, PEND_BLOCK_RESIZE = 6, PEND_SENSOR_TAP = 7, PEND_CHART_TAP = 8, PEND_ADD_CHART = 9,
            PEND_UNDO = 10, PEND_REDO = 11;
    private int pendKind = PEND_NONE;
    private Layout.Card pendCard;
    private Layout.Chart pendChart;
    private Layout.SensorSpec pendSensor;
    private boolean pendLinked = false;
    private float downX, downY, dragStartVx, dragStartVy;
    private boolean dragging = false;
    private int dragKind = PEND_NONE;
    private Layout.Card dragCard;
    private Layout.Chart dragChart;
    private Layout.SensorSpec dragSensor;
    private float dragOrigX, dragOrigY, dragOrigW, dragOrigH;
    private float dragContentW = 1f, dragContentH = 1f;

    private final Paint pFill = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint pStroke = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint pText = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint pLine = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint pImg = new Paint(Paint.FILTER_BITMAP_FLAG);
    private Typeface tfRegular = Typeface.create("sans-serif", Typeface.NORMAL);
    private Typeface tfMedium = Typeface.create("sans-serif-medium", Typeface.NORMAL);
    private Typeface tfBold = Typeface.create("sans-serif", Typeface.BOLD);
    private String fontKey = "";

    // Wallpaper + cached background bitmap
    private Bitmap wallpaper;
    private Bitmap bgCache;
    private String bgKey = "";

    // Battery indicator (reported by MainActivity)
    private int batteryLevel = -1;
    private boolean batteryCharging = false;

    // Reused scratch buffers so drawing a frame allocates far less (no GC churn on animated dashboards)
    private final List<Layout.Card> pageCardsBuf = new ArrayList<>();
    private final List<Layout.SensorSpec> unassignedBuf = new ArrayList<>();
    private int[] slotR = new int[8], slotC = new int[8], slotCS = new int[8], slotRS = new int[8];
    private float[] fxBuf, fyBuf, qxBuf, qyBuf;
    private final Path fillPath = new Path();
    private final Path linePath = new Path();

    DashboardView(Context context) {
        super(context);
        setFocusable(true);
        pStroke.setStrokeCap(Paint.Cap.BUTT);
    }

    void setListener(Listener l) { listener = l; }

    void setWallpaper(Bitmap bmp) {
        if (wallpaper == bmp) { invalidate(); return; }
        wallpaper = bmp;
        bgKey = "";
        invalidate();
    }

    void setBattery(int level, boolean charging) {
        if (level == batteryLevel && charging == batteryCharging) return;
        batteryLevel = level;
        batteryCharging = charging;
        invalidate();
    }

    private void applyFont(Layout.Profile profile) {
        String fam = layout.effectiveFontFamily(profile);
        if (fam.equals(fontKey)) return;
        fontKey = fam;
        Typeface[] tf = Fonts.get(getContext(), fam);
        tfRegular = tf[0];
        tfBold = tf[1];
        tfMedium = tf[2];
    }

    void setLayout(Layout l) {
        if (l == null) return;
        if (dragging) { pendingLayout = l; return; }
        applyIncomingLayout(l);
    }

    void setHistoryState(boolean undoAvailable, boolean redoAvailable) {
        if (canUndo == undoAvailable && canRedo == redoAvailable) return;
        canUndo = undoAvailable;
        canRedo = redoAvailable;
        invalidate();
    }

    private void applyIncomingLayout(Layout l) {
        this.layout = l;
        if (l.tabletEditLocked) {
            editMode = false;
            editToggleRect.setEmpty();
            undoRect.setEmpty();
            redoRect.setEmpty();
            pendKind = PEND_NONE;
            pendCard = null;
            pendChart = null;
            pendSensor = null;
            pendLinked = false;
        }
        Loc.apply(l.uiLanguage);
        Layout.Profile prof = layout.matchProfile(snapshot.game);
        List<Layout.Page> pages = layout.pagesFor(prof);
        if (pageId.isEmpty() || !Layout.hasPage(pages, pageId)) pageId = layout.defaultPageFor(prof);
        invalidate();
    }

    Layout getLayout() { return layout; }

    void setSensors(Snapshot s) {
        if (s == null) return;
        this.snapshot = s;
        Layout.Profile prof = layout.matchProfile(s.game);
        List<Layout.Page> pages = layout.pagesFor(prof);
        if (pageId.isEmpty() || !Layout.hasPage(pages, pageId)) pageId = layout.defaultPageFor(prof);
        if (s.connected && s.tickMs != 0 && s.tickMs != lastSampleTick) {
            lastSampleTick = s.tickMs;
            data.sample(layout, s, s.tickMs);
        }
        invalidate();
    }

    Snapshot getSnapshot() { return snapshot; }

    Layout.Profile currentProfile() { return layout.matchProfile(snapshot.game); }

    void setLinkHint(String hint) {
        linkHint = hint == null ? "" : hint;
        invalidate();
    }

    /** Updates the connection status pill (bottom-right). Tap it to open the IP settings popup. */
    void setConnectionStatus(boolean connected, boolean searching, int sensors, int latencyMs, String host) {
        int ns;
        if (connected) ns = PILL_CONNECTED;
        else if (host == null || host.isEmpty()) ns = searching ? PILL_SEARCHING : PILL_OFFLINE;
        else ns = searching && (host == null || host.isEmpty()) ? PILL_SEARCHING : PILL_CONNECTING;
        if (ns != pillState || sensors != pillSensors) {
            pillState = ns;
            pillSensors = Math.max(0, sensors);
            postInvalidate();
        }
    }

    /** Pill bounds in view pixels (used by the first-launch tutorial highlight). */
    RectF getPillBounds() {
        return new RectF(pillRect);
    }

    void resetPage() {
        pageId = layout.defaultPageFor(layout.matchProfile(snapshot.game));
        invalidate();
    }

    void advancePage() {
        Layout.Profile prof = layout.matchProfile(snapshot.game);
        List<Layout.Page> pages = layout.pagesFor(prof);
        if (pages.size() < 2) return;
        int idx = 0;
        for (int i = 0; i < pages.size(); i++) if (pages.get(i).id.equals(pageId)) idx = i;
        pageId = pages.get((idx + 1) % pages.size()).id;
        invalidate();
    }

    // ── Palette ─────────────────────────────────────────────────────────────

    private Pal buildPal(Layout.Profile profile) {
        Pal p = new Pal();
        String cs = layout.effectiveCardStyle(profile);
        p.hud = "hud".equals(cs);
        p.glass = "glass".equals(cs);
        p.liquid = "liquid".equals(cs);
        p.material = "material".equals(cs);
        p.outline = "outline".equals(cs);
        int transp = Layout.clamp(layout.effectiveTransparency(profile), 0, 100);
        p.bg = Layout.color(layout.themeColor(profile, "--bg", "#080e1a"), 0xFF080E1A);
        p.card = Layout.color(layout.themeColor(profile, "--card", "#111827"), 0xFF111827);
        p.cardSub = Layout.color(layout.themeColor(profile, "--card-sub", "#1f2937"), 0xFF1F2937);
        p.accent = Layout.color(layout.themeColor(profile, "--accent", "#67e8f9"), 0xFF67E8F9);
        p.text = Layout.color(layout.themeColor(profile, "--text", "#f0fdfa"), 0xFFF0FDFA);
        p.muted = Layout.color(layout.themeColor(profile, "--muted", "#9ca3af"), 0xFF9CA3AF);
        p.border = Layout.color(layout.themeColor(profile, "--border", "#374151"), 0xFF374151);
        p.light = Layout.luminance(p.bg) > 0.5;
        if ((p.muted & 0xFFFFFF) == (p.text & 0xFFFFFF)) p.muted = Layout.mix(p.muted, p.bg, 0.25);
        p.onAccent = Layout.luminance(p.accent) > 0.55 ? 0xFF0B1220 : 0xFFFFFFFF;
        p.danger = 0xFFF43F5E;
        p.warning = 0xFFF59E0B;
        p.success = 0xFF10B981;
        p.radius = p.hud ? 14f : p.liquid ? 26f : p.material ? 28f : 20f;
        p.fontScale = Layout.clampD(layout.effectiveSettingsFontSize(profile) / 100.0, 0.5, 2.0);

        double ft = 1.0 - transp / 100.0;
        int fill;
        if (p.glass) fill = Layout.alpha(p.card, 0.62);
        else if (p.liquid) fill = Layout.alpha(Layout.mix(p.card, 0xFFFFFFFF, 0.10), 0.42);
        else if (p.hud) fill = Layout.alpha(Layout.mix(p.card, p.bg, 0.15), 0.82);
        else if (p.outline) fill = 0;
        else fill = p.card;
        p.cardFill = fill == 0 ? 0 : Layout.alpha(fill, ft);

        if (p.glass) p.cardBorder = Layout.alpha(p.text, 0.16);
        else if (p.liquid) p.cardBorder = Layout.alpha(Layout.mix(p.text, p.accent, 0.30), p.light ? 0.50 : 0.42);
        else if (p.material) p.cardBorder = Layout.mix(p.card, p.text, p.light ? 0.05 : 0.06);
        else if (p.hud) p.cardBorder = Layout.alpha(Layout.mix(p.card, p.text, 0.13), 0.85);
        else if (p.outline) p.cardBorder = Layout.mix(p.bg, p.text, 0.28);
        else p.cardBorder = Layout.mix(p.card, p.text, 0.075);

        if (p.glass) {
            p.insetFill = Layout.alpha(p.cardSub, 0.55);
            p.insetBorder = Layout.alpha(p.text, 0.10);
        } else if (p.liquid) {
            p.insetFill = Layout.alpha(Layout.mix(p.cardSub, 0xFFFFFFFF, 0.12), 0.34);
            p.insetBorder = Layout.alpha(Layout.mix(p.text, 0xFFFFFFFF, 0.45), p.light ? 0.50 : 0.24);
        } else if (p.material) {
            p.insetFill = Layout.mix(p.card, p.accent, p.light ? 0.07 : 0.12);
            p.insetBorder = 0;
        } else if (p.outline) {
            p.insetFill = 0;
            p.insetBorder = Layout.mix(p.bg, p.text, 0.18);
        } else {
            int c = Layout.mix(p.card, p.text, 0.04);
            p.insetFill = ft >= 0.999 ? c : Layout.alpha(c, ft);
            p.insetBorder = Layout.mix(p.card, p.text, 0.065);
        }
        return p;
    }

    // ── Low-level drawing helpers ───────────────────────────────────────────

    private float rowH(boolean bold, float size) {
        pText.setTypeface(bold ? tfBold : tfRegular);
        pText.setTextSize(Math.max(1f, size));
        Paint.FontMetrics fm = pText.getFontMetrics();
        return fm.descent - fm.ascent;
    }

    private float textW(String s, boolean bold, float size) {
        pText.setTypeface(bold ? tfBold : tfRegular);
        pText.setTextSize(Math.max(1f, size));
        return pText.measureText(Layout.cleanText(s));
    }

    private void drawText(Canvas c, String s, float l, float t, float r, float b, float size,
                          int color, boolean bold, Paint.Align align, boolean clip) {
        if (s == null || s.isEmpty() || r <= l || b <= t) return;
        Paint p = pText;
        p.setTypeface(bold ? tfBold : tfRegular);
        p.setTextSize(Math.max(1f, size));
        p.setColor(color);
        p.setTextAlign(align);
        Paint.FontMetrics fm = p.getFontMetrics();
        float baseline = t + (b - t - (fm.descent - fm.ascent)) / 2f - fm.ascent;
        int save = 0;
        if (clip) {
            save = c.save();
            c.clipRect(l, t - size * 0.08f, r, b + size * 0.08f);
        }
        float x = align == Paint.Align.LEFT ? l : align == Paint.Align.RIGHT ? r : (l + r) / 2f;
        c.drawText(Layout.cleanText(s), x, baseline, p);
        if (clip) c.restoreToCount(save);
    }

    private void fillRound(Canvas c, float l, float t, float r, float b, float rad, int color) {
        if (color == 0 || r <= l || b <= t) return;
        float rr = Math.max(0f, Math.min(rad, Math.min(r - l, b - t) / 2f));
        pFill.setStyle(Paint.Style.FILL);
        pFill.setColor(color);
        pFill.setShader(null);
        c.drawRoundRect(l, t, r, b, rr, rr, pFill);
    }

    private void strokeRound(Canvas c, float l, float t, float r, float b, float rad, int color, float width) {
        if (color == 0 || r <= l || b <= t) return;
        float rr = Math.max(0f, Math.min(rad, Math.min(r - l, b - t) / 2f));
        pStroke.setStyle(Paint.Style.STROKE);
        pStroke.setColor(color);
        pStroke.setStrokeWidth(Math.max(0.5f, width));
        pStroke.setShader(null);
        c.drawRoundRect(l, t, r, b, rr, rr, pStroke);
    }

    // ── Background (mirrors the companion's PaintBg: solid, gradient, glow, aurora, tonal, image) ──

    private static int shiftHue(int color, float deg) {
        float[] hsv = new float[3];
        Color.colorToHSV(color, hsv);
        hsv[0] = (hsv[0] + deg) % 360f;
        return Color.HSVToColor((color >>> 24) & 0xFF, hsv);
    }

    private void radial(Canvas c, float cx, float cy, float radius, int c0, int c1, int c2, int w, int h) {
        if (radius < 2f) return;
        pFill.setStyle(Paint.Style.FILL);
        pFill.setShader(new RadialGradient(cx, cy, radius, new int[]{c0, c1, c2}, new float[]{0f, 0.30f, 1f}, Shader.TileMode.CLAMP));
        c.drawRect(0f, 0f, w, h, pFill);
        pFill.setShader(null);
    }

    private void drawWallpaperCover(Canvas c, Bitmap img, float l, float t, float w, float h) {
        float tw = img.getWidth(), th = img.getHeight();
        if (tw <= 0 || th <= 0) return;
        float rectAr = w / h, texAr = tw / th;
        float sx, sy, sw, sh;
        if (texAr > rectAr) {
            sh = th;
            sw = th * rectAr;
            sx = (tw - sw) / 2f;
            sy = 0;
        } else {
            sw = tw;
            sh = tw / rectAr;
            sx = 0;
            sy = (th - sh) / 2f;
        }
        Rect src = new Rect((int) sx, (int) sy, (int) (sx + sw), (int) (sy + sh));
        RectF dst = new RectF(l, t, l + w, t + h);
        c.drawBitmap(img, src, dst, pImg);
    }

    private void drawBackground(Canvas canvas, Pal pal, Layout.Profile profile, float lw, float lh) {
        String style = layout.effectiveBgStyle(profile);
        if (style == null || style.isEmpty()) style = "solid";
        boolean fancy = "image".equals(style) || "gradient".equals(style) || "glow".equals(style)
                || "aurora".equals(style) || "tonal".equals(style);
        if (!fancy) {
            canvas.drawColor(pal.bg);
            return;
        }
        int w = Math.max(1, Math.round(lw)), h = Math.max(1, Math.round(lh));
        String key = style + "|" + w + "x" + h + "|" + pal.bg + "|" + pal.accent + "|" + pal.light + "|"
                + (wallpaper == null ? 0 : System.identityHashCode(wallpaper));
        if (bgCache != null && key.equals(bgKey) && bgCache.getWidth() == w && bgCache.getHeight() == h) {
            canvas.drawBitmap(bgCache, 0f, 0f, pImg);
            return;
        }
        if (bgCache != null) {
            try { bgCache.recycle(); } catch (Exception ignored) { }
            bgCache = null;
        }
        Bitmap bmp = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(bmp);
        c.drawColor(pal.bg);
        if ("image".equals(style)) {
            if (wallpaper != null) drawWallpaperCover(c, wallpaper, 0f, 0f, w, h);
            c.drawColor(Layout.alpha(pal.bg, pal.light ? 0.38 : 0.48));
        } else {
            int top, bottom;
            if ("gradient".equals(style)) {
                top = Layout.mix(pal.bg, pal.accent, 0.10);
                bottom = Layout.mix(pal.bg, pal.light ? 0xFFFFFFFF : 0xFF000000, 0.12);
            } else if ("glow".equals(style)) {
                top = Layout.mix(pal.bg, pal.accent, 0.26);
                bottom = Layout.mix(pal.bg, 0xFF000000, 0.30);
            } else if ("aurora".equals(style)) {
                int second = shiftHue(pal.accent, 70f);
                top = Layout.mix(pal.bg, pal.accent, 0.30);
                bottom = Layout.mix(pal.bg, second, 0.28);
            } else {
                top = Layout.mix(pal.bg, pal.accent, 0.14);
                bottom = Layout.mix(pal.bg, pal.accent, pal.light ? 0.04 : 0.10);
            }
            pFill.setStyle(Paint.Style.FILL);
            pFill.setShader(new LinearGradient(0f, 0f, 0f, h, new int[]{top, pal.bg, bottom}, new float[]{0f, 0.5f, 1f}, Shader.TileMode.CLAMP));
            c.drawRect(0f, 0f, w, h, pFill);
            pFill.setShader(null);
            float maxDim = Math.max(w, h);
            if ("glow".equals(style)) {
                radial(c, w / 2f, h * 0.10f, maxDim * 0.95f,
                        Layout.mix(pal.bg, pal.accent, 0.26), pal.bg, Layout.mix(pal.bg, 0xFF000000, 0.30), w, h);
            } else if ("aurora".equals(style)) {
                int second = shiftHue(pal.accent, 70f);
                radial(c, w * 0.12f, h * 0.05f, maxDim * 0.85f,
                        Layout.alpha(pal.accent, 0.60), Layout.alpha(pal.accent, 0.30), Layout.alpha(pal.accent, 0.0), w, h);
                radial(c, w * 0.88f, h * 0.95f, maxDim * 0.85f,
                        Layout.alpha(second, 0.55), Layout.alpha(second, 0.27), Layout.alpha(second, 0.0), w, h);
            }
        }
        bgCache = bmp;
        bgKey = key;
        canvas.drawBitmap(bgCache, 0f, 0f, pImg);
    }

    // ── Draw ────────────────────────────────────────────────────────────────

    @Override
    protected void onDraw(Canvas canvas) {
        int vw = getWidth(), vh = getHeight();
        if (vw <= 0 || vh <= 0) return;
        Layout.Profile profile = layout.matchProfile(snapshot.game);
        applyFont(profile);
        Pal pal = buildPal(profile);
        canvas.drawColor(pal.bg);

        float lw = layout.width, lh = layout.height;
        scale = Math.min(vw / lw, vh / lh);
        offX = (vw - lw * scale) / 2f;
        offY = (vh - lh * scale) / 2f;

        canvas.save();
        canvas.translate(offX, offY);
        canvas.scale(scale, scale);
        canvas.clipRect(0f, 0f, lw, lh);
        drawBackground(canvas, pal, profile, lw, lh);

        List<Layout.Page> pages = layout.pagesFor(profile);
        List<Layout.Card> cards = layout.cardsFor(profile);
        if (pageId.isEmpty() || !Layout.hasPage(pages, pageId)) pageId = layout.defaultPageFor(profile);
        pageHits.clear();

        drawHeader(canvas, pal, profile, lw);

        float pageBarH = pages.size() > 1 ? 42f : 0f;
        float cardsAreaH = lh - layout.topBarHeight - pageBarH;
        drawCards(canvas, pal, profile, cards, pages.size() > 1, lw, lh, cardsAreaH);
        if (pages.size() > 1) drawPageBar(canvas, pal, pages, lw, lh, pageBarH);

        canvas.restore();
        drawConnectionPill(canvas, pal);
    }

    private static float clampF(float v, float lo, float hi) { return Math.max(lo, Math.min(hi, v)); }

    private static float scaleK(int v) { return Layout.clamp(v, 70, 160) / 100f; }

    // ── Clock ────────────────────────────────────────────────────────────────

    private float[] clockSizes(Pal pal) {
        float h = clampF(layout.topBarHeight, 48f, 120f);
        float k = scaleK(layout.topBarClockScale) * clampF(h / 68f, 0.75f, 1.5f);
        String style = layout.clockStyle == null ? "classic" : layout.clockStyle;
        float maxH = h - 8f;
        float baseH;
        switch (style) {
            case "card": case "badge": baseH = 54f; break;
            case "pill": baseH = 32f; break;
            case "stacked": baseH = 40f; break;
            case "minimal": baseH = 36f; break;
            case "bold": baseH = 58f; break;
            case "neon": baseH = 56f; break;
            default: baseH = 52f; break;
        }
        float boxH = Math.min(maxH, baseH * k);
        float fit = Math.min(1f, boxH / (baseH * k));
        float s = k * Math.max(0.55f, fit);
        float time, date;
        switch (style) {
            case "card": case "badge": time = 26f * s; date = 11f * s; break;
            case "pill": time = 18f * s; date = 11f * s; break;
            case "stacked": time = 24f * s; date = 11f * s; break;
            case "minimal": time = 28f * s; date = 0f; break;
            case "bold": time = 34f * s; date = 12f * s; break;
            case "neon": time = 28f * s; date = 11.5f * s; break;
            default: time = 28f * s; date = 11.5f * s; break;
        }
        float fs = (float) pal.fontScale;
        return new float[]{time * fs, date * fs, boxH, s};
    }

    private float measureClock(Pal pal, String time, String date) {
        float[] z = clockSizes(pal);
        float ts = z[0], ds = z[1];
        String style = layout.clockStyle == null ? "classic" : layout.clockStyle;
        float tw = textW(time, true, ts);
        float dw = (date == null || date.isEmpty()) ? 0f : textW(date, false, ds);
        if ("minimal".equals(style)) return tw + 4f;
        if ("card".equals(style) || "badge".equals(style)) return Math.max(tw, dw) + 28f;
        if ("pill".equals(style)) return tw + (dw > 0 ? 8f + dw : 0f) + 24f;
        if ("stacked".equals(style)) return 12f + Math.max(tw, dw);
        return Math.max(tw, dw) + 4f;
    }

    private void drawHeaderClock(Canvas canvas, Pal pal, float x, float w, String time, String date) {
        float h = clampF(layout.topBarHeight, 48f, 120f);
        float cy = h / 2f;
        float[] z = clockSizes(pal);
        float ts = z[0], ds = z[1], boxH = z[2];
        String style = layout.clockStyle == null ? "classic" : layout.clockStyle;
        float top = cy - boxH / 2f;
        boolean hasDate = date != null && !date.isEmpty();
        if ("minimal".equals(style)) {
            drawText(canvas, time, x, cy - ts * 0.65f, x + w, cy + ts * 0.65f, ts, pal.text, true, Paint.Align.RIGHT, false);
            return;
        }
        if ("card".equals(style)) {
            fillRound(canvas, x, top, x + w, top + boxH, 12f, Layout.alpha(pal.card, 0.78));
            strokeRound(canvas, x, top, x + w, top + boxH, 12f, Layout.alpha(pal.border, 0.9), 1f);
            drawText(canvas, time, x + 12f, top + 4f, x + w - 12f, top + boxH * 0.59f, ts, pal.text, true, Paint.Align.RIGHT, false);
            if (hasDate)
                drawText(canvas, date, x + 12f, top + boxH * 0.52f, x + w - 12f, top + boxH * 0.90f, ds, pal.muted, false, Paint.Align.RIGHT, false);
            return;
        }
        if ("badge".equals(style)) {
            fillRound(canvas, x, top, x + w, top + boxH, 12f, pal.accent);
            drawText(canvas, time, x + 10f, top + 4f, x + w - 10f, top + boxH * 0.59f, ts, pal.onAccent, true, Paint.Align.CENTER, false);
            if (hasDate)
                drawText(canvas, date, x + 10f, top + boxH * 0.52f, x + w - 10f, top + boxH * 0.90f, ds, Layout.alpha(pal.onAccent, 0.85), false, Paint.Align.CENTER, false);
            return;
        }
        if ("pill".equals(style)) {
            fillRound(canvas, x, top, x + w, top + boxH, boxH / 2f, Layout.alpha(pal.card, 0.78));
            strokeRound(canvas, x, top, x + w, top + boxH, boxH / 2f, Layout.alpha(pal.border, 0.9), 1f);
            float tw = textW(time, true, ts);
            float dw = hasDate ? textW(date, false, ds) : 0f;
            float content = tw + (dw > 0 ? 8f + dw : 0f);
            float cx = x + (w - content) / 2f;
            drawText(canvas, time, cx, top, cx + tw + 4f, top + boxH, ts, pal.text, true, Paint.Align.LEFT, false);
            if (dw > 0)
                drawText(canvas, date, cx + tw + 8f, top, cx + tw + 8f + dw + 4f, top + boxH, ds, pal.muted, false, Paint.Align.LEFT, false);
            return;
        }
        if ("stacked".equals(style)) {
            float barW = 3f;
            fillRound(canvas, x, cy - boxH / 2f, x + barW, cy + boxH / 2f, barW / 2f, pal.accent);
            float tx = x + barW + 8f;
            float tw = w - barW - 8f;
            drawText(canvas, time, tx, top, tx + tw, top + boxH * 0.55f, ts, pal.text, true, Paint.Align.LEFT, false);
            if (hasDate)
                drawText(canvas, date, tx, top + boxH * 0.52f, tx + tw, top + boxH * 0.90f, ds, pal.muted, false, Paint.Align.LEFT, false);
            return;
        }
        if ("bold".equals(style)) {
            drawText(canvas, time, x, top, x + w, top + boxH * 0.62f, ts, pal.accent, true, Paint.Align.RIGHT, false);
            if (hasDate)
                drawText(canvas, date, x, top + boxH * 0.58f, x + w, top + boxH * 0.92f, ds, pal.muted, false, Paint.Align.RIGHT, false);
            return;
        }
        if ("neon".equals(style)) {
            drawText(canvas, time, x, top, x + w, top + boxH * 0.62f, ts, pal.accent, true, Paint.Align.RIGHT, false);
            if (hasDate)
                drawText(canvas, date, x, top + boxH * 0.58f, x + w, top + boxH * 0.88f, ds, pal.muted, false, Paint.Align.RIGHT, false);
            float uw = Math.min(96f, w);
            fillRound(canvas, x + w - uw, top + boxH - 2f, x + w, top + boxH, 1f, Layout.alpha(pal.accent, 0.85));
            return;
        }
        drawText(canvas, time, x, top, x + w, top + boxH * 0.62f, ts, pal.text, true, Paint.Align.RIGHT, false);
        if (hasDate)
            drawText(canvas, date, x, top + boxH * 0.58f, x + w, top + boxH * 0.92f, ds, pal.muted, false, Paint.Align.RIGHT, false);
    }

    // ── Weather ──────────────────────────────────────────────────────────────

    private float[] weatherSizes(Pal pal) {
        float h = clampF(layout.topBarHeight, 48f, 120f);
        float k = scaleK(layout.topBarWeatherScale) * clampF(h / 68f, 0.75f, 1.5f);
        String style = layout.weatherStyle == null ? "inline" : layout.weatherStyle;
        float baseH = "pill".equals(style) ? 30f : ("card".equals(style) || "banner".equals(style)) ? 54f : 52f;
        float boxH = Math.min(h - 8f, baseH * k);
        float fit = Math.min(1f, boxH / (baseH * k));
        float s = k * Math.max(0.55f, fit);
        float icon = 30f * s, temp = 22f * s, desc = 14f * s, city = 12.5f * s;
        if ("pill".equals(style)) { icon *= 0.8f; temp *= 0.82f; desc *= 0.85f; }
        if ("stacked".equals(style)) { icon = 22f * s; temp = 19f * s; desc = 13.5f * s; city = 12.5f * s; }
        float fs = (float) pal.fontScale;
        return new float[]{icon * fs, temp * fs, desc * fs, city * fs, boxH, s};
    }

    private float measureWeather(Pal pal, WeatherInfo w) {
        float[] z = weatherSizes(pal);
        float icon = z[0], temp = z[1], desc = z[2], city = z[3];
        String style = layout.weatherStyle == null ? "inline" : layout.weatherStyle;
        String tempTxt = Layout.tempText(w.tempC) + "°C";
        String descTxt = Layout.weatherText(w.code);
        String cityTxt = w.city == null ? "" : w.city.trim();
        float tw = textW(tempTxt, true, temp);
        float dw = textW(descTxt, false, desc);
        float cw = cityTxt.isEmpty() ? 0f : textW(cityTxt, false, city);
        float iw = icon * 0.95f;
        if ("minimal".equals(style)) return iw + 6f + tw;
        if ("compact".equals(style)) return iw + 6f + tw + 8f + dw;
        if ("text".equals(style)) return Math.max(tw + 8f + dw, cw);
        if ("card".equals(style)) return 12f + iw + 8f + Math.max(tw + 8f + dw, cw) + 12f;
        if ("banner".equals(style)) return 10f + 4f + 10f + iw + 8f + Math.max(tw + 8f + dw, cw) + 12f;
        if ("pill".equals(style)) return 12f + iw + 6f + tw + 8f + dw + 12f;
        if ("stacked".equals(style)) return Math.max(Math.max(iw, tw), Math.max(dw, cw)) + 10f;
        return iw + 6f + Math.max(tw + 8f + dw, cw);
    }

    private void drawHeaderWeather(Canvas canvas, Pal pal, float x, float wd) {
        WeatherInfo w = snapshot.weather;
        if (!layout.weatherEnabled || w == null || !w.valid) return;
        float h = clampF(layout.topBarHeight, 48f, 120f);
        float cy = h / 2f;
        weatherHitRect.set(x, 0f, x + wd, h);
        float[] z = weatherSizes(pal);
        float icon = z[0], temp = z[1], desc = z[2], city = z[3], boxH = z[4];
        String style = layout.weatherStyle == null ? "inline" : layout.weatherStyle;
        String iconTxt = Layout.weatherIcon(w.code, w.day);
        String tempTxt = Layout.tempText(w.tempC) + "°C";
        String descTxt = Layout.weatherText(w.code);
        String cityTxt = w.city == null ? "" : w.city.trim();
        float tw = textW(tempTxt, true, temp);
        float dw = textW(descTxt, false, desc);
        float cw = cityTxt.isEmpty() ? 0f : textW(cityTxt, false, city);
        float iw = icon * 0.95f;
        float top = cy - boxH / 2f;
        float lineTop = top + boxH * 0.06f;
        float lineH = boxH * 0.52f;
        float subTop = top + boxH * 0.56f;
        float subH = boxH * 0.38f;
        if ("minimal".equals(style)) {
            drawText(canvas, iconTxt, x, cy - temp * 0.7f, x + iw, cy + temp * 0.7f, icon, pal.text, false, Paint.Align.CENTER, false);
            drawText(canvas, tempTxt, x + iw + 6f, cy - temp * 0.7f, x + iw + 6f + tw + 4f, cy + temp * 0.7f, temp, pal.text, true, Paint.Align.LEFT, false);
            return;
        }
        if ("compact".equals(style)) {
            drawText(canvas, iconTxt, x, cy - temp * 0.7f, x + iw, cy + temp * 0.7f, icon, pal.text, false, Paint.Align.CENTER, false);
            drawText(canvas, tempTxt, x + iw + 6f, cy - temp * 0.7f, x + iw + 6f + tw + 4f, cy + temp * 0.7f, temp, pal.text, true, Paint.Align.LEFT, false);
            drawText(canvas, descTxt, x + iw + 6f + tw + 8f, cy - desc * 0.7f, x + iw + 6f + tw + 8f + dw + 4f, cy + desc * 0.7f, desc, pal.muted, false, Paint.Align.LEFT, false);
            return;
        }
        if ("text".equals(style)) {
            drawText(canvas, tempTxt, x, lineTop, x + tw + 4f, lineTop + lineH, temp, pal.text, true, Paint.Align.LEFT, false);
            drawText(canvas, descTxt, x + tw + 8f, lineTop, x + tw + 8f + dw + 4f, lineTop + lineH, desc, pal.muted, false, Paint.Align.LEFT, false);
            if (!cityTxt.isEmpty())
                drawText(canvas, cityTxt, x, subTop, x + wd, subTop + subH, city, pal.muted, false, Paint.Align.LEFT, false);
            return;
        }
        if ("card".equals(style) || "banner".equals(style)) {
            if ("banner".equals(style)) {
                fillRound(canvas, x, top, x + wd, top + boxH, 12f, Layout.alpha(pal.accent, 0.18));
                strokeRound(canvas, x, top, x + wd, top + boxH, 12f, Layout.alpha(pal.accent, 0.45), 1f);
                fillRound(canvas, x + 10f, top + 8f, x + 14f, top + boxH - 8f, 2f, pal.accent);
            } else {
                fillRound(canvas, x, top, x + wd, top + boxH, 12f, Layout.alpha(pal.card, 0.78));
                strokeRound(canvas, x, top, x + wd, top + boxH, 12f, Layout.alpha(pal.border, 0.9), 1f);
            }
            float ix = "banner".equals(style) ? x + 24f : x + 12f;
            float tx = ix + iw + 8f;
            drawText(canvas, iconTxt, ix, top + boxH * 0.16f, ix + iw, top + boxH * 0.84f, icon, pal.text, false, Paint.Align.CENTER, false);
            drawText(canvas, tempTxt, tx, lineTop, tx + tw + 4f, lineTop + lineH, temp, pal.text, true, Paint.Align.LEFT, false);
            drawText(canvas, descTxt, tx + tw + 8f, lineTop, tx + tw + 8f + dw + 4f, lineTop + lineH, desc, pal.muted, false, Paint.Align.LEFT, false);
            if (!cityTxt.isEmpty())
                drawText(canvas, cityTxt, tx, subTop, x + wd - 8f, subTop + subH, city, pal.muted, false, Paint.Align.LEFT, true);
            return;
        }
        if ("pill".equals(style)) {
            fillRound(canvas, x, top, x + wd, top + boxH, boxH / 2f, Layout.alpha(pal.card, 0.78));
            strokeRound(canvas, x, top, x + wd, top + boxH, boxH / 2f, Layout.alpha(pal.border, 0.9), 1f);
            float ix = x + 12f;
            drawText(canvas, iconTxt, ix, top, ix + iw, top + boxH, icon, pal.text, false, Paint.Align.CENTER, false);
            drawText(canvas, tempTxt, ix + iw + 6f, top, ix + iw + 6f + tw + 4f, top + boxH, temp, pal.text, true, Paint.Align.LEFT, false);
            drawText(canvas, descTxt, ix + iw + 6f + tw + 8f, top, ix + iw + 6f + tw + 8f + dw + 4f, top + boxH, desc, pal.muted, false, Paint.Align.LEFT, false);
            return;
        }
        if ("stacked".equals(style)) {
            drawText(canvas, iconTxt, x, top, x + wd, top + boxH * 0.30f, icon, pal.text, false, Paint.Align.CENTER, false);
            drawText(canvas, tempTxt, x, top + boxH * 0.27f, x + wd, top + boxH * 0.55f, temp, pal.text, true, Paint.Align.CENTER, false);
            drawText(canvas, descTxt, x, top + boxH * 0.53f, x + wd, top + boxH * 0.75f, desc, pal.muted, false, Paint.Align.CENTER, false);
            if (!cityTxt.isEmpty())
                drawText(canvas, cityTxt, x, top + boxH * 0.74f, x + wd, top + boxH * 0.94f, city, pal.muted, false, Paint.Align.CENTER, true);
            return;
        }
        // inline
        drawText(canvas, iconTxt, x, top + boxH * 0.16f, x + iw, top + boxH * 0.84f, icon, pal.text, false, Paint.Align.CENTER, false);
        float tx2 = x + iw + 6f;
        drawText(canvas, tempTxt, tx2, lineTop, tx2 + tw + 4f, lineTop + lineH, temp, pal.text, true, Paint.Align.LEFT, false);
        drawText(canvas, descTxt, tx2 + tw + 8f, lineTop, tx2 + tw + 8f + dw + 4f, lineTop + lineH, desc, pal.muted, false, Paint.Align.LEFT, false);
        if (!cityTxt.isEmpty())
            drawText(canvas, cityTxt, tx2, subTop, x + wd, subTop + subH, city, pal.muted, false, Paint.Align.LEFT, true);
    }

    // ── Battery ──────────────────────────────────────────────────────────────

    private float[] batterySizes(Pal pal) {
        float h = clampF(layout.topBarHeight, 48f, 120f);
        float k = scaleK(layout.topBarBatteryScale) * clampF(h / 68f, 0.75f, 1.5f);
        String style = layout.batteryStyle == null ? "icon" : layout.batteryStyle;
        float baseH = ("ring".equals(style) || "stacked".equals(style)) ? 34f : "bar".equals(style) ? 30f : 24f;
        float boxH = Math.min(h - 8f, baseH * k);
        float fit = Math.min(1f, boxH / (baseH * k));
        float s = k * Math.max(0.55f, fit);
        float pctSize = 13f * s;
        float batH = 14f * s, batW = 28f * s;
        if ("ring".equals(style)) pctSize = 12f * s;
        else if ("bar".equals(style) || "pill".equals(style) || "segments".equals(style)) pctSize = 12.5f * s;
        else if ("stacked".equals(style)) pctSize = 12f * s;
        float fs = (float) pal.fontScale;
        return new float[]{pctSize * fs, batW, batH, boxH, s};
    }

    private float measureBattery(Pal pal, int level) {
        float[] z = batterySizes(pal);
        float ps = z[0], bw = z[1], s = z[4];
        String style = layout.batteryStyle == null ? "icon" : layout.batteryStyle;
        String pct = Math.max(0, Math.min(100, level)) + "%";
        float tw = textW(pct, true, ps);
        if ("text".equals(style)) return tw + 4f;
        if ("pill".equals(style)) return Math.max(64f * s, tw + 24f * s);
        if ("bar".equals(style)) return Math.max(84f * s, tw + 4f);
        if ("segments".equals(style)) return 4f * 13f * s + 3f * 3f * s + 7f * s + tw + 4f * s;
        if ("ring".equals(style)) return Math.min(clampF(layout.topBarHeight, 48f, 120f) - 10f, 34f * s);
        if ("dot".equals(style)) return 8f * s + 6f * s + tw + 4f;
        if ("stacked".equals(style)) return Math.max(bw + 3f * s, tw + 4f);
        return bw + 3f * s + 6f * s + tw + 4f;
    }

    private void drawBatteryIcon(Canvas canvas, Pal pal, float x, float y, float bw, float bh, float s, int level, boolean charging) {
        int icol = level <= 15 && !charging ? pal.danger : pal.muted;
        strokeRound(canvas, x, y, x + bw, y + bh, 4f * s, icol, Math.max(1f, 1.4f * s));
        fillRound(canvas, x + bw + 0.5f * s, y + bh * 0.3f, x + bw + 3.5f * s, y + bh * 0.7f, 1.5f * s, icol);
        float inner = Math.max(0f, (bw - 5f * s) * level / 100f);
        if (inner > 0.5f)
            fillRound(canvas, x + 2.5f * s, y + 2.5f * s, x + 2.5f * s + inner, y + bh - 2.5f * s, 1.5f * s, charging ? pal.success : icol);
    }

    private void drawHeaderBattery(Canvas canvas, Pal pal, float x, float w) {
        if (!layout.batteryEnabled || batteryLevel < 0) return;
        int level = Math.max(0, Math.min(100, batteryLevel));
        float h = clampF(layout.topBarHeight, 48f, 120f);
        float cy = h / 2f;
        float[] z = batterySizes(pal);
        float ps = z[0], bw = z[1], bh = z[2], boxH = z[3], s = z[4];
        String style = layout.batteryStyle == null ? "icon" : layout.batteryStyle;
        int col = level <= 15 && !batteryCharging ? pal.danger : batteryCharging ? pal.success : pal.accent;
        String pct = level + "%";
        float top = cy - boxH / 2f;
        if ("pill".equals(style)) {
            fillRound(canvas, x, top, x + w, top + boxH, boxH / 2f, Layout.alpha(pal.card, 0.78));
            strokeRound(canvas, x, top, x + w, top + boxH, boxH / 2f, Layout.alpha(pal.border, 0.9), 1f);
            float innerW = Math.max(0f, (w - 4f * s) * level / 100f);
            if (innerW > 0.5f)
                fillRound(canvas, x + 2f * s, top + 2f * s, x + 2f * s + innerW, top + boxH - 2f * s, (boxH - 4f * s) / 2f, Layout.alpha(col, 0.55));
            drawText(canvas, pct, x, top, x + w, top + boxH, ps, pal.text, true, Paint.Align.CENTER, false);
            return;
        }
        if ("bar".equals(style)) {
            drawText(canvas, pct, x, top, x + w, top + boxH * 0.55f, ps, pal.text, true, Paint.Align.LEFT, false);
            float barH = 7f * s;
            float barY = top + boxH * 0.62f;
            fillRound(canvas, x, barY, x + w, barY + barH, barH / 2f, Layout.alpha(pal.border, 0.65));
            float fw = Math.max(0f, w * level / 100f);
            if (fw > 0.5f) fillRound(canvas, x, barY, x + fw, barY + barH, barH / 2f, col);
            return;
        }
        if ("text".equals(style)) {
            drawText(canvas, pct, x, cy - ps * 0.8f, x + w, cy + ps * 0.8f, ps, col, true, Paint.Align.RIGHT, false);
            return;
        }
        if ("segments".equals(style)) {
            float segW = 13f * s, segH = 13f * s, gap = 3f * s;
            int lit = (int) Math.ceil(level / 25.0);
            for (int i = 0; i < 4; i++) {
                float sx = x + i * (segW + gap);
                fillRound(canvas, sx, cy - segH / 2f, sx + segW, cy + segH / 2f, 3f * s, i < lit ? col : Layout.alpha(pal.border, 0.55));
            }
            float tx = x + 4f * segW + 3f * gap + 7f * s;
            drawText(canvas, pct, tx, cy - ps * 0.8f, x + w, cy + ps * 0.8f, ps, pal.text, true, Paint.Align.LEFT, false);
            return;
        }
        if ("ring".equals(style)) {
            float d = Math.min(h - 10f, 34f * s);
            RectF rect = new RectF(x, cy - d / 2f, x + d, cy + d / 2f);
            float stroke = Math.max(2f, 3f * s);
            pStroke.setStyle(Paint.Style.STROKE);
            pStroke.setShader(null);
            pStroke.setStrokeWidth(stroke);
            pStroke.setColor(Layout.alpha(pal.border, 0.55));
            canvas.drawArc(rect, -90f, 360f, false, pStroke);
            if (level > 0) {
                pStroke.setColor(col);
                canvas.drawArc(rect, -90f, 360f * level / 100f, false, pStroke);
            }
            drawText(canvas, pct, x, cy - ps * 0.8f, x + d, cy + ps * 0.8f, ps, pal.text, true, Paint.Align.CENTER, false);
            return;
        }
        if ("dot".equals(style)) {
            float dotD = 8f * s;
            pFill.setStyle(Paint.Style.FILL);
            pFill.setShader(null);
            pFill.setColor(col);
            canvas.drawCircle(x + dotD / 2f, cy, dotD / 2f, pFill);
            drawText(canvas, pct, x + dotD + 6f * s, cy - ps * 0.8f, x + w, cy + ps * 0.8f, ps, pal.text, true, Paint.Align.LEFT, false);
            return;
        }
        if ("stacked".equals(style)) {
            float ix = x + (w - (bw + 3f * s)) / 2f;
            float by = top + boxH * 0.04f;
            drawBatteryIcon(canvas, pal, ix, by, bw, bh, s, level, batteryCharging);
            drawText(canvas, pct, x, top + boxH * 0.54f, x + w, top + boxH * 0.96f, ps, col, true, Paint.Align.CENTER, false);
            return;
        }
        drawBatteryIcon(canvas, pal, x, cy - bh / 2f, bw, bh, s, level, batteryCharging);
        float tx2 = x + bw + 3f * s + 6f * s;
        drawText(canvas, pct, tx2, cy - ps * 0.8f, x + w, cy + ps * 0.8f, ps, col, true, Paint.Align.LEFT, false);
    }

    // ── Game pill ────────────────────────────────────────────────────────────

    private float gameBaseFont() {
        float h = clampF(layout.topBarHeight, 48f, 120f);
        float hk = clampF(h / 68f, 0.75f, 1.5f);
        return Math.min(14f, 11.5f * hk);
    }

    private float measureGame(Pal pal, String game) {
        float baseFs = gameBaseFont();
        float fs = baseFs * (float) pal.fontScale;
        float u = baseFs / 12f;
        float tw = textW(game, true, fs);
        String style = layout.topBarGameStyle == null ? "pill" : layout.topBarGameStyle;
        if ("text".equals(style)) return 7f * u + 6f * u + tw + 4f;
        return tw + 34f * u;
    }

    private void drawHeaderGame(Canvas canvas, Pal pal, float x, float w, String game) {
        float h = clampF(layout.topBarHeight, 48f, 120f);
        float cy = h / 2f;
        float baseFs = gameBaseFont();
        float fs = baseFs * (float) pal.fontScale;
        float u = baseFs / 12f;
        String style = layout.topBarGameStyle == null ? "pill" : layout.topBarGameStyle;
        float pillH = Math.min(h - 8f, 26f * u);
        if ("pill".equals(style)) {
            fillRound(canvas, x, cy - pillH / 2f, x + w, cy + pillH / 2f, pillH / 2f, Layout.alpha(pal.card, 0.55));
            strokeRound(canvas, x, cy - pillH / 2f, x + w, cy + pillH / 2f, pillH / 2f, Layout.alpha(pal.text, 0.12), 1f);
        } else if ("outline".equals(style)) {
            strokeRound(canvas, x, cy - pillH / 2f, x + w, cy + pillH / 2f, pillH / 2f, Layout.alpha(pal.accent, 0.55), 1f);
        }
        float dotR = 3.5f * u;
        float dotX = x + ("text".equals(style) ? dotR : 13f * u);
        pFill.setStyle(Paint.Style.FILL);
        pFill.setShader(null);
        pFill.setColor(pal.success);
        canvas.drawCircle(dotX, cy, dotR, pFill);
        float tx = "text".equals(style) ? dotX + dotR + 6f * u : x + 21f * u;
        drawText(canvas, game, tx, cy - fs * 0.75f, x + w - 2f * u, cy + fs * 0.75f, fs, pal.text, true, Paint.Align.LEFT, true);
    }

    private void drawHeader(Canvas canvas, Pal pal, Layout.Profile profile, float vw) {
        weatherHitRect.setEmpty();
        double fscale = pal.fontScale;
        float h = clampF(layout.topBarHeight, 48f, 120f);
        float pad = clampF(layout.topBarPadding, 8f, 56f);
        float gap = clampF(layout.topBarGap, 4f, 40f);
        float cy = h / 2f;
        if (layout.topBarBackground) {
            float a = Layout.clamp(layout.topBarBackgroundAlpha, 0, 100) / 100f;
            fillRound(canvas, 0f, 0f, vw, h, 0f, Layout.alpha(pal.card, a));
            if (layout.topBarBorder) fillRound(canvas, 0f, h - 1f, vw, h, 0f, Layout.alpha(pal.border, 0.9));
        }
        float leftCursor = pad;
        if (layout.topBarShowBrand) {
            String brand = layout.topBarBrandText == null ? "" : layout.topBarBrandText.trim();
            if (!brand.isEmpty()) {
                float bs = (float) (layout.topBarBrandSize * fscale);
                float barW = Math.max(3f, bs * 0.22f);
                float barH = Math.min(h - 10f, bs * 1.3f);
                fillRound(canvas, pad, cy - barH / 2f, pad + barW, cy + barH / 2f, barW / 2f, pal.accent);
                float tx = pad + barW + 10f;
                if (layout.topBarBrandAccent) {
                    int sp = brand.lastIndexOf(' ');
                    String first = sp > 0 ? brand.substring(0, sp + 1) : brand;
                    String last = sp > 0 ? brand.substring(sp + 1) : "";
                    float fw = textW(first, true, bs);
                    drawText(canvas, first, tx, cy - bs * 0.85f, tx + fw + 6f, cy + bs * 0.85f, bs, pal.text, true, Paint.Align.LEFT, false);
                    if (!last.isEmpty())
                        drawText(canvas, last, tx + fw, cy - bs * 0.85f, tx + fw + 360f, cy + bs * 0.85f, bs, pal.accent, true, Paint.Align.LEFT, false);
                    leftCursor = tx + fw + textW(last, true, bs) + 16f;
                } else {
                    float bw = textW(brand, true, bs);
                    drawText(canvas, brand, tx, cy - bs * 0.85f, tx + bw + 6f, cy + bs * 0.85f, bs, pal.text, true, Paint.Align.LEFT, false);
                    leftCursor = tx + bw + 16f;
                }
            }
        }
        if (layout.topBarShowProfile && profile != null && profile.name != null && !profile.name.trim().isEmpty()) {
            String prefix = layout.topBarProfilePrefix == null ? "" : layout.topBarProfilePrefix;
            if ("Profile · ".equals(prefix)) prefix = Loc.t(prefix);
            String pn = prefix + profile.name;
            float hk = clampF(h / 68f, 0.75f, 1.5f);
            float pSize = (float) (Math.min(14.0, 11.5 * hk) * fscale);
            float pillH = Math.min(28f, 24f * hk);
            float pw = textW(pn, true, pSize) + 26f;
            fillRound(canvas, leftCursor, cy - pillH / 2f, leftCursor + pw, cy + pillH / 2f, pillH / 2f, Layout.alpha(pal.accent, 0.16));
            strokeRound(canvas, leftCursor, cy - pillH / 2f, leftCursor + pw, cy + pillH / 2f, pillH / 2f, Layout.alpha(pal.accent, 0.42), 1f);
            drawText(canvas, pn, leftCursor, cy - pillH / 2f, leftCursor + pw, cy + pillH / 2f, pSize, pal.accent, true, Paint.Align.CENTER, false);
            leftCursor += pw + gap;
        }

        String[] tokens = new String[4];
        float[] widths = new float[4];
        int n = 0;
        String[] clock = layout.clockParts();
        WeatherInfo w = snapshot.weather;
        String game = snapshot.game == null ? "" : snapshot.game.trim();
        for (String token : layout.topBarOrderList()) {
            float iw = 0f;
            if ("clock".equals(token) && layout.topBarShowClock) iw = measureClock(pal, clock[0], clock[1]);
            else if ("weather".equals(token) && layout.weatherEnabled && w != null && w.valid) iw = measureWeather(pal, w);
            else if ("battery".equals(token) && layout.batteryEnabled && batteryLevel >= 0) iw = measureBattery(pal, batteryLevel);
            else if ("game".equals(token) && layout.topBarShowGame && !game.isEmpty()) iw = measureGame(pal, game);
            if (iw > 0f && n < 4) {
                tokens[n] = token;
                widths[n] = iw;
                n++;
            }
        }
        if (n == 0) return;
        float sum = 0f;
        for (int i = 0; i < n; i++) sum += widths[i];
        float avail = Math.max(0f, vw - pad - leftCursor - gap);
        if (n > 1 && sum + gap * (n - 1) > avail) {
            float fitGap = (avail - sum) / (n - 1);
            gap = clampF(fitGap, 2f, gap);
        }
        float total = sum + gap * (n - 1);
        float x = vw - pad - total;
        if (x < leftCursor + gap) x = leftCursor + gap;
        for (int i = 0; i < n; i++) {
            String token = tokens[i];
            if ("clock".equals(token)) drawHeaderClock(canvas, pal, x, widths[i], clock[0], clock[1]);
            else if ("weather".equals(token)) drawHeaderWeather(canvas, pal, x, widths[i]);
            else if ("battery".equals(token)) drawHeaderBattery(canvas, pal, x, widths[i]);
            else if ("game".equals(token)) drawHeaderGame(canvas, pal, x, widths[i], game);
            x += widths[i] + gap;
        }
    }

    private void drawCards(Canvas canvas, Pal pal, Layout.Profile profile, List<Layout.Card> all, boolean multiPage,
                           float vw, float vh, float cardsAreaH) {
        List<Layout.Card> pageCards = pageCardsBuf;
        pageCards.clear();
        for (Layout.Card c : all) if (pageId.equals(c.pageId)) pageCards.add(c);
        cardHits.clear();
        if (pageCards.isEmpty()) {
            drawEmpty(canvas, pal, vw, cardsAreaH, multiPage);
            drawEditToggle(canvas, pal, vw);
            return;
        }
        final float pad = 12f, gap = 10f;
        final int MAX_ROWS = 1024;
        final int nCards = pageCards.size();

        // Legacy grid placement only for cards without a free pixel rect.
        // There is no 12-column limit: the column count grows to the widest card.
        List<Layout.Card> legacy = legacyCardsBuf;
        legacy.clear();
        int cols = 12;
        for (int k = 0; k < nCards; k++) {
            Layout.Card card = pageCards.get(k);
            if (card.hasRect()) continue;
            legacy.add(card);
            int sp = Math.max(1, card.colSpan);
            if (sp > cols) cols = sp;
        }
        int nLegacy = legacy.size();
        if (slotR.length < nLegacy) {
            int cap = Math.max(8, nLegacy);
            slotR = new int[cap];
            slotC = new int[cap];
            slotCS = new int[cap];
            slotRS = new int[cap];
        }
        int maxUsedRow = 0;
        for (int k = 0; k < nLegacy; k++) {
            Layout.Card card = legacy.get(k);
            int cs = Math.min(Math.max(1, card.colSpan), cols);
            int rs = Math.min(Math.max(1, card.rowSpan), MAX_ROWS);
            int r = -1, cc = 0;
            int scanMax = Math.min(maxUsedRow, Math.max(0, MAX_ROWS - rs));
            for (int rr = 0; rr <= scanMax && r < 0; rr++) {
                for (int c = 0; c <= cols - cs; c++) {
                    boolean fits = true;
                    for (int i = 0; i < k && fits; i++) {
                        if (c < slotC[i] + slotCS[i] && c + cs > slotC[i]
                                && rr < slotR[i] + slotRS[i] && rr + rs > slotR[i]) fits = false;
                    }
                    if (fits) { r = rr; cc = c; break; }
                }
            }
            if (r < 0) { r = Math.max(0, MAX_ROWS - rs); cc = 0; }
            slotR[k] = r; slotC[k] = cc; slotCS[k] = cs; slotRS[k] = rs;
            maxUsedRow = Math.max(maxUsedRow, r + rs);
        }
        int totalRows = 1;
        for (int k = 0; k < nLegacy; k++) totalRows = Math.max(totalRows, slotR[k] + slotRS[k]);
        float usableW = Math.max(20f, vw - pad * 2f);
        float usableH = Math.max(20f, cardsAreaH - pad * 2f);
        float colW = Math.max(1f, (usableW - gap * (cols - 1)) / cols);
        float rowH = Math.max(1f, (usableH - gap * (totalRows - 1)) / totalRows);
        int li = 0;
        for (int k = 0; k < nCards; k++) {
            Layout.Card card = pageCards.get(k);
            float x, y, w, h;
            if (card.hasRect()) {
                x = (float) card.x;
                y = (float) card.y;
                w = (float) card.w;
                h = (float) card.h;
            } else {
                int si = Math.min(li++, Math.max(0, nLegacy - 1));
                x = pad + slotC[si] * (colW + gap);
                y = layout.topBarHeight + pad + slotR[si] * (rowH + gap);
                w = slotCS[si] * colW + (slotCS[si] - 1) * gap;
                h = slotRS[si] * rowH + (slotRS[si] - 1) * gap;
            }
            drawCard(canvas, pal, card, x, y, w, h);
        }
        if (editMode) drawEditChrome(canvas, pal);
        drawEditToggle(canvas, pal, vw);
    }

    private void drawEmpty(Canvas canvas, Pal pal, float vw, float cardsAreaH, boolean multiPage) {
        double fscale = pal.fontScale;
        float cx = vw * 0.5f;
        float cy = layout.topBarHeight + cardsAreaH * 0.5f;
        float iconDp = (float) (46.0 * fscale);
        drawText(canvas, "▦", cx - 80f, cy - 118f, cx + 80f, cy - 54f, iconDp, pal.accent, true, Paint.Align.CENTER, false);
        String t1 = Loc.t(multiPage ? "No cards on this page" : "No cards yet");
        drawText(canvas, t1, cx - 280f, cy - 44f, cx + 280f, cy - 12f, (float) (19.0 * fscale), pal.text, true, Paint.Align.CENTER, false);
        drawText(canvas, linkHint, cx - 320f, cy + 2f, cx + 320f, cy + 28f, (float) (13.0 * fscale), pal.muted, false, Paint.Align.CENTER, true);
    }

    private void drawPageBar(Canvas canvas, Pal pal, List<Layout.Page> pages, float vw, float vh, float barH) {
        // Vertical fade like the companion (transparent -> bg 72% -> bg 90%).
        for (int i = 0; i < 3; i++) {
            float y0 = vh - barH + barH * (i / 3f);
            float y1 = vh - barH + barH * ((i + 1) / 3f);
            double a = i == 0 ? 0.0 : i == 1 ? 0.72 : 0.90;
            pFill.setStyle(Paint.Style.FILL);
            pFill.setColor(Layout.alpha(pal.bg, a));
            pFill.setShader(null);
            canvas.drawRect(0f, y0, vw, y1 + 0.5f, pFill);
        }
        float fs = (float) (12.0 * pal.fontScale);
        float x = 12f;
        for (Layout.Page pg : pages) {
            String name = Layout.cleanText(pg.name);
            float tw = textW(name, true, fs) + 28f;
            float l = x, t = vh - barH + 4f, w = tw, h = 32f;
            boolean active = pg.id.equals(pageId);
            int bg = active ? pal.accent : Layout.mix(pal.card, pal.text, 0.06);
            int bd = active ? pal.accent : Layout.mix(pal.card, pal.text, 0.14);
            float rad = pal.hud ? 10f : 14f;
            fillRound(canvas, l, t, l + w, t + h, rad, bg);
            strokeRound(canvas, l, t, l + w, t + h, rad, bd, 1f);
            drawText(canvas, name, l, t, l + w, t + h, fs, active ? pal.onAccent : pal.text, true, Paint.Align.CENTER, true);
            pageHits.add(new Object[]{new RectF(l, t, l + w, t + h), pg.id});
            x += tw + 6f;
        }
    }

    // ── Card ────────────────────────────────────────────────────────────────

    private float metricHeight(Pal pal, Layout.SensorSpec s) {
        float[] fs = Layout.metricFontSizes(s.fontSize);
        float padV = pal.hud ? 5f : 4f;
        float minH = pal.hud ? 32f : 30f;
        float f = (float) pal.fontScale;
        float textH = Math.max(rowH(false, fs[0] * f), rowH(true, (pal.hud ? fs[1] + 1f : fs[1]) * f));
        float mainH = Math.max(textH, minH - padV * 2f);
        float total = padV * 2f + mainH;
        if (layout.hasMinMax(s)) total += 4f + rowH(true, fs[2] * f);
        return Math.max(minH, total);
    }

    private float linkedHeight(Pal pal, Layout.Card card, Layout.Chart ch) {
        float total = 0f;
        for (Layout.SensorSpec s : card.sensors) {
            if (!ch.id.equals(s.chartId)) continue;
            total += metricHeight(pal, s) + 4f;
        }
        return total;
    }

    private void drawCard(Canvas canvas, Pal pal, Layout.Card card, float x, float y, float w, float h) {
        CardHit hit = new CardHit(card);
        hit.rect.set(x, y, x + w, y + h);
        cardHits.add(hit);

        fillRound(canvas, x, y, x + w, y + h, pal.radius, pal.cardFill);
        strokeRound(canvas, x, y, x + w, y + h, pal.radius, pal.cardBorder, 1f);

        float padH = pal.hud ? 14f : 12f;
        float padT = pal.hud ? 12f : 10f;
        float padB = pal.hud ? 14f : 12f;
        float contentX = x + padH;
        float contentW = Math.max(8f, w - padH * 2f);
        float cy = y + padT;
        float f = (float) pal.fontScale;
        float titleDp = pal.hud ? 11.5f : 14.5f;
        String title = Layout.cleanText(card.title);
        if (pal.hud) title = title.toUpperCase(Locale.ROOT);
        float titleSize = titleDp * f;
        float titleH = rowH(true, titleSize) + 2f;
        float handleW = 18f;
        if (!pal.hud) {
            float barW = 3f;
            fillRound(canvas, contentX, cy + 2f, contentX + barW, cy + titleH - 2f, 1.5f, pal.accent);
            contentX += barW + 8f;
            contentW -= barW + 8f;
        }
        drawText(canvas, title, contentX, cy, contentX + Math.max(4f, contentW - handleW - 4f), cy + titleH,
                titleSize, pal.hud ? pal.accent : pal.text, true, Paint.Align.LEFT, true);
        drawText(canvas, "≡", contentX + contentW - handleW, cy, contentX + contentW, cy + titleH,
                (pal.hud ? 9.5f : 12f) * f, pal.muted, false, Paint.Align.RIGHT, false);
        cy += titleH + (pal.hud ? 7f : 8f);
        if (pal.hud) {
            pLine.setColor(pal.cardBorder);
            pLine.setStrokeWidth(1f);
            canvas.drawLine(contentX, cy, contentX + contentW, cy, pLine);
            cy += 11f;
        }

        float contentY = cy;
        float contentH = Math.max(4f, y + h - padB - contentY);
        hit.content.set(contentX, contentY, contentX + contentW, contentY + contentH);

        List<Layout.Chart> charts = card.charts;
        List<Layout.SensorSpec> unassigned = unassignedBuf;
        unassigned.clear();
        for (Layout.SensorSpec s : card.sensors) {
            if (s.chartId != null && !s.chartId.isEmpty() && card.hasChart(s.chartId)) continue;
            if (s.hasBlock()) continue; // free block, drawn separately below
            unassigned.add(s);
        }
        float uRowH = 0f;
        if (!unassigned.isEmpty()) {
            int cols = Layout.clamp(card.sensorColumns, 1, 4);
            int rows = (unassigned.size() + cols - 1) / cols;
            for (int r = 0; r < rows; r++) {
                float rh = 0f;
                for (int c = 0; c < cols; c++) {
                    int idx = r * cols + c;
                    if (idx < unassigned.size()) rh = Math.max(rh, metricHeight(pal, unassigned.get(idx)));
                }
                uRowH += rh;
                if (r + 1 < rows) uRowH += 4f;
            }
        }

        float chartsH = charts.isEmpty() ? 0f : Math.max(12f, contentH - (unassigned.isEmpty() ? 0f : uRowH + 8f));
        if (!charts.isEmpty()) {
            int n = charts.size();
            boolean stacked = "stacked".equals(card.chartLayout);
            float gap = pal.hud ? 12f : 8f;
            float cellW, cellH;
            if (stacked) {
                cellW = contentW;
                cellH = (chartsH - gap * (n - 1)) / n;
            } else {
                cellW = (contentW - gap * (n - 1)) / n;
                cellH = chartsH;
            }
            for (int i = 0; i < n; i++) {
                Layout.Chart ch = charts.get(i);
                float bx, by, bw, bh;
                if (ch.hasBlock()) {
                    // Free block: fractions of the card content box.
                    bx = contentX + (float) ch.blockX * contentW;
                    by = contentY + (float) ch.blockY * contentH;
                    bw = Math.max(2f, (float) ch.blockW * contentW);
                    bh = Math.max(2f, (float) ch.blockH * contentH);
                } else if (stacked) {
                    bx = contentX; by = contentY + i * (cellH + gap); bw = cellW; bh = cellH;
                } else {
                    bx = contentX + i * (cellW + gap); by = contentY; bw = cellW; bh = cellH;
                }
                float linkedH = linkedHeight(pal, card, ch);
                float boxH = Math.max(18f, bh - linkedH);
                BlockHit chartHit = new BlockHit(ch);
                chartHit.rect.set(bx, by, bx + bw, by + bh);
                hit.blocks.add(chartHit);
                drawChartBox(canvas, pal, card, ch, bx, by, bw, boxH);
                float ly = by + boxH + 4f;
                for (Layout.SensorSpec s : card.sensors) {
                    if (ch.id == null || !ch.id.equals(s.chartId)) continue;
                    float lh = metricHeight(pal, s);
                    BlockHit linkedHit = new BlockHit(s, true);
                    linkedHit.rect.set(bx, ly, bx + bw, ly + lh);
                    hit.blocks.add(linkedHit);
                    drawMetric(canvas, pal, s, bx, ly, bw, lh);
                    ly += lh + 4f;
                }
            }
        }

        // Unassigned sensors with a free block rect.
        for (int i = 0; i < card.sensors.size(); i++) {
            Layout.SensorSpec s = card.sensors.get(i);
            if (s.chartId != null && !s.chartId.isEmpty() && card.hasChart(s.chartId)) continue;
            if (!s.hasBlock()) continue;
            float sx = contentX + (float) s.blockX * contentW;
            float sy = contentY + (float) s.blockY * contentH;
            float sw = Math.max(8f, (float) s.blockW * contentW);
            float sh = Math.max(8f, (float) s.blockH * contentH);
            BlockHit sensorHit = new BlockHit(s, false);
            sensorHit.rect.set(sx, sy, sx + sw, sy + sh);
            hit.blocks.add(sensorHit);
            drawMetric(canvas, pal, s, sx, sy, sw, sh);
        }

        if (!unassigned.isEmpty()) {
            int cols = Layout.clamp(card.sensorColumns, 1, 4);
            float gapH = 5f, gapV = 4f;
            float colW = (contentW - gapH * (cols - 1)) / cols;
            float sy = charts.isEmpty() ? contentY : contentY + contentH - uRowH;
            int rows = (unassigned.size() + cols - 1) / cols;
            int idx = 0;
            for (int r = 0; r < rows; r++) {
                float rh = 0f;
                for (int c = 0; c < cols; c++) {
                    int k = r * cols + c;
                    if (k < unassigned.size()) rh = Math.max(rh, metricHeight(pal, unassigned.get(k)));
                }
                for (int c = 0; c < cols && idx < unassigned.size(); c++, idx++) {
                    Layout.SensorSpec s = unassigned.get(idx);
                    float mx = contentX + c * (colW + gapH);
                    BlockHit sensorHit = new BlockHit(s, false);
                    sensorHit.rect.set(mx, sy, mx + colW, sy + rh);
                    hit.blocks.add(sensorHit);
                    drawMetric(canvas, pal, s, mx, sy, colW, rh);
                }
                sy += rh + gapV;
            }
        }
    }

    // ── Edit mode chrome + helpers ────────────────────────────────

    private void drawEditChrome(Canvas canvas, Pal pal) {
        for (CardHit h : cardHits) {
            RectF r = h.rect;
            strokeRound(canvas, r.left, r.top, r.right, r.bottom, pal.radius, pal.accent, 2.5f);
            h.resizeRect.set(r.right - 38f, r.bottom - 38f, r.right - 8f, r.bottom - 8f);
            fillRound(canvas, h.resizeRect.left, h.resizeRect.top, h.resizeRect.right, h.resizeRect.bottom, 7f, pal.accent);
            drawText(canvas, "⤡", h.resizeRect.left, h.resizeRect.top, h.resizeRect.right, h.resizeRect.bottom,
                    15f, pal.onAccent, true, Paint.Align.CENTER, false);
            float bh = 44f, gap = 8f;
            String sLabel = Loc.t("+ Sensor"), cLabel = Loc.t("+ Chart");
            float ts = 16f;
            float sw = textW(sLabel, true, ts) + 22f, cw = textW(cLabel, true, ts) + 22f;
            float avail = Math.max(20f, r.width() - 20f);
            if (sw + gap + cw > avail) {
                float k = avail / (sw + gap + cw);
                ts = Math.max(9f, ts * k);
                sw = textW(sLabel, true, ts) + 16f;
                cw = textW(cLabel, true, ts) + 16f;
            }
            h.addChartRect.set(r.right - 10f - cw, r.top + 10f, r.right - 10f, r.top + 10f + bh);
            h.addRect.set(h.addChartRect.left - gap - sw, r.top + 10f, h.addChartRect.left - gap, r.top + 10f + bh);
            if (h.addRect.left < r.left + 6f) {
                float dx = r.left + 6f - h.addRect.left;
                h.addRect.offset(dx, 0f);
                h.addChartRect.offset(dx, 0f);
            }
            fillRound(canvas, h.addRect.left, h.addRect.top, h.addRect.right, h.addRect.bottom, 10f, pal.accent);
            drawText(canvas, sLabel, h.addRect.left, h.addRect.top, h.addRect.right, h.addRect.bottom,
                    ts, pal.onAccent, true, Paint.Align.CENTER, false);
            fillRound(canvas, h.addChartRect.left, h.addChartRect.top, h.addChartRect.right, h.addChartRect.bottom, 10f, pal.accent);
            drawText(canvas, cLabel, h.addChartRect.left, h.addChartRect.top, h.addChartRect.right, h.addChartRect.bottom,
                    ts, pal.onAccent, true, Paint.Align.CENTER, false);
            for (BlockHit b : h.blocks) {
                RectF br = b.rect;
                strokeRound(canvas, br.left, br.top, br.right, br.bottom, 8f, Layout.alpha(pal.accent, 0.95), 1.75f);
                if (!b.linked) {
                    float hs = Math.max(16f, Math.min(26f, Math.min(br.width(), br.height()) * 0.35f));
                    b.handle.set(br.right - hs - 3f, br.bottom - hs - 3f, br.right - 3f, br.bottom - 3f);
                    fillRound(canvas, b.handle.left, b.handle.top, b.handle.right, b.handle.bottom, 5f, pal.accent);
                }
            }
        }
    }

    private void drawEditToggle(Canvas canvas, Pal pal, float vw) {
        if (layout.tabletEditLocked) {
            editToggleRect.setEmpty();
            undoRect.setEmpty();
            redoRect.setEmpty();
            String note = Loc.t("Locked from PC");
            float nts = 12.5f * (float) Math.max(1.0, pal.fontScale * 0.9);
            float nw = textW(note, true, nts) + 26f;
            float nh = 30f;
            float nx = vw - 14f - nw, ny = layout.topBarHeight + 12f;
            if (nx < 12f) nx = 12f;
            fillRound(canvas, nx, ny, nx + nw, ny + nh, nh / 2f, Layout.alpha(pal.card, 0.9));
            strokeRound(canvas, nx, ny, nx + nw, ny + nh, nh / 2f, Layout.alpha(pal.muted, 0.6), 1f);
            drawText(canvas, note, nx, ny, nx + nw, ny + nh, nts, pal.muted, true, Paint.Align.CENTER, false);
            return;
        }
        String label = Loc.t(editMode ? "Done" : "Edit layout");
        float ts = 15f * (float) Math.max(1.0, pal.fontScale * 0.9);
        float tw = textW(label, true, ts);
        float w = tw + 34f, h = 42f;
        float x = vw - 14f - w, y = layout.topBarHeight + 12f;
        if (x < 12f) x = 12f;
        editToggleRect.set(x, y, x + w, y + h);
        int bg = editMode ? pal.accent : Layout.alpha(Layout.mix(pal.card, pal.accent, 0.35), 0.95);
        int fg = editMode ? pal.onAccent : pal.text;
        fillRound(canvas, x, y, x + w, y + h, h / 2f, bg);
        strokeRound(canvas, x, y, x + w, y + h, h / 2f, Layout.alpha(pal.accent, 0.85), 1.25f);
        drawText(canvas, label, x, y, x + w, y + h, ts, fg, true, Paint.Align.CENTER, false);
        if (!editMode) {
            undoRect.setEmpty();
            redoRect.setEmpty();
            return;
        }
        float hs = 15f * (float) Math.max(1.0, pal.fontScale * 0.9);
        String ul = Loc.t("Undo"), rl = Loc.t("Redo");
        float ubw = Math.max(78f, Math.max(textW(ul, true, hs), textW(rl, true, hs)) + 30f);
        float redoX = x - 8f - ubw;
        float undoX = redoX - 6f - ubw;
        undoRect.set(undoX, y, undoX + ubw, y + h);
        redoRect.set(redoX, y, redoX + ubw, y + h);
        drawHistoryBtn(canvas, pal, undoRect, ul, canUndo, hs);
        drawHistoryBtn(canvas, pal, redoRect, rl, canRedo, hs);
    }

    private void drawHistoryBtn(Canvas canvas, Pal pal, RectF r, String label, boolean enabled, float ts) {
        int bg = enabled ? Layout.alpha(Layout.mix(pal.card, pal.accent, 0.35), 0.95) : Layout.alpha(pal.card, 0.78);
        int fg = enabled ? pal.text : Layout.alpha(pal.muted, 0.55);
        fillRound(canvas, r.left, r.top, r.right, r.bottom, r.height() / 2f, bg);
        strokeRound(canvas, r.left, r.top, r.right, r.bottom, r.height() / 2f, Layout.alpha(pal.accent, enabled ? 0.85 : 0.28), 1.25f);
        drawText(canvas, label, r.left, r.top, r.right, r.bottom, ts, fg, true, Paint.Align.CENTER, false);
    }

    private CardHit findCardHit(Layout.Card card) {
        for (CardHit h : cardHits) if (h.card == card) return h;
        return null;
    }

    private boolean virtualUiHit(float vx, float vy) {
        if (weatherHitRect.width() > 0f && weatherHitRect.contains(vx, vy)) return true;
        for (Object[] hit : pageHits) {
            RectF r = (RectF) hit[0];
            if (r.contains(vx, vy)) return true;
        }
        return false;
    }

    /** Fixes legacy grid card positions into pixel rects so cards can move freely. */
    private static double round1(double v) { return Math.round(v * 10.0) / 10.0; }
    private static double round4(double v) { return Math.round(v * 10000.0) / 10000.0; }

    private void materializeCards() {
        Layout.Profile prof = layout.matchProfile(snapshot.game);
        List<Layout.Card> all = layout.cardsFor(prof);
        for (Layout.Card c : all) {
            if (!pageId.equals(c.pageId) || c.hasRect()) continue;
            CardHit h = findCardHit(c);
            if (h != null) c.setRect(round1(h.rect.left), round1(h.rect.top), round1(h.rect.width()), round1(h.rect.height()));
        }
    }

    /** Fixes auto chart/sensor positions into free block fractions so they can move/resize. */
    private void materializeBlocks(CardHit hit) {
        if (hit == null) return;
        float cw = hit.content.width(), chh = hit.content.height();
        if (cw < 2f || chh < 2f) return;
        for (BlockHit b : hit.blocks) {
            if (b.isChart && b.chart != null && !b.chart.hasBlock()) {
                b.chart.setBlock(round4((b.rect.left - hit.content.left) / cw), round4((b.rect.top - hit.content.top) / chh),
                        round4(b.rect.width() / cw), round4(b.rect.height() / chh));
            } else if (!b.isChart && b.sensor != null && !b.linked && !b.sensor.hasBlock()) {
                b.sensor.setBlock(round4((b.rect.left - hit.content.left) / cw), round4((b.rect.top - hit.content.top) / chh),
                        round4(b.rect.width() / cw), round4(b.rect.height() / chh));
            }
        }
    }

    private static final double NEW_BLOCK_W = 0.48, NEW_BLOCK_H = 0.14;
    private static final double NEW_CHART_W = 0.48, NEW_CHART_H = 0.34;

    private boolean isLinkedSensor(Layout.Card card, Layout.SensorSpec s) {
        if (card == null || s == null || s.chartId == null || s.chartId.isEmpty()) return false;
        for (Layout.Chart c : card.charts) if (s.chartId.equals(c.id)) return true;
        return false;
    }

    /** First free spot for a new block, scanning from the top-left in 1 % steps. */
    private double[] findFreeBlock(Layout.Card card, double w, double h) {
        List<double[]> blocks = new ArrayList<>();
        for (Layout.Chart c : card.charts) if (c.hasBlock()) blocks.add(new double[]{c.blockX, c.blockY, c.blockW, c.blockH});
        for (Layout.SensorSpec s : card.sensors) if (!isLinkedSensor(card, s) && s.hasBlock()) blocks.add(new double[]{s.blockX, s.blockY, s.blockW, s.blockH});
        double eps = 0.004;
        int maxX = (int) Math.round((1.0 - w) * 100.0), maxY = (int) Math.round((1.0 - h) * 100.0);
        for (int yi = 0; yi <= maxY; yi++) {
            double y = yi / 100.0;
            for (int xi = 0; xi <= maxX; xi++) {
                double x = xi / 100.0;
                boolean hit = false;
                for (double[] b : blocks) {
                    if (x < b[0] + b[2] + eps && x + w > b[0] - eps && y < b[1] + b[3] + eps && y + h > b[1] - eps) { hit = true; break; }
                }
                if (!hit) return new double[]{Math.round(x * 100.0) / 100.0, Math.round(y * 100.0) / 100.0};
            }
        }
        return null;
    }

    private void rescaleBlocksY(Layout.Card card, double k) {
        for (Layout.Chart c : card.charts) if (c.hasBlock()) { c.blockY /= k; c.blockH /= k; Layout.clampBlock(c); }
        for (Layout.SensorSpec s : card.sensors) if (!isLinkedSensor(card, s) && s.hasBlock()) { s.blockY /= k; s.blockH /= k; Layout.clampBlock(s); }
    }

    /** Finds a free spot for a new block. If the card is full, grows the card and rescales
     *  existing blocks so they keep their pixel size. */
    private double[] placeNewBlock(Layout.Card card, double w, double h) {
        double[] free = findFreeBlock(card, w, h);
        if (free != null) return new double[]{free[0], free[1], w, h};
        double maxBottom = 0;
        for (Layout.Chart c : card.charts) if (c.hasBlock()) maxBottom = Math.max(maxBottom, c.blockY + c.blockH);
        for (Layout.SensorSpec s : card.sensors) if (!isLinkedSensor(card, s) && s.hasBlock()) maxBottom = Math.max(maxBottom, s.blockY + s.blockH);
        double target = 1.0 - h - 0.002;
        double k = Math.max(1.0, maxBottom > 0 ? maxBottom / target : 1.0);
        rescaleBlocksY(card, k);
        CardHit hit = findCardHit(card);
        double contentH = hit != null ? hit.content.height() : 0;
        double limitH = hit != null ? layout.height - hit.rect.top : 0;
        if (hit != null) {
            // Do not grow over another card: stop 10 px above the nearest card below.
            for (CardHit o : cardHits) {
                if (o.card == card) continue;
                if (o.rect.top >= hit.rect.bottom - 1f && o.rect.left < hit.rect.right - 1f && o.rect.right > hit.rect.left + 1f)
                    limitH = Math.min(limitH, o.rect.top - hit.rect.top - 10f);
            }
        }
        materializeCards();
        hit = findCardHit(card);
        if (hit != null) {
            double grown = hit.rect.height() + (k - 1.0) * contentH;
            double newH = Math.max(hit.rect.height(), Math.min(grown, Math.max(100.0, limitH)));
            card.setRect(round1(hit.rect.left), round1(hit.rect.top), round1(hit.rect.width()), round1(newH));
        }
        return new double[]{0.02, round4(1.0 - h), w, h};
    }

    private void startDrag() {
        dragKind = pendKind;
        dragCard = pendCard;
        dragChart = null;
        dragSensor = null;
        dragging = true;
        if (dragKind == PEND_CARD_MOVE || dragKind == PEND_CARD_RESIZE) {
            materializeCards();
            dragCard = pendCard;
            if (dragCard != null && dragCard.hasRect()) {
                dragOrigX = (float) dragCard.x;
                dragOrigY = (float) dragCard.y;
                dragOrigW = (float) dragCard.w;
                dragOrigH = (float) dragCard.h;
            }
        } else {
            CardHit hit = findCardHit(pendCard);
            materializeBlocks(hit);
            dragContentW = hit != null ? Math.max(2f, hit.content.width()) : 1f;
            dragContentH = hit != null ? Math.max(2f, hit.content.height()) : 1f;
            dragChart = pendChart;
            dragSensor = pendSensor;
            if (dragChart != null && dragChart.hasBlock()) {
                dragOrigX = (float) dragChart.blockX;
                dragOrigY = (float) dragChart.blockY;
                dragOrigW = (float) dragChart.blockW;
                dragOrigH = (float) dragChart.blockH;
            } else if (dragSensor != null && dragSensor.hasBlock()) {
                dragOrigX = (float) dragSensor.blockX;
                dragOrigY = (float) dragSensor.blockY;
                dragOrigW = (float) dragSensor.blockW;
                dragOrigH = (float) dragSensor.blockH;
            }
        }
        pendKind = PEND_NONE;
        pendCard = null;
        pendChart = null;
        pendSensor = null;
        pendLinked = false;
    }

    private void applyDrag(float vx, float vy) {
        float dx = vx - dragStartVx, dy = vy - dragStartVy;
        float lw = layout.width, lh = layout.height;
        if (dragKind == PEND_CARD_MOVE) {
            if (dragCard == null) return;
            float nx = clampF(dragOrigX + dx, 0f, Math.max(0f, lw - dragOrigW));
            float ny = clampF(dragOrigY + dy, 0f, Math.max(0f, lh - dragOrigH));
            dragCard.setRect(round1(nx), round1(ny), round1(dragOrigW), round1(dragOrigH));
        } else if (dragKind == PEND_CARD_RESIZE) {
            if (dragCard == null) return;
            float nw = clampF(dragOrigW + dx, 160f, Math.max(160f, lw - dragOrigX));
            float nh = clampF(dragOrigH + dy, 100f, Math.max(100f, lh - dragOrigY));
            dragCard.setRect(round1(dragOrigX), round1(dragOrigY), round1(nw), round1(nh));
        } else if (dragKind == PEND_BLOCK_MOVE) {
            float nx = clampF(dragOrigX + dx / dragContentW, 0f, Math.max(0f, 1f - dragOrigW));
            float ny = clampF(dragOrigY + dy / dragContentH, 0f, Math.max(0f, 1f - dragOrigH));
            if (dragChart != null) dragChart.setBlock(round4(nx), round4(ny), round4(dragOrigW), round4(dragOrigH));
            else if (dragSensor != null) dragSensor.setBlock(round4(nx), round4(ny), round4(dragOrigW), round4(dragOrigH));
        } else if (dragKind == PEND_BLOCK_RESIZE) {
            float nw = clampF(dragOrigW + dx / dragContentW, 0.06f, Math.max(0.06f, 1f - dragOrigX));
            float nh = clampF(dragOrigH + dy / dragContentH, 0.06f, Math.max(0.06f, 1f - dragOrigY));
            if (dragChart != null) dragChart.setBlock(round4(dragOrigX), round4(dragOrigY), round4(nw), round4(nh));
            else if (dragSensor != null) dragSensor.setBlock(round4(dragOrigX), round4(dragOrigY), round4(nw), round4(nh));
        }
    }

    private void finishDrag() {
        dragging = false;
        dragKind = PEND_NONE;
        dragCard = null;
        dragChart = null;
        dragSensor = null;
        if (pendingLayout != null) {
            // A newer layout arrived from the PC during the drag. Use it and drop the drag edit.
            Layout pl = pendingLayout;
            pendingLayout = null;
            applyIncomingLayout(pl);
            return;
        }
        if (listener != null) listener.onLayoutEdited();
    }

    // ── Chart box ───────────────────────────────────────────────────────────

    private void drawChartBox(Canvas canvas, Pal pal, Layout.Card card, Layout.Chart ch, float x, float y, float w, float h) {
        float f = (float) pal.fontScale;
        float[] sizes = Layout.chartFontSizes(ch.fontSize);
        boolean gauge = "gauge".equals(ch.displayType);
        boolean bar = "bar".equals(ch.displayType);
        boolean stats = "stats".equals(ch.displayType);
        boolean clock = "clock".equals(ch.displayType);
        boolean distribution = "distribution".equals(ch.displayType);
        boolean ranking = "ranking".equals(ch.displayType);
        boolean multiline = "multiline".equals(ch.displayType);
        boolean stacked = "stacked".equals(ch.displayType);
        boolean vbar = "vbar".equals(ch.displayType);
        boolean rectInside = !pal.hud;

        int baseColor = Layout.color((ch.color == null || ch.color.isEmpty()) ? "#38bdf8" : ch.color, pal.accent);
        SensorVal val = snapshot.get(ch.sensorId);
        boolean dim = val == null;
        String text;
        int color = baseColor;
        double alpha = 1.0;
        double frac = 0;
        double rangeMin = 0, rangeMax = 100;
        String minTxt = "0", maxTxt = "100";
        double numeric = 0;
        boolean hideRange = false;
        int color2 = Layout.color(ch.color2 == null || ch.color2.isEmpty() ? "#f472b6" : ch.color2, 0xFFF472B6);
        String text2 = null;
        boolean dim2 = false;
        if ((multiline || stacked) && ch.sensorId2 != null && !ch.sensorId2.isEmpty()) {
            SensorVal val2 = snapshot.get(ch.sensorId2);
            if (val2 != null) text2 = Layout.formatValue(val2.value, val2.unit, ch.convert, ch.decimals);
            else { text2 = "--"; dim2 = true; }
        }
        DashboardData.WidgetState ws = data.widget(card.id, ch.id);

        if (val != null) {
            numeric = Layout.convertNumeric(val.value, val.unit, ch.convert);
            text = Layout.formatValue(val.value, val.unit, ch.convert, ch.decimals);
            Double colorSensorVal = null;
            if (ch.dyn != null && ch.dyn.enabled && !ch.dyn.colorSensorId.isEmpty()) {
                SensorVal cv = snapshot.get(ch.dyn.colorSensorId);
                if (cv != null) colorSensorVal = Layout.convertNumeric(cv.value, cv.unit, ch.dyn.colorSensorConvert);
            }
            color = Layout.color(Layout.chartColorHex(ch, numeric, colorSensorVal), pal.accent);
            if (ch.isWidget()) {
                double[] range = Layout.widgetRange(ch, numeric, val.unit, data.peaks, DashboardData.widgetKey(card.id, ch.id));
                rangeMin = range[0];
                rangeMax = range[1];
                frac = Layout.clampD((numeric - rangeMin) / (rangeMax - rangeMin), 0.0, 1.0);
                hideRange = Layout.isPercentSensor(val.unit, ch.convert);
            }
        } else {
            alpha = 0.45;
            color = pal.muted;
            frac = 0;
            text = Loc.t("No data");
            if (ch.isWidget() && ws != null && ws.valid) {
                rangeMin = ws.min;
                rangeMax = ws.max;
                hideRange = ws.hideRange;
            }
        }
        String clockTime = null, clockDate = null;
        if (clock) {
            String[] cp = layout.clockParts();
            clockTime = cp[0];
            clockDate = cp[1];
            text = "";
            color = baseColor;
            alpha = 1.0;
            dim = false;
        }
        if (ranking && val == null) {
            text = "";
            color = baseColor;
            alpha = 1.0;
            dim = false;
        }
        if (ch.isWidget()) {
            minTxt = Layout.fmtRangeNum(rangeMin);
            maxTxt = Layout.fmtRangeNum(rangeMax);
        }

        float padH = pal.hud ? 0f : 8f;
        float padT = pal.hud ? 2f : 6f;
        float padB = 7f;
        if (rectInside) {
            fillRound(canvas, x, y, x + w, y + h, 12f, pal.insetFill);
            strokeRound(canvas, x, y, x + w, y + h, 12f, pal.insetBorder, 1f);
        }
        float ix = x + padH, iy = y + padT;
        float iw = Math.max(8f, w - padH * 2f);
        float ih = Math.max(8f, h - padT - padB);
        if (iw <= 0 || ih <= 8f) return;

        float titleDp = pal.hud ? sizes[0] + 0.5f : sizes[0];
        float valDp = pal.hud ? sizes[1] + 2.5f : sizes[1];
        float titleSize = titleDp * f;
        float valSize = valDp * f;
        String title = Layout.cleanText(ch.title);
        title = title.toUpperCase(Locale.ROOT);
        int titleColor = pal.hud ? baseColor : pal.muted;
        float headerH = Math.max(rowH(true, titleSize), rowH(true, valSize)) + 2f;

        if (!gauge) {
            if (text2 != null) {
                String clean1 = Layout.cleanText(text);
                String clean2 = Layout.cleanText(text2);
                float gap = 10f;
                float valueSize = valSize;
                float w1 = textW(clean1, true, valueSize);
                float w2 = textW(clean2, true, valueSize);
                float maxW = Math.max(iw * 0.62f, 24f);
                if (w1 + w2 + gap > maxW) {
                    float sc = Math.max(0.6f, (maxW - gap) / Math.max(w1 + w2, 1f));
                    valueSize = Math.max(valDp * sc * f, 6f);
                    w1 = textW(clean1, true, valueSize);
                    w2 = textW(clean2, true, valueSize);
                }
                float titleW = Math.max(iw - w1 - w2 - gap - 4f, 8f);
                drawText(canvas, title, ix, iy, ix + titleW, iy + headerH, titleSize, titleColor, true, Paint.Align.LEFT, true);
                int vc1 = dim ? Layout.alpha(color, 0.45) : color;
                int vc2 = dim2 ? Layout.alpha(color2, 0.45) : color2;
                float mainRight = ix + iw - w2 - gap;
                drawText(canvas, clean1, mainRight - w1 - 2f, iy, mainRight, iy + headerH, valueSize, vc1, true, Paint.Align.RIGHT, true);
                drawText(canvas, clean2, ix + iw - w2 - 2f, iy, ix + iw, iy + headerH, valueSize, vc2, true, Paint.Align.RIGHT, true);
            } else {
                float vwT = textW(text, true, valSize);
                float plainW = Math.min(iw, vwT + 6f);
                float valW = Math.min(iw, vwT + 20f);
                float titleW = Math.max(8f, iw - plainW - 4f);
                drawText(canvas, title, ix, iy, ix + titleW, iy + headerH, titleSize, titleColor, true, Paint.Align.LEFT, true);
                drawText(canvas, text, ix + iw - valW, iy, ix + iw, iy + headerH, valSize,
                        dim ? Layout.alpha(color, 0.45) : color, true, Paint.Align.RIGHT, true);
            }
        } else {
            drawText(canvas, title, ix, iy, ix + iw, iy + headerH, titleSize, titleColor, true, Paint.Align.LEFT, true);
        }

        float by = iy + headerH + 2f;
        float bh = ih - headerH - 2f;
        if (bh < 6f) return;
        if (gauge) {
            drawGauge(canvas, pal, ix, by, iw, bh, frac, minTxt, maxTxt, text, color, alpha, dim);
        } else if (bar || vbar) {
            drawBar(canvas, pal, ix, by, iw, bh, frac, minTxt, maxTxt, color, alpha, vbar, !hideRange);
        } else if (stats) {
            drawStats(canvas, pal, ix, by, iw, bh, data.lineData(card.id, ch), val == null ? "" : val.unit, ch, color, alpha);
        } else if (clock) {
            drawClock(canvas, pal, ix, by, iw, bh, clockTime, clockDate, color, alpha);
        } else if (distribution) {
            drawDistribution(canvas, pal, ix, by, iw, bh, data.lineData(card.id, ch), val == null ? "" : val.unit, ch, color, alpha);
        } else if (ranking) {
            String rk = Layout.topProcessKind(ch);
            String rawKind = ch.topProcesses == null ? "" : ch.topProcesses.trim().toLowerCase(Locale.ROOT);
            if (rk.isEmpty() && !"none".equals(rawKind) && !"off".equals(rawKind)) rk = "cpu";
            List<ProcItem> rp = rk.isEmpty() || snapshot == null ? null : snapshot.procsFor(rk);
            drawRanking(canvas, pal, ix, by, iw, bh, rk, rp, color, alpha, ch);
        } else {
            boolean percent = Layout.isPercentSensor(val == null ? "" : val.unit, ch.convert);
            List<Double> series = data.lineData(card.id, ch);
            if (multiline || stacked) {
                List<Double> series2 = ch.sensorId2 != null && !ch.sensorId2.isEmpty() ? data.lineData2(card.id, ch) : null;
                drawCompareChart(canvas, pal, ix, by, ix + iw, by + bh, series, series2, color, color2, ch.fill,
                        ch.lineWidth, layout.chartTension, percent ? 100.0 : 0.0, pal.hud, alpha, ch, stacked);
            } else {
                String procKind = Layout.topProcessKind(ch);
                List<ProcItem> procs = procKind.isEmpty() || snapshot == null ? null : snapshot.procsFor(procKind);
                int procRows = procs == null ? 0 : Math.min(5, procs.size());
                float procText = 10.5f * f * (Math.max(50, Math.min(200, ch.topProcessFontSize)) / 100f);
                float procRowH = Math.max(8.0f, rowH(false, procText) + 1f);
                float procListH = procRows > 0 ? procRows * procRowH + 4f : 0f;
                if (procRows > 0 && bh < procListH + 24f) procRows = 0;
                if (procRows > 0) {
                    float chartBottom = by + Math.max(8f, bh - procListH - 2f);
                    drawLineChart(canvas, pal, ix, by, ix + iw, chartBottom, series, color, ch.fill,
                            ch.lineWidth, layout.chartTension, percent ? 100.0 : 0.0, pal.hud, alpha, ch);
                    drawTopProcesses(canvas, pal, ix, by + bh - procListH, iw, procKind, procs, color, alpha, procText, procRowH, procRows);
                } else {
                    drawLineChart(canvas, pal, ix, by, ix + iw, by + bh, series, color, ch.fill,
                            ch.lineWidth, layout.chartTension, percent ? 100.0 : 0.0, pal.hud, alpha, ch);
                }
            }
        }
    }

    private static String formatProcValue(String kind, double value) {
        if ("ram".equals(kind) || "vram".equals(kind)) {
            if (value >= 1024.0) return String.format(Locale.US, "%.1f GB", value / 1024.0);
            return String.format(Locale.US, "%.0f MB", value);
        }
        return String.format(Locale.US, "%.1f%%", value);
    }

    private String fitProcName(String s, float size, float maxW) {
        if (s == null) return "";
        if (maxW <= 0f) return "";
        if (textW(s, false, size) <= maxW) return s;
        int lo = 0, hi = s.length();
        while (lo < hi) {
            int mid = (lo + hi + 1) / 2;
            if (textW(s.substring(0, mid) + "...", false, size) <= maxW) lo = mid;
            else hi = mid - 1;
        }
        return lo == 0 ? "" : s.substring(0, lo) + "...";
    }

    private void drawTopProcesses(Canvas canvas, Pal pal, float l, float t, float w, String kind,
                                   List<ProcItem> procs, int color, double alpha, float textSize, float rowH, int rows) {
        pLine.setColor(Layout.alpha(Layout.mix(pal.card, pal.text, 0.09), 0.75 * alpha));
        pLine.setStrokeWidth(1f);
        pLine.setStyle(Paint.Style.STROKE);
        canvas.drawLine(l, t + 1f, l + w, t + 1f, pLine);
        int nameColor = Layout.alpha(pal.text, 0.92 * alpha);
        int valColor = Layout.alpha(color, alpha);
        for (int i = 0; i < rows && i < procs.size(); i++) {
            ProcItem item = procs.get(i);
            String val = formatProcValue(kind, item.value);
            float valW = Math.min(textW(val, true, textSize) + 4f, w * 0.45f);
            float nameW = Math.max(8f, w - valW - 8f);
            float y = t + 3f + i * rowH;
            String name = fitProcName(item.name, textSize, nameW);
            drawText(canvas, name, l, y, l + nameW, y + rowH, textSize, nameColor, false, Paint.Align.LEFT, false);
            drawText(canvas, val, l + w - valW, y, l + w, y + rowH, textSize, valColor, true, Paint.Align.RIGHT, false);
        }
    }

    private void drawClock(Canvas canvas, Pal pal, float l, float t, float w, float h, String time, String date,
                           int color, double alpha) {
        if (w < 8f || h < 8f) return;
        float f = (float) pal.fontScale;
        boolean hasDate = date != null && !date.isEmpty();
        float baseDp = Math.max(10f, Math.min(h * (hasDate ? 0.46f : 0.62f), 46f));
        float ts = baseDp * f;
        float tw = textW(time, true, ts);
        float maxW = w * 0.94f;
        if (tw > maxW && tw > 0f) { ts = Math.max(8f, ts * maxW / tw); tw = textW(time, true, ts); }
        float th = rowH(true, ts);
        float ds = Math.max(8.5f, Math.min(14f, h * 0.2f)) * f;
        float dh = hasDate ? rowH(false, ds) : 0f;
        float gap = hasDate ? Math.max(2f, h * 0.04f) : 0f;
        float total = th + gap + dh;
        float y = t + Math.max(0f, (h - total) / 2f);
        drawText(canvas, time, l, y, l + w, y + th, ts, Layout.alpha(color, alpha), true, Paint.Align.CENTER, false);
        if (hasDate)
            drawText(canvas, date, l, y + th + gap, l + w, y + th + gap + dh, ds, Layout.alpha(pal.muted, alpha), false, Paint.Align.CENTER, false);
    }

    private void drawStats(Canvas canvas, Pal pal, float l, float t, float w, float h, List<Double> series,
                           String unit, Layout.Chart ch, int color, double alpha) {
        if (w < 8f || h < 8f) return;
        double sum = 0, mn = Double.MAX_VALUE, mx = -Double.MAX_VALUE;
        int n = 0;
        if (series != null) {
            for (double v : series) {
                if (Double.isNaN(v) || Double.isInfinite(v)) continue;
                sum += v; mn = Math.min(mn, v); mx = Math.max(mx, v); n++;
            }
        }
        String[] labels = { Loc.t("Average"), Loc.t("Minimum"), Loc.t("Maximum") };
        String[] vals = n > 0
                ? new String[]{ Layout.formatConverted(sum / n, unit, ch.convert, ch.decimals),
                        Layout.formatConverted(mn, unit, ch.convert, ch.decimals),
                        Layout.formatConverted(mx, unit, ch.convert, ch.decimals) }
                : new String[]{ "--", "--", "--" };
        float f = (float) pal.fontScale;
        float rowH = h / 3f;
        float fs = Math.max(7.5f * f, Math.min(13.5f * f, rowH * 0.5f));
        float th = rowH(true, fs);
        for (int i = 0; i < 3; i++) {
            float y = t + i * rowH + Math.max(0f, (rowH - th) / 2f);
            drawText(canvas, labels[i], l, y, l + w * 0.5f, y + th, fs, Layout.alpha(pal.muted, alpha), false, Paint.Align.LEFT, false);
            drawText(canvas, vals[i], l + w * 0.45f, y, l + w, y + th, fs, Layout.alpha(color, alpha), true, Paint.Align.RIGHT, false);
        }
    }

    private void drawDistribution(Canvas canvas, Pal pal, float l, float t, float w, float h, List<Double> series,
                                  String unit, Layout.Chart ch, int color, double alpha) {
        if (w <= 2f || h <= 2f) return;
        List<Double> vals = new ArrayList<>();
        double dataMin = Double.MAX_VALUE, dataMax = -Double.MAX_VALUE;
        if (series != null) {
            for (double v : series) {
                if (Double.isNaN(v) || Double.isInfinite(v)) continue;
                vals.add(v);
                if (v < dataMin) dataMin = v;
                if (v > dataMax) dataMax = v;
            }
        }
        float f = (float) pal.fontScale;
        if (vals.isEmpty()) {
            drawText(canvas, Loc.t("No data"), l, t, l + w, t + h, 10f * f, Layout.alpha(pal.muted, alpha), false, Paint.Align.CENTER, false);
            return;
        }
        double lo = dataMin, hi = dataMax;
        if (hi - lo < 1e-9) { lo = dataMin - 0.5; hi = dataMax + 0.5; }
        final int bins = 10;
        int[] counts = new int[bins];
        for (double v : vals) {
            int idx = (int) ((v - lo) / (hi - lo) * bins);
            if (idx < 0) idx = 0;
            if (idx >= bins) idx = bins - 1;
            counts[idx]++;
        }
        int maxCount = 1;
        for (int c : counts) if (c > maxCount) maxCount = c;
        float labelDp = 8.5f * f;
        float labelH = rowH(false, labelDp);
        float plotTop = t + 2f;
        float plotBottom = t + h - labelH - 3f;
        float plotH = plotBottom - plotTop;
        if (plotH < 6f) return;
        float gap = Math.max(1.5f, w * 0.008f);
        float barW = (w - gap * (bins - 1)) / bins;
        if (barW <= 0f) return;
        for (int i = 0; i < bins; i++) {
            if (counts[i] <= 0) continue;
            float bh = Math.max(2f, plotH * counts[i] / (float) maxCount);
            fillRound(canvas, l + i * (barW + gap), plotBottom - bh, l + i * (barW + gap) + barW, plotBottom,
                    Math.min(3f, barW * 0.3f), Layout.alpha(color, alpha));
        }
        pLine.setColor(Layout.alpha(Layout.mix(pal.card, pal.text, 0.16), 0.6 * alpha));
        pLine.setStrokeWidth(1f);
        pLine.setStyle(Paint.Style.STROKE);
        canvas.drawLine(l, plotBottom, l + w, plotBottom, pLine);
        String minL = Layout.formatConverted(dataMin, unit, ch.convert, ch.decimals);
        String maxL = Layout.formatConverted(dataMax, unit, ch.convert, ch.decimals);
        float ly = t + h - labelH;
        int muted = Layout.alpha(pal.muted, alpha);
        drawText(canvas, minL, l, ly, l + w * 0.55f, ly + labelH, labelDp, muted, false, Paint.Align.LEFT, false);
        drawText(canvas, maxL, l + w * 0.45f, ly, l + w, ly + labelH, labelDp, muted, false, Paint.Align.RIGHT, false);
    }

    private void drawRanking(Canvas canvas, Pal pal, float l, float t, float w, float h, String kind,
                             List<ProcItem> procs, int color, double alpha, Layout.Chart ch) {
        if (w <= 2f || h <= 2f) return;
        float f = (float) pal.fontScale;
        if (procs == null || procs.isEmpty()) {
            drawText(canvas, Loc.t("No data"), l, t, l + w, t + h, 10f * f, Layout.alpha(pal.muted, alpha), false, Paint.Align.CENTER, false);
            return;
        }
        int rows = Math.min(5, procs.size());
        double maxVal = 0;
        for (int i = 0; i < rows; i++) if (procs.get(i).value > maxVal) maxVal = procs.get(i).value;
        if (maxVal <= 0) maxVal = 1;
        float rowGap = Math.min(4f, h * 0.03f);
        float rowH = (h - rowGap * (rows - 1)) / rows;
        float procText = 10.5f * f * (Math.max(50, Math.min(200, ch.topProcessFontSize)) / 100f);
        float fs = Math.max(7f * f, Math.min(procText, rowH * 0.42f));
        float th = rowH(true, fs);
        int nameColor = Layout.alpha(pal.text, 0.92 * alpha);
        int valColor = Layout.alpha(color, alpha);
        for (int i = 0; i < rows; i++) {
            ProcItem item = procs.get(i);
            float y = t + i * (rowH + rowGap);
            String val = formatProcValue(kind, item.value);
            float valW = Math.min(textW(val, true, fs) + 4f, w * 0.4f);
            float nameW = Math.max(8f, w - valW - 6f);
            String name = fitProcName(item.name, fs, nameW);
            drawText(canvas, name, l, y, l + nameW, y + th, fs, nameColor, false, Paint.Align.LEFT, false);
            drawText(canvas, val, l + w - valW, y, l + w, y + th, fs, valColor, true, Paint.Align.RIGHT, false);
            float barY = y + th + Math.max(1.5f, rowH * 0.05f);
            float barH = Math.min(7f, rowH - th - 3f);
            if (barH < 2f) continue;
            fillRound(canvas, l, barY, l + w, barY + barH, barH * 0.5f, Layout.alpha(pal.muted, 0.18 * alpha));
            float frac = (float) Layout.clampD(item.value / maxVal, 0.0, 1.0);
            if (frac > 0.001f) fillRound(canvas, l, barY, l + Math.max(barH, w * frac), barY + barH, barH * 0.5f, valColor);
        }
    }

    private void drawGauge(Canvas canvas, Pal pal, float l, float t, float w, float h, double frac,
                           String minTxt, String maxTxt, String text, int color, double alpha, boolean dim) {
        float sg = Math.min(w / 200f, h / 172f);
        if (sg <= 0f) return;
        float f = (float) pal.fontScale;
        float r = 76f * sg;
        float offXg = (w - 184f * sg) / 2f;
        float offYg = (h - 172f * sg) / 2f;
        float cx = l + offXg + 92f * sg;
        float cy = t + offYg + 96f * sg;
        float sw = Math.max(1f, 13f * sg);
        RectF oval = new RectF(cx - r, cy - r, cx + r, cy + r);
        pStroke.setStyle(Paint.Style.STROKE);
        pStroke.setStrokeCap(Paint.Cap.ROUND);
        pStroke.setStrokeJoin(Paint.Join.ROUND);
        pStroke.setStrokeWidth(sw);
        pStroke.setColor(Layout.withAlpha(color, 0.22 * alpha));
        canvas.drawArc(oval, 135f, 270f, false, pStroke);
        float sweep = (float) (270.0 * Layout.clampD(frac, 0.0, 1.0));
        if (sweep > 0.5f) {
            pStroke.setColor(Layout.alpha(color, alpha));
            canvas.drawArc(oval, 135f, sweep, false, pStroke);
        }
        float baseDp = 10f * f;
        float baseH = rowH(true, baseDp);
        float valuePx = Math.max(8f, (r * 0.52f / Math.max(1f, baseH)) * baseDp);
        float maxW = r * 1.5f;
        float tw = textW(text, true, valuePx);
        if (tw > maxW && tw > 0f) valuePx = Math.max(8f, valuePx * maxW / tw);
        float vh = rowH(true, valuePx);
        drawText(canvas, text, cx - r, cy - vh * 0.55f, cx + r, cy + vh * 0.55f, valuePx,
                dim ? Layout.alpha(color, 0.45) : color, true, Paint.Align.CENTER, false);
        float mmDp = 9f * f;
        float mmH = rowH(false, mmDp);
        float mmY = t + offYg + 164f * sg;
        drawText(canvas, minTxt, l + 4f * sg, mmY, cx - 6f * sg, mmY + mmH, mmDp, Layout.alpha(pal.muted, alpha), false, Paint.Align.LEFT, false);
        drawText(canvas, maxTxt, cx + 6f * sg, mmY, l + w - 4f * sg, mmY + mmH, mmDp, Layout.alpha(pal.muted, alpha), false, Paint.Align.RIGHT, false);
    }

    private void drawBar(Canvas canvas, Pal pal, float l, float t, float w, float h, double frac,
                         String minTxt, String maxTxt, int color, double alpha, boolean vertical, boolean showRange) {
        float f = (float) pal.fontScale;
        float labDp = Math.max(7.5f, 9f * f);
        float labH = rowH(false, labDp);
        if (vertical) {
            if (w <= 4f || h <= 4f) return;
            float trackW = Math.min(14f * f, Math.max(7f, w - 6f));
            float top = t + 3f;
            float bottom = showRange ? t + h - labH - 4f : t + h - 3f;
            float trackH = Math.max(2f, bottom - top);
            float left = l + (w - trackW) / 2f;
            fillRound(canvas, left, top, left + trackW, top + trackH, trackW / 2f, Layout.alpha(pal.muted, 0.16 * alpha));
            double fac = Layout.clampD(frac, 0.0, 1.0);
            if (fac > 0.001) {
                float fh = Math.max(0.5f, trackH * (float) fac);
                float y0 = top + trackH - fh;
                fillRound(canvas, left, y0, left + trackW, top + trackH, trackW / 2f, Layout.alpha(color, alpha));
            }
            if (showRange) {
                float ly = t + h - labH;
                drawText(canvas, minTxt, l + 3f, ly, l + w / 2f, ly + labH, labDp, Layout.alpha(pal.muted, alpha), false, Paint.Align.LEFT, false);
                drawText(canvas, maxTxt, l + w / 2f, ly, l + w - 3f, ly + labH, labDp, Layout.alpha(pal.muted, alpha), false, Paint.Align.RIGHT, false);
            }
            return;
        }
        float trackH = Math.min(14f * f, Math.max(7f, showRange ? h - labH - 7f : h - 4f));
        float top = showRange ? t + Math.max(0f, (h - trackH - 6f - labH) / 2f) : t + Math.max(0f, (h - trackH) / 2f);
        float left = l + 3f, right = l + w - 3f;
        if (right <= left) return;
        fillRound(canvas, left, top, right, top + trackH, trackH / 2f, Layout.alpha(pal.muted, 0.16 * alpha));
        float fw = (right - left) * (float) Layout.clampD(frac, 0.0, 1.0);
        if (fw > 0.5f) {
            float rr = Math.min(right, left + Math.max(fw, trackH));
            fillRound(canvas, left, top, rr, top + trackH, trackH / 2f, Layout.alpha(color, alpha));
        }
        if (showRange) {
            float ly = top + trackH + 6f;
            drawText(canvas, minTxt, left, ly, (left + right) / 2f, ly + labH, labDp, Layout.alpha(pal.muted, alpha), false, Paint.Align.LEFT, false);
            drawText(canvas, maxTxt, (left + right) / 2f, ly, right, ly + labH, labDp, Layout.alpha(pal.muted, alpha), false, Paint.Align.RIGHT, false);
        }
    }

    private void drawLineChart(Canvas canvas, Pal pal, float l, float t, float r, float b, List<Double> data,
                               int color, boolean fill, int lineWidth, double tension, double percentMax,
                               boolean minimal, double alpha, Layout.Chart ch) {
        float w = r - l, h = b - t;
        if (w < 4f || h < 4f) return;
        float f = (float) pal.fontScale;
        float padL = minimal ? 2f : Math.min(w * 0.24f, 26f);
        float padR = minimal ? 2f : 4f;
        float padT = minimal ? 3f : 4f;
        float padB = minimal ? 3f : 4f;
        float pl = l + padL, pr = r - padR, pt = t + padT, pb = b - padB;
        float pw = pr - pl, ph = pb - pt;
        if (pw < 4f || ph < 4f) return;
        if (ph < (minimal ? 8f : 26f)) return;

        double maxVal;
        if (percentMax > 0) {
            maxVal = percentMax;
        } else {
            double mx = 0;
            if (data != null) for (double v : data) if (!Double.isNaN(v) && v > mx) mx = v;
            maxVal = mx > 0 ? Layout.niceCeil(mx) : 1.0;
        }
        if (!(maxVal > 0)) maxVal = 1.0;
        if (ch != null) {
            drawZoneBand(canvas, pl, pt, pw, ph, maxVal, ch.zoneWarn, Layout.alpha(0xFFF59E0B, 0.14 * alpha));
            drawZoneBand(canvas, pl, pt, pw, ph, maxVal, ch.zoneCrit, Layout.alpha(0xFFEF4444, 0.18 * alpha));
        }

        if (!minimal) {
            int gridColor = Layout.withAlpha(Layout.mix(pal.card, pal.text, 0.09), 0.75 * alpha);
            int tickColor = Layout.alpha(pal.muted, alpha);
            float tickPx = Math.max(8f, 8f * f);
            float tickSize = tickPx * f;
            pLine.setColor(gridColor);
            pLine.setStrokeWidth(1f);
            pLine.setStyle(Paint.Style.STROKE);
            for (int k = 0; k <= 4; k++) {
                float yy = pt + ph * (1f - k / 4f);
                canvas.drawLine(pl, yy, pr, yy, pLine);
                String lab = Layout.fmtTick(maxVal * k / 4.0);
                float lrT = yy - tickPx * 0.55f;
                drawText(canvas, lab, l, lrT, pl - 4f, lrT + tickPx * 1.6f, tickSize, tickColor, false, Paint.Align.RIGHT, false);
            }
        }
        if (data == null || data.size() < 2) return;

        int n = data.size();
        if (fxBuf == null || fxBuf.length < n) {
            fxBuf = new float[n];
            fyBuf = new float[n];
        }
        if (qxBuf == null || qxBuf.length < n * 5 + 2) {
            qxBuf = new float[n * 5 + 2];
            qyBuf = new float[n * 5 + 2];
        }
        float[] fx = fxBuf, fy = fyBuf;
        for (int i = 0; i < n; i++) {
            double v = data.get(i);
            if (Double.isNaN(v)) v = 0;
            float fv = (float) Layout.clampD(v / maxVal, 0.0, 1.0);
            fx[i] = pl + pw * ((float) i / (n - 1));
            fy[i] = pb - ph * fv;
        }
        int maxPts = n * 5 + 2;
        float[] qx = qxBuf, qy = qyBuf;
        int m = 0;
        qx[m] = fx[0];
        qy[m] = fy[0];
        m++;
        float prevX = fx[0], prevY = fy[0], prevPrevY = fy[0];
        boolean smooth = tension > 0.01 && n >= 3;
        for (int i = 1; i < n; i++) {
            float x = fx[i], yy = fy[i];
            if (smooth) {
                float dx = (x - prevX) / 3f;
                float nextY = fy[Math.min(n - 1, i + 1)];
                float c1y = prevY + (yy - prevPrevY) * (float) tension / 6f;
                float c2y = yy - (nextY - prevY) * (float) tension / 6f;
                float p1x = prevX + dx, p2x = x - dx;
                for (int step = 1; step <= 5; step++) {
                    float u = step / 5f, mu = 1f - u;
                    float bx = mu * mu * mu * prevX + 3f * mu * mu * u * p1x + 3f * mu * u * u * p2x + u * u * u * x;
                    float by2 = mu * mu * mu * prevY + 3f * mu * mu * u * c1y + 3f * mu * u * u * c2y + u * u * u * yy;
                    if (m < maxPts) {
                        qx[m] = bx;
                        qy[m] = by2;
                        m++;
                    }
                }
            } else {
                if (m < maxPts) {
                    qx[m] = x;
                    qy[m] = yy;
                    m++;
                }
            }
            prevPrevY = prevY;
            prevY = yy;
            prevX = x;
        }
        if (fill && m >= 2) {
            Path fp = fillPath;
            fp.reset();
            fp.moveTo(qx[0], pb);
            fp.lineTo(qx[0], qy[0]);
            for (int i = 1; i < m; i++) fp.lineTo(qx[i], qy[i]);
            fp.lineTo(qx[m - 1], pb);
            fp.close();
            pFill.setStyle(Paint.Style.FILL);
            pFill.setColor(Layout.alpha(color, (minimal ? 30.0 : 24.0) / 255.0 * alpha));
            pFill.setShader(null);
            canvas.drawPath(fp, pFill);
        }
        Path lp = linePath;
        lp.reset();
        lp.moveTo(qx[0], qy[0]);
        for (int i = 1; i < m; i++) lp.lineTo(qx[i], qy[i]);
        pLine.setStyle(Paint.Style.STROKE);
        pLine.setColor(Layout.alpha(color, alpha));
        float lwV = Math.max(1f, lineWidth * 0.75f);
        pLine.setStrokeWidth(minimal ? Math.min(lwV, 2.2f) : lwV);
        pLine.setStrokeCap(Paint.Cap.ROUND);
        pLine.setStrokeJoin(Paint.Join.ROUND);
        canvas.drawPath(lp, pLine);
    }

    private static final class Curve {
        float[] x;
        float[] y;
        int n;
    }

    private static float curveY(double[] a, double[] b, int i, boolean cumulative, float pb, float ph, double maxVal) {
        double v = a[i] + (cumulative && b != null ? b[i] : 0.0);
        return pb - ph * (float) Layout.clampD(v / maxVal, 0.0, 1.0);
    }

    private Curve buildCurve(double[] a, double[] b, int n, boolean cumulative, float pl, float pb, float pw, float ph, double maxVal, double tension) {
        int maxPts = n * 5 + 2;
        Curve c = new Curve();
        c.x = new float[maxPts];
        c.y = new float[maxPts];
        int m = 0;
        c.x[m] = pl;
        c.y[m] = curveY(a, b, 0, cumulative, pb, ph, maxVal);
        m++;
        float prevX = pl, prevY = c.y[0], prevPrevY = prevY;
        boolean smooth = tension > 0.01 && n >= 3;
        for (int i = 1; i < n; i++) {
            float x = pl + pw * ((float) i / (n - 1));
            float yy = curveY(a, b, i, cumulative, pb, ph, maxVal);
            if (smooth) {
                float dx = (x - prevX) / 3f;
                float nextY = curveY(a, b, Math.min(n - 1, i + 1), cumulative, pb, ph, maxVal);
                float c1y = prevY + (yy - prevPrevY) * (float) tension / 6f;
                float c2y = yy - (nextY - prevY) * (float) tension / 6f;
                float p1x = prevX + dx, p2x = x - dx;
                for (int step = 1; step <= 5; step++) {
                    float u = step / 5f, mu = 1f - u;
                    if (m < maxPts) {
                        c.x[m] = mu * mu * mu * prevX + 3f * mu * mu * u * p1x + 3f * mu * u * u * p2x + u * u * u * x;
                        c.y[m] = mu * mu * mu * prevY + 3f * mu * mu * u * c1y + 3f * mu * u * u * c2y + u * u * u * yy;
                        m++;
                    }
                }
            } else if (m < maxPts) {
                c.x[m] = x;
                c.y[m] = yy;
                m++;
            }
            prevPrevY = prevY;
            prevY = yy;
            prevX = x;
        }
        c.n = m;
        return c;
    }

    private void drawZoneBand(Canvas canvas, float pl, float pt, float pw, float ph, double maxVal, double thr, int color) {
        if (Double.isNaN(thr) || Double.isInfinite(thr)) return;
        float frac = (float) Layout.clampD(thr / maxVal, 0.0, 1.0);
        if (frac >= 1f) return;
        float y = pt + ph * (1f - frac);
        pFill.setStyle(Paint.Style.FILL);
        pFill.setShader(null);
        pFill.setColor(color);
        canvas.drawRect(pl, pt, pl + pw, y, pFill);
    }

    private void fillCurve(Canvas canvas, Curve c, float bottom, int color) {
        if (c == null || c.n < 2) return;
        Path p = new Path();
        p.moveTo(c.x[0], bottom);
        p.lineTo(c.x[0], c.y[0]);
        for (int i = 1; i < c.n; i++) p.lineTo(c.x[i], c.y[i]);
        p.lineTo(c.x[c.n - 1], bottom);
        p.close();
        pFill.setStyle(Paint.Style.FILL);
        pFill.setShader(null);
        pFill.setColor(color);
        canvas.drawPath(p, pFill);
    }

    private void strokeCurve(Canvas canvas, Curve c, int color, float width, double alpha) {
        if (c == null || c.n < 2) return;
        Path p = new Path();
        p.moveTo(c.x[0], c.y[0]);
        for (int i = 1; i < c.n; i++) p.lineTo(c.x[i], c.y[i]);
        pLine.setStyle(Paint.Style.STROKE);
        pLine.setColor(Layout.alpha(color, alpha));
        pLine.setStrokeWidth(Math.max(1f, width));
        pLine.setStrokeCap(Paint.Cap.ROUND);
        pLine.setStrokeJoin(Paint.Join.ROUND);
        canvas.drawPath(p, pLine);
    }

    private void drawCompareChart(Canvas canvas, Pal pal, float l, float t, float r, float b,
                                  List<Double> data, List<Double> data2, int color, int color2,
                                  boolean fill, int lineWidth, double tension, double percentMax,
                                  boolean minimal, double alpha, Layout.Chart ch, boolean stacked) {
        float w = r - l, h = b - t;
        if (w < 4f || h < 4f) return;
        float f = (float) pal.fontScale;
        float padL = minimal ? 2f : Math.min(w * 0.24f, 26f);
        float padR = minimal ? 2f : 4f;
        float padT = minimal ? 3f : 4f;
        float padB = minimal ? 3f : 4f;
        float pl = l + padL, pr = r - padR, pt = t + padT, pb = b - padB;
        float pw = pr - pl, ph = pb - pt;
        if (pw < 4f || ph < 4f) return;
        if (ph < (minimal ? 8f : 26f)) return;
        int n1 = data == null ? 0 : data.size();
        int n2 = data2 == null ? 0 : data2.size();
        boolean has2 = n2 > 0;
        int n = has2 ? Math.min(n1, n2) : n1;
        if (n < 2) return;
        double[] a = new double[n], bv = new double[n];
        for (int i = 0; i < n; i++) {
            double va = data.get(n1 - n + i);
            if (Double.isNaN(va) || Double.isInfinite(va)) va = 0;
            if (stacked) va = Math.max(0, va);
            a[i] = va;
            if (has2) {
                double vb = data2.get(n2 - n + i);
                if (Double.isNaN(vb) || Double.isInfinite(vb)) vb = 0;
                if (stacked) vb = Math.max(0, vb);
                bv[i] = vb;
            }
        }
        double maxVal;
        if (stacked) {
            double mx = 0;
            for (int i = 0; i < n; i++) if (a[i] + bv[i] > mx) mx = a[i] + bv[i];
            maxVal = mx > 0 ? Layout.niceCeil(mx) : 1.0;
        } else if (percentMax > 0) {
            maxVal = percentMax;
        } else {
            double mx = 0;
            for (int i = 0; i < n; i++) {
                if (a[i] > mx) mx = a[i];
                if (bv[i] > mx) mx = bv[i];
            }
            maxVal = mx > 0 ? Layout.niceCeil(mx) : 1.0;
        }
        if (!(maxVal > 0)) maxVal = 1.0;
        if (ch != null) {
            drawZoneBand(canvas, pl, pt, pw, ph, maxVal, ch.zoneWarn, Layout.alpha(0xFFF59E0B, 0.14 * alpha));
            drawZoneBand(canvas, pl, pt, pw, ph, maxVal, ch.zoneCrit, Layout.alpha(0xFFEF4444, 0.18 * alpha));
        }
        if (!minimal) {
            int gridColor = Layout.withAlpha(Layout.mix(pal.card, pal.text, 0.09), 0.75 * alpha);
            int tickColor = Layout.alpha(pal.muted, alpha);
            float tickPx = Math.max(8f, 8f * f);
            float tickSize = tickPx * f;
            pLine.setColor(gridColor);
            pLine.setStrokeWidth(1f);
            pLine.setStyle(Paint.Style.STROKE);
            for (int k = 0; k <= 4; k++) {
                float yy = pt + ph * (1f - k / 4f);
                canvas.drawLine(pl, yy, pr, yy, pLine);
                String lab = Layout.fmtTick(maxVal * k / 4.0);
                float lrT = yy - tickPx * 0.55f;
                drawText(canvas, lab, l, lrT, pl - 4f, lrT + tickPx * 1.6f, tickSize, tickColor, false, Paint.Align.RIGHT, false);
            }
        }
        Curve c1 = buildCurve(a, bv, n, false, pl, pb, pw, ph, maxVal, tension);
        float lwV = Math.max(1f, lineWidth * 0.75f);
        float lw = minimal ? Math.min(lwV, 2.2f) : lwV;
        if (stacked) {
            if (has2) {
                Curve cs = buildCurve(a, bv, n, true, pl, pb, pw, ph, maxVal, tension);
                Path band = new Path();
                band.moveTo(cs.x[0], cs.y[0]);
                for (int i = 1; i < cs.n; i++) band.lineTo(cs.x[i], cs.y[i]);
                for (int i = c1.n - 1; i >= 0; i--) band.lineTo(c1.x[i], c1.y[i]);
                band.close();
                pFill.setStyle(Paint.Style.FILL);
                pFill.setShader(null);
                pFill.setColor(Layout.alpha(color2, 0.30 * alpha));
                canvas.drawPath(band, pFill);
                fillCurve(canvas, c1, pb, Layout.alpha(color, 0.30 * alpha));
                strokeCurve(canvas, cs, color2, lw, alpha);
                strokeCurve(canvas, c1, color, Math.max(1f, lw * 0.8f), alpha);
            } else {
                fillCurve(canvas, c1, pb, Layout.alpha(color, 0.28 * alpha));
                strokeCurve(canvas, c1, color, lw, alpha);
            }
            return;
        }
        Curve c2 = has2 ? buildCurve(bv, null, n, false, pl, pb, pw, ph, maxVal, tension) : null;
        if (fill) {
            if (c2 != null) fillCurve(canvas, c2, pb, Layout.alpha(color2, 18.0 / 255.0 * alpha));
            fillCurve(canvas, c1, pb, Layout.alpha(color, 22.0 / 255.0 * alpha));
        }
        if (c2 != null) strokeCurve(canvas, c2, color2, lw, alpha);
        strokeCurve(canvas, c1, color, lw, alpha);
    }

    // ── Metric row ──────────────────────────────────────────────────────────

    private void drawMetric(Canvas canvas, Pal pal, Layout.SensorSpec s, float l, float t, float w, float h) {
        float f = (float) pal.fontScale;
        float[] fs = Layout.metricFontSizes(s.fontSize);
        boolean showMM = layout.hasMinMax(s);
        float padH = pal.hud ? 0f : 9f;
        float padV = pal.hud ? 5f : 4f;
        float minH = pal.hud ? 32f : 30f;
        float x = l + padH, ww = Math.max(8f, w - padH * 2f);
        float labelDp = fs[0], valDp = pal.hud ? fs[1] + 1f : fs[1];
        float labelSize = labelDp * f, valSize = valDp * f, mmSize = fs[2] * f;
        float textH = Math.max(rowH(false, labelSize), rowH(true, valSize));
        float mainH = Math.max(textH, minH - padV * 2f);
        float mainY = t + padV;
        float cy = mainY + mainH / 2f;

        SensorVal val = snapshot.get(s.sensorId);
        boolean dim = val == null;
        String text;
        int col = pal.text;
        if (val != null) {
            text = Layout.formatValue(val.value, val.unit, s.convert, s.decimals);
            double numeric = Layout.convertNumeric(val.value, val.unit, s.convert);
            Integer sc = Layout.sensorColor(s, numeric);
            if (sc != null) col = sc;
        } else {
            text = Loc.t("No data");
        }

        float valW = Math.min(ww, textW(text, true, valSize) + 6f);
        float valDrawW = Math.min(ww, textW(text, true, valSize) + 22f);
        float sparkW = s.sparkline ? 50f : 0f;
        float labelX = x + (pal.hud ? 0f : 2f);
        float labelRight = x + ww - valW - sparkW - 6f;
        float labelW = Math.max(4f, labelRight - labelX);
        String label = Layout.cleanText(s.label == null || s.label.isEmpty() ? s.sensorId : s.label);
        if (pal.hud) label = label.toUpperCase(Locale.ROOT);
        drawText(canvas, label, labelX, mainY, labelX + labelW, mainY + mainH, labelSize, pal.muted, false, Paint.Align.LEFT, true);

        if (s.sparkline) {
            float sx = x + ww - valW - 8f - 42f, sy = cy - 7f;
            drawSparkline(canvas, sx, sy, 42f, 14f, data.spark(s.sensorId), dim ? Layout.alpha(col, 0.45) : col);
        }
        drawText(canvas, text, x + ww - valDrawW, mainY, x + ww, mainY + mainH, valSize,
                dim ? Layout.alpha(col, 0.45) : col, true, Paint.Align.RIGHT, true);

        if (showMM) {
            float mmH = rowH(true, mmSize);
            float mmY = mainY + mainH + 4f;
            float mmX = x + (pal.hud ? 0f : 16f);
            float mmW = ww - (pal.hud ? 0f : 16f);
            drawText(canvas, "Min " + data.minText(s), mmX, mmY, mmX + mmW / 2f - 2f, mmY + mmH, mmSize, pal.accent, true, Paint.Align.LEFT, true);
            drawText(canvas, "Max " + data.maxText(s), mmX + mmW / 2f, mmY, mmX + mmW, mmY + mmH, mmSize, pal.accent, true, Paint.Align.RIGHT, true);
        }
    }

    private void drawSparkline(Canvas canvas, float l, float t, float w, float h, List<Double> data, int color) {
        if (data == null || data.size() < 2) return;
        double mn = Double.MAX_VALUE, mx = -Double.MAX_VALUE;
        for (double v : data) {
            if (Double.isNaN(v)) continue;
            if (v < mn) mn = v;
            if (v > mx) mx = v;
        }
        if (mx < mn) return;
        double range = mx - mn;
        Path p = new Path();
        int n = data.size();
        float off = 1.5f;
        for (int i = 0; i < n; i++) {
            double v = data.get(i);
            if (Double.isNaN(v)) v = mn;
            float fv = range > 1e-9 ? (float) ((v - mn) / range) : 0.5f;
            float x = l + off + (w - 2f * off) * ((float) i / (n - 1));
            float y = t + h - off - (h - 2f * off) * fv;
            if (i == 0) p.moveTo(x, y);
            else p.lineTo(x, y);
        }
        pLine.setStyle(Paint.Style.STROKE);
        pLine.setColor(color);
        pLine.setStrokeWidth(1.5f);
        pLine.setStrokeCap(Paint.Cap.ROUND);
        pLine.setStrokeJoin(Paint.Join.ROUND);
        canvas.drawPath(p, pLine);
    }

    // ── Connection status pill (top center of the header; tap = dashboard IP setting) ───

    private void drawConnectionPill(Canvas canvas, Pal pal) {
        float d = getResources().getDisplayMetrics().density;
        if (d <= 0f) d = 1f;
        float lw = layout.width, lh = layout.height;
        float headerH = layout.topBarHeight * scale;
        float bh = Math.min(40f * d, Math.max(24f * d, headerH - 8f * d));
        float textSize = Math.min(13.5f * d, bh * 0.36f);
        pText.setTypeface(tfMedium);
        pText.setTextSize(textSize);

        String label;
        int stateColor;
        switch (pillState) {
            case PILL_CONNECTED:
                label = pillSensors == 1 ? Loc.t("Connected · 1 sensor") : (Loc.t("Connected · ") + pillSensors + Loc.t(" sensors"));
                stateColor = pal.success;
                break;
            case PILL_CONNECTING:
                label = Loc.t("Connecting…");
                stateColor = pal.warning;
                break;
            case PILL_OFFLINE:
                label = Loc.t("No bridge");
                stateColor = pal.danger;
                break;
            case PILL_SEARCHING:
            default:
                label = Loc.t("Searching…");
                stateColor = pal.warning;
                break;
        }
        float maxTextW = 196f * d;
        float tw = pText.measureText(label);
        if (tw > maxTextW && pillState == PILL_CONNECTED) {
            label = Loc.t("Connected · ") + pillSensors;
            tw = pText.measureText(label);
        }
        if (tw > maxTextW) {
            label = android.text.TextUtils.ellipsize(label, new android.text.TextPaint(pText), maxTextW, android.text.TextUtils.TruncateAt.END).toString();
            tw = pText.measureText(label);
        }

        float dot = 8f * d, dotGap = 7f * d, padH = 15f * d;
        float bw = padH + dot + dotGap + tw + padH;
        // Center the pill in the dashboard header bar (top center), not in the corner.
        float centerX = offX + lw * scale / 2f;
        float centerY = offY + 34f * scale;
        float left = centerX - bw / 2f;
        float top = centerY - bh / 2f;
        float minLeft = 8f * d, maxLeft = getWidth() - 8f * d - bw;
        if (left > maxLeft) left = maxLeft;
        if (left < minLeft) left = minLeft;
        if (top < 4f * d) top = 4f * d;
        if (top + bh > getHeight() - 4f * d) top = getHeight() - 4f * d - bh;
        pillRect.set(left, top, left + bw, top + bh);
        // A slightly larger touch target (at least 48dp high) for easy tapping.
        float ex = 6f * d, ey = Math.max(4f * d, (48f * d - bh) / 2f);
        pillHitRect.set(pillRect.left - ex, pillRect.top - ey, pillRect.right + ex, pillRect.bottom + ey);

        float radius = bh / 2f;
        int fill = Layout.alpha(Layout.mix(pal.card, pal.bg, pal.light ? 0.05 : 0.22), 0.92);
        fillRound(canvas, pillRect.left, pillRect.top, pillRect.right, pillRect.bottom, radius, fill);
        int border = Layout.withAlpha(Layout.mix(pal.card, stateColor, 0.45), 0.80);
        strokeRound(canvas, pillRect.left, pillRect.top, pillRect.right, pillRect.bottom, radius, border, Math.max(1.2f * d, 1.2f));

        float cx = pillRect.left + padH + dot / 2f;
        float cy = pillRect.centerY();
        pFill.setStyle(Paint.Style.FILL);
        pFill.setShader(null);
        // Soft halo + solid status dot.
        pFill.setColor(Layout.withAlpha(stateColor, pillState == PILL_CONNECTED ? 0.30 : 0.22));
        canvas.drawCircle(cx, cy, 7.5f * d, pFill);
        pFill.setColor(stateColor);
        canvas.drawCircle(cx, cy, 3.8f * d, pFill);

        drawText(canvas, label, pillRect.left + padH + dot + dotGap, pillRect.top, pillRect.right - padH + 2f * d, pillRect.bottom,
                textSize, pal.text, true, Paint.Align.LEFT, true);
    }

    // ── Touch ───────────────────────────────────────────────────────────────

    @Override
    public boolean onTouchEvent(MotionEvent e) {
        int action = e.getActionMasked();
        float x = e.getX(), y = e.getY();
        float vx = scale > 0f ? (x - offX) / scale : 0f;
        float vy = scale > 0f ? (y - offY) / scale : 0f;
        int slop = Math.max(12, (int) (10f * getResources().getDisplayMetrics().density));

        if (action == MotionEvent.ACTION_DOWN) {
            downX = x; downY = y; dragStartVx = vx; dragStartVy = vy;
            pendKind = PEND_NONE; pendCard = null; pendChart = null; pendSensor = null; pendLinked = false;
            boolean pillHit = pillHitRect.contains(x, y);
            if (scale > 0f && !pillHit) {
                if (editMode && !layout.tabletEditLocked && undoRect.contains(vx, vy)) {
                    pendKind = PEND_UNDO;
                } else if (editMode && !layout.tabletEditLocked && redoRect.contains(vx, vy)) {
                    pendKind = PEND_REDO;
                } else if (editToggleRect.contains(vx, vy)) {
                    pendKind = PEND_TOGGLE;
                } else if (editMode && !virtualUiHit(vx, vy)) {
                    for (int i = cardHits.size() - 1; i >= 0 && pendKind == PEND_NONE; i--) {
                        CardHit h = cardHits.get(i);
                        if (!h.rect.contains(vx, vy)) continue;
                        if (h.addChartRect.contains(vx, vy)) {
                            pendKind = PEND_ADD_CHART;
                            pendCard = h.card;
                        } else if (h.addRect.contains(vx, vy)) {
                            pendKind = PEND_ADD;
                            pendCard = h.card;
                        } else if (h.resizeRect.contains(vx, vy)) {
                            pendKind = PEND_CARD_RESIZE;
                            pendCard = h.card;
                        } else {
                            boolean found = false;
                            for (int bi = h.blocks.size() - 1; bi >= 0 && !found; bi--) {
                                BlockHit b = h.blocks.get(bi);
                                if (!b.rect.contains(vx, vy)) continue;
                                found = true;
                                pendCard = h.card;
                                if (b.isChart) {
                                    pendChart = b.chart;
                                    pendKind = b.handle.contains(vx, vy) ? PEND_BLOCK_RESIZE : PEND_BLOCK_MOVE;
                                } else {
                                    pendSensor = b.sensor;
                                    pendLinked = b.linked;
                                    if (b.linked) pendKind = PEND_SENSOR_TAP;
                                    else pendKind = b.handle.contains(vx, vy) ? PEND_BLOCK_RESIZE : PEND_BLOCK_MOVE;
                                }
                            }
                            if (!found) {
                                pendKind = PEND_CARD_MOVE;
                                pendCard = h.card;
                            }
                        }
                    }
                }
            }
            return true;
        }

        if (action == MotionEvent.ACTION_MOVE) {
            if (!dragging && pendKind != PEND_NONE && scale > 0f) {
                if (Math.abs(x - downX) > slop || Math.abs(y - downY) > slop) {
                    boolean canDrag = pendKind == PEND_CARD_MOVE || pendKind == PEND_CARD_RESIZE
                            || ((pendKind == PEND_BLOCK_MOVE || pendKind == PEND_BLOCK_RESIZE) && !pendLinked);
                    if (canDrag) startDrag();
                    else pendKind = PEND_NONE;
                }
            }
            if (dragging) {
                applyDrag(vx, vy);
                invalidate();
                return true;
            }
            return true;
        }

        if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_CANCEL) {
            if (dragging) {
                finishDrag();
                invalidate();
                return true;
            }
            int kind = pendKind;
            Layout.Card pCard = pendCard;
            Layout.Chart pChart = pendChart;
            Layout.SensorSpec pSensor = pendSensor;
            pendKind = PEND_NONE; pendCard = null; pendChart = null; pendSensor = null; pendLinked = false;
            if (action == MotionEvent.ACTION_CANCEL) return true;
            if (kind == PEND_UNDO) {
                if (listener != null) listener.onUndo();
                invalidate();
                return true;
            }
            if (kind == PEND_REDO) {
                if (listener != null) listener.onRedo();
                invalidate();
                return true;
            }
            if (kind == PEND_TOGGLE) {
                if (!layout.tabletEditLocked) editMode = !editMode;
                invalidate();
                return true;
            }
            if (kind == PEND_ADD && pCard != null) {
                materializeBlocks(findCardHit(pCard));
                double[] blk = placeNewBlock(pCard, NEW_BLOCK_W, NEW_BLOCK_H);
                Layout.SensorSpec s = layout.addSensor(pCard);
                s.setBlock(blk[0], blk[1], blk[2], blk[3]);
                invalidate();
                if (listener != null) {
                    listener.onLayoutEdited();
                    listener.onEditSensor(pCard, s);
                }
                return true;
            }
            if (kind == PEND_ADD_CHART && pCard != null) {
                materializeBlocks(findCardHit(pCard));
                double[] blk = placeNewBlock(pCard, NEW_CHART_W, NEW_CHART_H);
                Layout.Chart c = layout.addChart(pCard);
                c.setBlock(blk[0], blk[1], blk[2], blk[3]);
                invalidate();
                if (listener != null) {
                    listener.onLayoutEdited();
                    listener.onEditChart(pCard, c);
                }
                return true;
            }
            if (pSensor != null && pCard != null) {
                materializeBlocks(findCardHit(pCard));
                invalidate();
                if (listener != null) listener.onEditSensor(pCard, pSensor);
                return true;
            }
            if (pChart != null && pCard != null) {
                materializeBlocks(findCardHit(pCard));
                invalidate();
                if (listener != null) listener.onEditChart(pCard, pChart);
                return true;
            }
            if (kind != PEND_NONE) return true;
            if (layout.kioskMode) return true;

            // Normal taps: connection pill, weather, page chips
            RectF pillHit = pillHitRect;
            if (pillHit.width() <= 0f) {
                float d = getResources().getDisplayMetrics().density;
                float cx = getWidth() / 2f;
                pillHit = new RectF(cx - 120f * d, 4f * d, cx + 120f * d, 56f * d);
            }
            if (pillHit.contains(x, y)) {
                performClick();
                if (listener != null) listener.onConnectionTap();
                return true;
            }
            if (scale > 0f) {
                if (weatherHitRect.width() > 0f && weatherHitRect.contains(vx, vy)) {
                    performClick();
                    if (listener != null) listener.onWeatherTap();
                    return true;
                }
                for (Object[] hit : pageHits) {
                    RectF r = (RectF) hit[0];
                    if (r.contains(vx, vy)) {
                        String pid = (String) hit[1];
                        if (!pid.equals(pageId)) {
                            pageId = pid;
                            invalidate();
                        }
                        return true;
                    }
                }
            }
            return true;
        }
        return super.onTouchEvent(e);
    }

    @Override
    public boolean performClick() {
        super.performClick();
        return true;
    }
}
