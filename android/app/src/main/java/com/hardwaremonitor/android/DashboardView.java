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
    private final List<Object[]> pageHits = new ArrayList<>();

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
    private int[] occRows;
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
        this.layout = l;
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

    private float drawHeaderClock(Canvas canvas, Pal pal, float vw, String time, String date) {
        double fscale = pal.fontScale;
        float k = Layout.clamp(layout.topBarClockScale, 70, 160) / 100f;
        float h = layout.topBarHeight;
        float pad = layout.topBarPadding;
        float right = vw - pad;
        float cy = h / 2f;
        String style = layout.clockStyle == null ? "classic" : layout.clockStyle;
        if ("minimal".equals(style)) {
            float dp = (float) (28.0 * fscale * k);
            float w = textW(time, true, dp) + 4f * k;
            float x = right - w;
            drawText(canvas, time, x, cy - 18f * k, right, cy + 18f * k, dp, pal.text, true, Paint.Align.RIGHT, false);
            return x;
        }
        if ("card".equals(style)) {
            float timeDp = (float) (26.0 * fscale * k);
            float dateDp = (float) (11.0 * fscale * k);
            float w = Math.max(textW(time, true, timeDp), textW(date, false, dateDp)) + 32f * k;
            float x = right - w;
            float top = cy - 27f * k;
            fillRound(canvas, x, top, right, top + 54f * k, 12f * k, Layout.alpha(pal.card, 0.78));
            strokeRound(canvas, x, top, right, top + 54f * k, 12f * k, Layout.alpha(pal.border, 0.9), 1f);
            drawText(canvas, time, x + 16f * k, top + 4f * k, right - 16f * k, top + 36f * k, timeDp, pal.text, true, Paint.Align.RIGHT, false);
            if (date != null && !date.isEmpty())
                drawText(canvas, date, x + 16f * k, top + 34f * k, right - 16f * k, top + 50f * k, dateDp, pal.muted, false, Paint.Align.RIGHT, false);
            return x;
        }
        if ("bold".equals(style)) {
            float timeDp = (float) (34.0 * fscale * k);
            float dateDp = (float) (12.0 * fscale * k);
            float w = Math.max(textW(time, true, timeDp), textW(date, false, dateDp)) + 4f * k;
            float x = right - w;
            float top = cy - 29f * k;
            drawText(canvas, time, x, top, right, top + 42f * k, timeDp, pal.accent, true, Paint.Align.RIGHT, false);
            if (date != null && !date.isEmpty())
                drawText(canvas, date, x, top + 40f * k, right, top + 58f * k, dateDp, pal.muted, false, Paint.Align.RIGHT, false);
            return x;
        }
        if ("neon".equals(style)) {
            float w = 190f * k;
            float x = right - w;
            float top = cy - 27f * k;
            drawText(canvas, time, x, top, right, top + 36f * k, (float) (28.0 * fscale * k), pal.accent, true, Paint.Align.RIGHT, false);
            if (date != null && !date.isEmpty())
                drawText(canvas, date, x, top + 34f * k, right, top + 54f * k, (float) (11.5 * fscale * k), pal.muted, false, Paint.Align.RIGHT, false);
            fillRound(canvas, x + w - 96f * k, top + 54f * k, x + w, top + 56f * k, 1f * k, Layout.alpha(pal.accent, 0.85));
            return x;
        }
        float cw = 190f * k;
        float cx = right - cw;
        float ctop = cy - 27f * k;
        drawText(canvas, time, cx, ctop, right, ctop + 36f * k, (float) (28.0 * fscale * k), pal.text, true, Paint.Align.RIGHT, false);
        if (date != null && !date.isEmpty())
            drawText(canvas, date, cx, ctop + 34f * k, right, ctop + 54f * k, (float) (11.5 * fscale * k), pal.muted, false, Paint.Align.RIGHT, false);
        return cx;
    }

    private float drawHeaderWeather(Canvas canvas, Pal pal, float rightEdge) {
        WeatherInfo w = snapshot.weather;
        if (!layout.weatherEnabled || w == null || !w.valid) return rightEdge;
        double fscale = pal.fontScale;
        float k = Layout.clamp(layout.topBarWeatherScale, 70, 160) / 100f;
        float cy = layout.topBarHeight / 2f;
        String style = layout.weatherStyle == null ? "inline" : layout.weatherStyle;
        String icon = Layout.weatherIcon(w.code, w.day);
        String temp = Layout.tempText(w.tempC) + "°C";
        String desc = Layout.weatherText(w.code);
        String city = w.city == null ? "" : w.city.trim();
        float iconDp = (float) (30.0 * fscale * k);
        float tempDp = (float) (22.0 * fscale * k);
        float descDp = (float) (15.0 * fscale * k);
        float cityDp = (float) (14.0 * fscale * k);
        float cwTemp = textW(temp, true, tempDp);
        float cwDesc = textW(desc, false, descDp);
        float cwCity = city.isEmpty() ? 0f : textW(city, false, cityDp);
        float top = cy - 27f * k;
        if ("compact".equals(style)) {
            float total = 34f * k + 6f * k + cwTemp;
            float x0 = rightEdge - total;
            drawText(canvas, icon, x0, top + 4f * k, x0 + 34f * k, top + 42f * k, iconDp, pal.text, false, Paint.Align.CENTER, false);
            drawText(canvas, temp, x0 + 40f * k, top + 2f * k, x0 + 40f * k + cwTemp + 4f, top + 34f * k, tempDp, pal.text, true, Paint.Align.LEFT, false);
            return x0;
        }
        if ("text".equals(style)) {
            float total = Math.max(cwTemp + 10f * k + cwDesc, cwCity);
            float x0 = rightEdge - total;
            drawText(canvas, temp, x0, top + 2f * k, x0 + cwTemp + 4f, top + 34f * k, tempDp, pal.text, true, Paint.Align.LEFT, false);
            drawText(canvas, desc, x0 + cwTemp + 9f * k, top + 6f * k, x0 + cwTemp + 9f * k + cwDesc + 4f, top + 34f * k, descDp, pal.muted, false, Paint.Align.LEFT, false);
            if (!city.isEmpty())
                drawText(canvas, city, x0, top + 28f * k, rightEdge, top + 50f * k, cityDp, pal.muted, false, Paint.Align.LEFT, true);
            return x0;
        }
        if ("card".equals(style)) {
            float content = Math.max(34f * k + 6f * k + cwTemp + 10f * k + cwDesc, 42f * k + cwCity);
            float boxW = content + 28f * k;
            float x0 = rightEdge - boxW;
            fillRound(canvas, x0, top, rightEdge, top + 54f * k, 12f * k, Layout.alpha(pal.card, 0.78));
            strokeRound(canvas, x0, top, rightEdge, top + 54f * k, 12f * k, Layout.alpha(pal.border, 0.9), 1f);
            drawText(canvas, icon, x0 + 14f * k, top + 4f * k, x0 + 48f * k, top + 42f * k, iconDp, pal.text, false, Paint.Align.CENTER, false);
            drawText(canvas, temp, x0 + 50f * k, top + 2f * k, x0 + 50f * k + cwTemp + 4f, top + 34f * k, tempDp, pal.text, true, Paint.Align.LEFT, false);
            drawText(canvas, desc, x0 + 50f * k + cwTemp + 9f * k, top + 6f * k, x0 + 50f * k + cwTemp + 9f * k + cwDesc + 4f, top + 34f * k, descDp, pal.muted, false, Paint.Align.LEFT, false);
            if (!city.isEmpty())
                drawText(canvas, city, x0 + 50f * k, top + 28f * k, rightEdge - 14f * k, top + 50f * k, cityDp, pal.muted, false, Paint.Align.LEFT, true);
            return x0;
        }
        if ("stacked".equals(style)) {
            float sTempDp = (float) (19.0 * fscale * k);
            float sDescDp = (float) (13.5 * fscale * k);
            float sCityDp = (float) (13.0 * fscale * k);
            float sIconDp = (float) (22.0 * fscale * k);
            float sTempW = textW(temp, true, sTempDp);
            float sDescW = textW(desc, false, sDescDp);
            float sCityW = city.isEmpty() ? 0f : textW(city, false, sCityDp);
            float boxW = Math.max(34f * k, Math.max(sTempW, Math.max(sDescW, sCityW))) + 10f * k;
            float x0 = rightEdge - boxW;
            float st = cy - 34f * k;
            drawText(canvas, icon, x0, st, rightEdge, st + 24f * k, sIconDp, pal.text, false, Paint.Align.CENTER, false);
            drawText(canvas, temp, x0, st + 20f * k, rightEdge, st + 44f * k, sTempDp, pal.text, true, Paint.Align.CENTER, false);
            drawText(canvas, desc, x0, st + 38f * k, rightEdge, st + 56f * k, sDescDp, pal.muted, false, Paint.Align.CENTER, false);
            if (!city.isEmpty())
                drawText(canvas, city, x0, st + 52f * k, rightEdge, st + 68f * k, sCityDp, pal.muted, false, Paint.Align.CENTER, true);
            return x0;
        }
        float totalV = 34f * k + 6f * k + cwTemp + 10f * k + cwDesc;
        float x0 = rightEdge - totalV;
        drawText(canvas, icon, x0, top + 4f * k, x0 + 34f * k, top + 42f * k, iconDp, pal.text, false, Paint.Align.CENTER, false);
        drawText(canvas, temp, x0 + 40f * k, top + 2f * k, x0 + 40f * k + cwTemp + 4f, top + 34f * k, tempDp, pal.text, true, Paint.Align.LEFT, false);
        drawText(canvas, desc, x0 + 40f * k + cwTemp + 9f * k, top + 6f * k, x0 + 40f * k + cwTemp + 9f * k + cwDesc + 4f, top + 34f * k, descDp, pal.muted, false, Paint.Align.LEFT, false);
        if (!city.isEmpty())
            drawText(canvas, city, x0 + 40f * k, top + 28f * k, rightEdge, top + 50f * k, cityDp, pal.muted, false, Paint.Align.LEFT, true);
        return x0;
    }

    private float drawHeaderBattery(Canvas canvas, Pal pal, float rightEdge) {
        if (!layout.batteryEnabled || batteryLevel < 0) return rightEdge;
        double fscale = pal.fontScale;
        int level = Math.max(0, Math.min(100, batteryLevel));
        String style = layout.batteryStyle == null ? "icon" : layout.batteryStyle;
        float cy = layout.topBarHeight / 2f;
        int col = level <= 15 && !batteryCharging ? pal.danger : batteryCharging ? pal.success : pal.accent;
        String pct = level + "%";
        if ("pill".equals(style)) {
            float w = 72f, h = 24f;
            float x = rightEdge - w;
            float y = cy - h / 2f;
            fillRound(canvas, x, y, rightEdge, y + h, 12f, Layout.alpha(pal.card, 0.78));
            strokeRound(canvas, x, y, rightEdge, y + h, 12f, Layout.alpha(pal.border, 0.9), 1f);
            float innerW = Math.max(0f, (w - 4f) * level / 100f);
            if (innerW > 0.5f) fillRound(canvas, x + 2f, y + 2f, x + 2f + innerW, y + h - 2f, 10f, Layout.alpha(col, 0.55));
            drawText(canvas, pct, x, y, rightEdge, y + h, (float) (12.5 * fscale), pal.text, true, Paint.Align.CENTER, false);
            return x;
        }
        if ("bar".equals(style)) {
            float w = 88f;
            float x = rightEdge - w;
            drawText(canvas, pct, x, cy - 21f, rightEdge, cy - 5f, (float) (12.5 * fscale), pal.text, true, Paint.Align.LEFT, false);
            fillRound(canvas, x, cy - 3.5f, rightEdge, cy + 3.5f, 3.5f, Layout.alpha(pal.border, 0.65));
            float fw = Math.max(0f, w * level / 100f);
            if (fw > 0.5f) fillRound(canvas, x, cy - 3.5f, x + fw, cy + 3.5f, 3.5f, col);
            return x;
        }
        if ("text".equals(style)) {
            float size = (float) (14.0 * fscale);
            float w = textW(pct, true, size) + 4f;
            float x = rightEdge - w;
            drawText(canvas, pct, x, cy - 10f, rightEdge, cy + 10f, size, col, true, Paint.Align.RIGHT, false);
            return x;
        }
        if ("segments".equals(style)) {
            float segW = 13f, segH = 13f, gap = 3f;
            float segTotal = segW * 4f + gap * 3f;
            float size = (float) (12.5 * fscale);
            float tw = textW(pct, true, size);
            float w = segTotal + 7f + tw + 4f;
            float x = rightEdge - w;
            int lit = (int) Math.ceil(level / 25.0);
            for (int i = 0; i < 4; i++) {
                float sx = x + i * (segW + gap);
                fillRound(canvas, sx, cy - 6.5f, sx + segW, cy + 6.5f, 3f, i < lit ? col : Layout.alpha(pal.border, 0.55));
            }
            drawText(canvas, pct, x + segTotal + 7f, cy - 10f, rightEdge, cy + 10f, size, pal.text, true, Paint.Align.LEFT, false);
            return x;
        }
        float iw = 78f;
        float ix = rightEdge - iw;
        float batW = 28f, batH = 13f;
        float by = cy - batH / 2f;
        int icol = level <= 15 && !batteryCharging ? pal.danger : pal.muted;
        strokeRound(canvas, ix, by, ix + batW, by + batH, 4f, icol, 1.4f);
        fillRound(canvas, ix + batW + 0.5f, by + 4f, ix + batW + 3.5f, by + batH - 4f, 1.5f, icol);
        float inner = Math.max(0f, (batW - 5f) * level / 100f);
        if (inner > 0.5f) fillRound(canvas, ix + 2.5f, by + 2.5f, ix + 2.5f + inner, by + batH - 2.5f, 1.5f, batteryCharging ? pal.success : icol);
        drawText(canvas, pct, ix + batW + 7f, cy - 10f, rightEdge, cy + 10f, (float) (12.5 * fscale), icol, true, Paint.Align.LEFT, false);
        return ix;
    }

    private void drawHeaderGame(Canvas canvas, Pal pal, float rightEdge, String game) {
        double fscale = pal.fontScale;
        float cy = layout.topBarHeight / 2f;
        float size = (float) (11.5 * fscale);
        float gw = textW(game, true, size) + 34f;
        float x = rightEdge - gw;
        String style = layout.topBarGameStyle == null ? "pill" : layout.topBarGameStyle;
        if ("pill".equals(style)) {
            fillRound(canvas, x, cy - 13f, x + gw, cy + 13f, 13f, Layout.alpha(pal.card, 0.55));
            strokeRound(canvas, x, cy - 13f, x + gw, cy + 13f, 13f, Layout.alpha(pal.text, 0.12), 1f);
        } else if ("outline".equals(style)) {
            strokeRound(canvas, x, cy - 13f, x + gw, cy + 13f, 13f, Layout.alpha(pal.accent, 0.55), 1f);
        }
        pFill.setStyle(Paint.Style.FILL);
        pFill.setShader(null);
        pFill.setColor(pal.success);
        canvas.drawCircle(x + 13f, cy, 3.5f, pFill);
        drawText(canvas, game, x + 21f, cy - 13f, x + gw - 3f, cy + 13f, size, pal.text, true, Paint.Align.LEFT, true);
    }

    private void drawHeader(Canvas canvas, Pal pal, Layout.Profile profile, float vw) {
        double fscale = pal.fontScale;
        float h = layout.topBarHeight;
        float pad = layout.topBarPadding;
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
                float barH = bs * 1.35f;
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
            float pSize = (float) (11.5 * fscale);
            float pw = textW(pn, true, pSize) + 26f;
            fillRound(canvas, leftCursor, cy - 12f, leftCursor + pw, cy + 12f, 12f, Layout.alpha(pal.accent, 0.16));
            strokeRound(canvas, leftCursor, cy - 12f, leftCursor + pw, cy + 12f, 12f, Layout.alpha(pal.accent, 0.42), 1f);
            drawText(canvas, pn, leftCursor, cy - 12f, leftCursor + pw, cy + 12f, pSize, pal.accent, true, Paint.Align.CENTER, false);
        }
        float rightEdge = vw - pad;
        if (layout.topBarShowClock) {
            String[] clock = layout.clockParts();
            float clockLeft = drawHeaderClock(canvas, pal, vw, clock[0], clock[1]);
            rightEdge = clockLeft - 18f;
        }
        float batteryLeft = drawHeaderBattery(canvas, pal, rightEdge);
        if (batteryLeft < rightEdge) rightEdge = batteryLeft - 14f;
        float weatherLeft = drawHeaderWeather(canvas, pal, rightEdge);
        if (weatherLeft < rightEdge) rightEdge = weatherLeft - 22f;
        String game = snapshot.game == null ? "" : snapshot.game.trim();
        if (layout.topBarShowGame && !game.isEmpty()) drawHeaderGame(canvas, pal, rightEdge, game);
    }

    private void drawCards(Canvas canvas, Pal pal, Layout.Profile profile, List<Layout.Card> all, boolean multiPage,
                           float vw, float vh, float cardsAreaH) {
        List<Layout.Card> pageCards = pageCardsBuf;
        pageCards.clear();
        for (Layout.Card c : all) if (pageId.equals(c.pageId)) pageCards.add(c);
        if (pageCards.isEmpty()) {
            drawEmpty(canvas, pal, vw, cardsAreaH, multiPage);
            return;
        }
        final int COLS = 12;
        final int MAX_ROWS = 1024;
        final int nCards = pageCards.size();
        if (slotR.length < nCards) {
            int cap = Math.max(nCards, slotR.length * 2);
            slotR = new int[cap];
            slotC = new int[cap];
            slotCS = new int[cap];
            slotRS = new int[cap];
        }
        // One 12-bit mask per grid row instead of a 1024x12 int array on every frame.
        if (occRows == null) occRows = new int[MAX_ROWS];
        Arrays.fill(occRows, 0);
        int cursorRow = 0, cursorCol = 0;
        for (int k = 0; k < nCards; k++) {
            Layout.Card card = pageCards.get(k);
            int cs = Layout.clamp(card.colSpan, 1, COLS);
            int rs = Layout.clamp(card.rowSpan, 1, MAX_ROWS);
            int r = cursorRow, cc = cursorCol;
            while (true) {
                if (cc + cs > COLS) { r++; cc = 0; continue; }
                if (r + rs > MAX_ROWS) { r = Math.max(0, MAX_ROWS - rs); cc = 0; break; }
                int mask = ((1 << cs) - 1) << cc;
                boolean fits = true;
                for (int rr = r; rr < r + rs; rr++) {
                    if ((occRows[rr] & mask) != 0) { fits = false; break; }
                }
                if (fits) break;
                cc++;
            }
            int placed = ((1 << cs) - 1) << cc;
            for (int rr = r; rr < Math.min(r + rs, MAX_ROWS); rr++) occRows[rr] |= placed;
            slotR[k] = r; slotC[k] = cc; slotCS[k] = cs; slotRS[k] = rs;
            cursorRow = r; cursorCol = cc + cs;
            if (cursorCol >= COLS) { cursorRow++; cursorCol = 0; }
        }
        int totalRows = 1;
        for (int k = 0; k < nCards; k++) totalRows = Math.max(totalRows, slotR[k] + slotRS[k]);
        float pad = 12f, gap = 10f;
        float usableW = Math.max(20f, vw - pad * 2f);
        float usableH = Math.max(20f, cardsAreaH - pad * 2f);
        float colW = Math.max(1f, (usableW - gap * (COLS - 1)) / COLS);
        float rowH = Math.max(1f, (usableH - gap * (totalRows - 1)) / totalRows);
        for (int k = 0; k < pageCards.size(); k++) {
            float x = pad + slotC[k] * (colW + gap);
            float y = layout.topBarHeight + pad + slotR[k] * (rowH + gap);
            float w = slotCS[k] * colW + (slotCS[k] - 1) * gap;
            float h = slotRS[k] * rowH + (slotRS[k] - 1) * gap;
            drawCard(canvas, pal, pageCards.get(k), x, y, w, h);
        }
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

        List<Layout.Chart> charts = card.charts;
        List<Layout.SensorSpec> unassigned = unassignedBuf;
        unassigned.clear();
        for (Layout.SensorSpec s : card.sensors) {
            if (s.chartId == null || s.chartId.isEmpty() || !card.hasChart(s.chartId)) unassigned.add(s);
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
                float bx = stacked ? contentX : contentX + i * (cellW + gap);
                float by = stacked ? contentY + i * (cellH + gap) : contentY;
                float linkedH = linkedHeight(pal, card, ch);
                float boxH = Math.max(18f, cellH - linkedH);
                drawChartBox(canvas, pal, card, ch, bx, by, cellW, boxH);
                float ly = by + boxH + 4f;
                for (Layout.SensorSpec s : card.sensors) {
                    if (!ch.id.equals(s.chartId)) continue;
                    float lh = metricHeight(pal, s);
                    drawMetric(canvas, pal, s, bx, ly, cellW, lh);
                    ly += lh + 4f;
                }
            }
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
                    drawMetric(canvas, pal, unassigned.get(idx), contentX + c * (colW + gapH), sy, colW, rh);
                }
                sy += rh + gapV;
            }
        }
    }

    // ── Chart box ───────────────────────────────────────────────────────────

    private void drawChartBox(Canvas canvas, Pal pal, Layout.Card card, Layout.Chart ch, float x, float y, float w, float h) {
        float f = (float) pal.fontScale;
        float[] sizes = Layout.chartFontSizes(ch.fontSize);
        boolean gauge = "gauge".equals(ch.displayType);
        boolean bar = "bar".equals(ch.displayType);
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
            }
        } else {
            alpha = 0.45;
            color = pal.muted;
            frac = 0;
            text = Loc.t("No data");
            if (ch.isWidget() && ws != null && ws.valid) {
                rangeMin = ws.min;
                rangeMax = ws.max;
            }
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
            float vwT = textW(text, true, valSize);
            float plainW = Math.min(iw, vwT + 6f);
            float valW = Math.min(iw, vwT + 20f);
            float titleW = Math.max(8f, iw - plainW - 4f);
            drawText(canvas, title, ix, iy, ix + titleW, iy + headerH, titleSize, titleColor, true, Paint.Align.LEFT, true);
            drawText(canvas, text, ix + iw - valW, iy, ix + iw, iy + headerH, valSize,
                    dim ? Layout.alpha(color, 0.45) : color, true, Paint.Align.RIGHT, true);
        } else {
            drawText(canvas, title, ix, iy, ix + iw, iy + headerH, titleSize, titleColor, true, Paint.Align.LEFT, true);
        }

        float by = iy + headerH + 2f;
        float bh = ih - headerH - 2f;
        if (bh < 6f) return;
        if (gauge) {
            drawGauge(canvas, pal, ix, by, iw, bh, frac, minTxt, maxTxt, text, color, alpha, dim);
        } else if (bar) {
            drawBar(canvas, pal, ix, by, iw, bh, frac, minTxt, maxTxt, color, alpha);
        } else {
            boolean percent = Layout.isPercentSensor(val == null ? "" : val.unit, ch.convert);
            drawLineChart(canvas, pal, ix, by, ix + iw, by + bh, data.lineData(card.id, ch), color, ch.fill,
                    ch.lineWidth, layout.chartTension, percent ? 100.0 : 0.0, pal.hud, alpha);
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
                         String minTxt, String maxTxt, int color, double alpha) {
        float f = (float) pal.fontScale;
        float labDp = Math.max(7.5f, 9f * f);
        float labH = rowH(false, labDp);
        float trackH = Math.min(14f * f, Math.max(7f, h - labH - 7f));
        float top = t + Math.max(0f, (h - trackH - 6f - labH) / 2f);
        float left = l + 3f, right = l + w - 3f;
        if (right <= left) return;
        fillRound(canvas, left, top, right, top + trackH, trackH / 2f, Layout.alpha(pal.muted, 0.16 * alpha));
        float fw = (right - left) * (float) Layout.clampD(frac, 0.0, 1.0);
        if (fw > 0.5f) {
            float rr = Math.min(right, left + Math.max(fw, trackH));
            fillRound(canvas, left, top, rr, top + trackH, trackH / 2f, Layout.alpha(color, alpha));
        }
        float ly = top + trackH + 6f;
        drawText(canvas, minTxt, left, ly, (left + right) / 2f, ly + labH, labDp, Layout.alpha(pal.muted, alpha), false, Paint.Align.LEFT, false);
        drawText(canvas, maxTxt, (left + right) / 2f, ly, right, ly + labH, labDp, Layout.alpha(pal.muted, alpha), false, Paint.Align.RIGHT, false);
    }

    private void drawLineChart(Canvas canvas, Pal pal, float l, float t, float r, float b, List<Double> data,
                               int color, boolean fill, int lineWidth, double tension, double percentMax,
                               boolean minimal, double alpha) {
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
        if (action == MotionEvent.ACTION_DOWN) return true;
        if (action == MotionEvent.ACTION_UP) {
            float x = e.getX(), y = e.getY();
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
                float vx = (x - offX) / scale, vy = (y - offY) / scale;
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
        }
        return super.onTouchEvent(e);
    }

    @Override
    public boolean performClick() {
        super.performClick();
        return true;
    }
}
