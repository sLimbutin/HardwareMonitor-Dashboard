package com.hardwaremonitor.android;

import org.json.JSONArray;
import org.json.JSONObject;
import org.json.JSONTokener;

import java.util.ArrayList;
import java.util.Calendar;
import java.util.HashMap;
import java.util.Iterator;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/**
 * Dashboard layout model, JSON parser and value formatting helpers.
 * Uses the same layout format as the PC companion (hardware-monitor-layout.json).
 */
final class Layout {
    static final String[] THEME_KEYS = {"--bg", "--card", "--card-sub", "--accent", "--text", "--muted", "--border"};

    static final class Thr {
        double value;
        int color;
        Thr(double v, int c) { value = v; color = c; }
    }

    static final class DynamicColor {
        boolean enabled = false;
        String baseColor = "";
        String colorSensorId = "";
        String colorSensorSource = "hwinfo";
        String colorSensorConvert = "none";
        final List<Thr> thresholds = new ArrayList<>();
    }

    static final class Chart {
        String id = "";
        String title = "Chart";
        String sensorId = "";
        String convert = "none";
        String color = "#38bdf8";
        String fontSize = "md";
        String displayType = "chart";
        String topProcesses = "";
        int topProcessFontSize = 100;
        int decimals = 1;
        int lineWidth = 2;
        int historyMinutes = 0;
        boolean fill = true;
        double rangeMin = Double.NaN;
        double rangeMax = Double.NaN;
        String sensorId2 = "";
        String color2 = "#f472b6";
        double zoneWarn = Double.NaN;
        double zoneCrit = Double.NaN;
        DynamicColor dyn = null;
        // Free block rect inside the card content area, fractions 0..1. NaN = auto layout.
        double blockX = Double.NaN, blockY = Double.NaN, blockW = Double.NaN, blockH = Double.NaN;
        JSONObject raw = null;

        boolean hasBlock() {
            return !Double.isNaN(blockX) && !Double.isNaN(blockY) && !Double.isNaN(blockW) && !Double.isNaN(blockH);
        }

        void setBlock(double x, double y, double w, double h) {
            blockX = x; blockY = y; blockW = w; blockH = h;
            clampBlock(this);
        }

        void clearBlock() { blockX = blockY = blockW = blockH = Double.NaN; }

        boolean isWidget() { return "gauge".equals(displayType) || "bar".equals(displayType) || "vbar".equals(displayType); }

        static String normDisplayType(String dt) {
            if ("gauge".equals(dt) || "bar".equals(dt) || "stats".equals(dt) || "clock".equals(dt)
                    || "distribution".equals(dt) || "ranking".equals(dt)
                    || "multiline".equals(dt) || "stacked".equals(dt) || "vbar".equals(dt)) return dt;
            return "chart";
        }
    }

    static final class SensorSpec {
        String id = "";
        String label = "Sensor";
        String sensorId = "";
        String convert = "none";
        String fontSize = "md";
        String chartId = "";
        int decimals = 1;
        boolean sparkline = false;
        double alertThreshold = Double.NaN;
        boolean sensorColorEnabled = false;
        String sensorColorBase = "";
        final List<Thr> sensorColorThresholds = new ArrayList<>();
        // Free block rect inside the card content area, fractions 0..1. NaN = auto layout.
        double blockX = Double.NaN, blockY = Double.NaN, blockW = Double.NaN, blockH = Double.NaN;
        JSONObject raw = null;

        boolean hasBlock() {
            return !Double.isNaN(blockX) && !Double.isNaN(blockY) && !Double.isNaN(blockW) && !Double.isNaN(blockH);
        }

        void setBlock(double x, double y, double w, double h) {
            blockX = x; blockY = y; blockW = w; blockH = h;
            clampBlock(this);
        }

        void clearBlock() { blockX = blockY = blockW = blockH = Double.NaN; }
    }

    static final class Card {
        String id = "";
        String title = "Card";
        String pageId = "";
        String chartLayout = "side";
        int colSpan = 6;
        int rowSpan = 6;
        int sensorColumns = 1;
        // Free pixel rect on the virtual dashboard canvas. NaN = legacy grid placement.
        double x = Double.NaN, y = Double.NaN, w = Double.NaN, h = Double.NaN;
        JSONObject raw = null;
        final List<Chart> charts = new ArrayList<>();
        final List<SensorSpec> sensors = new ArrayList<>();

        boolean hasRect() {
            return !Double.isNaN(x) && !Double.isNaN(y) && !Double.isNaN(w) && !Double.isNaN(h);
        }

        void setRect(double rx, double ry, double rw, double rh) { x = rx; y = ry; w = rw; h = rh; }
        void clearRect() { x = y = w = h = Double.NaN; }

        boolean hasChart(String chartId) {
            for (Chart ch : charts) if (ch.id.equals(chartId)) return true;
            return false;
        }
    }

    static final class Page {
        String id = "";
        String name = "";
        Page(String id, String name) { this.id = id; this.name = name; }
    }

    static final class Profile {
        String id = "";
        String name = "";
        String match = "";
        String defaultPageId = "";
        final List<Page> pages = new ArrayList<>();
        final List<Card> cards = new ArrayList<>();
        final Map<String, String> theme = new HashMap<>();
        String cardStyle = "";
        int cardTransparency = -1;
        String bgStyle = "";
        String fontFamily = "";
        String themePreset = "";
        int settingsFontSize = -1;
        int pageRotateSec = -1;

        boolean hasLook() {
            return !theme.isEmpty() || !cardStyle.isEmpty() || cardTransparency >= 0 || !bgStyle.isEmpty()
                    || !fontFamily.isEmpty() || !themePreset.isEmpty() || settingsFontSize > 0 || pageRotateSec >= 0;
        }
    }

    // Main layout fields
    int width = 1920;
    int height = 1200;
    int refreshMs = 250;
    int chartMaxPoints = 60;
    double chartTension = 0.8;
    String clockTimeFormat = "24";
    String clockDateFormat = "dmy_dot";
    String clockStyle = "classic";
    String weatherStyle = "inline";
    String batteryStyle = "icon";
    String uiLanguage = "auto";
    boolean topBarShowBrand = true;
    String topBarBrandText = "Hardware Monitor";
    boolean topBarBrandAccent = true;
    int topBarBrandSize = 18;
    boolean topBarShowProfile = true;
    String topBarProfilePrefix = "Profile · ";
    boolean topBarShowClock = true;
    int topBarClockScale = 100;
    int topBarWeatherScale = 100;
    int topBarBatteryScale = 100;
    int topBarGap = 16;
    String topBarOrder = "game,weather,battery,clock";
    boolean topBarShowGame = true;
    String topBarGameStyle = "pill";
    int topBarHeight = 68;
    int topBarPadding = 24;
    boolean topBarBackground = true;
    int topBarBackgroundAlpha = 70;
    boolean topBarBorder = true;
    String defaultPageId = "page_main";
    boolean weatherEnabled = true;
    boolean kioskMode = false;
    boolean tabletEditLocked = false;
    int cardTransparency = 0;
    int settingsFontSize = 100;
    int pageRotateSec = 0;
    String cardStyle = "solid";
    String bgStyle = "solid";
    String themePreset = "";
    String fontFamily = "sans-serif";
    boolean batteryEnabled = false;
    boolean screensaverEnabled = true;
    int screensaverDelayMin = 10;
    int activeBrightness = 100;
    int screensaverBrightness = 25;
    boolean pixelShift = true;
    boolean alertSound = true;
    boolean startOnBoot = false;
    boolean brightnessScheduleEnabled = false;
    int brightnessScheduleStart = 22 * 60;
    int brightnessScheduleEnd = 7 * 60;
    int brightnessScheduleBrightness = 20;
    final Map<String, String> theme = new HashMap<>();
    final List<Page> pages = new ArrayList<>();
    final List<Card> cards = new ArrayList<>();
    final List<Profile> profiles = new ArrayList<>();
    final Map<String, Boolean> minmaxToggles = new HashMap<>();
    // Original JSON tree, kept so edits save back without losing unknown fields.
    JSONObject raw = null;
    JSONArray rawArray = null;

    static Layout parse(String text) {
        Layout l = new Layout();
        try {
            String t = text == null ? "" : text.trim();
            if (t.startsWith("\uFEFF")) t = t.substring(1).trim();
            if (t.isEmpty()) return l;
            Object root = new JSONTokener(t).nextValue();
            if (root instanceof JSONArray) {
                l.pages.add(new Page("page_main", "Main"));
                l.defaultPageId = "page_main";
                l.rawArray = (JSONArray) root;
                parseCards(l.cards, l.rawArray, l.width, l.height);
                for (Card c : l.cards) if (c.pageId.isEmpty()) c.pageId = l.defaultPageId;
                return l;
            }
            if (!(root instanceof JSONObject)) return l;
            JSONObject o = (JSONObject) root;
            l.raw = o;
            JSONObject res = o.optJSONObject("resolution");
            if (res != null) {
                l.width = intv(res, "width", l.width);
                l.height = intv(res, "height", l.height);
            }
            l.width = Math.max(640, l.width);
            l.height = Math.max(400, l.height);
            l.refreshMs = Math.max(250, intv(o, "refreshMs", 250));
            l.chartMaxPoints = clamp(intv(o, "chartMaxPoints", 60), 5, 300);
            l.chartTension = clampD(dbl(o, "chartTension", 0.8), 0.0, 1.0);
            l.clockTimeFormat = str(o, "clockTimeFormat", "24");
            l.clockDateFormat = str(o, "clockDateFormat", "dmy_dot");
            l.clockStyle = str(o, "clockStyle", "classic");
            l.weatherStyle = str(o, "weatherStyle", "inline");
            l.batteryStyle = str(o, "batteryStyle", "icon");
            l.uiLanguage = str(o, "uiLanguage", "auto");
            l.topBarShowBrand = boolv(o, "topBarShowBrand", true);
            l.topBarBrandText = str(o, "topBarBrandText", "Hardware Monitor");
            l.topBarBrandAccent = boolv(o, "topBarBrandAccent", true);
            l.topBarBrandSize = clamp(intv(o, "topBarBrandSize", 18), 10, 40);
            l.topBarShowProfile = boolv(o, "topBarShowProfile", true);
            l.topBarProfilePrefix = str(o, "topBarProfilePrefix", "Profile · ");
            l.topBarShowClock = boolv(o, "topBarShowClock", true);
            l.topBarClockScale = clamp(intv(o, "topBarClockScale", 100), 70, 160);
            l.topBarWeatherScale = clamp(intv(o, "topBarWeatherScale", 100), 70, 160);
            l.topBarBatteryScale = clamp(intv(o, "topBarBatteryScale", 100), 70, 160);
            l.topBarGap = clamp(intv(o, "topBarGap", 16), 4, 40);
            l.topBarOrder = normalizeTopBarOrder(str(o, "topBarOrder", "game,weather,battery,clock"));
            l.topBarShowGame = boolv(o, "topBarShowGame", true);
            l.topBarGameStyle = str(o, "topBarGameStyle", "pill");
            l.topBarHeight = clamp(intv(o, "topBarHeight", 68), 48, 110);
            l.topBarPadding = clamp(intv(o, "topBarPadding", 24), 8, 56);
            l.topBarBackground = boolv(o, "topBarBackground", true);
            l.topBarBackgroundAlpha = clamp(intv(o, "topBarBackgroundAlpha", 70), 0, 100);
            l.topBarBorder = boolv(o, "topBarBorder", true);
            if (!l.uiLanguage.equals("auto") && !l.uiLanguage.equals("en") && !l.uiLanguage.equals("fi")) l.uiLanguage = "auto";
            if (!l.topBarGameStyle.equals("pill") && !l.topBarGameStyle.equals("outline") && !l.topBarGameStyle.equals("text")) l.topBarGameStyle = "pill";
            if (l.topBarBrandText == null || l.topBarBrandText.trim().isEmpty()) l.topBarBrandText = "Hardware Monitor";
            if (l.topBarProfilePrefix == null) l.topBarProfilePrefix = "";
            if (!l.clockStyle.equals("classic") && !l.clockStyle.equals("card") && !l.clockStyle.equals("minimal")
                    && !l.clockStyle.equals("bold") && !l.clockStyle.equals("neon") && !l.clockStyle.equals("pill")
                    && !l.clockStyle.equals("badge") && !l.clockStyle.equals("stacked")) l.clockStyle = "classic";
            if (!l.weatherStyle.equals("inline") && !l.weatherStyle.equals("compact") && !l.weatherStyle.equals("card")
                    && !l.weatherStyle.equals("stacked") && !l.weatherStyle.equals("text") && !l.weatherStyle.equals("pill")
                    && !l.weatherStyle.equals("banner") && !l.weatherStyle.equals("minimal")) l.weatherStyle = "inline";
            if (!l.batteryStyle.equals("icon") && !l.batteryStyle.equals("pill") && !l.batteryStyle.equals("bar")
                    && !l.batteryStyle.equals("text") && !l.batteryStyle.equals("segments") && !l.batteryStyle.equals("ring")
                    && !l.batteryStyle.equals("dot") && !l.batteryStyle.equals("stacked")) l.batteryStyle = "icon";
            l.weatherEnabled = boolv(o, "weatherEnabled", true);
            l.kioskMode = boolv(o, "kioskMode", false);
            l.tabletEditLocked = boolv(o, "tabletEditLocked", false);
            l.cardStyle = str(o, "cardStyle", "solid");
            l.bgStyle = str(o, "bgStyle", "solid");
            l.themePreset = str(o, "themePreset", "");
            l.fontFamily = str(o, "fontFamily", "sans-serif");
            l.batteryEnabled = boolv(o, "batteryEnabled", false);
            l.screensaverEnabled = boolv(o, "screensaverEnabled", true);
            l.screensaverDelayMin = clamp(intv(o, "screensaverDelayMin", 10), 1, 120);
            l.activeBrightness = clamp(intv(o, "activeBrightness", 100), 1, 100);
            l.screensaverBrightness = clamp(intv(o, "screensaverBrightness", 25), 1, 100);
            l.pixelShift = boolv(o, "pixelShift", true);
            l.alertSound = boolv(o, "alertSound", true);
            l.startOnBoot = boolv(o, "startOnBoot", false);
            l.brightnessScheduleEnabled = boolv(o, "brightnessScheduleEnabled", false);
            l.brightnessScheduleStart = clamp(intv(o, "brightnessScheduleStart", 22 * 60), 0, 1439);
            l.brightnessScheduleEnd = clamp(intv(o, "brightnessScheduleEnd", 7 * 60), 0, 1439);
            l.brightnessScheduleBrightness = clamp(intv(o, "brightnessScheduleBrightness", 20), 1, 100);
            l.cardTransparency = clamp(intv(o, "cardTransparency", 0), 0, 100);
            l.settingsFontSize = clamp(intv(o, "settingsFontSize", 100), 50, 200);
            l.pageRotateSec = clamp(intv(o, "pageRotateSec", 0), 0, 3600);
            JSONObject th = o.optJSONObject("theme");
            if (th != null) {
                for (String k : THEME_KEYS) if (th.has(k)) l.theme.put(k, th.optString(k, ""));
            }
            JSONArray pages = o.optJSONArray("pages");
            if (pages != null) {
                for (int i = 0; i < pages.length(); i++) {
                    JSONObject po = pages.optJSONObject(i);
                    if (po != null) l.pages.add(new Page(str(po, "id", "page_" + i), str(po, "name", "Page")));
                }
            }
            l.defaultPageId = str(o, "defaultPageId", "");
            if (l.pages.isEmpty()) {
                l.pages.add(new Page("page_main", "Main"));
                l.defaultPageId = "page_main";
            }
            if (l.defaultPageId.isEmpty()) l.defaultPageId = l.pages.get(0).id;
            JSONArray cfg = o.optJSONArray("config");
            if (cfg == null) cfg = o.optJSONArray("cards");
            if (cfg != null) parseCards(l.cards, cfg, l.width, l.height);
            for (Card c : l.cards) if (!hasPage(l.pages, c.pageId)) c.pageId = l.defaultPageId;

            JSONObject mm = o.optJSONObject("minmaxToggles");
            if (mm != null) {
                Iterator<String> it = mm.keys();
                while (it.hasNext()) {
                    String k = it.next();
                    l.minmaxToggles.put(k, mm.optBoolean(k, false));
                }
            }
            JSONArray profs = o.optJSONArray("profiles");
            if (profs != null) {
                for (int i = 0; i < profs.length(); i++) {
                    JSONObject po = profs.optJSONObject(i);
                    if (po == null) continue;
                    Profile p = new Profile();
                    p.id = str(po, "id", "");
                    p.name = str(po, "name", "");
                    p.match = str(po, "match", "").trim();
                    p.cardStyle = str(po, "cardStyle", "");
                    if (po.has("cardTransparency")) p.cardTransparency = clamp(intv(po, "cardTransparency", -1), -1, 100);
                    p.bgStyle = str(po, "bgStyle", "");
                    p.fontFamily = str(po, "fontFamily", "");
                    p.themePreset = str(po, "themePreset", "");
                    if (po.has("settingsFontSize")) p.settingsFontSize = clamp(intv(po, "settingsFontSize", 100), 50, 200);
                    if (po.has("pageRotateSec")) p.pageRotateSec = clamp(intv(po, "pageRotateSec", 0), 0, 3600);
                    JSONObject pth = po.optJSONObject("theme");
                    if (pth != null) {
                        for (String k : THEME_KEYS) if (pth.has(k)) p.theme.put(k, pth.optString(k, ""));
                    }
                    JSONArray pp = po.optJSONArray("pages");
                    if (pp != null) {
                        for (int j = 0; j < pp.length(); j++) {
                            JSONObject pgo = pp.optJSONObject(j);
                            if (pgo != null) p.pages.add(new Page(str(pgo, "id", "page_" + j), str(pgo, "name", "Page")));
                        }
                    }
                    if (p.pages.isEmpty()) p.pages.addAll(l.pages);
                    JSONArray pc = po.optJSONArray("cards");
                    if (pc != null) parseCards(p.cards, pc, l.width, l.height);
                    p.defaultPageId = str(po, "defaultPageId", "");
                    if (p.defaultPageId.isEmpty() || !hasPage(p.pages, p.defaultPageId)) p.defaultPageId = p.pages.get(0).id;
                    for (Card c : p.cards) if (!hasPage(p.pages, c.pageId)) c.pageId = p.defaultPageId;
                    l.profiles.add(p);
                }
            }
        } catch (Exception ignored) {
            // Keep whatever could be parsed; defaults stay valid.
        }
        return l;
    }

    static boolean hasPage(List<Page> pages, String id) {
        for (Page p : pages) if (p.id.equals(id)) return true;
        return false;
    }

    static String normProcess(String name) {
        String s = name == null ? "" : name.trim();
        if (s.startsWith("\"") && s.endsWith("\"") && s.length() > 1) s = s.substring(1, s.length() - 1);
        int idx = Math.max(s.lastIndexOf('\\'), s.lastIndexOf('/'));
        if (idx >= 0) s = s.substring(idx + 1);
        if (s.toLowerCase(Locale.ROOT).endsWith(".exe")) s = s.substring(0, s.length() - 4);
        return s.trim().toLowerCase(Locale.ROOT);
    }

    Profile matchProfile(String game) {
        if (game == null || game.trim().isEmpty()) return null;
        String raw = game.trim().toLowerCase(Locale.ROOT);
        String g = normProcess(game);
        for (Profile p : profiles) {
            if (p.match.isEmpty()) continue;
            for (String token : p.match.split("[,;\\n]")) {
                String tok = token.trim();
                if (tok.length() < 2) continue;
                String tl = tok.toLowerCase(Locale.ROOT);
                boolean looksExe = tl.endsWith(".exe") || tl.contains("\\") || tl.contains("/") || !tl.contains(" ");
                if (looksExe) {
                    if (!g.isEmpty() && normProcess(tok).equals(g)) return p;
                } else if (raw.contains(tl)) {
                    return p;
                }
            }
        }
        return null;
    }

    List<Card> cardsFor(Profile profile) {
        return profile != null && !profile.cards.isEmpty() ? profile.cards : cards;
    }

    List<Page> pagesFor(Profile profile) {
        return profile != null && !profile.pages.isEmpty() ? profile.pages : pages;
    }

    String defaultPageFor(Profile profile) {
        return profile != null && !profile.defaultPageId.isEmpty() ? profile.defaultPageId : defaultPageId;
    }

    int effectiveTransparency(Profile profile) {
        return profile != null && profile.cardTransparency >= 0 ? profile.cardTransparency : cardTransparency;
    }

    String effectiveCardStyle(Profile profile) {
        return profile != null && !profile.cardStyle.isEmpty() ? profile.cardStyle : cardStyle;
    }

    String effectiveBgStyle(Profile profile) {
        return profile != null && !profile.bgStyle.isEmpty() ? profile.bgStyle : bgStyle;
    }

    String effectiveFontFamily(Profile profile) {
        String f = profile != null && !profile.fontFamily.isEmpty() ? profile.fontFamily : fontFamily;
        f = f == null ? "" : f.trim();
        return f.isEmpty() ? "sans-serif" : f;
    }

    int effectiveSettingsFontSize(Profile profile) {
        return profile != null && profile.settingsFontSize > 0 ? profile.settingsFontSize : settingsFontSize;
    }

    int effectivePageRotateSec(Profile profile) {
        return profile != null && profile.pageRotateSec >= 0 ? profile.pageRotateSec : pageRotateSec;
    }

    String themeColor(Profile profile, String key, String fallback) {
        String v = null;
        if (profile != null && profile.theme.containsKey(key)) v = profile.theme.get(key);
        if (v == null || v.isEmpty()) v = theme.get(key);
        if (v == null || v.isEmpty()) v = fallback;
        return v;
    }

    boolean hasMinMax(SensorSpec s) {
        Boolean b = minmaxToggles.get(s.id);
        return b != null && b;
    }

    static String topProcessKind(Chart ch) {
        String v = ch == null || ch.topProcesses == null ? "" : ch.topProcesses.trim().toLowerCase(Locale.ROOT);
        if (v.equals("none") || v.equals("off")) return "";
        if (v.equals("cpu") || v.equals("gpu") || v.equals("vram")) return v;
        if (v.equals("ram") || v.equals("memory") || v.equals("mem")) return "ram";
        String t = ((ch == null ? "" : ch.title) + " " + (ch == null ? "" : ch.sensorId)).toLowerCase(Locale.ROOT);
        boolean usage = t.contains("usage") || t.contains("load") || t.contains("utilization") || t.contains("util");
        if (!usage) return "";
        if (t.contains("vram")) return "vram";
        if (t.contains("gpu") && (t.contains("memory") || t.contains("mem"))) return "vram";
        if (t.contains("gpu")) return "gpu";
        if (t.contains("ram") || t.contains("memory")) return "ram";
        if (t.contains("cpu")) return "cpu";
        return "";
    }

    // ── JSON helpers ────────────────────────────────────────────────────────

    private static void parseCards(List<Card> out, JSONArray arr, int lw, int lh) {
        for (int i = 0; i < arr.length(); i++) {
            JSONObject o = arr.optJSONObject(i);
            if (o == null) continue;
            Card c = new Card();
            c.raw = o;
            c.id = str(o, "id", "card_" + i);
            c.title = str(o, "title", "Card");
            c.pageId = str(o, "pageId", "");
            c.colSpan = Math.max(1, intv(o, "colSpan", 6));
            c.rowSpan = Math.max(1, intv(o, "rowSpan", 6));
            c.sensorColumns = clamp(intv(o, "sensorColumns", 1), 1, 4);
            c.chartLayout = "stacked".equals(str(o, "chartLayout", "side")) ? "stacked" : "side";
            c.x = dblOpt(o, "x");
            c.y = dblOpt(o, "y");
            c.w = dblOpt(o, "w");
            c.h = dblOpt(o, "h");
            if (c.hasRect()) clampCard(c, lw, lh); else c.clearRect();
            JSONArray charts = o.optJSONArray("charts");
            if (charts != null) {
                for (int j = 0; j < charts.length(); j++) {
                    JSONObject co = charts.optJSONObject(j);
                    if (co != null) c.charts.add(parseChart(co, j));
                }
            }
            JSONArray sensors = o.optJSONArray("sensors");
            if (sensors != null) {
                for (int j = 0; j < sensors.length(); j++) {
                    JSONObject so = sensors.optJSONObject(j);
                    if (so != null) c.sensors.add(parseSensor(so, j));
                }
            }
            out.add(c);
        }
    }

    private static Chart parseChart(JSONObject o, int idx) {
        Chart c = new Chart();
        c.raw = o;
        c.id = str(o, "id", "c_" + idx);
        c.title = str(o, "title", "Chart");
        c.sensorId = str(o, "sensorId", "");
        c.color = str(o, "color", "#38bdf8");
        c.fontSize = str(o, "fontSize", "md");
        c.decimals = clamp(intv(o, "decimals", 1), 0, 4);
        c.convert = str(o, "convert", "none");
        c.fill = boolv(o, "fill", true);
        c.lineWidth = clamp(intv(o, "lineWidth", 2), 1, 8);
        String dt = str(o, "displayType", "chart");
        c.displayType = Chart.normDisplayType(dt);
        c.topProcesses = str(o, "topProcesses", "");
        c.topProcessFontSize = clamp(intv(o, "topProcessFontSize", 100), 50, 200);
        c.rangeMin = dblOpt(o, "rangeMin");
        c.rangeMax = dblOpt(o, "rangeMax");
        c.sensorId2 = str(o, "sensorId2", "");
        c.color2 = str(o, "color2", "#f472b6");
        c.zoneWarn = dblOpt(o, "zoneWarn");
        c.zoneCrit = dblOpt(o, "zoneCrit");
        c.historyMinutes = normalizeHistoryMinutes(intv(o, "historyMinutes", 0));
        c.blockX = dblOpt(o, "x");
        c.blockY = dblOpt(o, "y");
        c.blockW = dblOpt(o, "w");
        c.blockH = dblOpt(o, "h");
        if (c.hasBlock()) clampBlock(c); else c.clearBlock();
        JSONObject dc = o.optJSONObject("dynamicColor");
        if (dc != null) {
            DynamicColor d = new DynamicColor();
            d.enabled = boolv(dc, "enabled", false);
            d.baseColor = str(dc, "baseColor", c.color);
            d.colorSensorId = str(dc, "colorSensorId", "");
            d.colorSensorSource = "lhm".equals(str(dc, "colorSensorSource", "hwinfo")) ? "lhm" : "hwinfo";
            d.colorSensorConvert = str(dc, "colorSensorConvert", "none");
            d.thresholds.addAll(parseThresholds(dc.optJSONArray("thresholds")));
            c.dyn = d;
        }
        return c;
    }

    private static SensorSpec parseSensor(JSONObject o, int idx) {
        SensorSpec s = new SensorSpec();
        s.raw = o;
        String rawId = str(o, "id", "s_" + idx);
        String sid = str(o, "sensorId", "");
        if (sid.isEmpty() && (rawId.startsWith("remotehw_") || rawId.startsWith("lhm_"))) {
            sid = rawId;
            rawId = "s_" + idx;
        }
        s.id = rawId;
        s.sensorId = sid;
        s.label = str(o, "label", "Sensor");
        s.convert = str(o, "convert", "none");
        s.fontSize = str(o, "fontSize", "md");
        s.decimals = clamp(intv(o, "decimals", 1), 0, 4);
        s.chartId = str(o, "chartId", "");
        s.sparkline = boolv(o, "sparkline", false);
        s.alertThreshold = dblOpt(o, "alertThreshold");
        if (Double.isNaN(s.alertThreshold)) s.alertThreshold = dblOpt(o, "alertAbove");
        JSONObject sc = o.optJSONObject("sensorColor");
        if (sc != null) {
            s.sensorColorEnabled = boolv(sc, "enabled", false);
            s.sensorColorBase = str(sc, "baseColor", "#ffffff");
            s.sensorColorThresholds.addAll(parseThresholds(sc.optJSONArray("thresholds")));
        }
        s.blockX = dblOpt(o, "x");
        s.blockY = dblOpt(o, "y");
        s.blockW = dblOpt(o, "w");
        s.blockH = dblOpt(o, "h");
        if (s.hasBlock()) clampBlock(s); else s.clearBlock();
        return s;
    }

    private static List<Thr> parseThresholds(JSONArray arr) {
        List<Thr> list = new ArrayList<>();
        if (arr == null) return list;
        for (int i = 0; i < arr.length(); i++) {
            JSONObject o = arr.optJSONObject(i);
            if (o == null) continue;
            list.add(new Thr(dbl(o, "value", 0.0), color(str(o, "color", "#f59e0b"), 0xFFF59E0B)));
        }
        return list;
    }

    static String str(JSONObject o, String k, String def) {
        if (o == null || !o.has(k) || o.isNull(k)) return def;
        Object v = o.opt(k);
        if (v instanceof String) return (String) v;
        return def;
    }

    private static long roundAway(double d) {
        return (long) (d >= 0 ? Math.floor(d + 0.5) : Math.ceil(d - 0.5));
    }

    static int intv(JSONObject o, String k, int def) {
        if (o == null || !o.has(k) || o.isNull(k)) return def;
        Object v = o.opt(k);
        if (v instanceof Number) {
            double d = ((Number) v).doubleValue();
            if (Double.isNaN(d) || Double.isInfinite(d)) return def;
            long r = roundAway(d);
            if (r > Integer.MAX_VALUE) return Integer.MAX_VALUE;
            if (r < Integer.MIN_VALUE) return Integer.MIN_VALUE;
            return (int) r;
        }
        if (v instanceof String) {
            try { return (int) roundAway(Double.parseDouble(((String) v).trim().replace(',', '.'))); } catch (Exception ignored) { }
        }
        return def;
    }

    static double dbl(JSONObject o, String k, double def) {
        double v = dblOpt(o, k);
        return Double.isNaN(v) ? def : v;
    }

    static double dblOpt(JSONObject o, String k) {
        if (o == null || !o.has(k) || o.isNull(k)) return Double.NaN;
        Object v = o.opt(k);
        if (v instanceof Number) return ((Number) v).doubleValue();
        if (v instanceof String) {
            try { return Double.parseDouble(((String) v).trim().replace(',', '.')); } catch (Exception ignored) { }
        }
        return Double.NaN;
    }

    static boolean boolv(JSONObject o, String k, boolean def) {
        if (o == null || !o.has(k) || o.isNull(k)) return def;
        Object v = o.opt(k);
        if (v instanceof Boolean) return (Boolean) v;
        if (v instanceof Number) return ((Number) v).doubleValue() != 0;
        if (v instanceof String) return "true".equalsIgnoreCase(((String) v).trim());
        return def;
    }

    static int clamp(int v, int lo, int hi) { return Math.max(lo, Math.min(hi, v)); }

    static double clampD(double v, double lo, double hi) {
        if (Double.isNaN(v)) return lo;
        return Math.max(lo, Math.min(hi, v));
    }

    // ── Free layout blocks (card pixels, chart/sensor fractions) ────────────

    void clampAllBlocks(Card card) {
        if (card == null) return;
        for (Chart c : card.charts) clampBlock(c);
        for (SensorSpec s : card.sensors) clampBlock(s);
    }

    static void clampBlock(Chart c) {
        if (c == null) return;
        if (!c.hasBlock()) { c.clearBlock(); return; }
        double[] v = clampBlockVals(c.blockX, c.blockY, c.blockW, c.blockH);
        c.blockX = v[0]; c.blockY = v[1]; c.blockW = v[2]; c.blockH = v[3];
    }

    static void clampBlock(SensorSpec s) {
        if (s == null) return;
        if (!s.hasBlock()) { s.clearBlock(); return; }
        double[] v = clampBlockVals(s.blockX, s.blockY, s.blockW, s.blockH);
        s.blockX = v[0]; s.blockY = v[1]; s.blockW = v[2]; s.blockH = v[3];
    }

    static double[] clampBlockVals(double x, double y, double w, double h) {
        if (Double.isNaN(x) || Double.isNaN(y) || Double.isNaN(w) || Double.isNaN(h)) {
            return new double[]{Double.NaN, Double.NaN, Double.NaN, Double.NaN};
        }
        final double min = 0.06;
        w = round(Math.max(min, Math.min(1.0, w)), 10000.0);
        h = round(Math.max(min, Math.min(1.0, h)), 10000.0);
        x = round(Math.max(0.0, Math.min(1.0 - w, x)), 10000.0);
        y = round(Math.max(0.0, Math.min(1.0 - h, y)), 10000.0);
        x = Math.max(0.0, Math.min(1.0 - w, x));
        y = Math.max(0.0, Math.min(1.0 - h, y));
        return new double[]{x, y, w, h};
    }

    static void clampCard(Card c, double lw, double lh) {
        if (c == null || !c.hasRect()) { if (c != null) c.clearRect(); return; }
        double maxW = Math.max(640.0, lw), maxH = Math.max(400.0, lh);
        c.w = round(Math.max(160.0, Math.min(maxW, c.w)), 10.0);
        c.h = round(Math.max(100.0, Math.min(maxH, c.h)), 10.0);
        c.x = round(Math.max(0.0, Math.min(maxW - c.w, c.x)), 10.0);
        c.y = round(Math.max(0.0, Math.min(maxH - c.h, c.y)), 10.0);
        c.x = Math.max(0.0, Math.min(maxW - c.w, c.x));
        c.y = Math.max(0.0, Math.min(maxH - c.h, c.y));
    }

    static int normalizeHistoryMinutes(int m) {
        if (m <= 0) return 0;
        int best = 0, bestDiff = Integer.MAX_VALUE;
        for (int v : new int[]{1, 5, 15, 60, 180, 360, 1440}) {
            int d = Math.abs(v - m);
            if (d < bestDiff) { bestDiff = d; best = v; }
        }
        return best;
    }

    private static int idSeq = 0;

    static String newId(String prefix) {
        idSeq = (idSeq + 1) & 0xFFFF;
        return prefix + Long.toString(System.currentTimeMillis(), 36) + Integer.toString(idSeq, 36);
    }

    static void copyChartFields(Chart dst, Chart src) {
        dst.title = src.title; dst.sensorId = src.sensorId; dst.convert = src.convert; dst.color = src.color;
        dst.fontSize = src.fontSize; dst.displayType = src.displayType; dst.topProcesses = src.topProcesses;
        dst.topProcessFontSize = src.topProcessFontSize; dst.decimals = src.decimals; dst.lineWidth = src.lineWidth;
        dst.historyMinutes = src.historyMinutes; dst.fill = src.fill; dst.rangeMin = src.rangeMin; dst.rangeMax = src.rangeMax;
        dst.sensorId2 = src.sensorId2; dst.color2 = src.color2; dst.zoneWarn = src.zoneWarn; dst.zoneCrit = src.zoneCrit;
        dst.blockX = src.blockX; dst.blockY = src.blockY; dst.blockW = src.blockW; dst.blockH = src.blockH;
        if (src.dyn != null) {
            DynamicColor d = new DynamicColor();
            d.enabled = src.dyn.enabled; d.baseColor = src.dyn.baseColor; d.colorSensorId = src.dyn.colorSensorId;
            d.colorSensorSource = src.dyn.colorSensorSource;
            d.colorSensorConvert = src.dyn.colorSensorConvert;
            for (Thr t : src.dyn.thresholds) d.thresholds.add(new Thr(t.value, t.color));
            dst.dyn = d;
        } else {
            dst.dyn = null;
        }
    }

    static void copySensorFields(SensorSpec dst, SensorSpec src) {
        dst.label = src.label; dst.sensorId = src.sensorId; dst.convert = src.convert; dst.fontSize = src.fontSize;
        dst.chartId = src.chartId; dst.decimals = src.decimals; dst.sparkline = src.sparkline;
        dst.alertThreshold = src.alertThreshold; dst.sensorColorEnabled = src.sensorColorEnabled;
        dst.sensorColorBase = src.sensorColorBase;
        dst.sensorColorThresholds.clear();
        for (Thr t : src.sensorColorThresholds) dst.sensorColorThresholds.add(new Thr(t.value, t.color));
        dst.blockX = src.blockX; dst.blockY = src.blockY; dst.blockW = src.blockW; dst.blockH = src.blockH;
    }

    SensorSpec addSensor(Card card) {
        SensorSpec s = new SensorSpec();
        s.id = newId("s_");
        s.label = "Sensor";
        s.sensorId = "";
        s.fontSize = "md";
        s.decimals = 1;
        s.convert = "none";
        s.chartId = "";
        s.sensorColorBase = "#ffffff";
        minmaxToggles.put(s.id, false);
        card.sensors.add(s);
        return s;
    }

    Chart addChart(Card card) {
        Chart c = new Chart();
        c.id = newId("c_");
        c.title = "Chart";
        card.charts.add(c);
        return c;
    }

    SensorSpec duplicateSensor(Card card, SensorSpec src) {
        SensorSpec n = new SensorSpec();
        copySensorFields(n, src);
        n.id = newId("s_");
        n.label = (src.label == null || src.label.isEmpty() ? "Sensor" : src.label) + " copy";
        if (n.hasBlock()) n.setBlock(n.blockX + 0.03, n.blockY + 0.03, n.blockW, n.blockH);
        n.raw = null;
        if (src.raw != null) {
            try {
                n.raw = new JSONObject(src.raw.toString());
                n.raw.put("id", n.id);
            } catch (Exception ignored) { n.raw = null; }
        }
        int idx = card.sensors.indexOf(src);
        card.sensors.add(idx >= 0 ? idx + 1 : card.sensors.size(), n);
        return n;
    }

    void removeSensor(Card card, SensorSpec s) {
        card.sensors.remove(s);
    }

    Chart duplicateChart(Card card, Chart src) {
        Chart n = new Chart();
        copyChartFields(n, src);
        n.id = newId("c_");
        n.title = (src.title == null || src.title.isEmpty() ? "Chart" : src.title) + " copy";
        if (n.hasBlock()) n.setBlock(n.blockX + 0.03, n.blockY + 0.03, n.blockW, n.blockH);
        n.raw = null;
        if (src.raw != null) {
            try {
                n.raw = new JSONObject(src.raw.toString());
                n.raw.put("id", n.id);
            } catch (Exception ignored) { n.raw = null; }
        }
        int idx = card.charts.indexOf(src);
        card.charts.add(idx >= 0 ? idx + 1 : card.charts.size(), n);
        return n;
    }

    void removeChart(Card card, Chart src) {
        card.charts.remove(src);
        if (src != null && src.id != null) {
            for (SensorSpec s : card.sensors) if (src.id.equals(s.chartId)) s.chartId = "";
        }
    }

    // ── Raw JSON save (patch the parsed tree so unknown fields survive) ─────

    private static double round(double v, double scale) {
        if (Double.isNaN(v) || Double.isInfinite(v)) return 0.0;
        return Math.round(v * scale) / scale;
    }

    private static void putBlock(JSONObject o, double x, double y, double w, double h, boolean has) throws Exception {
        if (has) {
            o.put("x", round(x, 10000.0));
            o.put("y", round(y, 10000.0));
            o.put("w", round(w, 10000.0));
            o.put("h", round(h, 10000.0));
        } else {
            o.remove("x"); o.remove("y"); o.remove("w"); o.remove("h");
        }
    }

    private static JSONArray thresholdsJson(List<Thr> list) throws Exception {
        JSONArray arr = new JSONArray();
        if (list != null) {
            for (Thr t : list) {
                JSONObject o = new JSONObject();
                o.put("value", Double.isNaN(t.value) || Double.isInfinite(t.value) ? 0.0 : t.value);
                o.put("color", String.format(Locale.US, "#%06x", t.color & 0xFFFFFF));
                arr.put(o);
            }
        }
        return arr;
    }

    private static void syncChartRaw(Chart ch, JSONObject o) throws Exception {
        o.put("id", ch.id == null ? "" : ch.id);
        o.put("title", ch.title == null || ch.title.isEmpty() ? "Chart" : ch.title);
        o.put("sensorId", ch.sensorId == null ? "" : ch.sensorId);
        o.put("source", "lhm".equals(str(o, "source", "hwinfo")) ? "lhm" : "hwinfo");
        o.put("color", ch.color == null ? "" : ch.color);
        o.put("fontSize", ch.fontSize == null ? "md" : ch.fontSize);
        o.put("decimals", clamp(ch.decimals, 0, 4));
        o.put("convert", ch.convert == null ? "none" : ch.convert);
        o.put("fill", ch.fill);
        o.put("lineWidth", clamp(ch.lineWidth, 1, 8));
        String dt = Chart.normDisplayType(ch.displayType);
        if ("chart".equals(dt)) o.remove("displayType"); else o.put("displayType", dt);
        if (ch.topProcesses != null && !ch.topProcesses.isEmpty()) o.put("topProcesses", ch.topProcesses); else o.remove("topProcesses");
        if (ch.topProcessFontSize != 100) o.put("topProcessFontSize", clamp(ch.topProcessFontSize, 50, 200)); else o.remove("topProcessFontSize");
        if (!Double.isNaN(ch.rangeMin) && !Double.isInfinite(ch.rangeMin)) o.put("rangeMin", ch.rangeMin); else o.remove("rangeMin");
        if (!Double.isNaN(ch.rangeMax) && !Double.isInfinite(ch.rangeMax)) o.put("rangeMax", ch.rangeMax); else o.remove("rangeMax");
        if (ch.sensorId2 != null && !ch.sensorId2.isEmpty()) {
            o.put("sensorId2", ch.sensorId2);
            o.put("color2", ch.color2 == null || ch.color2.isEmpty() ? "#f472b6" : ch.color2);
        } else {
            o.remove("sensorId2"); o.remove("color2");
        }
        if (!Double.isNaN(ch.zoneWarn) && !Double.isInfinite(ch.zoneWarn)) o.put("zoneWarn", ch.zoneWarn); else o.remove("zoneWarn");
        if (!Double.isNaN(ch.zoneCrit) && !Double.isInfinite(ch.zoneCrit)) o.put("zoneCrit", ch.zoneCrit); else o.remove("zoneCrit");
        ch.historyMinutes = normalizeHistoryMinutes(ch.historyMinutes);
        if (ch.historyMinutes > 0) o.put("historyMinutes", ch.historyMinutes); else o.remove("historyMinutes");
        putBlock(o, ch.blockX, ch.blockY, ch.blockW, ch.blockH, ch.hasBlock());
        if (ch.dyn != null) {
            JSONObject d = new JSONObject();
            d.put("enabled", ch.dyn.enabled);
            d.put("baseColor", ch.dyn.baseColor == null || ch.dyn.baseColor.isEmpty() ? (ch.color == null ? "" : ch.color) : ch.dyn.baseColor);
            d.put("thresholds", thresholdsJson(ch.dyn.thresholds));
            d.put("colorSensorId", ch.dyn.colorSensorId == null ? "" : ch.dyn.colorSensorId);
            d.put("colorSensorSource", "lhm".equals(ch.dyn.colorSensorSource) ? "lhm" : "hwinfo");
            d.put("colorSensorConvert", ch.dyn.colorSensorConvert == null ? "none" : ch.dyn.colorSensorConvert);
            o.put("dynamicColor", d);
        } else {
            o.remove("dynamicColor");
        }
    }

    private static void syncSensorRaw(SensorSpec s, JSONObject o) throws Exception {
        o.put("id", s.id == null ? "" : s.id);
        o.put("label", s.label == null || s.label.isEmpty() ? "Sensor" : s.label);
        o.put("sensorId", s.sensorId == null ? "" : s.sensorId);
        o.put("source", "lhm".equals(str(o, "source", "hwinfo")) ? "lhm" : "hwinfo");
        o.put("fontSize", s.fontSize == null ? "md" : s.fontSize);
        o.put("decimals", clamp(s.decimals, 0, 4));
        o.put("convert", s.convert == null ? "none" : s.convert);
        o.put("chartId", s.chartId == null ? "" : s.chartId);
        if (!Double.isNaN(s.alertThreshold) && !Double.isInfinite(s.alertThreshold)) o.put("alertThreshold", s.alertThreshold); else o.remove("alertThreshold");
        o.remove("alertAbove");
        if (s.sparkline) o.put("sparkline", true); else o.remove("sparkline");
        boolean hasColor = s.sensorColorEnabled || (s.sensorColorBase != null && !s.sensorColorBase.isEmpty()) || !s.sensorColorThresholds.isEmpty();
        if (hasColor) {
            JSONObject c = new JSONObject();
            c.put("enabled", s.sensorColorEnabled);
            c.put("baseColor", s.sensorColorBase == null ? "" : s.sensorColorBase);
            c.put("thresholds", thresholdsJson(s.sensorColorThresholds));
            o.put("sensorColor", c);
        } else {
            o.remove("sensorColor");
        }
        putBlock(o, s.blockX, s.blockY, s.blockW, s.blockH, s.hasBlock());
    }

    private void syncCardRaw(Card c) {
        if (c == null) return;
        clampCard(c, width, height);
        JSONObject o = c.raw;
        if (o == null) return;
        try {
            o.put("id", c.id == null ? "" : c.id);
            o.put("title", c.title == null || c.title.isEmpty() ? "Card" : c.title);
            if (c.hasRect()) {
                o.put("x", round(c.x, 10.0));
                o.put("y", round(c.y, 10.0));
                o.put("w", round(c.w, 10.0));
                o.put("h", round(c.h, 10.0));
            } else {
                o.remove("x"); o.remove("y"); o.remove("w"); o.remove("h");
            }
            o.put("colSpan", Math.max(1, c.colSpan));
            o.put("rowSpan", Math.max(1, c.rowSpan));
            o.put("sensorColumns", clamp(c.sensorColumns, 1, 4));
            o.put("chartLayout", "stacked".equals(c.chartLayout) ? "stacked" : "side");
            if (c.pageId != null && !c.pageId.isEmpty()) o.put("pageId", c.pageId); else o.remove("pageId");
            JSONArray charts = new JSONArray();
            for (Chart ch : c.charts) {
                JSONObject co = ch.raw != null ? ch.raw : new JSONObject();
                ch.raw = co;
                syncChartRaw(ch, co);
                charts.put(co);
            }
            o.put("charts", charts);
            JSONArray sensors = new JSONArray();
            for (SensorSpec s : c.sensors) {
                JSONObject so = s.raw != null ? s.raw : new JSONObject();
                s.raw = so;
                syncSensorRaw(s, so);
                sensors.put(so);
            }
            o.put("sensors", sensors);
        } catch (Exception ignored) { }
    }

    void syncRaw() {
        try {
            for (Card c : cards) syncCardRaw(c);
            for (Profile p : profiles) for (Card c : p.cards) syncCardRaw(c);
            if (raw != null) {
                JSONObject mm = new JSONObject();
                for (Map.Entry<String, Boolean> e : minmaxToggles.entrySet()) {
                    mm.put(e.getKey(), e.getValue() != null && e.getValue());
                }
                raw.put("minmaxToggles", mm);
                raw.put("refreshMs", refreshMs);
                raw.put("chartMaxPoints", chartMaxPoints);
                raw.put("chartTension", chartTension);
            }
        } catch (Exception ignored) { }
    }

    String toJsonText() {
        syncRaw();
        try {
            if (raw != null) return raw.toString(2);
            if (rawArray != null) return rawArray.toString(2);
        } catch (Exception ignored) { }
        return "";
    }

    // ── Colors ──────────────────────────────────────────────────────────────

    static int color(String hex, int def) {
        if (hex == null) return def;
        String s = hex.trim();
        if (s.startsWith("#")) s = s.substring(1);
        try {
            if (s.length() == 3) {
                int r = Integer.parseInt(s.substring(0, 1), 16);
                int g = Integer.parseInt(s.substring(1, 2), 16);
                int b = Integer.parseInt(s.substring(2, 3), 16);
                return 0xFF000000 | (r * 17 << 16) | (g * 17 << 8) | (b * 17);
            }
            if (s.length() == 6) return 0xFF000000 | Integer.parseInt(s, 16);
            if (s.length() == 8) return (int) Long.parseLong(s, 16);
        } catch (Exception ignored) { }
        return def;
    }

    static int withAlpha(int c, double a) {
        int al = (int) Math.round(Math.max(0.0, Math.min(1.0, a)) * 255.0);
        return (c & 0x00FFFFFF) | (al << 24);
    }

    static int alpha(int c, double a) {
        double base = ((c >>> 24) & 0xFF) / 255.0;
        return withAlpha(c, base * Math.max(0.0, Math.min(1.0, a)));
    }

    static int mix(int a, int b, double t) {
        double k = Math.max(0.0, Math.min(1.0, t));
        int aa = (a >>> 24) & 0xFF, ar = (a >> 16) & 0xFF, ag = (a >> 8) & 0xFF, ab = a & 0xFF;
        int ba = (b >>> 24) & 0xFF, br = (b >> 16) & 0xFF, bg = (b >> 8) & 0xFF, bb = b & 0xFF;
        int ra = (int) Math.round(aa + (ba - aa) * k);
        int rr = (int) Math.round(ar + (br - ar) * k);
        int rg = (int) Math.round(ag + (bg - ag) * k);
        int rb = (int) Math.round(ab + (bb - ab) * k);
        return (ra << 24) | (rr << 16) | (rg << 8) | rb;
    }

    static double luminance(int c) {
        double r = ((c >> 16) & 0xFF) / 255.0;
        double g = ((c >> 8) & 0xFF) / 255.0;
        double b = (c & 0xFF) / 255.0;
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    static int readable(int c) { return c; }

    // ── Sensor math / formatting ────────────────────────────────────────────

    static String fmtNum(double v, int decimals) {
        if (Double.isNaN(v) || Double.isInfinite(v)) return "--";
        int d = Math.max(0, Math.min(6, decimals));
        return String.format(Locale.US, "%." + d + "f", v);
    }

    private static Double rateToBps(double num, String ul) {
        if (ul.isEmpty()) return null;
        if (ul.contains("tib/s") || ul.contains("tb/s")) return num * 1024.0 * 1024.0 * 1024.0 * 1024.0;
        if (ul.contains("gib/s") || ul.contains("gb/s")) return num * 1024.0 * 1024.0 * 1024.0;
        if (ul.contains("mib/s") || ul.contains("mb/s")) return num * 1024.0 * 1024.0;
        if (ul.contains("kib/s") || ul.contains("kb/s")) return num * 1024.0;
        if (ul.contains("/s")) return num;
        return null;
    }

    private static String formatRate(double bps, int decimals) {
        double a = Math.abs(bps);
        final double K = 1024.0, M = K * K, G = M * K, T = G * K;
        if (a >= T) return fmtNum(bps / T, decimals) + " TB/s";
        if (a >= G) return fmtNum(bps / G, decimals) + " GB/s";
        if (a >= M) return fmtNum(bps / M, decimals) + " MB/s";
        if (a >= K) return fmtNum(bps / K, decimals) + " KB/s";
        return fmtNum(bps, decimals) + " B/s";
    }

    private static String plain(double num, String unit, int decimals) {
        String u = unit == null ? "" : unit;
        String n = fmtNum(num, decimals);
        return u.isEmpty() ? n : (n + " " + u);
    }

    static String formatValue(double num, String unit, String convert, int decimals) {
        String u = unit == null ? "" : unit;
        String ul = u.toLowerCase(Locale.ROOT);
        String c = (convert == null || convert.isEmpty()) ? "none" : convert;
        switch (c) {
            case "none":
                return plain(num, u, decimals);
            case "mhz_to_ghz": {
                double ghz = ul.contains("ghz") ? num : ul.contains("mhz") ? num / 1000.0 : num > 1000.0 ? num / 1000.0 : num;
                return fmtNum(ghz, decimals) + " GHz";
            }
            case "ghz_to_mhz": {
                double mhz = ul.contains("mhz") ? num : ul.contains("ghz") ? num * 1000.0 : num < 100.0 ? num * 1000.0 : num;
                return fmtNum(mhz, 0) + " MHz";
            }
            case "c_to_f": return fmtNum(num * 9.0 / 5.0 + 32.0, decimals) + " °F";
            case "f_to_c": return fmtNum((num - 32.0) * 5.0 / 9.0, decimals) + " °C";
            case "auto_speed": {
                Double bps = rateToBps(num, ul);
                return bps != null ? formatRate(bps, decimals) : plain(num, u, decimals);
            }
            case "bytes_to_mb": return fmtNum(num / (1024.0 * 1024.0), decimals) + " MB";
            case "bytes_to_gb":
            case "mb_to_gb": {
                double v = ("mb_to_gb".equals(c) || ul.contains("mb")) ? num / 1024.0 : num / (1024.0 * 1024.0 * 1024.0);
                return fmtNum(v, decimals) + " GB";
            }
            case "rpm": return fmtNum(num, 0) + " RPM";
            case "percent": return fmtNum(num, decimals) + " %";
            case "volts": return fmtNum(num, decimals) + " V";
            case "watts": return fmtNum(num, decimals) + " W";
            default: return plain(num, u, decimals);
        }
    }

    static String formatConverted(double value, String rawUnit, String convert, int decimals) {
        String u = rawUnit == null ? "" : rawUnit;
        String c = (convert == null || convert.isEmpty()) ? "none" : convert;
        if ("none".equals(c)) return plain(value, u, decimals);
        switch (c) {
            case "mhz_to_ghz": return fmtNum(value, decimals) + " GHz";
            case "ghz_to_mhz": return fmtNum(value, 0) + " MHz";
            case "c_to_f": return fmtNum(value, decimals) + " °F";
            case "f_to_c": return fmtNum(value, decimals) + " °C";
            case "auto_speed": return plain(value, u, decimals);
            case "bytes_to_mb": return fmtNum(value, decimals) + " MB";
            case "bytes_to_gb":
            case "mb_to_gb": return fmtNum(value, decimals) + " GB";
            case "rpm": return fmtNum(value, 0) + " RPM";
            case "percent": return fmtNum(value, decimals) + " %";
            case "volts": return fmtNum(value, decimals) + " V";
            case "watts": return fmtNum(value, decimals) + " W";
            default: return plain(value, u, decimals);
        }
    }

    static double convertNumeric(double num, String unit, String convert) {
        String ul = unit == null ? "" : unit.toLowerCase(Locale.ROOT);
        String c = (convert == null || convert.isEmpty()) ? "none" : convert;
        switch (c) {
            case "mhz_to_ghz":
                return ul.contains("ghz") ? num : ul.contains("mhz") ? num / 1000.0 : num > 1000.0 ? num / 1000.0 : num;
            case "ghz_to_mhz":
                return ul.contains("mhz") ? num : ul.contains("ghz") ? num * 1000.0 : num < 100.0 ? num * 1000.0 : num;
            case "c_to_f": return num * 9.0 / 5.0 + 32.0;
            case "f_to_c": return (num - 32.0) * 5.0 / 9.0;
            case "auto_speed": {
                Double bps = rateToBps(num, ul);
                return bps != null ? bps / (1024.0 * 1024.0) : num;
            }
            case "bytes_to_mb": return num / (1024.0 * 1024.0);
            case "bytes_to_gb":
            case "mb_to_gb":
                return ("mb_to_gb".equals(c) || ul.contains("mb")) ? num / 1024.0 : num / (1024.0 * 1024.0 * 1024.0);
            default: return num;
        }
    }

    static boolean isPercentSensor(String unit, String convert) {
        return "percent".equals(convert) || (unit != null && unit.contains("%"));
    }

    static Thr bestThreshold(List<Thr> list, double v) {
        Thr best = null;
        for (Thr t : list) {
            if (v >= t.value && (best == null || t.value > best.value)) best = t;
        }
        return best;
    }

    static String chartColorHex(Chart chart, double numeric, Double colorSensorVal) {
        String base = (chart.color == null || chart.color.isEmpty()) ? "#38bdf8" : chart.color;
        DynamicColor dc = chart.dyn;
        if (dc == null || !dc.enabled) return base;
        double v = (colorSensorVal != null && !dc.colorSensorId.isEmpty()) ? colorSensorVal : numeric;
        Thr t = bestThreshold(dc.thresholds, v);
        if (t != null) return String.format(Locale.US, "#%06x", t.color & 0xFFFFFF);
        return dc.baseColor.isEmpty() ? base : dc.baseColor;
    }

    static Integer sensorColor(SensorSpec s, double numeric) {
        if (s == null || !s.sensorColorEnabled) return null;
        Thr t = bestThreshold(s.sensorColorThresholds, numeric);
        if (t != null) return t.color;
        if (!s.sensorColorBase.isEmpty()) return color(s.sensorColorBase, 0);
        return null;
    }

    static double niceCeil(double x) {
        if (!(x > 0.0)) return 1.0;
        double e = Math.pow(10.0, Math.floor(Math.log10(x)));
        double f = x / e;
        double m = f <= 1.0 ? 1.0 : f <= 2.0 ? 2.0 : f <= 5.0 ? 5.0 : 10.0;
        return m * e;
    }

    private static boolean isTempUnit(String u, char letter) {
        String s = u == null ? "" : u.trim();
        if (s.length() == 1) return Character.toLowerCase(s.charAt(0)) == letter;
        if (s.length() == 2) {
            char f = s.charAt(0);
            return (f == '°' || f == 'º') && Character.toLowerCase(s.charAt(1)) == letter;
        }
        if (letter == 'c' && "℃".equals(s)) return true;
        if (letter == 'f' && "℉".equals(s)) return true;
        return false;
    }

    /** Returns {min, max} for gauge/bar widgets; updates the auto-range peak map. */
    static double[] widgetRange(Chart ch, double value, String unit, Map<String, Double> peaks, String key) {
        boolean hasMin = !Double.isNaN(ch.rangeMin);
        boolean hasMax = !Double.isNaN(ch.rangeMax);
        double min = hasMin ? ch.rangeMin : 0.0;
        double max;
        if (hasMax) {
            max = ch.rangeMax;
        } else if (isPercentSensor(unit, ch.convert)) {
            max = 100.0;
        } else {
            String cv = (ch.convert == null || ch.convert.isEmpty()) ? "none" : ch.convert;
            String u = unit == null ? "" : unit.trim();
            boolean isC = "f_to_c".equals(cv) || (!"c_to_f".equals(cv) && isTempUnit(u, 'c'));
            boolean isF = "c_to_f".equals(cv) || (!"f_to_c".equals(cv) && isTempUnit(u, 'f'));
            if (isC) {
                max = 100.0;
            } else if (isF) {
                max = 212.0;
            } else {
                Double old = peaks.get(key);
                double peak = Math.max(Math.max(old == null ? 0.0 : old, value), 0.0);
                peaks.put(key, peak);
                max = niceCeil(peak);
            }
        }
        if (!(max > min)) max = min + 1.0;
        return new double[]{min, max};
    }

    static String fmtRangeNum(double n) {
        if (Double.isNaN(n) || Double.isInfinite(n)) return "--";
        if (n == Math.rint(n)) return String.valueOf((long) n);
        double r = Math.rint(n * 10.0) / 10.0;
        if (r == Math.rint(r)) return String.valueOf((long) r);
        return String.format(Locale.US, "%.1f", r);
    }

    /** Axis tick label formatting (same as the companion's fmt_tick). */
    static String fmtTick(double v) {
        if (v <= 0.0) return "0";
        if (v >= 10.0) return String.valueOf(Math.round(v));
        double r = Math.rint(v * 10.0) / 10.0;
        if (r >= 1.0) {
            long i = (long) r;
            int d = (int) Math.round((r - i) * 10.0);
            return d == 0 ? String.valueOf(i) : (i + "." + d);
        }
        long h = Math.round(v * 100.0);
        if (h == 0) return "0";
        if (h % 10 == 0) return "0." + (h / 10);
        return "0." + (h < 10 ? "0" + h : String.valueOf(h));
    }

    static String tempText(double v) {
        if (Double.isNaN(v) || Double.isInfinite(v)) return "--";
        double r = Math.rint(v * 10.0) / 10.0;
        if (r == Math.rint(r)) return String.valueOf((long) r);
        return String.format(Locale.US, "%.1f", r);
    }

    static String weatherIcon(int code, boolean day) {
        switch (code) {
            case 0: return day ? "☀" : "☾";
            case 1: return "☀";
            case 2: return "⛅";
            case 3: return "☁";
            case 45: case 48: return "≋";
            case 51: case 53: case 54: case 55: case 56: case 57: return "☂";
            case 61: case 63: case 65: case 66: case 67: return "☂";
            case 71: case 73: case 75: case 77: return "❄";
            case 80: case 81: case 82: return "☂";
            case 85: case 86: return "❄";
            case 95: case 96: case 99: return "⚡";
            default: return "°";
        }
    }

    static String weatherText(int code) {
        String en;
        switch (code) {
            case 0: en = "Clear sky"; break;
            case 1: en = "Mainly clear"; break;
            case 2: en = "Partly cloudy"; break;
            case 3: en = "Overcast"; break;
            case 45: case 48: en = "Fog"; break;
            case 51: case 53: case 55: en = "Drizzle"; break;
            case 56: case 57: en = "Freezing drizzle"; break;
            case 61: en = "Light rain"; break;
            case 63: en = "Rain"; break;
            case 65: en = "Heavy rain"; break;
            case 66: case 67: en = "Freezing rain"; break;
            case 71: en = "Light snow"; break;
            case 73: en = "Snow"; break;
            case 75: en = "Heavy snow"; break;
            case 77: en = "Snow grains"; break;
            case 80: case 81: en = "Rain showers"; break;
            case 82: en = "Violent rain showers"; break;
            case 85: case 86: en = "Snow showers"; break;
            case 95: en = "Thunderstorm"; break;
            case 96: case 99: en = "Thunderstorm with hail"; break;
            default: en = ""; break;
        }
        return Loc.t(en);
    }

    /** Returns {time, date} strings for the header clock. */
    String[] clockParts() {
        Calendar cal = Calendar.getInstance();
        int h = cal.get(Calendar.HOUR_OF_DAY);
        int mi = cal.get(Calendar.MINUTE);
        int se = cal.get(Calendar.SECOND);
        String tf = clockTimeFormat == null ? "24" : clockTimeFormat;
        boolean h24 = tf.startsWith("24");
        boolean withSec = tf.endsWith("s");
        String time;
        if (h24) {
            time = withSec ? String.format(Locale.US, "%02d:%02d:%02d", h, mi, se)
                    : String.format(Locale.US, "%02d:%02d", h, mi);
        } else {
            int h12 = h % 12;
            if (h12 == 0) h12 = 12;
            String suffix = h < 12 ? " am" : " pm";
            time = (withSec ? String.format(Locale.US, "%02d:%02d:%02d", h12, mi, se)
                    : String.format(Locale.US, "%02d:%02d", h12, mi)) + suffix;
        }
        int y = cal.get(Calendar.YEAR);
        int mo = cal.get(Calendar.MONTH) + 1;
        int da = cal.get(Calendar.DAY_OF_MONTH);
        String df = clockDateFormat == null ? "dmy_dot" : clockDateFormat;
        String date;
        switch (df) {
            case "dmy_dot": date = String.format(Locale.US, "%02d.%02d.%04d", da, mo, y); break;
            case "dmy_slash": date = String.format(Locale.US, "%02d/%02d/%04d", da, mo, y); break;
            case "mdy_slash": date = String.format(Locale.US, "%02d/%02d/%04d", mo, da, y); break;
            case "ymd_dash": date = String.format(Locale.US, "%04d-%02d-%02d", y, mo, da); break;
            case "none": date = ""; break;
            default: date = String.format(Locale.US, "%02d.%02d.%04d", da, mo, y); break;
        }
        return new String[]{time, date};
    }

    static String cleanText(String s) {
        if (s == null) return "";
        StringBuilder sb = new StringBuilder(s.length());
        for (int i = 0; i < s.length(); i++) {
            char ch = s.charAt(i);
            if (ch == '\n' || ch == '\r' || ch == '\t') sb.append(' ');
            else if (ch >= 32) sb.append(ch);
        }
        return sb.toString();
    }

    static float[] metricFontSizes(String key) {
        if ("sm".equals(key)) return new float[]{10.0f, 12.5f, 9.5f};
        if ("lg".equals(key)) return new float[]{12.0f, 15.5f, 11.0f};
        if ("xl".equals(key)) return new float[]{13.0f, 17.5f, 12.0f};
        return new float[]{11.0f, 13.5f, 10.0f};
    }

    static float[] chartFontSizes(String key) {
        if ("sm".equals(key)) return new float[]{8.5f, 11.5f};
        if ("lg".equals(key)) return new float[]{10.5f, 16.0f};
        if ("xl".equals(key)) return new float[]{12.0f, 19.0f};
        return new float[]{9.5f, 13.5f};
    }

    static final String[] TOP_BAR_ITEMS = {"clock", "weather", "battery", "game"};

    static String normalizeTopBarOrder(String raw) {
        List<String> seen = new ArrayList<>();
        if (raw != null) {
            for (String part : raw.split(",")) {
                String t = part.trim().toLowerCase(Locale.ROOT);
                if (java.util.Arrays.asList(TOP_BAR_ITEMS).contains(t) && !seen.contains(t)) seen.add(t);
            }
        }
        for (String t : TOP_BAR_ITEMS) if (!seen.contains(t)) seen.add(t);
        return android.text.TextUtils.join(",", seen);
    }

    List<String> topBarOrderList() {
        List<String> out = new ArrayList<>();
        for (String part : normalizeTopBarOrder(topBarOrder).split(",")) if (!part.isEmpty()) out.add(part);
        return out;
    }
}
