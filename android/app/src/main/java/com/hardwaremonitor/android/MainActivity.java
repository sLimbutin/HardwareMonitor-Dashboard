package com.hardwaremonitor.android;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.DialogInterface;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.graphics.Bitmap;
import android.graphics.Typeface;
import android.media.AudioManager;
import android.media.ToneGenerator;
import android.os.BatteryManager;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.text.InputType;
import android.util.DisplayMetrics;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.KeyEvent;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.view.WindowManager;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import org.json.JSONObject;

import java.io.File;
import java.text.SimpleDateFormat;
import java.util.Calendar;
import java.util.Date;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

public final class MainActivity extends Activity implements DashboardView.Listener, BridgeService.Callback {
    private static final String PREFS = "hwm_prefs";
    private static final String PREF_TUTORIAL_SEEN = "tutorial_seen";

    private DashboardView view;
    private ScreensaverView screensaver;
    private TutorialOverlayView tutorialOverlay;
    private LinearLayout tutorialCard;
    private BridgeService bridge;
    private final Handler handler = new Handler(Looper.getMainLooper());

    // Power features: screensaver, brightness, alert beeps, battery indicator
    private boolean screensaverOn = false;
    private long lastTouchAt = 0;
    private long disconnectedSince = 0;
    private float appliedBrightness = -1f;
    private ToneGenerator tone;
    private long lastBeepAt = 0;
    private final Map<String, Boolean> alertAbove = new HashMap<>();
    private BroadcastReceiver batteryReceiver;

    private AlertDialog dialog;
    private AlertDialog weatherDialog;
    private EditText hostEdit;
    private EditText keyEdit;
    private TextView statusView;
    private TextView noteView;
    private TextView updateStatusView;
    private Button updateOpenBtn;
    private boolean updateChecking = false;
    private boolean updateChecked = false;
    private boolean updateAvailable = false;
    private boolean updateDownloading = false;
    private boolean updateInstalling = false;
    private boolean updateDownloaded = false;
    private boolean installAfterPermission = false;
    private int updateDownloadPct = 0;
    private String updateLatestVersion = "";
    private String updateReleaseUrl = UpdateChecker.RELEASES_URL;
    private String updateError = "";
    private String updateApkUrl = "";
    private String updateApkSha256 = "";
    private long updateApkSize = 0;
    private String pendingApkPath = "";
    private String updateInstallError = "";
    private Button findBtn;
    private String localNote = "";
    private long lastRotateMs = 0;
    private boolean tutorialShown = false;
    private boolean optionsOpen = false;
    private boolean pendingRefresh = false;
    private AlertDialog optionsDialog;
    private boolean discardOptionsSave = false;
    private boolean reportedEditLock = false;

    // Layout undo/redo history
    private final java.util.ArrayList<String> undoStack = new java.util.ArrayList<>();
    private final java.util.ArrayList<String> redoStack = new java.util.ArrayList<>();
    private String historyBaseline = null;
    private static final int HISTORY_LIMIT = 40;

    private final Runnable ticker = new Runnable() {
        @Override public void run() {
            long now = SystemClock.uptimeMillis();
            view.invalidate();
            Layout curL = view == null ? null : view.getLayout();
            if (curL != null && curL.tabletEditLocked != reportedEditLock) setupDeviceInfo();
            updateConnectionPill();
            if (dialog != null && dialog.isShowing()) updateSettingsStatus();
            maybeRotatePage();
            updatePower(now);
            handler.postDelayed(this, 1000);
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        Loc.apply("auto");
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);

        FrameLayout root = new FrameLayout(this);
        view = new DashboardView(this);
        view.setListener(this);
        root.addView(view, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        screensaver = new ScreensaverView(this);
        screensaver.setVisibility(View.GONE);
        screensaver.setListener(new ScreensaverView.Listener() {
            @Override public void onWake() { wakeScreensaver(); }
        });
        root.addView(screensaver, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        tutorialOverlay = new TutorialOverlayView(this);
        tutorialOverlay.setDashboard(view);
        tutorialOverlay.setVisibility(View.GONE);
        root.addView(tutorialOverlay, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        tutorialCard = buildTutorialCard();
        tutorialCard.setVisibility(View.GONE);
        FrameLayout.LayoutParams tlp = new FrameLayout.LayoutParams(dp(360), ViewGroup.LayoutParams.WRAP_CONTENT);
        tlp.gravity = Gravity.TOP | Gravity.CENTER_HORIZONTAL;
        // Sit below the highlighted connection pill at the top center of the screen.
        tlp.topMargin = dp(58);
        root.addView(tutorialCard, tlp);

        setContentView(root);
        applyImmersive();
        root.post(new Runnable() {
            @Override public void run() { applyImmersive(); }
        });
        handler.postDelayed(new Runnable() {
            @Override public void run() { applyImmersive(); }
        }, 800);

        bridge = new BridgeService(this, this);
        String cached = bridge.readCache();
        if (!cached.isEmpty()) {
            Layout l = Layout.parse(cached);
            if (!l.cards.isEmpty() || !l.pages.isEmpty()) { Loc.apply(l.uiLanguage); view.setLayout(l); updateLinkHint(); updateConnectionPill(); }
        }
        resetHistory(view.getLayout());
        Bitmap cachedWp = BridgeService.decodeWallpaper(bridge.readWallpaperBytes());
        if (cachedWp != null) view.setWallpaper(cachedWp);

        batteryReceiver = new BroadcastReceiver() {
            @Override public void onReceive(Context context, Intent intent) {
                int level = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1);
                int scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, 100);
                int status = intent.getIntExtra(BatteryManager.EXTRA_STATUS, -1);
                if (level < 0 || scale <= 0) return;
                if (view != null) view.setBattery(Math.round(level * 100f / scale),
                        status == BatteryManager.BATTERY_STATUS_CHARGING || status == BatteryManager.BATTERY_STATUS_FULL);
            }
        };
        registerReceiver(batteryReceiver, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        lastTouchAt = SystemClock.uptimeMillis();

        bridge.start();
        setupDeviceInfo();
        updateLinkHint();
        updateConnectionPill();
        maybeShowTutorial();
        checkForUpdates(false);
        handler.post(ticker);
    }

    @Override
    public boolean dispatchTouchEvent(android.view.MotionEvent ev) {
        lastTouchAt = SystemClock.uptimeMillis();
        return super.dispatchTouchEvent(ev);
    }

    // ── Screensaver, brightness and alerts ─────────────────────────────────

    private void updatePower(long now) {
        Layout l = view.getLayout();
        if (l == null) return;
        Snapshot s = view.getSnapshot();
        boolean connected = s != null && s.connected;
        if (connected) {
            disconnectedSince = 0;
        } else if (disconnectedSince == 0) {
            disconnectedSince = now;
        }
        boolean show = !connected && l.screensaverEnabled && disconnectedSince > 0
                && now - disconnectedSince >= Math.max(1, l.screensaverDelayMin) * 60000L
                && (dialog == null || !dialog.isShowing()) && !tutorialOverlay.isShown();
        if (show != screensaverOn) setScreensaver(show, l);
        if (screensaverOn && l.pixelShift) {
            if (Calendar.getInstance().get(Calendar.SECOND) == 0) screensaver.invalidate();
        }
        int pct = l.activeBrightness;
        if (screensaverOn) pct = l.screensaverBrightness;
        else if (l.brightnessScheduleEnabled && inSchedule(l, Calendar.getInstance())) pct = l.brightnessScheduleBrightness;
        applyBrightness(pct / 100f);
    }

    private static boolean inSchedule(Layout l, Calendar cal) {
        int m = cal.get(Calendar.HOUR_OF_DAY) * 60 + cal.get(Calendar.MINUTE);
        int start = l.brightnessScheduleStart, end = l.brightnessScheduleEnd;
        if (start == end) return false;
        if (start < end) return m >= start && m < end;
        return m >= start || m < end; // crosses midnight
    }

    private void applyBrightness(float value) {
        if (Math.abs(value - appliedBrightness) < 0.004f) return;
        appliedBrightness = value;
        try {
            WindowManager.LayoutParams lp = getWindow().getAttributes();
            lp.screenBrightness = Math.max(0.01f, Math.min(1f, value));
            getWindow().setAttributes(lp);
        } catch (Exception ignored) { }
    }

    private void setScreensaver(boolean on, Layout l) {
        screensaverOn = on;
        if (screensaver == null) return;
        if (on) {
            screensaver.setLayout(l);
            screensaver.setVisibility(View.VISIBLE);
            screensaver.invalidate();
        } else {
            screensaver.setVisibility(View.GONE);
        }
    }

    private void wakeScreensaver() {
        disconnectedSince = SystemClock.uptimeMillis();
        setScreensaver(false, view.getLayout());
        applyImmersive();
    }

    private void checkAlerts(Snapshot s) {
        Layout l = view.getLayout();
        if (l == null || s == null) return;
        if (!s.connected) { alertAbove.clear(); return; }
        Layout.Profile prof = l.matchProfile(s.game);
        boolean fire = false;
        for (Layout.Card card : l.cardsFor(prof)) {
            for (Layout.SensorSpec sp : card.sensors) {
                if (Double.isNaN(sp.alertThreshold)) continue;
                SensorVal v = s.get(sp.sensorId);
                if (v == null) continue;
                double num = Layout.convertNumeric(v.value, v.unit, sp.convert);
                String key = card.id + "/" + sp.id;
                boolean above = num >= sp.alertThreshold;
                Boolean prev = alertAbove.put(key, above);
                if (prev != null && above && !prev) fire = true;
            }
        }
        if (fire && l.alertSound) beep();
    }

    private void beep() {
        long now = SystemClock.uptimeMillis();
        if (now - lastBeepAt < 1200) return;
        lastBeepAt = now;
        try {
            if (tone == null) tone = new ToneGenerator(AudioManager.STREAM_NOTIFICATION, 75);
            tone.startTone(ToneGenerator.TONE_PROP_BEEP, 180);
        } catch (Exception ignored) { }
    }

    @Override
    protected void onDestroy() {
        handler.removeCallbacks(ticker);
        if (dialog != null) {
            try { dialog.dismiss(); } catch (Exception ignored) { }
            dialog = null;
        }
        if (batteryReceiver != null) {
            try { unregisterReceiver(batteryReceiver); } catch (Exception ignored) { }
            batteryReceiver = null;
        }
        if (tone != null) {
            try { tone.release(); } catch (Exception ignored) { }
            tone = null;
        }
        if (isFinishing() && bridge != null) bridge.stop();
        super.onDestroy();
    }

    @Override
    protected void onResume() {
        super.onResume();
        applyImmersive();
        handler.postDelayed(new Runnable() {
            @Override public void run() { applyImmersive(); }
        }, 350);
        if (updateInstalling) {
            updateInstalling = false;
            refreshUpdateStatus();
        }
        if (installAfterPermission) {
            installAfterPermission = false;
            if (UpdateInstaller.canInstall(this)) tryInstallUpdate();
            else refreshUpdateStatus();
        }
    }

    @Override
    public void onWindowFocusChanged(boolean hasFocus) {
        super.onWindowFocusChanged(hasFocus);
        if (hasFocus) applyImmersive();
    }

    private void applyImmersive() {
        Window w = getWindow();
        if (Build.VERSION.SDK_INT >= 30) {
            w.setDecorFitsSystemWindows(false);
            WindowInsetsController c = w.getInsetsController();
            if (c != null) {
                c.hide(WindowInsets.Type.systemBars());
                c.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
            }
        } else {
            View decor = w.getDecorView();
            decor.setSystemUiVisibility(View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
                    | View.SYSTEM_UI_FLAG_FULLSCREEN
                    | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
                    | View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                    | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION
                    | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN);
        }
    }

    // ── Device report ───────────────────────────────────────────────────────

    private static String safe(String s) { return s == null ? "" : s.trim(); }

    private static String cap(String s) {
        if (s.isEmpty()) return s;
        return Character.toUpperCase(s.charAt(0)) + s.substring(1);
    }

    private void setupDeviceInfo() {
        DisplayMetrics dm = new DisplayMetrics();
        if (Build.VERSION.SDK_INT >= 30 && getDisplay() != null) {
            getDisplay().getRealMetrics(dm);
        } else {
            WindowManager wm = (WindowManager) getSystemService(Context.WINDOW_SERVICE);
            if (wm != null) wm.getDefaultDisplay().getRealMetrics(dm);
        }
        int width = dm.widthPixels, height = dm.heightPixels;
        int dpi = dm.densityDpi;
        Layout curLayout = view == null ? null : view.getLayout();
        boolean editLocked = curLayout != null && curLayout.tabletEditLocked;
        reportedEditLock = editLocked;
        String manufacturer = safe(Build.MANUFACTURER);
        String model = safe(Build.MODEL);
        String device = safe(Build.DEVICE);
        String android = safe(Build.VERSION.RELEASE);
        try {
            JSONObject d = new JSONObject();
            d.put("manufacturer", manufacturer);
            d.put("model", model);
            d.put("device", device);
            d.put("android", android);
            d.put("sdk", Build.VERSION.SDK_INT);
            d.put("width", width);
            d.put("height", height);
            d.put("densityDpi", dpi);
            d.put("density", Math.round(dm.density * 100.0) / 100.0);
            d.put("editLocked", editLocked);
            String shown;
            String mn = manufacturer.toLowerCase(Locale.ROOT);
            if (manufacturer.isEmpty() || mn.equals("unknown")) shown = model;
            else if (model.toLowerCase(Locale.ROOT).contains(mn)) shown = model;
            else shown = cap(manufacturer) + " " + model;
            String text = shown + "\n" + width + " × " + height + " px · " + dpi + " dpi\nAndroid " + android + " (API " + Build.VERSION.SDK_INT + ")";
            bridge.setDeviceInfo(d.toString(), text);
        } catch (Exception ignored) { }
    }

    // ── Bridge callbacks (main thread) ──────────────────────────────────────

    @Override
    public void onSensors(Snapshot s) {
        view.setSensors(s);
        checkAlerts(s);
        updateLinkHint();
        updateConnectionPill();
    }

    @Override
    public void onWallpaper(Bitmap bmp) {
        view.setWallpaper(bmp);
    }

    @Override
    public void onLayout(Layout layout, long rev, boolean fromPush, String note) {
        // Do not swap the layout under an open options dialog. A lock from the PC closes the dialog at once.
        // While dragging, DashboardView keeps the newest layout and applies it when the drag ends.
        if (optionsOpen) {
            if (layout.tabletEditLocked && optionsDialog != null) {
                discardOptionsSave = true;
                try { optionsDialog.dismiss(); } finally { discardOptionsSave = false; }
            }
            if (optionsOpen) { pendingRefresh = true; return; }
        }
        Loc.apply(layout.uiLanguage);
        view.setLayout(layout);
        resetHistory(layout);
        if (layout.tabletEditLocked != reportedEditLock) setupDeviceInfo();
        lastRotateMs = SystemClock.uptimeMillis();
        updateLinkHint();
        updateConnectionPill();
        if (dialog != null && dialog.isShowing()) updateSettingsStatus();
    }

    // ── Dashboard edit mode callbacks ───────────────────────────────────────

    @Override
    public void onEditSensor(final Layout.Card card, final Layout.SensorSpec sensor) {
        openOptionsDialog(true, card, sensor, null);
    }

    @Override
    public void onEditChart(final Layout.Card card, final Layout.Chart chart) {
        openOptionsDialog(false, card, null, chart);
    }

    private void openOptionsDialog(boolean sensor, final Layout.Card card, final Layout.SensorSpec sensorSpec, final Layout.Chart chartSpec) {
        final Layout layout = view.getLayout();
        if (layout == null || card == null) return;
        Snapshot snap = view.getSnapshot();
        java.util.ArrayList<SensorVal> catalog = new java.util.ArrayList<>();
        if (snap != null) catalog.addAll(snap.catalog);
        optionsOpen = true;
        CardOptionsDialog.Callback cb = new CardOptionsDialog.Callback() {
            @Override public void onChanged() {
                if (!discardOptionsSave) {
                    commitHistory();
                    if (bridge != null) bridge.saveLayout(layout.toJsonText());
                }
                view.invalidate();
            }
            @Override public void onDismiss() {
                optionsOpen = false;
                optionsDialog = null;
                if (pendingRefresh) {
                    pendingRefresh = false;
                    if (bridge != null) bridge.refreshNow();
                }
                applyImmersive();
            }
        };
        if (sensor) optionsDialog = CardOptionsDialog.showSensor(this, layout, card, sensorSpec, catalog, cb);
        else optionsDialog = CardOptionsDialog.showChart(this, layout, card, chartSpec, catalog, cb);
    }

    @Override
    public void onLayoutEdited() {
        Layout l = view.getLayout();
        if (l == null) return;
        commitHistory();
        if (bridge != null) bridge.saveLayout(l.toJsonText());
    }

    // ── Layout undo/redo ────────────────────────────────────────────────────

    private void resetHistory(Layout l) {
        undoStack.clear();
        redoStack.clear();
        historyBaseline = l != null ? l.toJsonText() : null;
        updateHistoryButtons();
    }

    private void commitHistory() {
        Layout l = view == null ? null : view.getLayout();
        if (l == null) return;
        String cur = l.toJsonText();
        if (historyBaseline == null) {
            historyBaseline = cur;
            updateHistoryButtons();
            return;
        }
        if (cur.equals(historyBaseline)) return;
        undoStack.add(historyBaseline);
        if (undoStack.size() > HISTORY_LIMIT) undoStack.remove(0);
        redoStack.clear();
        historyBaseline = cur;
        updateHistoryButtons();
    }

    private void updateHistoryButtons() {
        if (view != null) view.setHistoryState(!undoStack.isEmpty(), !redoStack.isEmpty());
    }

    private void applyHistorySnapshot(String json) {
        if (view == null) return;
        Layout restored = Layout.parse(json);
        view.setLayout(restored);
        Loc.apply(restored.uiLanguage);
        historyBaseline = restored.toJsonText();
        if (bridge != null) bridge.saveLayout(historyBaseline);
        if (restored.tabletEditLocked != reportedEditLock) setupDeviceInfo();
        lastRotateMs = SystemClock.uptimeMillis();
        updateLinkHint();
        updateConnectionPill();
        view.invalidate();
        updateHistoryButtons();
    }

    private void undoLayout() {
        if (optionsOpen || view == null || undoStack.isEmpty()) return;
        Layout l = view.getLayout();
        if (l == null) return;
        String cur = l.toJsonText();
        String prev = undoStack.remove(undoStack.size() - 1);
        redoStack.add(cur);
        applyHistorySnapshot(prev);
    }

    private void redoLayout() {
        if (optionsOpen || view == null || redoStack.isEmpty()) return;
        Layout l = view.getLayout();
        if (l == null) return;
        String cur = l.toJsonText();
        String next = redoStack.remove(redoStack.size() - 1);
        undoStack.add(cur);
        applyHistorySnapshot(next);
    }

    @Override
    public void onUndo() { undoLayout(); }

    @Override
    public void onRedo() { redoLayout(); }

    @Override
    public boolean dispatchKeyEvent(KeyEvent event) {
        if (event != null && event.getAction() == KeyEvent.ACTION_DOWN && event.isCtrlPressed() && !optionsOpen) {
            boolean settingsOpen = (dialog != null && dialog.isShowing()) || (weatherDialog != null && weatherDialog.isShowing());
            if (!settingsOpen) {
                int kc = event.getKeyCode();
                if (kc == KeyEvent.KEYCODE_Z && !event.isShiftPressed()) { undoLayout(); return true; }
                if (kc == KeyEvent.KEYCODE_Y || (kc == KeyEvent.KEYCODE_Z && event.isShiftPressed())) { redoLayout(); return true; }
            }
        }
        return super.dispatchKeyEvent(event);
    }

    @Override
    public void onHostChanged(String host) {
        if (dialog != null && dialog.isShowing() && hostEdit != null) {
            String cur = hostEdit.getText().toString().trim();
            if (cur.isEmpty() || (!hostEdit.hasFocus() && !cur.equals(host))) {
                hostEdit.setText(host);
                hostEdit.setSelection(hostEdit.getText().length());
            }
        }
        updateLinkHint();
        updateConnectionPill();
    }

    @Override
    public void onLinkChanged() {
        updateLinkHint();
        updateConnectionPill();
        if (dialog != null && dialog.isShowing()) updateSettingsStatus();
    }

    @Override
    public void onDiscoverFinished(String found) {
        if (dialog == null || !dialog.isShowing()) return;
        if (findBtn != null) {
            findBtn.setEnabled(true);
            findBtn.setText(Loc.t("Find bridge"));
        }
        if (found != null) {
            if (hostEdit != null) {
                hostEdit.setText(found);
                hostEdit.setSelection(hostEdit.getText().length());
            }
            localNote = Loc.t("Found ") + found + Loc.t(". Press Save & Connect.");
        } else {
            localNote = Loc.t("No bridge found. Enter the address by hand.");
        }
        updateSettingsStatus();
    }

    private void updateConnectionPill() {
        if (view == null || bridge == null) return;
        view.setConnectionStatus(bridge.isConnected(), bridge.isSearching(), bridge.sensorCount(),
                bridge.latencyMs(), bridge.host());
    }

    private void updateLinkHint() {
        Snapshot s = view.getSnapshot();
        String h = bridge == null ? "" : bridge.host();
        if (s != null && s.connected) {
            view.setLinkHint(Loc.t("Push a layout from the companion app on your PC."));
        } else if (h == null || h.isEmpty()) {
            view.setLinkHint(Loc.t("Tap the connection pill to set the PC bridge IP address."));
        } else {
            view.setLinkHint(Loc.t("Connecting to ") + h + "...");
        }
    }

    private void maybeRotatePage() {
        Layout l = view.getLayout();
        if (l == null || bridge == null || !bridge.isConnected()) return;
        Layout.Profile prof = view.currentProfile();
        int rotateSec = l.effectivePageRotateSec(prof);
        if (rotateSec <= 0) return;
        List<Layout.Page> pages = l.pagesFor(prof);
        if (pages.size() < 2) return;
        long now = SystemClock.uptimeMillis();
        if (now - lastRotateMs >= rotateSec * 1000L) {
            lastRotateMs = now;
            view.advancePage();
        }
    }

    // ── First-launch tutorial ───────────────────────────────────────────────

    private LinearLayout buildTutorialCard() {
        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setPadding(dp(20), dp(16), dp(20), dp(16));
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(0xFF0F172A);
        bg.setCornerRadius(dp(16));
        bg.setStroke(Math.max(1, dp(1)), 0xFF67E8F9);
        card.setBackground(bg);
        card.setElevation(dp(10));

        TextView eyebrow = new TextView(this);
        eyebrow.setText(Loc.t("FIRST STEP"));
        eyebrow.setTextColor(0xFF67E8F9);
        eyebrow.setTextSize(TypedValue.COMPLEX_UNIT_SP, 10.5f);
        eyebrow.setTypeface(Typeface.DEFAULT_BOLD);
        eyebrow.setLetterSpacing(0.12f);
        card.addView(eyebrow);

        TextView title = new TextView(this);
        title.setText(Loc.t("Set the dashboard IP address"));
        title.setTextColor(0xFFF0FDFA);
        title.setTextSize(TypedValue.COMPLEX_UNIT_SP, 18f);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(6);
        card.addView(title, lp);

        TextView body = new TextView(this);
        body.setText(Loc.t("This tablet shows live sensor data from your PC. Tap the connection pill at the top center of the screen to enter the PC bridge IP address (for example 192.168.1.50:8765)."));
        body.setTextColor(0xFFCBD5E1);
        body.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f);
        body.setLineSpacing(dp(2), 1.0f);
        lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(8);
        card.addView(body, lp);

        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(14);
        card.addView(row, lp);
        Button setBtn = makeBtn(Loc.t("Set IP address"), true);
        row.addView(setBtn, btnLp(1f, 0));
        Button laterBtn = makeBtn(Loc.t("Later"), false);
        row.addView(laterBtn, btnLp(1f, 8));

        setBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                dismissTutorial();
                showSettings();
            }
        });
        laterBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                dismissTutorial();
            }
        });
        return card;
    }

    private void maybeShowTutorial() {
        if (tutorialShown) return;
        SharedPreferences prefs = getSharedPreferences(PREFS, MODE_PRIVATE);
        if (prefs.getBoolean(PREF_TUTORIAL_SEEN, false)) return;
        tutorialShown = true;
        handler.postDelayed(new Runnable() {
            @Override public void run() {
                if (isFinishing() || isDestroyed()) return;
                if (getSharedPreferences(PREFS, MODE_PRIVATE).getBoolean(PREF_TUTORIAL_SEEN, false)) return;
                tutorialOverlay.setVisibility(View.VISIBLE);
                tutorialCard.setVisibility(View.VISIBLE);
                tutorialCard.setAlpha(0f);
                tutorialCard.animate().alpha(1f).setDuration(220).start();
                tutorialOverlay.invalidate();
                applyImmersive();
            }
        }, 450);
    }

    private void dismissTutorial() {
        tutorialShown = true;
        try {
            getSharedPreferences(PREFS, MODE_PRIVATE).edit().putBoolean(PREF_TUTORIAL_SEEN, true).apply();
        } catch (Exception ignored) { }
        if (tutorialOverlay != null) tutorialOverlay.setVisibility(View.GONE);
        if (tutorialCard != null) tutorialCard.setVisibility(View.GONE);
    }

    // ── Connection popup (opened from the status pill) ──────────────────────

    @Override
    public void onConnectionTap() {
        showSettings();
    }

    // ── Weather details popup (opened by tapping the weather in the top bar) ──

    private GradientDrawable roundedBg(int color, int radiusDp, int strokeColor) {
        GradientDrawable g = new GradientDrawable();
        g.setColor(color);
        g.setCornerRadius(dp(radiusDp));
        if (strokeColor != 0) g.setStroke(Math.max(1, dp(1)), strokeColor);
        return g;
    }

    private TextView weatherLabel(String text, int color, float sp, boolean bold) {
        TextView t = new TextView(this);
        t.setText(text);
        t.setTextColor(color);
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, sp);
        if (bold) t.setTypeface(Typeface.DEFAULT_BOLD);
        return t;
    }

    private void addWeatherStat(LinearLayout parent, String label, String value) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setPadding(0, dp(5), 0, dp(5));
        TextView l = weatherLabel(label, 0xFF94A3B8, 13f, false);
        row.addView(l, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        TextView v = weatherLabel(value, 0xFFF8FAFC, 13f, true);
        v.setGravity(Gravity.END);
        row.addView(v);
        parent.addView(row);
    }

    private String weatherDayLabel(String raw) {
        if (raw == null || raw.isEmpty()) return "";
        try {
            SimpleDateFormat in = new SimpleDateFormat("yyyy-MM-dd", Locale.ROOT);
            Date d = in.parse(raw);
            if (d == null) return raw;
            Locale loc = "fi".equals(Loc.lang) ? new Locale("fi", "FI") : Locale.ENGLISH;
            return new SimpleDateFormat("EEE d.M.", loc).format(d);
        } catch (Exception e) {
            return raw;
        }
    }

    private String fmt1(double v) {
        if (Double.isNaN(v) || Double.isInfinite(v)) return "--";
        return String.format(Locale.US, "%.1f", v);
    }

    @Override
    public void onWeatherTap() {
        if (weatherDialog != null && weatherDialog.isShowing()) return;
        Snapshot snap = view.getSnapshot();
        WeatherInfo w = snap == null ? null : snap.weather;
        if (w == null || !w.valid) return;

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(dp(20), dp(16), dp(20), dp(14));
        root.setBackgroundColor(0x00000000);

        LinearLayout head = new LinearLayout(this);
        head.setOrientation(LinearLayout.HORIZONTAL);
        head.setGravity(Gravity.CENTER_VERTICAL);
        TextView icon = weatherLabel(Layout.weatherIcon(w.code, w.day), 0xFFF0FDFA, 34f, false);
        head.addView(icon);
        LinearLayout headCol = new LinearLayout(this);
        headCol.setOrientation(LinearLayout.VERTICAL);
        LinearLayout.LayoutParams hclp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        hclp.leftMargin = dp(12);
        String city = w.city == null ? "" : w.city.trim();
        String titleTxt = Loc.t("Weather") + (city.isEmpty() ? "" : " · " + city);
        headCol.addView(weatherLabel(titleTxt, 0xFFF0FDFA, 18f, true));
        headCol.addView(weatherLabel(Layout.weatherText(w.code), 0xFF9CA3AF, 13f, false));
        head.addView(headCol, hclp);
        root.addView(head);

        LinearLayout tempRow = new LinearLayout(this);
        tempRow.setOrientation(LinearLayout.HORIZONTAL);
        tempRow.setGravity(Gravity.BOTTOM);
        LinearLayout.LayoutParams trlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        trlp.topMargin = dp(10);
        TextView bigTemp = weatherLabel(Layout.tempText(w.tempC) + "°C", 0xFF67E8F9, 38f, true);
        tempRow.addView(bigTemp);
        if (Double.isFinite(w.feelsC)) {
            TextView feels = weatherLabel(Loc.t("Feels like") + " " + Layout.tempText(w.feelsC) + "°C", 0xFFCBD5E1, 13f, false);
            LinearLayout.LayoutParams flp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            flp.leftMargin = dp(12);
            flp.bottomMargin = dp(6);
            tempRow.addView(feels, flp);
        }
        root.addView(tempRow, trlp);

        ScrollView scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        LinearLayout content = new LinearLayout(this);
        content.setOrientation(LinearLayout.VERTICAL);
        scroll.addView(content, new ScrollView.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        LinearLayout.LayoutParams slp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f);
        slp.topMargin = dp(6);
        root.addView(scroll, slp);

        boolean hasStats = Double.isFinite(w.feelsC) || Double.isFinite(w.humidity) || Double.isFinite(w.windKmh)
                || Double.isFinite(w.precipMm) || Double.isFinite(w.pressureHpa);
        if (hasStats) {
            LinearLayout stats = new LinearLayout(this);
            stats.setOrientation(LinearLayout.VERTICAL);
            stats.setBackground(roundedBg(0xFF1E293B, 12, 0xFF334155));
            stats.setPadding(dp(14), dp(8), dp(14), dp(8));
            if (Double.isFinite(w.feelsC)) addWeatherStat(stats, Loc.t("Feels like"), Layout.tempText(w.feelsC) + "°C");
            if (Double.isFinite(w.humidity)) addWeatherStat(stats, Loc.t("Humidity"), Math.round(w.humidity) + " %");
            if (Double.isFinite(w.windKmh)) addWeatherStat(stats, Loc.t("Wind"), fmt1(w.windKmh) + " km/h");
            if (Double.isFinite(w.precipMm)) addWeatherStat(stats, Loc.t("Precipitation"), fmt1(w.precipMm) + " mm");
            if (Double.isFinite(w.pressureHpa)) addWeatherStat(stats, Loc.t("Pressure"), Math.round(w.pressureHpa) + " hPa");
            content.addView(stats);
        }

        if (!w.hours.isEmpty()) {
            TextView ht = weatherLabel(Loc.t("Hourly forecast"), 0xFFF0FDFA, 14f, true);
            LinearLayout.LayoutParams htlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            htlp.topMargin = dp(14);
            htlp.bottomMargin = dp(6);
            content.addView(ht, htlp);
            HorizontalScrollView hs = new HorizontalScrollView(this);
            hs.setHorizontalScrollBarEnabled(false);
            LinearLayout hrow = new LinearLayout(this);
            hrow.setOrientation(LinearLayout.HORIZONTAL);
            for (WeatherHour h : w.hours) {
                LinearLayout card = new LinearLayout(this);
                card.setOrientation(LinearLayout.VERTICAL);
                card.setGravity(Gravity.CENTER_HORIZONTAL);
                card.setBackground(roundedBg(0xFF1E293B, 10, 0xFF334155));
                card.setPadding(dp(10), dp(8), dp(10), dp(8));
                LinearLayout.LayoutParams clp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
                clp.rightMargin = dp(8);
                card.addView(weatherLabel(h.time, 0xFF94A3B8, 11f, false));
                TextView hi = weatherLabel(Layout.weatherIcon(h.code, true), 0xFFF8FAFC, 20f, false);
                hi.setPadding(0, dp(3), 0, dp(2));
                card.addView(hi);
                card.addView(weatherLabel(Layout.tempText(h.tempC) + "°", 0xFFF8FAFC, 14f, true));
                if (h.precipProb >= 0) {
                    TextView hp = weatherLabel(h.precipProb + "%", 0xFF67E8F9, 10.5f, false);
                    hp.setPadding(0, dp(2), 0, 0);
                    card.addView(hp);
                }
                hrow.addView(card, clp);
            }
            hs.addView(hrow);
            content.addView(hs);
        }

        if (!w.days.isEmpty()) {
            TextView dt = weatherLabel(Loc.t("Daily forecast"), 0xFFF0FDFA, 14f, true);
            LinearLayout.LayoutParams dtlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            dtlp.topMargin = dp(14);
            dtlp.bottomMargin = dp(6);
            content.addView(dt, dtlp);
            LinearLayout dcol = new LinearLayout(this);
            dcol.setOrientation(LinearLayout.VERTICAL);
            dcol.setBackground(roundedBg(0xFF1E293B, 12, 0xFF334155));
            dcol.setPadding(dp(14), dp(4), dp(14), dp(4));
            for (WeatherDay d : w.days) {
                LinearLayout row = new LinearLayout(this);
                row.setOrientation(LinearLayout.HORIZONTAL);
                row.setGravity(Gravity.CENTER_VERTICAL);
                row.setPadding(0, dp(7), 0, dp(7));
                TextView dl = weatherLabel(weatherDayLabel(d.date), 0xFFE2E8F0, 13f, true);
                row.addView(dl, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
                TextView di = weatherLabel(Layout.weatherIcon(d.code, true), 0xFFF8FAFC, 19f, false);
                di.setGravity(Gravity.CENTER);
                row.addView(di, new LinearLayout.LayoutParams(dp(44), ViewGroup.LayoutParams.WRAP_CONTENT));
                TextView dmin = weatherLabel(Layout.tempText(d.minC) + "°", 0xFF94A3B8, 13f, false);
                dmin.setGravity(Gravity.END);
                row.addView(dmin, new LinearLayout.LayoutParams(dp(48), ViewGroup.LayoutParams.WRAP_CONTENT));
                TextView dmax = weatherLabel(Layout.tempText(d.maxC) + "°", 0xFFF8FAFC, 13f, true);
                dmax.setGravity(Gravity.END);
                row.addView(dmax, new LinearLayout.LayoutParams(dp(48), ViewGroup.LayoutParams.WRAP_CONTENT));
                dcol.addView(row);
            }
            content.addView(dcol);
        }

        if (!hasStats && w.hours.isEmpty() && w.days.isEmpty()) {
            content.addView(weatherLabel(Loc.t("No weather data"), 0xFF94A3B8, 13f, false));
        }

        Button closeBtn = makeBtn(Loc.t("Close"), false);
        LinearLayout.LayoutParams cblp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(40));
        cblp.topMargin = dp(10);
        root.addView(closeBtn, cblp);
        closeBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                if (weatherDialog != null) weatherDialog.dismiss();
            }
        });

        AlertDialog.Builder ab = new AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert);
        ab.setView(root);
        final AlertDialog dlg = ab.create();
        weatherDialog = dlg;
        dlg.setCanceledOnTouchOutside(true);
        Window dw = dlg.getWindow();
        if (dw != null) {
            dw.clearFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND);
            dw.addFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND);
            WindowManager.LayoutParams wlp = dw.getAttributes();
            wlp.dimAmount = 0.55f;
            dw.setAttributes(wlp);
        }
        dlg.setOnDismissListener(new DialogInterface.OnDismissListener() {
            @Override public void onDismiss(DialogInterface di) {
                if (weatherDialog == dlg) weatherDialog = null;
                applyImmersive();
            }
        });
        dlg.show();
        if (dw != null) {
            dw.setBackgroundDrawable(roundedBg(0xFF0F172A, 16, 0xFF334155));
            int screenW = getResources().getDisplayMetrics().widthPixels;
            int screenH = getResources().getDisplayMetrics().heightPixels;
            int wpx = Math.min((int) (screenW * 0.62), dp(560));
            wpx = Math.min(wpx, screenW - dp(24));
            wpx = Math.max(wpx, Math.min(screenW - dp(24), dp(320)));
            int hpx = Math.min((int) (screenH * 0.86), dp(720));
            dw.setLayout(wpx, hpx);
        }
    }

    private int dp(float v) {
        return Math.round(v * getResources().getDisplayMetrics().density);
    }

    private Button makeBtn(String text, boolean primary) {
        Button b = new Button(this);
        b.setText(text);
        b.setAllCaps(false);
        b.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13.5f);
        b.setTextColor(primary ? 0xFF042F3A : 0xFFE2E8F0);
        b.setTypeface(Typeface.DEFAULT_BOLD);
        GradientDrawable g = new GradientDrawable();
        g.setCornerRadius(dp(10));
        g.setColor(primary ? 0xFF67E8F9 : 0xFF1E293B);
        g.setStroke(Math.max(1, dp(1)), primary ? 0xFF67E8F9 : 0xFF334155);
        b.setBackground(g);
        b.setPadding(dp(10), 0, dp(10), 0);
        b.setMinHeight(0);
        b.setMinWidth(0);
        b.setMinimumHeight(0);
        b.setMinimumWidth(0);
        b.setStateListAnimator(null);
        return b;
    }

    private LinearLayout.LayoutParams btnLp(float weight, int leftMarginDp) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, dp(40), weight);
        lp.leftMargin = dp(leftMarginDp);
        return lp;
    }

    private void hideKeyboard(View target) {
        try {
            InputMethodManager imm = (InputMethodManager) getSystemService(Context.INPUT_METHOD_SERVICE);
            if (imm != null && target != null) imm.hideSoftInputFromWindow(target.getWindowToken(), 0);
        } catch (Exception ignored) { }
    }

    private void showSettings() {
        if (dialog != null && dialog.isShowing()) return;
        localNote = "";

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(dp(18), dp(16), dp(18), dp(16));
        root.setBackgroundColor(0x00000000);

        TextView title = new TextView(this);
        title.setText(Loc.t("Bridge connection"));
        title.setTextColor(0xFFF0FDFA);
        title.setTextSize(TypedValue.COMPLEX_UNIT_SP, 18);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        root.addView(title);

        TextView lbl = new TextView(this);
        lbl.setText(Loc.t("PC bridge IP address (IP:port)"));
        lbl.setTextColor(0xFF9CA3AF);
        lbl.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(10);
        root.addView(lbl, lp);

        hostEdit = new EditText(this);
        hostEdit.setSingleLine(true);
        hostEdit.setSelectAllOnFocus(false);
        hostEdit.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        hostEdit.setImeOptions(android.view.inputmethod.EditorInfo.IME_ACTION_DONE);
        hostEdit.setHint("192.168.1.50:8765");
        hostEdit.setTextColor(0xFFF8FAFC);
        hostEdit.setHintTextColor(0xFF64748B);
        hostEdit.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14.5f);
        GradientDrawable editBg = new GradientDrawable();
        editBg.setCornerRadius(dp(8));
        editBg.setColor(0xFF1E293B);
        editBg.setStroke(Math.max(1, dp(1)), 0xFF334155);
        hostEdit.setBackground(editBg);
        hostEdit.setPadding(dp(12), dp(9), dp(12), dp(9));
        String curHost = bridge.host();
        hostEdit.setText(curHost);
        hostEdit.setSelection(hostEdit.getText().length());
        lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(5);
        root.addView(hostEdit, lp);

        TextView keyLbl = new TextView(this);
        keyLbl.setText(Loc.t("Access key (optional)"));
        keyLbl.setTextColor(0xFF9CA3AF);
        keyLbl.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f);
        lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(10);
        root.addView(keyLbl, lp);

        keyEdit = new EditText(this);
        keyEdit.setSingleLine(true);
        keyEdit.setSelectAllOnFocus(false);
        keyEdit.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD);
        keyEdit.setImeOptions(android.view.inputmethod.EditorInfo.IME_ACTION_DONE);
        keyEdit.setHint(Loc.t("Leave empty = no key"));
        keyEdit.setTextColor(0xFFF8FAFC);
        keyEdit.setHintTextColor(0xFF64748B);
        keyEdit.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14.5f);
        GradientDrawable keyBg = new GradientDrawable();
        keyBg.setCornerRadius(dp(8));
        keyBg.setColor(0xFF1E293B);
        keyBg.setStroke(Math.max(1, dp(1)), 0xFF334155);
        keyEdit.setBackground(keyBg);
        keyEdit.setPadding(dp(12), dp(9), dp(12), dp(9));
        keyEdit.setText(bridge.accessKey());
        keyEdit.setSelection(keyEdit.getText().length());
        lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(5);
        root.addView(keyEdit, lp);

        LinearLayout row1 = new LinearLayout(this);
        row1.setOrientation(LinearLayout.HORIZONTAL);
        lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(11);
        root.addView(row1, lp);
        Button saveBtn = makeBtn(Loc.t("Save & Connect"), true);
        row1.addView(saveBtn, btnLp(1f, 0));
        findBtn = makeBtn(Loc.t("Find bridge"), false);
        row1.addView(findBtn, btnLp(1f, 8));

        LinearLayout row2 = new LinearLayout(this);
        row2.setOrientation(LinearLayout.HORIZONTAL);
        lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(7);
        root.addView(row2, lp);
        Button refreshBtn = makeBtn(Loc.t("Refresh"), false);
        row2.addView(refreshBtn, btnLp(1f, 0));
        Button closeBtn = makeBtn(Loc.t("Close"), false);
        row2.addView(closeBtn, btnLp(1f, 8));

        statusView = new TextView(this);
        statusView.setTextColor(0xFFCBD5E1);
        statusView.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
        statusView.setLineSpacing(dp(2), 1.0f);
        lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(11);
        root.addView(statusView, lp);

        noteView = new TextView(this);
        noteView.setTextColor(0xFF67E8F9);
        noteView.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
        lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(6);
        root.addView(noteView, lp);

        TextView updTitle = new TextView(this);
        updTitle.setText(Loc.t("Updates"));
        updTitle.setTextColor(0xFFF0FDFA);
        updTitle.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13.5f);
        updTitle.setTypeface(Typeface.DEFAULT_BOLD);
        lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(12);
        root.addView(updTitle, lp);

        updateStatusView = new TextView(this);
        updateStatusView.setTextColor(0xFFCBD5E1);
        updateStatusView.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
        lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(3);
        root.addView(updateStatusView, lp);

        LinearLayout updRow = new LinearLayout(this);
        updRow.setOrientation(LinearLayout.HORIZONTAL);
        lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(7);
        root.addView(updRow, lp);
        Button checkUpdBtn = makeBtn(Loc.t("Check for updates"), false);
        updRow.addView(checkUpdBtn, btnLp(1f, 0));
        updateOpenBtn = makeBtn(Loc.t("Open release page"), false);
        updRow.addView(updateOpenBtn, btnLp(1f, 8));
        checkUpdBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) { checkForUpdates(true); }
        });
        updateOpenBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                if (updateDownloaded && !pendingApkPath.isEmpty()) tryInstallUpdate();
                else openReleasePage();
            }
        });

        saveBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                saveAndConnect();
            }
        });
        hostEdit.setOnEditorActionListener(new TextView.OnEditorActionListener() {
            @Override public boolean onEditorAction(TextView v, int actionId, android.view.KeyEvent event) {
                saveAndConnect();
                return true;
            }
        });
        keyEdit.setOnEditorActionListener(new TextView.OnEditorActionListener() {
            @Override public boolean onEditorAction(TextView v, int actionId, android.view.KeyEvent event) {
                saveAndConnect();
                return true;
            }
        });
        findBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                findBtn.setEnabled(false);
                findBtn.setText(Loc.t("Searching…"));
                localNote = Loc.t("Searching for the bridge on the local network…");
                updateSettingsStatus();
                bridge.discoverOnce();
            }
        });
        refreshBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                localNote = "";
                bridge.refreshNow();
                updateSettingsStatus();
            }
        });
        closeBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                dismissSettings();
            }
        });

        AlertDialog.Builder ab = new AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert);
        ab.setView(root);
        final AlertDialog dlg = ab.create();
        dialog = dlg;
        dlg.setCanceledOnTouchOutside(true);
        Window dw = dlg.getWindow();
        if (dw != null) {
            dw.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE);
            dw.clearFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND);
            dw.addFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND);
            WindowManager.LayoutParams wlp = dw.getAttributes();
            wlp.dimAmount = 0.55f;
            dw.setAttributes(wlp);
        }
        dlg.setOnDismissListener(new DialogInterface.OnDismissListener() {
            @Override public void onDismiss(DialogInterface di) {
                hideKeyboard(hostEdit);
                if (dialog == dlg) dialog = null;
                hostEdit = null;
                statusView = null;
                noteView = null;
                updateStatusView = null;
                updateOpenBtn = null;
                findBtn = null;
                applyImmersive();
            }
        });
        dlg.show();
        if (dw != null) {
            GradientDrawable bg = new GradientDrawable();
            bg.setColor(0xFF0F172A);
            bg.setCornerRadius(dp(16));
            bg.setStroke(Math.max(1, dp(1)), 0xFF334155);
            dw.setBackgroundDrawable(bg);
            int screenW = getResources().getDisplayMetrics().widthPixels;
            int screenH = getResources().getDisplayMetrics().heightPixels;
            int w = Math.min((int) (screenW * 0.55), dp(460));
            w = Math.min(w, screenW - dp(24));
            w = Math.max(w, Math.min(screenW - dp(24), dp(310)));
            int maxH = Math.max(dp(200), (int) (screenH * 0.86));
            dw.setLayout(w, ViewGroup.LayoutParams.WRAP_CONTENT);
            // Keep the compact popup usable on short landscape screens.
            root.setMinimumWidth(0);
            root.setMinimumHeight(0);
            dw.getDecorView().setMinimumHeight(0);
            if (maxH > 0) { /* height stays wrap_content; adjustResize keeps buttons visible */ }
        }
        updateSettingsStatus();
        refreshUpdateStatus();
    }

    // ── Update check ─────────────────────────────────────────────────────────

    private String appVersion() {
        try {
            return getPackageManager().getPackageInfo(getPackageName(), 0).versionName;
        } catch (Exception e) {
            return "0.0.0";
        }
    }

    private void checkForUpdates(final boolean manual) {
        if (updateChecking || updateDownloading || updateInstalling) return;
        updateChecking = true;
        updateError = "";
        updateInstallError = "";
        refreshUpdateStatus();
        UpdateChecker.check(appVersion(), new UpdateChecker.Callback() {
            @Override public void onResult(UpdateChecker.Result r) {
                updateChecking = false;
                updateChecked = r.ok;
                updateAvailable = r.ok && r.updateAvailable;
                updateLatestVersion = r.latestVersion == null ? "" : r.latestVersion;
                updateReleaseUrl = (r.releaseUrl == null || r.releaseUrl.isEmpty()) ? UpdateChecker.RELEASES_URL : r.releaseUrl;
                updateApkUrl = r.apkUrl == null ? "" : r.apkUrl;
                updateApkSha256 = r.apkSha256 == null ? "" : r.apkSha256;
                updateApkSize = r.apkSize;
                updateError = r.ok ? "" : (r.error == null ? "" : r.error);
                updateDownloading = false;
                updateInstalling = false;
                updateDownloaded = false;
                updateDownloadPct = 0;
                pendingApkPath = "";
                installAfterPermission = false;
                refreshUpdateStatus();
                if (updateAvailable) {
                    Toast.makeText(MainActivity.this, Loc.t("Update available: ") + "v" + updateLatestVersion, Toast.LENGTH_LONG).show();
                    if (!updateApkUrl.isEmpty()) startUpdateDownload();
                } else if (manual) {
                    Toast.makeText(MainActivity.this, r.ok ? Loc.t("You have the latest version.") : Loc.t("Could not check for updates."), Toast.LENGTH_SHORT).show();
                }
            }
        });
    }

    private void startUpdateDownload() {
        if (updateDownloading || updateInstalling || updateApkUrl.isEmpty()) return;
        updateDownloading = true;
        updateDownloadPct = 0;
        updateDownloaded = false;
        updateInstallError = "";
        pendingApkPath = "";
        refreshUpdateStatus();
        UpdateInstaller.download(this, updateApkUrl, updateApkSize, updateApkSha256,
            new UpdateInstaller.Progress() {
                @Override public void onProgress(long done, long total) {
                    int pct = total > 0 ? (int) Math.min(100, done * 100 / total) : 0;
                    if (pct != updateDownloadPct) {
                        updateDownloadPct = pct;
                        refreshUpdateStatus();
                    }
                }
            },
            new UpdateInstaller.Callback() {
                @Override public void onDone(File apk, String error) {
                    updateDownloading = false;
                    if (error != null || apk == null) {
                        updateInstallError = error == null ? "error" : error;
                        updateDownloaded = false;
                        pendingApkPath = "";
                        refreshUpdateStatus();
                        Toast.makeText(MainActivity.this, Loc.t("Could not download the update."), Toast.LENGTH_LONG).show();
                        return;
                    }
                    updateDownloadPct = 100;
                    updateDownloaded = true;
                    pendingApkPath = apk.getAbsolutePath();
                    updateInstallError = "";
                    refreshUpdateStatus();
                    tryInstallUpdate();
                }
            });
    }

    private void tryInstallUpdate() {
        if (pendingApkPath == null || pendingApkPath.isEmpty()) return;
        File apk = new File(pendingApkPath);
        if (!apk.exists()) {
            updateDownloaded = false;
            updateInstallError = Loc.t("The update file is missing.");
            refreshUpdateStatus();
            return;
        }
        if (!UpdateInstaller.canInstall(this)) {
            installAfterPermission = true;
            refreshUpdateStatus();
            Toast.makeText(this, Loc.t("Allow app installs for Hardware Monitor, then return to continue."), Toast.LENGTH_LONG).show();
            UpdateInstaller.openInstallPermissionSettings(this);
            return;
        }
        updateInstalling = true;
        updateInstallError = "";
        refreshUpdateStatus();
        try {
            UpdateInstaller.install(this, apk);
        } catch (Exception e) {
            updateInstalling = false;
            String msg = e.getMessage() == null ? e.getClass().getSimpleName() : e.getMessage();
            updateInstallError = msg;
            refreshUpdateStatus();
            Toast.makeText(this, Loc.t("Could not install the update.") + " (" + msg + ")", Toast.LENGTH_LONG).show();
        }
    }

    private void refreshUpdateStatus() {
        boolean canInstallBtn = updateDownloaded && !updateInstalling && pendingApkPath != null && !pendingApkPath.isEmpty();
        if (updateOpenBtn != null) updateOpenBtn.setText(Loc.t(canInstallBtn ? "Install update" : "Open release page"));
        if (updateStatusView == null) return;
        String cur = "v" + appVersion();
        if (updateChecking) {
            updateStatusView.setText(Loc.t("Checking for updates…"));
            updateStatusView.setTextColor(0xFF94A3B8);
        } else if (updateDownloading) {
            updateStatusView.setText(Loc.t("Downloading update…") + " v" + updateLatestVersion + " · " + updateDownloadPct + "%");
            updateStatusView.setTextColor(0xFF67E8F9);
        } else if (updateInstalling) {
            updateStatusView.setText(Loc.t("Installing update…") + " v" + updateLatestVersion);
            updateStatusView.setTextColor(0xFF67E8F9);
        } else if (installAfterPermission) {
            updateStatusView.setText(Loc.t("Allow app installs to finish the update."));
            updateStatusView.setTextColor(0xFFFBBF24);
        } else if (updateAvailable && !updateInstallError.isEmpty()) {
            updateStatusView.setText(Loc.t("Update available: ") + "v" + updateLatestVersion + " · " + Loc.t("Update failed: ") + updateInstallError);
            updateStatusView.setTextColor(0xFFF87171);
        } else if (updateAvailable) {
            String text = Loc.t("Update available: ") + "v" + updateLatestVersion + " (" + Loc.t("current: ") + cur + ")";
            if (updateDownloaded) text += " · " + Loc.t("Ready to install.");
            else if (updateApkUrl.isEmpty()) text += " " + Loc.t("Open the release page to install it.");
            updateStatusView.setText(text);
            updateStatusView.setTextColor(0xFF67E8F9);
        } else if (updateChecked) {
            updateStatusView.setText(Loc.t("You have the latest version.") + " (" + cur + ")");
            updateStatusView.setTextColor(0xFF94A3B8);
        } else if (!updateError.isEmpty()) {
            updateStatusView.setText(Loc.t("Could not check for updates.") + " (" + updateError + ")");
            updateStatusView.setTextColor(0xFFF87171);
        } else {
            updateStatusView.setText(Loc.t("Current version: ") + cur);
            updateStatusView.setTextColor(0xFF94A3B8);
        }
    }

    private void openReleasePage() {
        try {
            startActivity(new Intent(Intent.ACTION_VIEW, android.net.Uri.parse(updateReleaseUrl)));
        } catch (Exception ignored) { }
    }

    private void saveAndConnect() {
        if (hostEdit == null) return;
        String h = BridgeService.normalizeHost(hostEdit.getText().toString());
        if (h.isEmpty()) {
            localNote = Loc.t("Enter the bridge address first.");
            updateSettingsStatus();
            return;
        }
        if (!h.contains(":")) h = h + ":8765";
        String key = keyEdit != null ? keyEdit.getText().toString().trim() : "";
        bridge.setHost(h);
        bridge.setAccessKey(key);
        localNote = Loc.t("Connecting to ") + h + "…";
        hideKeyboard(hostEdit);
        String now = bridge.host();
        if (!now.isEmpty() && !now.equals(hostEdit.getText().toString().trim())) {
            hostEdit.setText(now);
            hostEdit.setSelection(hostEdit.getText().length());
        }
        updateSettingsStatus();
    }

    private void dismissSettings() {
        if (dialog != null) {
            try { dialog.dismiss(); } catch (Exception ignored) { }
        }
    }

    private void updateSettingsStatus() {
        if (dialog == null || !dialog.isShowing() || statusView == null) return;
        StringBuilder sb = new StringBuilder();
        String h = bridge.host();
        sb.append(Loc.t("Bridge: ")).append(h.isEmpty() ? Loc.t("searching on the local network…") : h).append('\n');
        if (bridge.isConnected()) {
            sb.append(Loc.t("Connected · ")).append(bridge.sensorCount()).append(Loc.t(" sensors")).append(" · ").append(bridge.latencyMs()).append(" ms");
            long rev = bridge.revision();
            if (rev >= 0) sb.append(Loc.t(" · layout rev ")).append(rev);
            sb.append('\n');
        } else if (bridge.isSearching()) {
            sb.append(Loc.t("Searching for the bridge…")).append('\n');
        } else {
            sb.append(Loc.t("Not connected"));
            String err = bridge.error();
            if (err != null && !err.isEmpty()) sb.append(" · ").append(err);
            sb.append('\n');
        }
        String dt = bridge.deviceText();
        if (dt != null && !dt.isEmpty()) {
            sb.append(Loc.t("Tablet: ")).append(dt.replace("\n", " · ")).append('\n');
        }
        DisplayMetrics dm = getResources().getDisplayMetrics();
        sb.append(Loc.t("View: ")).append(view.getWidth()).append(" × ").append(view.getHeight()).append(" px · ").append(dm.densityDpi).append(" dpi");
        statusView.setText(sb.toString());
        String n = !localNote.isEmpty() ? localNote : bridge.note();
        if (n == null) n = "";
        noteView.setText(n);
        noteView.setVisibility(n.isEmpty() ? View.GONE : View.VISIBLE);
    }
}
