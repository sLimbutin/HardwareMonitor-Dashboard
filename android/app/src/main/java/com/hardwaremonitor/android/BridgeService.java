package com.hardwaremonitor.android;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.ConnectException;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.HttpURLConnection;
import java.net.InetAddress;
import java.net.InterfaceAddress;
import java.net.NetworkInterface;
import java.net.SocketTimeoutException;
import java.net.URL;
import java.net.UnknownHostException;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.List;
import java.util.Locale;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Background worker: UDP bridge auto-discovery, sensor polling, layout sync
 * (state polling + push/ack + cache upload), and device reporting.
 */
final class BridgeService {
    interface Callback {
        void onSensors(Snapshot s);
        void onLayout(Layout layout, long rev, boolean fromPush, String note);
        void onHostChanged(String host);
        void onLinkChanged();
        void onDiscoverFinished(String foundHost);
        void onWallpaper(Bitmap bmp);
    }

    static final int DISCOVERY_PORT = 48765;
    static final String DISCOVER_MSG = "HWMON_BRIDGE_DISCOVER";
    private static final Pattern VAL_RE = Pattern.compile("^\\s*([-+]?(?:\\d+(?:\\.\\d*)?|\\.\\d+)(?:[eE][-+]?\\d+)?)\\s*(.*)$");

    private final File filesDir;
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final Callback cb;
    private final Object lock = new Object();

    // State shared with the UI thread
    private static volatile String accessKey = "";
    private volatile String host = "";
    private volatile boolean connected = false;
    private volatile String error = "";
    private volatile int sensorCount = 0;
    private volatile int latencyMs = 0;
    private volatile long lastRev = -1;
    private volatile String note = "";
    private volatile String deviceText = "";
    private volatile boolean running = false;
    private volatile boolean searching = false;

    // Commands from the UI thread (guarded by lock)
    private String pendingHost = null;
    private boolean refreshRequested = false;
    private boolean discoverRequested = false;
    private String pendingSaveJson = null;
    private String deviceJson = "";

    // Worker-thread state
    private Thread thread;
    private volatile int refreshMs = 250;
    private long knownRev = -1;
    private boolean bootstrapped = false;
    private String deviceReported = "";
    private String lastPushId = "";
    private String lastLayoutRaw = "";
    private Snapshot lastGood = null;
    private boolean noHostNotified = false;
    private String wallpaperVer = null;

    // SSE sensor stream (dedicated thread; polling stays as the fallback).
    private Thread streamThread;
    private volatile boolean streamStop = false;
    private volatile boolean streamActive = false;
    private volatile long streamLastMs = 0;
    private volatile Snapshot streamSnap = null;
    private volatile long streamSnapSeq = 0;
    private long streamSeenSeq = 0;
    private long lastDrainedTick = 0;
    private volatile HttpURLConnection streamConn = null;

    BridgeService(Context ctx, Callback cb) {
        this.filesDir = ctx.getApplicationContext().getFilesDir();
        this.cb = cb;
        String saved = loadConfigHost();
        if (!saved.isEmpty()) this.host = saved;
        String cached = readCache();
        if (!cached.isEmpty()) {
            int r = Layout.parse(cached).refreshMs;
            if (r >= 250) refreshMs = Math.min(r, 60000);
        }
    }

    // ── UI API ──────────────────────────────────────────────────────────────

    void start() {
        if (running) return;
        running = true;
        thread = new Thread(new Runnable() {
            @Override public void run() { workerLoop(); }
        }, "bridge-worker");
        thread.setDaemon(true);
        thread.start();
        streamStop = false;
        streamThread = new Thread(new Runnable() {
            @Override public void run() { streamLoop(); }
        }, "bridge-sse");
        streamThread.setDaemon(true);
        streamThread.start();
    }

    void stop() {
        running = false;
        streamStop = true;
        closeStreamConnection();
        synchronized (lock) { lock.notifyAll(); }
    }

    void setHost(String h) {
        String norm = normalizeHost(h);
        closeStreamConnection();
        synchronized (lock) {
            pendingHost = norm;
            lock.notifyAll();
        }
    }

    void refreshNow() {
        synchronized (lock) {
            refreshRequested = true;
            lock.notifyAll();
        }
    }

    void discoverOnce() {
        synchronized (lock) {
            discoverRequested = true;
            lock.notifyAll();
        }
    }

    /** Saves an edited layout to the bridge (POST /api/v1/layout/state) on the worker thread. */
    void saveLayout(String json) {
        if (json == null || json.isEmpty()) return;
        synchronized (lock) {
            pendingSaveJson = json;
            lock.notifyAll();
        }
    }

    void setDeviceInfo(String json, String text) {
        synchronized (lock) {
            deviceJson = json == null ? "" : json;
            deviceText = text == null ? "" : text;
            deviceReported = "";
            lock.notifyAll();
        }
    }

    String host() { return host; }
    String accessKey() { return accessKey; }
    void setAccessKey(String k) {
        accessKey = k == null ? "" : k.trim();
        saveConfigHost(host);
        synchronized (lock) { lock.notifyAll(); }
    }
    boolean isConnected() { return connected; }
    String error() { return error; }
    int sensorCount() { return sensorCount; }
    int latencyMs() { return latencyMs; }
    long revision() { return lastRev; }
    String note() { return note; }
    String deviceText() { return deviceText; }
    boolean isSearching() { return searching; }

    // ── Worker loop ─────────────────────────────────────────────────────────

    private void workerLoop() {
        long now = SystemClock.elapsedRealtime();
        long nextSensors = now, nextState = now, nextPush = now, nextDevice = now, nextDiscover = now;
        boolean manualDiscover = false;

        while (running) {
            now = SystemClock.elapsedRealtime();
            synchronized (lock) {
                if (pendingHost != null) {
                    String h = pendingHost;
                    pendingHost = null;
                    applyHost(h, true);
                    closeStreamConnection();
                    streamActive = false;
                    now = SystemClock.elapsedRealtime();
                    nextSensors = nextState = nextPush = nextDevice = now;
                    nextDiscover = now + 6000;
                }
                if (refreshRequested) {
                    refreshRequested = false;
                    now = SystemClock.elapsedRealtime();
                    nextSensors = nextState = nextPush = nextDevice = now;
                }
                if (discoverRequested) {
                    discoverRequested = false;
                    manualDiscover = true;
                }
            }

            String saveJson;
            synchronized (lock) {
                saveJson = pendingSaveJson;
                pendingSaveJson = null;
            }
            if (saveJson != null) {
                if (host.isEmpty()) {
                    note = Loc.t("Bridge not connected. Layout not saved.");
                    postLink();
                } else {
                    try {
                        postJson(host, "/api/v1/layout/state?source=tablet", saveJson);
                        writeCache(saveJson);
                        lastLayoutRaw = normLayout(saveJson);
                        knownRev = -1;
                        bootstrapped = true;
                        note = Loc.t("Layout saved.");
                        now = SystemClock.elapsedRealtime();
                        nextState = now;
                        postLink();
                    } catch (Exception e) {
                        note = Loc.t("Save failed: ") + shortErr(e);
                        postLink();
                    }
                }
            }

            if (manualDiscover) {
                manualDiscover = false;
                searching = true;
                postLink();
                String found = discover(1500);
                searching = false;
                note = found != null ? (Loc.t("Found bridge at ") + found + ".") : Loc.t("No bridge found on the network.");
                final String f = found;
                ui.post(new Runnable() {
                    @Override public void run() {
                        cb.onDiscoverFinished(f);
                        cb.onLinkChanged();
                    }
                });
                nextDiscover = SystemClock.elapsedRealtime() + 3000;
            }

            now = SystemClock.elapsedRealtime();
            if (host.isEmpty()) {
                if (!noHostNotified) {
                    noHostNotified = true;
                    connected = false;
                    error = Loc.t("Searching for the bridge on the local network…");
                    final Snapshot ds = disconnectedSnapshot();
                    ui.post(new Runnable() {
                        @Override public void run() {
                            cb.onSensors(ds);
                            cb.onLinkChanged();
                        }
                    });
                }
                if (now >= nextDiscover) {
                    nextDiscover = now + 2500;
                    String found = discover(1400);
                    if (found != null) {
                        synchronized (lock) {
                            applyHostIfCurrent(found, false);
                        }
                        now = SystemClock.elapsedRealtime();
                        nextSensors = nextState = nextPush = nextDevice = now;
                    }
                }
                waitUntil(nextDiscover);
                continue;
            }
            noHostNotified = false;

            // Device report (retry every 3 s until the bridge accepts it)
            if (now >= nextDevice) {
                String dj;
                synchronized (lock) { dj = deviceJson; }
                if (!dj.isEmpty() && !deviceReported.equals(dj)) {
                    try {
                        postJson(host, "/api/v1/device", dj);
                        deviceReported = dj;
                        if (note.startsWith("Device report failed")) {
                            note = "";
                            postLink();
                        }
                    } catch (Exception e) {
                        nextDevice = SystemClock.elapsedRealtime() + 3000;
                        note = "Device report failed: " + shortErr(e);
                        postLink();
                    }
                } else if (dj.isEmpty()) {
                    nextDevice = now + 1000;
                }
            }

            // SSE sensor snapshot (newest one wins)
            long seq = streamSnapSeq;
            if (seq != streamSeenSeq) {
                streamSeenSeq = seq;
                Snapshot ss = streamSnap;
                if (ss != null && ss.tickMs != lastDrainedTick) {
                    lastDrainedTick = ss.tickMs;
                    boolean wasConnected = connected;
                    lastGood = ss;
                    connected = true;
                    error = "";
                    latencyMs = ss.latencyMs;
                    sensorCount = ss.byId.size();
                    nextSensors = SystemClock.elapsedRealtime() + Math.max(250, refreshMs);
                    if (!wasConnected) {
                        long t = SystemClock.elapsedRealtime();
                        nextState = t;
                        nextPush = t;
                        deviceReported = "";
                        nextDevice = t;
                        if (note.startsWith("Device report failed")) note = "";
                    }
                    final Snapshot fs = ss;
                    ui.post(new Runnable() {
                        @Override public void run() {
                            cb.onSensors(fs);
                            cb.onLinkChanged();
                        }
                    });
                }
            }

            // Sensors poll (fallback while the stream is not delivering)
            now = SystemClock.elapsedRealtime();
            boolean streamLive = streamActive && (now - streamLastMs) < 5000;
            if (streamLive && now >= nextSensors) {
                nextSensors = now + Math.max(250, refreshMs);
            }
            if (now >= nextSensors) {
                long t0 = SystemClock.elapsedRealtime();
                try {
                    String text = httpGet(host, "/api/v1/sensors");
                    Snapshot s = parseSensors(text, host, (int) (SystemClock.elapsedRealtime() - t0));
                    boolean wasConnected = connected;
                    lastGood = s;
                    connected = true;
                    error = "";
                    latencyMs = s.latencyMs;
                    sensorCount = s.byId.size();
                    nextSensors = SystemClock.elapsedRealtime() + Math.max(250, refreshMs);
                    if (!wasConnected) {
                        long t = SystemClock.elapsedRealtime();
                        nextState = t;
                        nextPush = t;
                        // Report the tablet again after every (re)connect.
                        deviceReported = "";
                        nextDevice = t;
                        if (note.startsWith("Device report failed")) note = "";
                    }
                    final Snapshot fs = s;
                    ui.post(new Runnable() {
                        @Override public void run() {
                            cb.onSensors(fs);
                            cb.onLinkChanged();
                        }
                    });
                } catch (Exception e) {
                    boolean was = connected;
                    connected = false;
                    error = shortErr(e);
                    sensorCount = 0;
                    latencyMs = 0;
                    nextSensors = SystemClock.elapsedRealtime() + 1500;
                    if (was || lastGood == null) {
                        final Snapshot ds = disconnectedSnapshot();
                        ui.post(new Runnable() {
                            @Override public void run() {
                                cb.onSensors(ds);
                                cb.onLinkChanged();
                            }
                        });
                    } else {
                        postLink();
                    }
                }
            }

            now = SystemClock.elapsedRealtime();
            if (connected && now >= nextState) {
                try {
                    fetchState();
                    nextState = SystemClock.elapsedRealtime() + 2000;
                } catch (Exception e) {
                    nextState = SystemClock.elapsedRealtime() + 2000;
                }
            }
            now = SystemClock.elapsedRealtime();
            if (connected && now >= nextPush) {
                try {
                    fetchPush();
                    nextPush = SystemClock.elapsedRealtime() + 1000;
                } catch (Exception e) {
                    nextPush = SystemClock.elapsedRealtime() + 1500;
                }
            }

            // If the bridge IP changed: look for it again while disconnected.
            now = SystemClock.elapsedRealtime();
            if (!connected && now >= nextDiscover) {
                nextDiscover = now + 8000;
                String found = discover(1200);
                if (found != null && !found.equals(host)) {
                    note = Loc.t("Bridge moved to ") + found + ".";
                    synchronized (lock) {
                        String cmd = pendingHost;
                        if (cmd == null) applyHostIfCurrent(found, false);
                    }
                    now = SystemClock.elapsedRealtime();
                    nextSensors = nextState = nextPush = nextDevice = now;
                    continue;
                }
            }

            long wake = nextSensors;
            if (connected) {
                wake = Math.min(wake, Math.min(nextState, nextPush));
            }
            wake = Math.min(wake, nextDevice);
            wake = Math.min(wake, nextDiscover);
            waitUntil(wake);
        }
    }

    // ── SSE sensor stream ───────────────────────────────────────────────────

    private void closeStreamConnection() {
        HttpURLConnection c = streamConn;
        if (c != null) {
            try { c.disconnect(); } catch (Exception ignored) { }
        }
    }

    /** Applies a new refresh interval (250-60000 ms) and reopens the live stream when it changes. */
    private void setRefreshMs(int ms) {
        int v = Math.max(250, Math.min(60000, ms));
        if (v == refreshMs) return;
        refreshMs = v;
        closeStreamConnection();
    }

    private static void sleepQuietly(long ms) {
        try { Thread.sleep(ms); } catch (InterruptedException ignored) { }
    }

    private void streamLoop() {
        while (running && !streamStop) {
            String h = host;
            if (h == null || h.isEmpty()) {
                streamActive = false;
                sleepQuietly(150);
                continue;
            }
            long backoff = 1000;
            int intv = refreshMs;
            HttpURLConnection c = null;
            InputStream is = null;
            try {
                c = open(h, "/api/v1/sensors/stream?interval=" + intv, 1500, 25000);
                c.setRequestProperty("Accept", "text/event-stream");
                streamConn = c;
                int code = c.getResponseCode();
                if (code == 200) {
                    is = c.getInputStream();
                    streamLastMs = SystemClock.elapsedRealtime();
                    java.io.BufferedReader br = new java.io.BufferedReader(
                            new java.io.InputStreamReader(is, StandardCharsets.UTF_8));
                    String line;
                    while (running && !streamStop && h.equals(host) && intv == refreshMs) {
                        line = br.readLine();
                        if (line == null) break;
                        streamLastMs = SystemClock.elapsedRealtime();
                        if (!line.startsWith("data:")) continue;
                        String json = line.substring(5).trim();
                        if (json.isEmpty()) continue;
                        try {
                            Snapshot s = parseSensors(json, h, 0);
                            streamSnap = s;
                            streamSnapSeq++;
                            streamActive = true;
                            synchronized (lock) { lock.notifyAll(); }
                        } catch (Exception ignored) { }
                    }
                } else {
                    // Old bridge (404) or too many stream clients (503): keep polling, retry later.
                    backoff = 30000;
                }
            } catch (Exception e) {
                backoff = 1000;
            } finally {
                streamActive = false;
                if (streamConn == c) streamConn = null;
                try { if (is != null) is.close(); } catch (Exception ignored) { }
                if (c != null) {
                    try { c.disconnect(); } catch (Exception ignored) { }
                }
            }
            if (!running || streamStop) break;
            if (h.equals(host) && intv != refreshMs) continue;
            sleepQuietly(backoff);
        }
        streamActive = false;
    }

    private void waitUntil(long targetElapsed) {
        long wait = targetElapsed - SystemClock.elapsedRealtime();
        if (wait <= 0) return;
        wait = Math.min(wait, 1000);
        synchronized (lock) {
            if (pendingHost == null && !refreshRequested && !discoverRequested && pendingSaveJson == null) {
                try { lock.wait(wait); } catch (InterruptedException ignored) { }
            }
        }
    }

    private void postLink() {
        ui.post(new Runnable() { @Override public void run() { cb.onLinkChanged(); } });
    }

    private void applyHostIfCurrent(String h, boolean userSet) {
        if (h != null) applyHost(h, userSet);
    }

    private void applyHost(String h, boolean userSet) {
        String norm = normalizeHost(h);
        host = norm;
        connected = false;
        error = norm.isEmpty() ? Loc.t("Searching for the bridge on the local network…") : Loc.t("Connecting to ") + norm + "...";
        sensorCount = 0;
        latencyMs = 0;
        lastRev = -1;
        knownRev = -1;
        bootstrapped = false;
        lastPushId = "";
        lastLayoutRaw = "";
        deviceReported = "";
        lastGood = null;
        noHostNotified = false;
        wallpaperVer = null;
        if (userSet) note = "";
        saveConfigHost(norm);
        final Snapshot ds = disconnectedSnapshot();
        final String fh = norm;
        ui.post(new Runnable() {
            @Override public void run() {
                cb.onHostChanged(fh);
                cb.onSensors(ds);
                cb.onLinkChanged();
            }
        });
    }

    // ── Protocol ────────────────────────────────────────────────────────────

    private void fetchState() throws Exception {
        String path = knownRev >= 0 ? "/api/v1/editor/state?rev=" + knownRev : "/api/v1/editor/state";
        String text = httpGet(host, path);
        JSONObject root = new JSONObject(text);
        if (!root.optBoolean("ok", true)) throw new IOException(root.optString("error", "Editor state failed"));
        long rev = root.optLong("rev", -1);
        final JSONObject lo = root.optJSONObject("layout");
        if (lo != null) {
            if (rev >= 0) {
                knownRev = rev;
                lastRev = rev;
            }
            String raw = lo.toString();
            if (raw.equals(lastLayoutRaw)) {
                // The tablet's own save coming back from the bridge. The view already has it.
                bootstrapped = true;
            } else {
                lastLayoutRaw = raw;
                Layout l = Layout.parse(raw);
                if (l.refreshMs >= 250) setRefreshMs(l.refreshMs);
                bootstrapped = true;
                writeCache(raw);
                final Layout fl = l;
                final long fr = rev;
                ui.post(new Runnable() {
                    @Override public void run() {
                        cb.onLayout(fl, fr, false, "Layout updated from PC.");
                        cb.onLinkChanged();
                    }
                });
            }
        } else if (!bootstrapped && rev >= 0) {
            bootstrapped = true;
            String cached = readCache();
            if (!cached.isEmpty()) {
                try {
                    postJson(host, "/api/v1/layout/state?source=tablet", cached);
                    knownRev = -1;
                } catch (Exception e) {
                    bootstrapped = false;
                    throw e;
                }
            }
        } else if (rev >= 0) {
            knownRev = rev;
            lastRev = rev;
            postLink();
        }
        syncWallpaper(root.optString("wallpaper", ""));
    }

    /** Downloads the shared wallpaper when its version changes (and clears it when removed on the PC). */
    private void syncWallpaper(String wv) {
        if (wv == null) wv = "";
        if (wallpaperVer != null && wallpaperVer.equals(wv)) return;
        if (wv.isEmpty()) {
            wallpaperVer = "";
            try { File f = wallpaperFile(); if (f.exists()) f.delete(); } catch (Exception ignored) { }
            ui.post(new Runnable() {
                @Override public void run() { cb.onWallpaper(null); }
            });
            return;
        }
        try {
            byte[] bytes = httpGetBytes(host, "/api/v1/wallpaper");
            Bitmap bmp = decodeWallpaper(bytes);
            if (bmp == null) throw new IOException("Wallpaper decode failed");
            writeBytes(wallpaperFile(), bytes);
            wallpaperVer = wv;
            ui.post(new Runnable() {
                @Override public void run() { cb.onWallpaper(bmp); }
            });
        } catch (Exception e) {
            // Keep the previous wallpaper; the next state poll retries.
        }
    }

    File wallpaperFile() { return new File(filesDir, "wallpaper.jpg"); }

    byte[] readWallpaperBytes() {
        try {
            File f = wallpaperFile();
            if (!f.exists()) return null;
            FileInputStream in = new FileInputStream(f);
            try {
                ByteArrayOutputStream bos = new ByteArrayOutputStream();
                byte[] buf = new byte[8192];
                int n;
                while ((n = in.read(buf)) != -1) bos.write(buf, 0, n);
                return bos.toByteArray();
            } finally {
                try { in.close(); } catch (Exception ignored) { }
            }
        } catch (Exception e) {
            return null;
        }
    }

    static Bitmap decodeWallpaper(byte[] bytes) {
        if (bytes == null || bytes.length == 0) return null;
        try {
            BitmapFactory.Options o = new BitmapFactory.Options();
            o.inJustDecodeBounds = true;
            BitmapFactory.decodeByteArray(bytes, 0, bytes.length, o);
            int maxDim = Math.max(o.outWidth, o.outHeight);
            if (maxDim <= 0) return null;
            int sample = 1;
            while (maxDim / sample > 2048) sample *= 2;
            o.inJustDecodeBounds = false;
            o.inSampleSize = sample;
            o.inPreferredConfig = Bitmap.Config.ARGB_8888;
            return BitmapFactory.decodeByteArray(bytes, 0, bytes.length, o);
        } catch (Exception e) {
            return null;
        }
    }

    private void fetchPush() throws Exception {
        String text = httpGet(host, "/api/v1/layout");
        JSONObject root = new JSONObject(text);
        JSONObject push = root.optJSONObject("push");
        if (push == null) return;
        String id = push.optString("id", "");
        if (id.isEmpty() || id.equals(lastPushId)) return;
        JSONObject lo = push.optJSONObject("layout");
        if (lo == null) return;
        // The pushed layout replaces the tablet layout. Drop an older queued save so it cannot undo the push.
        synchronized (lock) { pendingSaveJson = null; }
        postJson(host, "/api/v1/layout/ack", "{\"id\":" + JSONObject.quote(id) + "}");
        lastPushId = id;
        String raw = lo.toString();
        bootstrapped = true;
        knownRev = -1;
        lastRev = -1;
        if (raw.equals(lastLayoutRaw)) return;
        lastLayoutRaw = raw;
        Layout l = Layout.parse(raw);
        if (l.refreshMs >= 250) setRefreshMs(l.refreshMs);
        writeCache(raw);
        final Layout fl = l;
        ui.post(new Runnable() {
            @Override public void run() {
                cb.onLayout(fl, -1, true, "New layout pushed from PC.");
                cb.onLinkChanged();
            }
        });
    }

    private static String normLayout(String json) {
        if (json == null || json.isEmpty()) return "";
        try { return new JSONObject(json).toString(); } catch (Exception e) { return json; }
    }

    private Snapshot parseSensors(String text, String host, int latency) throws Exception {
        JSONObject root = new JSONObject(text);
        if (!root.optBoolean("ok", false)) throw new IOException(root.optString("error", "The sensor app is not ready"));
        JSONArray arr = root.optJSONArray("sensors");
        Snapshot s = new Snapshot();
        s.connected = true;
        s.host = host;
        s.latencyMs = latency;
        s.tickMs = System.currentTimeMillis();
        if (arr != null) {
            for (int i = 0; i < arr.length(); i++) {
                JSONArray a = arr.optJSONArray(i);
                if (a == null || a.length() < 4) continue;
                String id = a.optString(0, "").trim();
                if (id.isEmpty()) continue;
                String group = a.optString(1, "");
                String name = a.optString(2, "");
                String unit = a.optString(3, "");
                double val = 0;
                boolean hasVal = false;
                if (a.length() > 4 && !a.isNull(4)) {
                    Object v = a.opt(4);
                    if (v instanceof Number) {
                        val = ((Number) v).doubleValue();
                        hasVal = true;
                    } else if (v instanceof String) {
                        Matcher m = VAL_RE.matcher(((String) v).trim());
                        if (m.matches()) {
                            try {
                                val = Double.parseDouble(m.group(1));
                                hasVal = true;
                                if (unit.trim().isEmpty() && m.group(2) != null) unit = m.group(2).trim();
                            } catch (Exception ignored) { }
                        }
                    }
                }
                if (!hasVal || Double.isNaN(val) || Double.isInfinite(val)) continue;
                SensorVal sv = new SensorVal(id, group == null ? "" : group, name == null ? "" : name,
                        unit == null ? "" : unit.trim(), val);
                s.byId.put(id, sv);
                s.catalog.add(sv);
            }
        }
        if (s.byId.isEmpty()) throw new IOException("The sensor app returned no readings");
        Collections.sort(s.catalog, new Comparator<SensorVal>() {
            @Override public int compare(SensorVal a, SensorVal b) {
                int c = a.group.toLowerCase(Locale.ROOT).compareTo(b.group.toLowerCase(Locale.ROOT));
                if (c != 0) return c;
                return a.name.toLowerCase(Locale.ROOT).compareTo(b.name.toLowerCase(Locale.ROOT));
            }
        });
        s.game = root.optString("game", "").trim();
        s.lang = root.optString("lang", "").trim();
        s.weather = parseWeather(root.optJSONObject("weather"));
        JSONObject procs = root.optJSONObject("procs");
        if (procs != null) {
            for (String kind : new String[]{"cpu", "ram", "gpu", "vram"}) {
                JSONArray pa = procs.optJSONArray(kind);
                if (pa == null) continue;
                List<ProcItem> list = new ArrayList<>();
                for (int i = 0; i < pa.length() && list.size() < 5; i++) {
                    JSONArray a = pa.optJSONArray(i);
                    if (a == null || a.length() < 2) continue;
                    String name = a.optString(0, "").trim();
                    double v = a.optDouble(1, 0);
                    if (name.isEmpty() || !Double.isFinite(v)) continue;
                    list.add(new ProcItem(name, v));
                }
                if (!list.isEmpty()) s.procs.put(kind, list);
            }
        }
        return s;
    }

    private static WeatherInfo parseWeather(JSONObject w) {
        WeatherInfo wi = new WeatherInfo();
        if (w == null) return wi;
        double t = w.has("t") && !w.isNull("t") ? w.optDouble("t", Double.NaN) : Double.NaN;
        int c = w.has("c") && !w.isNull("c") ? w.optInt("c", -1) : -1;
        if (t < -100 || t > 100 || c < 0) return wi;
        wi.valid = true;
        wi.tempC = t;
        wi.code = c;
        wi.day = !w.has("d") || w.isNull("d") || w.optDouble("d", 1.0) != 0.0;
        wi.city = w.optString("city", "");
        wi.feelsC = w.has("f") && !w.isNull("f") ? w.optDouble("f", Double.NaN) : Double.NaN;
        wi.humidity = w.has("h") && !w.isNull("h") ? w.optDouble("h", Double.NaN) : Double.NaN;
        wi.windKmh = w.has("w") && !w.isNull("w") ? w.optDouble("w", Double.NaN) : Double.NaN;
        wi.precipMm = w.has("pr") && !w.isNull("pr") ? w.optDouble("pr", Double.NaN) : Double.NaN;
        wi.pressureHpa = w.has("p") && !w.isNull("p") ? w.optDouble("p", Double.NaN) : Double.NaN;
        JSONArray hours = w.optJSONArray("hours");
        if (hours != null) {
            for (int i = 0; i < hours.length(); i++) {
                JSONArray a = hours.optJSONArray(i);
                if (a == null || a.length() < 3) continue;
                WeatherHour h = new WeatherHour();
                h.time = a.optString(0, "");
                h.tempC = a.optDouble(1, Double.NaN);
                h.code = a.optInt(2, -1);
                h.precipProb = a.length() > 3 ? a.optInt(3, -1) : -1;
                if (Double.isFinite(h.tempC) && h.code >= 0) wi.hours.add(h);
            }
        }
        JSONArray days = w.optJSONArray("days");
        if (days != null) {
            for (int i = 0; i < days.length(); i++) {
                JSONArray a = days.optJSONArray(i);
                if (a == null || a.length() < 4) continue;
                WeatherDay d = new WeatherDay();
                d.date = a.optString(0, "");
                d.code = a.optInt(1, -1);
                d.minC = a.optDouble(2, Double.NaN);
                d.maxC = a.optDouble(3, Double.NaN);
                if (Double.isFinite(d.minC) && Double.isFinite(d.maxC) && d.code >= 0) wi.days.add(d);
            }
        }
        return wi;
    }

    private Snapshot disconnectedSnapshot() {
        Snapshot s = new Snapshot();
        s.connected = false;
        s.error = error;
        s.host = host;
        if (lastGood != null) {
            s.catalog.addAll(lastGood.catalog);
            s.game = lastGood.game;
            s.lang = lastGood.lang;
            s.weather = lastGood.weather;
        }
        return s;
    }

    // ── UDP discovery ───────────────────────────────────────────────────────

    private String discover(long timeoutMs) {
        DatagramSocket sock = null;
        try {
            sock = new DatagramSocket();
            sock.setBroadcast(true);
            sock.setSoTimeout(200);
            byte[] msg = DISCOVER_MSG.getBytes(StandardCharsets.UTF_8);
            List<InetAddress> targets = new ArrayList<>();
            targets.add(InetAddress.getByName("255.255.255.255"));
            try {
                for (NetworkInterface nif : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                    if (!nif.isUp() || nif.isLoopback()) continue;
                    for (InterfaceAddress ia : nif.getInterfaceAddresses()) {
                        InetAddress b = ia.getBroadcast();
                        if (b != null && !targets.contains(b)) targets.add(b);
                    }
                }
            } catch (Exception ignored) { }
            targets.add(InetAddress.getByName("127.0.0.1"));
            for (InetAddress t : targets) {
                try {
                    sock.send(new DatagramPacket(msg, msg.length, t, DISCOVERY_PORT));
                } catch (Exception ignored) { }
            }
            long deadline = SystemClock.elapsedRealtime() + timeoutMs;
            byte[] buf = new byte[1024];
            while (running && SystemClock.elapsedRealtime() < deadline) {
                DatagramPacket p = new DatagramPacket(buf, buf.length);
                try {
                    sock.receive(p);
                } catch (SocketTimeoutException ste) {
                    continue;
                } catch (IOException ioe) {
                    break;
                }
                String reply = new String(p.getData(), p.getOffset(), p.getLength(), StandardCharsets.UTF_8);
                try {
                    JSONObject o = new JSONObject(reply);
                    int port = o.optInt("port", 0);
                    if (port <= 0 || port > 65535) continue;
                    InetAddress src = p.getAddress();
                    if (src == null) continue;
                    String ip = src.isLoopbackAddress() ? "127.0.0.1" : src.getHostAddress();
                    if (ip == null || ip.isEmpty()) continue;
                    if (ip.contains("%")) ip = ip.substring(0, ip.indexOf('%'));
                    return ip + ":" + port;
                } catch (Exception ignored) { }
            }
        } catch (Exception ignored) {
        } finally {
            if (sock != null) {
                try { sock.close(); } catch (Exception ignored) { }
            }
        }
        return null;
    }

    static String normalizeHost(String h) {
        if (h == null) return "";
        String s = h.trim();
        if (s.toLowerCase(Locale.ROOT).startsWith("http://")) s = s.substring(7);
        if (s.toLowerCase(Locale.ROOT).startsWith("https://")) s = s.substring(8);
        while (s.endsWith("/")) s = s.substring(0, s.length() - 1);
        return s.trim();
    }

    // ── HTTP ────────────────────────────────────────────────────────────────

    private static HttpURLConnection open(String host, String path, int connectMs, int readMs) throws Exception {
        URL url = new URL("http://" + host + path);
        HttpURLConnection c = (HttpURLConnection) url.openConnection();
        c.setConnectTimeout(connectMs);
        c.setReadTimeout(readMs);
        c.setUseCaches(false);
        c.setRequestProperty("Accept", "application/json");
        c.setRequestProperty("Connection", "close");
        String k = accessKey;
        if (!k.isEmpty()) c.setRequestProperty("X-Api-Key", k);
        return c;
    }

    private static String httpGet(String host, String path) throws Exception {
        HttpURLConnection c = open(host, path, 1500, 4500);
        try {
            int code = c.getResponseCode();
            InputStream is = code >= 200 && code < 300 ? c.getInputStream() : c.getErrorStream();
            String body = readAll(is);
            if (code < 200 || code >= 300) {
                String msg = firstLine(body);
                throw new IOException("HTTP " + code + (msg.isEmpty() ? "" : " " + msg));
            }
            return body;
        } finally {
            c.disconnect();
        }
    }

    private static String postJson(String host, String path, String body) throws Exception {
        HttpURLConnection c = open(host, path, 1500, 4500);
        try {
            c.setRequestMethod("POST");
            c.setDoOutput(true);
            c.setRequestProperty("Content-Type", "application/json; charset=utf-8");
            byte[] data = body.getBytes(StandardCharsets.UTF_8);
            c.setFixedLengthStreamingMode(data.length);
            OutputStream os = c.getOutputStream();
            os.write(data);
            os.flush();
            os.close();
            int code = c.getResponseCode();
            InputStream is = code >= 200 && code < 300 ? c.getInputStream() : c.getErrorStream();
            String resp = readAll(is);
            if (code < 200 || code >= 300) {
                String msg = firstLine(resp);
                throw new IOException("HTTP " + code + (msg.isEmpty() ? "" : " " + msg));
            }
            return resp;
        } finally {
            c.disconnect();
        }
    }

    private static byte[] httpGetBytes(String host, String path) throws Exception {
        HttpURLConnection c = open(host, path, 1500, 8000);
        try {
            c.setRequestProperty("Accept", "image/*");
            int code = c.getResponseCode();
            InputStream is = code >= 200 && code < 300 ? c.getInputStream() : c.getErrorStream();
            if (code < 200 || code >= 300) {
                readAll(is);
                throw new IOException("HTTP " + code);
            }
            if (is == null) throw new IOException("Empty response");
            ByteArrayOutputStream bos = new ByteArrayOutputStream();
            byte[] buf = new byte[8192];
            int n;
            while ((n = is.read(buf)) != -1) bos.write(buf, 0, n);
            is.close();
            return bos.toByteArray();
        } finally {
            c.disconnect();
        }
    }

    private static void writeBytes(File f, byte[] data) throws IOException {
        File tmp = new File(f.getParentFile(), f.getName() + ".tmp");
        FileOutputStream out = new FileOutputStream(tmp);
        try {
            out.write(data);
            out.flush();
        } finally {
            out.close();
        }
        if (f.exists()) f.delete();
        if (!tmp.renameTo(f)) {
            FileOutputStream o2 = new FileOutputStream(f);
            try {
                o2.write(data);
                o2.flush();
            } finally {
                o2.close();
            }
            tmp.delete();
        }
    }

    private static String readAll(InputStream is) throws IOException {
        if (is == null) return "";
        ByteArrayOutputStream bos = new ByteArrayOutputStream();
        byte[] buf = new byte[8192];
        int n;
        while ((n = is.read(buf)) != -1) bos.write(buf, 0, n);
        is.close();
        return new String(bos.toByteArray(), StandardCharsets.UTF_8);
    }

    private static String firstLine(String s) {
        if (s == null) return "";
        String t = s.trim();
        int nl = t.indexOf('\n');
        if (nl >= 0) t = t.substring(0, nl).trim();
        try {
            JSONObject o = new JSONObject(t);
            if (o.has("error")) return o.optString("error", "");
        } catch (Exception ignored) { }
        return t.length() > 100 ? t.substring(0, 100) : t;
    }

    private static String shortErr(Exception e) {
        if (e instanceof SocketTimeoutException) return "timeout";
        if (e instanceof ConnectException) return "connection refused";
        if (e instanceof UnknownHostException) return "host not found";
        String m = e.getMessage();
        if (m == null || m.isEmpty()) m = e.getClass().getSimpleName();
        m = m.replace('\n', ' ').trim();
        return m.length() > 110 ? m.substring(0, 110) : m;
    }

    // ── Local files ─────────────────────────────────────────────────────────

    private String configFile() { return new File(filesDir, "config.json").getAbsolutePath(); }
    private String cacheFile() { return new File(filesDir, "layout-cache.json").getAbsolutePath(); }

    private String loadConfigHost() {
        try {
            String t = readFile(new File(configFile()));
            if (t.isEmpty()) return "";
            JSONObject o = new JSONObject(t);
            accessKey = o.optString("accessKey", "").trim();
            return normalizeHost(o.optString("host", ""));
        } catch (Exception e) {
            return "";
        }
    }

    private void saveConfigHost(String h) {
        try {
            JSONObject o = new JSONObject();
            o.put("host", h);
            o.put("accessKey", accessKey);
            writeFile(new File(configFile()), o.toString());
        } catch (Exception ignored) { }
    }

    String readCache() {
        try { return readFile(new File(cacheFile())); } catch (Exception e) { return ""; }
    }

    private void writeCache(String raw) {
        try { writeFile(new File(cacheFile()), raw); } catch (Exception ignored) { }
    }

    private static String readFile(File f) throws IOException {
        if (!f.exists()) return "";
        FileInputStream in = new FileInputStream(f);
        try {
            String s = readAll(in);
            return s == null ? "" : s.trim();
        } finally {
            try { in.close(); } catch (Exception ignored) { }
        }
    }

    private static void writeFile(File f, String text) throws IOException {
        File tmp = new File(f.getParentFile(), f.getName() + ".tmp");
        FileOutputStream out = new FileOutputStream(tmp);
        try {
            out.write(text.getBytes(StandardCharsets.UTF_8));
            out.flush();
        } finally {
            out.close();
        }
        if (f.exists() && !f.delete()) {
            // fall through; overwrite directly
            FileOutputStream o2 = new FileOutputStream(f);
            try {
                o2.write(text.getBytes(StandardCharsets.UTF_8));
                o2.flush();
            } finally {
                o2.close();
            }
            tmp.delete();
            return;
        }
        if (!tmp.renameTo(f)) {
            FileOutputStream o2 = new FileOutputStream(f);
            try {
                o2.write(text.getBytes(StandardCharsets.UTF_8));
                o2.flush();
            } finally {
                o2.close();
            }
            tmp.delete();
        }
    }
}
