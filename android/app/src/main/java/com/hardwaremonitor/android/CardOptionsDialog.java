package com.hardwaremonitor.android;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.DialogInterface;
import android.graphics.drawable.GradientDrawable;
import android.text.Editable;
import android.text.InputType;
import android.text.TextWatcher;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.view.WindowManager;
import android.widget.AdapterView;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/** Themed dialogs with all options for one sensor or chart block (used by the tablet edit mode). */
final class CardOptionsDialog {
    interface Callback {
        void onChanged();
        void onDismiss();
    }

    private static final String[] FONT_KEYS = {"sm", "md", "lg", "xl"};
    private static final String[] FONT_LABELS = {"Small", "Normal", "Large", "XL"};
    private static final String[] CONVERT_KEYS = {"none", "mhz_to_ghz", "ghz_to_mhz", "c_to_f", "f_to_c", "auto_speed", "bytes_to_mb", "bytes_to_gb", "mb_to_gb", "rpm", "percent", "volts", "watts"};
    private static final String[] CONVERT_LABELS = {"None", "MHz → GHz", "GHz → MHz", "°C → °F", "°F → °C", "Auto speed", "Bytes → MB", "Bytes → GB", "MB → GB", "RPM", "Force %", "Volts", "Watts"};
    private static final String[] DISPLAY_KEYS = {"chart", "gauge", "bar", "stats", "clock", "distribution", "ranking", "multiline", "stacked", "vbar"};
    private static final String[] DISPLAY_LABELS = {"Chart", "Gauge", "Bar", "Quick stats", "Clock", "Distribution", "Ranking", "Multi-line", "Stacked area", "Vertical bar"};
    private static final String[] PROC_KEYS = {"", "none", "cpu", "ram", "gpu", "vram"};
    private static final String[] PROC_LABELS = {"Auto (from title or sensor)", "Off", "CPU", "Memory (RAM)", "GPU", "Memory (VRAM)"};
    private static final int[] HISTORY_VALUES = {0, 1, 5, 15, 60, 180, 360, 1440};
    private static final String[] HISTORY_LABELS = {"Default (chart points)", "Last 1 min", "Last 5 min", "Last 15 min", "Last 1 hour", "Last 3 hours", "Last 6 hours", "Last 24 hours"};
    private static final String[] DEC_LABELS = {"0", "1", "2", "3", "4"};

    private static final int COL_BG = 0xFF0F172A, COL_STROKE = 0xFF334155;
    private static final int COL_TEXT = 0xFFF8FAFC, COL_ACCENT = 0xFF67E8F9, COL_ON_ACCENT = 0xFF042F3A;

    private CardOptionsDialog() {}

    // ── Sensor options ──────────────────────────────────────────────────────

    static AlertDialog showSensor(final Activity act, final Layout layout, final Layout.Card card,
                                  final Layout.SensorSpec s, final List<SensorVal> catalog, final Callback cb) {
        final List<String> chartIds = new ArrayList<>();
        List<String> chartTitles = new ArrayList<>();
        for (Layout.Chart ch : card.charts) {
            chartTitles.add(ch.title == null || ch.title.isEmpty() ? "Chart" : ch.title);
            chartIds.add(ch.id == null ? "" : ch.id);
        }
        String[] linkLabels = new String[chartTitles.size() + 1];
        linkLabels[0] = "— Unassigned —";
        for (int i = 0; i < chartTitles.size(); i++) linkLabels[i + 1] = chartTitles.get(i);
        final int linkCount = linkLabels.length;
        int linkSel = 0;
        for (int i = 0; i < chartIds.size(); i++) if (chartIds.get(i).equals(s.chartId)) linkSel = i + 1;

        final EditText labelEt = edit(act, s.label, "Label", false);
        final String[] picked = {s.sensorId == null ? "" : s.sensorId};
        final Button sensorBtn = pickButton(act, sensorLabel(s.sensorId, catalog));
        final Spinner fontSp = spinner(act, locArray(FONT_LABELS), indexOf(FONT_KEYS, s.fontSize));
        final Spinner decSp = spinner(act, DEC_LABELS, Layout.clamp(s.decimals, 0, 4));
        final Spinner convSp = spinner(act, locArray(CONVERT_LABELS), indexOf(CONVERT_KEYS, s.convert));
        final Spinner linkSp = spinner(act, linkLabels, linkSel);
        final EditText alertEt = edit(act, Double.isNaN(s.alertThreshold) ? "" : trimNum(s.alertThreshold), "none", true);
        final CheckBox sparkCb = check(act, Loc.t("Sparkline"), s.sparkline);
        final CheckBox mmCb = check(act, Loc.t("Show min/max"), layout.hasMinMax(s));
        final CheckBox colorCb = check(act, Loc.t("Enable sensor color"), s.sensorColorEnabled);
        final EditText colorBaseEt = edit(act, s.sensorColorBase == null || s.sensorColorBase.isEmpty() ? "#ffffff" : s.sensorColorBase, "#ffffff", false);
        final LinearLayout thrBox = new LinearLayout(act);
        thrBox.setOrientation(LinearLayout.VERTICAL);
        final List<EditText[]> thrRows = new ArrayList<>();
        for (Layout.Thr t : s.sensorColorThresholds) {
            addThresholdRow(act, thrBox, thrRows, t.value, String.format(Locale.US, "#%06x", t.color & 0xFFFFFF));
        }
        Button addThr = makeBtn(act, Loc.t("Add threshold"), false);
        addThr.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) { addThresholdRow(act, thrBox, thrRows, 80, "#f59e0b"); }
        });

        double[] blk = blockOr(s.blockX, s.blockY, s.blockW, s.blockH, 0.0, 0.80, 0.46, 0.15);
        final EditText bxEt = edit(act, pctText(blk[0]), "0", true);
        final EditText byEt = edit(act, pctText(blk[1]), "0", true);
        final EditText bwEt = edit(act, pctText(blk[2]), "30", true);
        final EditText bhEt = edit(act, pctText(blk[3]), "15", true);

        LinearLayout content = new LinearLayout(act);
        content.setOrientation(LinearLayout.VERTICAL);
        addField(act, content, "Label", labelEt);
        addField(act, content, "Sensor", sensorBtn);
        sensorBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) { pickSensor(act, catalog, picked[0], sensorBtn, picked); }
        });
        addField(act, content, "Font size", fontSp);
        addField(act, content, "Decimals", decSp);
        addField(act, content, "Convert", convSp);
        addField(act, content, "Linked chart", linkSp);
        addField(act, content, "Alert threshold", alertEt);
        addRowCheck(act, content, sparkCb, mmCb);
        addSection(act, content, "Sensor color");
        addField(act, content, null, colorCb);
        addField(act, content, "Base color", colorBaseEt);
        addField(act, content, "Thresholds", thrBox);
        addBtnBlock(act, content, addThr);
        addSection(act, content, "Block position and size (%)");
        LinearLayout blockRow1 = new LinearLayout(act);
        blockRow1.setOrientation(LinearLayout.HORIZONTAL);
        addQuad(act, blockRow1, "X %", bxEt, "Y %", byEt);
        content.addView(blockRow1);
        LinearLayout blockRow2 = new LinearLayout(act);
        blockRow2.setOrientation(LinearLayout.HORIZONTAL);
        addQuad(act, blockRow2, "W %", bwEt, "H %", bhEt);
        content.addView(blockRow2);

        final Runnable apply = new Runnable() {
            @Override public void run() {
                s.label = text(labelEt);
                s.sensorId = picked[0];
                s.fontSize = FONT_KEYS[pos(fontSp, FONT_KEYS.length)];
                s.decimals = pos(decSp, 5);
                s.convert = CONVERT_KEYS[pos(convSp, CONVERT_KEYS.length)];
                int li = pos(linkSp, linkCount);
                s.chartId = li <= 0 || li - 1 >= chartIds.size() ? "" : chartIds.get(li - 1);
                s.alertThreshold = parseNum(alertEt);
                s.sparkline = sparkCb.isChecked();
                layout.minmaxToggles.put(s.id, mmCb.isChecked());
                s.sensorColorEnabled = colorCb.isChecked();
                s.sensorColorBase = text(colorBaseEt).trim();
                s.sensorColorThresholds.clear();
                for (EditText[] pair : thrRows) {
                    double v = parseNum(pair[0]);
                    if (Double.isNaN(v)) continue;
                    s.sensorColorThresholds.add(new Layout.Thr(v, Layout.color(text(pair[1]).trim(), 0xFFF59E0B)));
                }
                s.setBlock(pct(bxEt, 0), pct(byEt, 0), pct(bwEt, 30), pct(bhEt, 15));
                layout.clampAllBlocks(card);
                layout.syncRaw();
            }
        };
        final Runnable duplicate = new Runnable() {
            @Override public void run() { layout.duplicateSensor(card, s); }
        };
        final Runnable delete = new Runnable() {
            @Override public void run() { layout.removeSensor(card, s); }
        };
        return present(act, Loc.t("Sensor options"), content, apply, duplicate, delete, cb);
    }

    // ── Chart options ───────────────────────────────────────────────────────

    static AlertDialog showChart(final Activity act, final Layout layout, final Layout.Card card,
                                 final Layout.Chart ch, final List<SensorVal> catalog, final Callback cb) {
        final EditText titleEt = edit(act, ch.title, "Chart title", false);
        final String[] picked = {ch.sensorId == null ? "" : ch.sensorId};
        final Button sensorBtn = pickButton(act, sensorLabel(ch.sensorId, catalog));
        sensorBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) { pickSensor(act, catalog, picked[0], sensorBtn, picked); }
        });
        final Spinner dispSp = spinner(act, locArray(DISPLAY_LABELS), indexOf(DISPLAY_KEYS, ch.displayType));
        final Spinner procSp = spinner(act, locArray(PROC_LABELS), indexOf(PROC_KEYS, ch.topProcesses == null ? "" : ch.topProcesses.trim().toLowerCase(Locale.ROOT)));
        final EditText procFontEt = edit(act, String.valueOf(Layout.clamp(ch.topProcessFontSize, 50, 200)), "100", true);
        final EditText colorEt = edit(act, ch.color == null || ch.color.isEmpty() ? "#38bdf8" : ch.color, "#38bdf8", false);
        final Spinner fontSp = spinner(act, locArray(FONT_LABELS), indexOf(FONT_KEYS, ch.fontSize));
        final Spinner decSp = spinner(act, DEC_LABELS, Layout.clamp(ch.decimals, 0, 4));
        final Spinner convSp = spinner(act, locArray(CONVERT_LABELS), indexOf(CONVERT_KEYS, ch.convert));
        final EditText lwEt = edit(act, String.valueOf(Layout.clamp(ch.lineWidth, 1, 6)), "2", true);
        final CheckBox fillCb = check(act, Loc.t("Fill area under line"), ch.fill);
        final EditText rminEt = edit(act, Double.isNaN(ch.rangeMin) ? "" : trimNum(ch.rangeMin), Loc.t("Auto"), true);
        final EditText rmaxEt = edit(act, Double.isNaN(ch.rangeMax) ? "" : trimNum(ch.rangeMax), Loc.t("Auto"), true);
        final Spinner histSp = spinner(act, locArray(HISTORY_LABELS), historyIndex(ch.historyMinutes));
        final String[] picked2 = {ch.sensorId2 == null ? "" : ch.sensorId2};
        final Button sensor2Btn = pickButton(act, sensorLabel(picked2[0], catalog));
        sensor2Btn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) { pickSensor(act, catalog, picked2[0], sensor2Btn, picked2); }
        });
        final EditText color2Et = edit(act, ch.color2 == null || ch.color2.isEmpty() ? "#f472b6" : ch.color2, "#f472b6", false);
        final EditText warnEt = edit(act, Double.isNaN(ch.zoneWarn) ? "" : trimNum(ch.zoneWarn), Loc.t("Off"), true);
        final EditText critEt = edit(act, Double.isNaN(ch.zoneCrit) ? "" : trimNum(ch.zoneCrit), Loc.t("Off"), true);

        final boolean hasDyn = ch.dyn != null;
        final CheckBox dynCb = check(act, Loc.t("Enable dynamic color"), hasDyn && ch.dyn.enabled);
        final EditText dynBaseEt = edit(act,
                hasDyn && ch.dyn.baseColor != null && !ch.dyn.baseColor.isEmpty() ? ch.dyn.baseColor
                        : (ch.color == null || ch.color.isEmpty() ? "#38bdf8" : ch.color), "#38bdf8", false);
        final String[] pickedColor = {hasDyn && ch.dyn.colorSensorId != null ? ch.dyn.colorSensorId : ""};
        final Button colorSensorBtn = pickButton(act, sensorLabel(pickedColor[0], catalog));
        colorSensorBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) { pickSensor(act, catalog, pickedColor[0], colorSensorBtn, pickedColor); }
        });
        final Spinner dynConvSp = spinner(act, locArray(CONVERT_LABELS), indexOf(CONVERT_KEYS, hasDyn ? ch.dyn.colorSensorConvert : "none"));
        final LinearLayout dynThrBox = new LinearLayout(act);
        dynThrBox.setOrientation(LinearLayout.VERTICAL);
        final List<EditText[]> dynThrRows = new ArrayList<>();
        if (hasDyn) {
            for (Layout.Thr t : ch.dyn.thresholds) {
                addThresholdRow(act, dynThrBox, dynThrRows, t.value, String.format(Locale.US, "#%06x", t.color & 0xFFFFFF));
            }
        }
        Button addDynThr = makeBtn(act, Loc.t("Add threshold"), false);
        addDynThr.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) { addThresholdRow(act, dynThrBox, dynThrRows, 80, "#f59e0b"); }
        });

        double[] blk = blockOr(ch.blockX, ch.blockY, ch.blockW, ch.blockH, 0.0, 0.0, 1.0, 1.0);
        final EditText bxEt = edit(act, pctText(blk[0]), "0", true);
        final EditText byEt = edit(act, pctText(blk[1]), "0", true);
        final EditText bwEt = edit(act, pctText(blk[2]), "100", true);
        final EditText bhEt = edit(act, pctText(blk[3]), "100", true);

        LinearLayout content = new LinearLayout(act);
        content.setOrientation(LinearLayout.VERTICAL);
        addField(act, content, "Title", titleEt);
        addField(act, content, "Sensor", sensorBtn);
        addField(act, content, "Display type", dispSp);
        addField(act, content, "Compare sensor", sensor2Btn);
        addField(act, content, "Compare color", color2Et);
        addField(act, content, "Top processes", procSp);
        addField(act, content, "Top process font size", procFontEt);
        addField(act, content, "Color", colorEt);
        addField(act, content, "Font size", fontSp);
        addField(act, content, "Decimals", decSp);
        addField(act, content, "Convert", convSp);
        addField(act, content, "Line width", lwEt);
        addField(act, content, null, fillCb);
        LinearLayout rangeRow = new LinearLayout(act);
        rangeRow.setOrientation(LinearLayout.HORIZONTAL);
        addQuad(act, rangeRow, "Range minimum", rminEt, "Range maximum", rmaxEt);
        content.addView(rangeRow);
        LinearLayout zoneRow = new LinearLayout(act);
        zoneRow.setOrientation(LinearLayout.HORIZONTAL);
        addQuad(act, zoneRow, "Warning zone", warnEt, "Critical zone", critEt);
        content.addView(zoneRow);
        addField(act, content, "History window", histSp);
        addSection(act, content, "Dynamic color");
        addField(act, content, null, dynCb);
        addField(act, content, "Base color", dynBaseEt);
        addField(act, content, "Color sensor", colorSensorBtn);
        addField(act, content, "Color sensor convert", dynConvSp);
        addField(act, content, "Thresholds", dynThrBox);
        addBtnBlock(act, content, addDynThr);
        addSection(act, content, "Block position and size (%)");
        LinearLayout blockRow1 = new LinearLayout(act);
        blockRow1.setOrientation(LinearLayout.HORIZONTAL);
        addQuad(act, blockRow1, "X %", bxEt, "Y %", byEt);
        content.addView(blockRow1);
        LinearLayout blockRow2 = new LinearLayout(act);
        blockRow2.setOrientation(LinearLayout.HORIZONTAL);
        addQuad(act, blockRow2, "W %", bwEt, "H %", bhEt);
        content.addView(blockRow2);

        final Runnable apply = new Runnable() {
            @Override public void run() {
                ch.title = text(titleEt);
                ch.sensorId = picked[0];
                ch.displayType = DISPLAY_KEYS[pos(dispSp, DISPLAY_KEYS.length)];
                ch.topProcesses = PROC_KEYS[pos(procSp, PROC_KEYS.length)];
                double pf = parseNum(procFontEt);
                ch.topProcessFontSize = (int) (Double.isNaN(pf) ? 100 : Math.max(50, Math.min(200, pf)));
                String color = text(colorEt).trim();
                ch.color = color.isEmpty() ? "#38bdf8" : color;
                ch.fontSize = FONT_KEYS[pos(fontSp, FONT_KEYS.length)];
                ch.decimals = pos(decSp, 5);
                ch.convert = CONVERT_KEYS[pos(convSp, CONVERT_KEYS.length)];
                double lw = parseNum(lwEt);
                ch.lineWidth = (int) (Double.isNaN(lw) ? 2 : Math.max(1, Math.min(6, lw)));
                ch.fill = fillCb.isChecked();
                ch.rangeMin = parseNum(rminEt);
                ch.rangeMax = parseNum(rmaxEt);
                ch.sensorId2 = picked2[0];
                String c2 = text(color2Et).trim();
                ch.color2 = c2.isEmpty() ? "#f472b6" : c2;
                ch.zoneWarn = parseNum(warnEt);
                ch.zoneCrit = parseNum(critEt);
                ch.historyMinutes = HISTORY_VALUES[pos(histSp, HISTORY_VALUES.length)];
                boolean dynOn = dynCb.isChecked();
                boolean anyDyn = dynOn || !pickedColor[0].isEmpty() || !dynThrRows.isEmpty();
                if (anyDyn) {
                    Layout.DynamicColor d = new Layout.DynamicColor();
                    d.enabled = dynOn;
                    String db = text(dynBaseEt).trim();
                    d.baseColor = db.isEmpty() ? ch.color : db;
                    d.colorSensorId = pickedColor[0];
                    d.colorSensorConvert = CONVERT_KEYS[pos(dynConvSp, CONVERT_KEYS.length)];
                    for (EditText[] pair : dynThrRows) {
                        double v = parseNum(pair[0]);
                        if (Double.isNaN(v)) continue;
                        d.thresholds.add(new Layout.Thr(v, Layout.color(text(pair[1]).trim(), 0xFFF59E0B)));
                    }
                    ch.dyn = d;
                } else {
                    ch.dyn = null;
                }
                ch.setBlock(pct(bxEt, 0), pct(byEt, 0), pct(bwEt, 100), pct(bhEt, 100));
                layout.clampAllBlocks(card);
                layout.syncRaw();
            }
        };
        final Runnable duplicate = new Runnable() {
            @Override public void run() { layout.duplicateChart(card, ch); }
        };
        final Runnable delete = new Runnable() {
            @Override public void run() { layout.removeChart(card, ch); }
        };
        return present(act, Loc.t("Chart options"), content, apply, duplicate, delete, cb);
    }

    // ── Dialog shell ────────────────────────────────────────────────────────

    private static AlertDialog present(final Activity act, String titleText, LinearLayout content,
                                       final Runnable apply, final Runnable duplicate, final Runnable delete, final Callback cb) {
        LinearLayout root = new LinearLayout(act);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(dp(act, 18), dp(act, 14), dp(act, 18), dp(act, 12));
        root.setBackgroundColor(0x00000000);
        TextView title = new TextView(act);
        title.setText(titleText);
        title.setTextColor(COL_TEXT);
        title.setTextSize(TypedValue.COMPLEX_UNIT_SP, 18f);
        title.setTypeface(android.graphics.Typeface.DEFAULT_BOLD);
        root.addView(title);

        ScrollView scroll = new ScrollView(act);
        scroll.setFillViewport(true);
        scroll.addView(content, new ScrollView.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        LinearLayout.LayoutParams slp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f);
        slp.topMargin = dp(act, 8);
        root.addView(scroll, slp);

        LinearLayout btns = new LinearLayout(act);
        btns.setOrientation(LinearLayout.HORIZONTAL);
        LinearLayout.LayoutParams blp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        blp.topMargin = dp(act, 10);
        root.addView(btns, blp);
        Button dupBtn = makeBtn(act, Loc.t("Duplicate"), false);
        Button delBtn = makeBtn(act, Loc.t("Delete"), false);
        Button doneBtn = makeBtn(act, Loc.t("Done"), true);
        btns.addView(dupBtn, btnLp(act, 1f, 0));
        btns.addView(delBtn, btnLp(act, 1f, 6));
        btns.addView(doneBtn, btnLp(act, 1f, 6));

        AlertDialog.Builder ab = new AlertDialog.Builder(act, android.R.style.Theme_Material_Dialog_Alert);
        ab.setView(root);
        final AlertDialog dlg = ab.create();
        dlg.setCanceledOnTouchOutside(true);
        final boolean[] handled = {false};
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
                if (!handled[0]) {
                    handled[0] = true;
                    apply.run();
                    cb.onChanged();
                }
                cb.onDismiss();
            }
        });
        doneBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) { dlg.dismiss(); }
        });
        dupBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                handled[0] = true;
                apply.run();
                duplicate.run();
                cb.onChanged();
                dlg.dismiss();
            }
        });
        delBtn.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                handled[0] = true;
                delete.run();
                cb.onChanged();
                dlg.dismiss();
            }
        });
        dlg.show();
        if (dw != null) {
            dw.setBackgroundDrawable(rounded(act, COL_BG, 16, COL_STROKE));
            int screenW = act.getResources().getDisplayMetrics().widthPixels;
            int screenH = act.getResources().getDisplayMetrics().heightPixels;
            int wpx = Math.min((int) (screenW * 0.66), dp(act, 640));
            wpx = Math.max(Math.min(screenW - dp(act, 24), dp(act, 320)), wpx);
            int hpx = Math.min((int) (screenH * 0.88), dp(act, 760));
            dw.setLayout(wpx, hpx);
        }
        return dlg;
    }

    // ── Sensor picker ───────────────────────────────────────────────────────

    private static String sensorLabel(String id, List<SensorVal> catalog) {
        if (id == null || id.isEmpty()) return Loc.t("— No sensor —");
        for (SensorVal v : catalog) {
            if (v != null && id.equals(v.id)) {
                String nm = v.name == null || v.name.isEmpty() ? v.group : v.name;
                String unit = v.unit == null ? "" : v.unit.trim();
                return nm + (unit.isEmpty() ? "" : " (" + unit + ")");
            }
        }
        return Loc.t("Missing: ") + id;
    }

    private static void pickSensor(final Activity act, final List<SensorVal> catalog, String currentId,
                                   final Button btn, final String[] out) {
        final List<String> ids = new ArrayList<>();
        final List<String> labels = new ArrayList<>();
        ids.add("");
        labels.add(Loc.t("— No sensor —"));
        boolean hasCurrent = currentId == null || currentId.isEmpty();
        for (SensorVal v : catalog) {
            if (v == null) continue;
            ids.add(v.id);
            String nm = v.name == null || v.name.isEmpty() ? v.group : v.name;
            String unit = v.unit == null ? "" : v.unit.trim();
            String grp = v.group == null ? "" : v.group.trim();
            String lab = nm + (unit.isEmpty() ? "" : " (" + unit + ")") + (!grp.isEmpty() && !grp.equals(nm) ? " · " + grp : "");
            labels.add(lab);
            if (v.id.equals(currentId)) hasCurrent = true;
        }
        if (!hasCurrent && currentId != null) {
            ids.add(1, currentId);
            labels.add(1, Loc.t("Missing: ") + currentId);
        }
        LinearLayout box = new LinearLayout(act);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(dp(act, 16), dp(act, 12), dp(act, 16), dp(act, 8));
        final EditText search = edit(act, "", Loc.t("Search sensors…"), false);
        box.addView(search, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        final ListView list = new ListView(act);
        final List<String> shownLabels = new ArrayList<>();
        final List<Integer> shownIdx = new ArrayList<>();
        final ArrayAdapter<String> adapter = new ArrayAdapter<String>(act, android.R.layout.simple_list_item_1, shownLabels) {
            @Override public View getView(int position, View convertView, ViewGroup parent) {
                TextView tv = (TextView) super.getView(position, convertView, parent);
                tv.setTextColor(COL_TEXT);
                tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14f);
                tv.setPadding(dp(act, 8), dp(act, 12), dp(act, 8), dp(act, 12));
                return tv;
            }
        };
        list.setAdapter(adapter);
        LinearLayout.LayoutParams llp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f);
        llp.topMargin = dp(act, 6);
        box.addView(list, llp);
        AlertDialog.Builder ab = new AlertDialog.Builder(act, android.R.style.Theme_Material_Dialog_Alert);
        ab.setView(box);
        ab.setNegativeButton(Loc.t("Close"), null);
        final AlertDialog dlg = ab.create();
        final Runnable refill = new Runnable() {
            @Override public void run() {
                String q = text(search).trim().toLowerCase(Locale.ROOT);
                shownLabels.clear();
                shownIdx.clear();
                for (int i = 0; i < labels.size(); i++) {
                    if (!q.isEmpty() && !(labels.get(i) + " " + ids.get(i)).toLowerCase(Locale.ROOT).contains(q)) continue;
                    shownLabels.add(labels.get(i));
                    shownIdx.add(i);
                }
                adapter.notifyDataSetChanged();
            }
        };
        search.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) { }
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) { refill.run(); }
            @Override public void afterTextChanged(Editable s) { }
        });
        list.setOnItemClickListener(new AdapterView.OnItemClickListener() {
            @Override public void onItemClick(AdapterView<?> parent, View view, int position, long id) {
                if (position < 0 || position >= shownIdx.size()) return;
                int idx = shownIdx.get(position);
                out[0] = ids.get(idx);
                btn.setText(labels.get(idx));
                dlg.dismiss();
            }
        });
        refill.run();
        dlg.show();
        Window dw = dlg.getWindow();
        if (dw != null) {
            dw.setBackgroundDrawable(rounded(act, COL_BG, 14, COL_STROKE));
            int screenW = act.getResources().getDisplayMetrics().widthPixels;
            int screenH = act.getResources().getDisplayMetrics().heightPixels;
            int wpx = Math.min((int) (screenW * 0.55), dp(act, 520));
            wpx = Math.max(Math.min(screenW - dp(act, 24), dp(act, 300)), wpx);
            int hpx = Math.min((int) (screenH * 0.80), dp(act, 620));
            dw.setLayout(wpx, hpx);
        }
    }

    // ── Small view factories ────────────────────────────────────────────────

    private static int dp(Activity act, float v) {
        return Math.round(v * act.getResources().getDisplayMetrics().density);
    }

    private static GradientDrawable rounded(Activity act, int color, float radiusDp, int stroke) {
        GradientDrawable g = new GradientDrawable();
        g.setColor(color);
        g.setCornerRadius(dp(act, radiusDp));
        if (stroke != 0) g.setStroke(Math.max(1, dp(act, 1)), stroke);
        return g;
    }

    private static String[] locArray(String[] items) {
        String[] out = new String[items.length];
        for (int i = 0; i < items.length; i++) out[i] = Loc.t(items[i]);
        return out;
    }

    private static int indexOf(String[] arr, String val) {
        if (val == null) return 0;
        for (int i = 0; i < arr.length; i++) if (arr[i].equalsIgnoreCase(val.trim())) return i;
        return 0;
    }

    private static int historyIndex(int minutes) {
        for (int i = 0; i < HISTORY_VALUES.length; i++) if (HISTORY_VALUES[i] == minutes) return i;
        return 0;
    }

    private static int pos(Spinner sp, int count) {
        if (count <= 0) return 0;
        return Math.max(0, Math.min(count - 1, sp.getSelectedItemPosition()));
    }

    private static String text(EditText et) {
        return et == null || et.getText() == null ? "" : et.getText().toString();
    }

    private static double parseNum(EditText et) {
        String t = text(et).trim().replace(',', '.');
        if (t.isEmpty()) return Double.NaN;
        try { return Double.parseDouble(t); } catch (Exception e) { return Double.NaN; }
    }

    private static double pct(EditText et, double defPct) {
        double v = parseNum(et);
        if (Double.isNaN(v)) v = defPct;
        v = Math.max(0.0, Math.min(100.0, v));
        return v / 100.0;
    }

    private static String pctText(double frac) {
        double pct = Math.max(0.0, Math.min(100.0, frac * 100.0));
        return trimNum(Math.round(pct * 10.0) / 10.0);
    }

    private static String trimNum(double v) {
        if (Double.isNaN(v) || Double.isInfinite(v)) return "";
        if (v == Math.rint(v)) return String.valueOf((long) v);
        String s = String.format(Locale.US, "%.4f", v);
        while (s.endsWith("0")) s = s.substring(0, s.length() - 1);
        if (s.endsWith(".")) s = s.substring(0, s.length() - 1);
        return s;
    }

    private static double[] blockOr(double x, double y, double w, double h, double dx, double dy, double dw, double dh) {
        if (Double.isNaN(x) || Double.isNaN(y) || Double.isNaN(w) || Double.isNaN(h)) return new double[]{dx, dy, dw, dh};
        return new double[]{x, y, w, h};
    }

    private static EditText edit(Activity act, String value, String hint, boolean numeric) {
        EditText et = new EditText(act);
        et.setSingleLine(true);
        et.setText(value == null ? "" : value);
        if (hint != null) et.setHint(hint);
        et.setTextColor(COL_TEXT);
        et.setHintTextColor(0xFF64748B);
        et.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14f);
        if (numeric) et.setInputType(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_FLAG_DECIMAL | InputType.TYPE_NUMBER_FLAG_SIGNED);
        et.setBackground(rounded(act, 0xFF1E293B, 8, COL_STROKE));
        et.setPadding(dp(act, 10), dp(act, 8), dp(act, 10), dp(act, 8));
        return et;
    }

    private static CheckBox check(Activity act, String text, boolean checked) {
        CheckBox cb = new CheckBox(act);
        cb.setText(text);
        cb.setTextColor(COL_TEXT);
        cb.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14f);
        cb.setChecked(checked);
        return cb;
    }

    private static Spinner spinner(Activity act, String[] labels, int selected) {
        final Activity a = act;
        Spinner sp = new Spinner(act);
        ArrayAdapter<String> ad = new ArrayAdapter<String>(act, android.R.layout.simple_spinner_item, labels) {
            @Override public View getView(int position, View convertView, ViewGroup parent) {
                TextView tv = (TextView) super.getView(position, convertView, parent);
                tv.setTextColor(COL_TEXT);
                tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14f);
                return tv;
            }
            @Override public View getDropDownView(int position, View convertView, ViewGroup parent) {
                TextView tv = (TextView) super.getDropDownView(position, convertView, parent);
                tv.setTextColor(COL_TEXT);
                tv.setBackgroundColor(0xFF1E293B);
                tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14.5f);
                tv.setPadding(dp(a, 14), dp(a, 10), dp(a, 14), dp(a, 10));
                return tv;
            }
        };
        ad.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
        sp.setAdapter(ad);
        sp.setSelection(Math.max(0, Math.min(labels.length - 1, selected)));
        sp.setBackground(rounded(act, 0xFF1E293B, 8, COL_STROKE));
        sp.setPadding(dp(act, 10), dp(act, 6), dp(act, 10), dp(act, 6));
        return sp;
    }

    private static Button makeBtn(Activity act, String text, boolean primary) {
        Button b = new Button(act);
        b.setText(text);
        b.setAllCaps(false);
        b.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13.5f);
        b.setTextColor(primary ? COL_ON_ACCENT : 0xFFE2E8F0);
        b.setTypeface(android.graphics.Typeface.DEFAULT_BOLD);
        GradientDrawable g = new GradientDrawable();
        g.setCornerRadius(dp(act, 10));
        g.setColor(primary ? COL_ACCENT : 0xFF1E293B);
        g.setStroke(Math.max(1, dp(act, 1)), primary ? COL_ACCENT : COL_STROKE);
        b.setBackground(g);
        b.setPadding(dp(act, 10), 0, dp(act, 10), 0);
        b.setMinHeight(0);
        b.setMinWidth(0);
        b.setMinimumHeight(0);
        b.setMinimumWidth(0);
        b.setStateListAnimator(null);
        return b;
    }

    private static Button pickButton(Activity act, String text) {
        Button b = makeBtn(act, text == null || text.isEmpty() ? Loc.t("— No sensor —") : text, false);
        b.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
        b.setAllCaps(false);
        return b;
    }

    private static LinearLayout.LayoutParams btnLp(Activity act, float weight, int leftMarginDp) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, dp(act, 42), weight);
        lp.leftMargin = dp(act, leftMarginDp);
        return lp;
    }

    private static void addField(Activity act, LinearLayout parent, String label, View v) {
        if (label != null) {
            TextView l = new TextView(act);
            l.setText(Loc.t(label));
            l.setTextColor(0xFF9CA3AF);
            l.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f);
            l.setTypeface(android.graphics.Typeface.DEFAULT_BOLD);
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            lp.topMargin = dp(act, 10);
            parent.addView(l, lp);
        }
        LinearLayout.LayoutParams vp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        vp.topMargin = dp(act, 4);
        if (v instanceof Button) vp.height = dp(act, 44);
        parent.addView(v, vp);
    }

    private static void addSection(Activity act, LinearLayout parent, String label) {
        TextView l = new TextView(act);
        l.setText(Loc.t(label));
        l.setTextColor(COL_ACCENT);
        l.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f);
        l.setTypeface(android.graphics.Typeface.DEFAULT_BOLD);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(act, 18);
        parent.addView(l, lp);
    }

    private static void addRowCheck(Activity act, LinearLayout parent, CheckBox a, CheckBox b) {
        LinearLayout row = new LinearLayout(act);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.addView(a, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        row.addView(b, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(act, 10);
        parent.addView(row, lp);
    }

    private static void addQuad(Activity act, LinearLayout row, String l1, View v1, String l2, View v2) {
        LinearLayout c1 = new LinearLayout(act);
        c1.setOrientation(LinearLayout.VERTICAL);
        addField(act, c1, l1, v1);
        LinearLayout c2 = new LinearLayout(act);
        c2.setOrientation(LinearLayout.VERTICAL);
        addField(act, c2, l2, v2);
        LinearLayout.LayoutParams p1 = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        p1.rightMargin = dp(act, 6);
        row.addView(c1, p1);
        LinearLayout.LayoutParams p2 = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        p2.leftMargin = dp(act, 6);
        row.addView(c2, p2);
    }

    private static void addBtnBlock(Activity act, LinearLayout parent, Button b) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(act, 42));
        lp.topMargin = dp(act, 8);
        parent.addView(b, lp);
    }

    private static void addThresholdRow(final Activity act, final LinearLayout box, final List<EditText[]> rows,
                                        double value, String color) {
        final LinearLayout row = new LinearLayout(act);
        row.setOrientation(LinearLayout.HORIZONTAL);
        final EditText v = edit(act, trimNum(value), Loc.t("Value"), true);
        final EditText c = edit(act, color == null || color.isEmpty() ? "#f59e0b" : color, "#f59e0b", false);
        Button del = makeBtn(act, "✕", false);
        LinearLayout.LayoutParams p1 = new LinearLayout.LayoutParams(0, dp(act, 44), 1f);
        p1.rightMargin = dp(act, 5);
        row.addView(v, p1);
        LinearLayout.LayoutParams p2 = new LinearLayout.LayoutParams(0, dp(act, 44), 1f);
        p2.leftMargin = dp(act, 5);
        p2.rightMargin = dp(act, 5);
        row.addView(c, p2);
        row.addView(del, new LinearLayout.LayoutParams(dp(act, 46), dp(act, 44)));
        LinearLayout.LayoutParams rlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        rlp.topMargin = dp(act, 5);
        box.addView(row, rlp);
        final EditText[] pair = {v, c};
        rows.add(pair);
        del.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View x) {
                rows.remove(pair);
                box.removeView(row);
            }
        });
    }
}
