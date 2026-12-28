package com.hardwaremonitor.android;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;

/**
 * Chart/sparkline/min-max/widget history sampled from each sensor snapshot.
 * Same behavior as the companion's DataCache.
 */
final class DashboardData {
    static final int MAX_BUCKETS = 240;
    static final int MAX_SPARK = 30;

    static final class WidgetState {
        float frac = 0f;
        int color = 0xFF38BDF8;
        double min = 0.0;
        double max = 100.0;
        String text = "";
        boolean valid = false;
        boolean hideRange = false;
    }

    private static final class TimedSeries {
        long[] buckets = new long[16];
        double[] values = new double[16];
        int size = 0;

        void add(long bucket, double v) {
            if (size > 0) {
                int end = size - 1;
                if (buckets[end] == bucket) {
                    values[end] = v;
                    return;
                }
                if (buckets[end] > bucket) {
                    // Clock went backwards: drop stale data.
                    size = 0;
                }
            }
            if (size >= MAX_BUCKETS) {
                System.arraycopy(buckets, 1, buckets, 0, MAX_BUCKETS - 1);
                System.arraycopy(values, 1, values, 0, MAX_BUCKETS - 1);
                size = MAX_BUCKETS - 1;
            }
            if (size >= buckets.length) {
                int newLen = Math.min(MAX_BUCKETS, buckets.length * 2);
                buckets = java.util.Arrays.copyOf(buckets, newLen);
                values = java.util.Arrays.copyOf(values, newLen);
            }
            buckets[size] = bucket;
            values[size] = v;
            size++;
        }
    }

    final HashMap<String, ArrayList<Double>> histories = new HashMap<>();
    final HashMap<String, Long> histTick = new HashMap<>();
    final HashMap<String, TimedSeries> timed = new HashMap<>();
    final HashMap<String, ArrayList<Double>> sparks = new HashMap<>();
    final HashMap<String, Long> sparkTick = new HashMap<>();
    final HashMap<String, String> minTexts = new HashMap<>();
    final HashMap<String, String> maxTexts = new HashMap<>();
    final HashMap<String, WidgetState> widgets = new HashMap<>();
    final HashMap<String, Double> peaks = new HashMap<>();

    static String widgetKey(String cardId, String chartId) {
        return cardId + ":" + chartId;
    }

    void sample(Layout layout, Snapshot snap, long nowMs) {
        int maxPoints = Math.max(5, layout.chartMaxPoints);
        for (Layout.Card c : layout.cards) sampleCard(c, snap, nowMs, maxPoints);
        for (Layout.Profile p : layout.profiles) {
            for (Layout.Card c : p.cards) sampleCard(c, snap, nowMs, maxPoints);
        }
    }

    private void sampleCard(Layout.Card card, Snapshot snap, long nowMs, int maxPoints) {
        for (Layout.Chart ch : card.charts) {
            SensorVal val = snap.get(ch.sensorId);
            if (val == null) continue;
            double numeric = Layout.convertNumeric(val.value, val.unit, ch.convert);
            String key = widgetKey(card.id, ch.id);
            if (ch.isWidget()) {
                double[] range = Layout.widgetRange(ch, numeric, val.unit, peaks, key);
                double min = range[0], max = range[1];
                double frac = Layout.clampD((numeric - min) / (max - min), 0.0, 1.0);
                Double colorSensorVal = null;
                if (ch.dyn != null && ch.dyn.enabled && !ch.dyn.colorSensorId.isEmpty()) {
                    SensorVal cv = snap.get(ch.dyn.colorSensorId);
                    if (cv != null) colorSensorVal = Layout.convertNumeric(cv.value, cv.unit, ch.dyn.colorSensorConvert);
                }
                WidgetState st = new WidgetState();
                st.min = min;
                st.max = max;
                st.frac = (float) frac;
                st.color = Layout.color(Layout.chartColorHex(ch, numeric, colorSensorVal), 0xFF38BDF8);
                st.text = Layout.formatValue(val.value, val.unit, ch.convert, ch.decimals);
                st.valid = true;
                st.hideRange = Layout.isPercentSensor(val.unit, ch.convert);
                widgets.put(key, st);
            } else if (ch.historyMinutes > 0) {
                long windowMs = ch.historyMinutes * 60000L;
                long bucketMs = Math.max(1000L, windowMs / MAX_BUCKETS);
                long bucket = nowMs / bucketMs;
                TimedSeries ts = timed.get(key);
                if (ts == null) {
                    ts = new TimedSeries();
                    timed.put(key, ts);
                }
                ts.add(bucket, numeric);
            } else {
                ArrayList<Double> list = histories.get(key);
                if (list == null) {
                    list = new ArrayList<>();
                    histories.put(key, list);
                }
                // The sensor stream can deliver 4 snapshots per second; keep chart history at ~1 sample per second.
                Long last = histTick.get(key);
                if (last == null || nowMs - last >= 900 || nowMs < last) {
                    histTick.put(key, nowMs);
                    list.add(numeric);
                    while (list.size() > maxPoints) list.remove(0);
                }
            }
            if (ch.sensorId2 != null && !ch.sensorId2.isEmpty() && !ch.sensorId2.equals(ch.sensorId) && !ch.isWidget()) {
                SensorVal v2 = snap.get(ch.sensorId2);
                if (v2 != null) {
                    double n2 = Layout.convertNumeric(v2.value, v2.unit, ch.convert);
                    sampleSeries(ch, key + ":2", n2, maxPoints, nowMs);
                }
            }
        }
        for (Layout.SensorSpec s : card.sensors) {
            SensorVal val = snap.get(s.sensorId);
            if (val == null) continue;
            double numeric = Layout.convertNumeric(val.value, val.unit, s.convert);
            ArrayList<Double> sp = sparks.get(s.sensorId);
            if (sp == null) {
                sp = new ArrayList<>();
                sparks.put(s.sensorId, sp);
            }
            Long lastSpark = sparkTick.get(s.sensorId);
            if (lastSpark == null || nowMs - lastSpark >= 900 || nowMs < lastSpark) {
                sparkTick.put(s.sensorId, nowMs);
                sp.add(numeric);
                while (sp.size() > MAX_SPARK) sp.remove(0);
            }

            Double oldMin = peaks.get("mm_min:" + s.id);
            Double oldMax = peaks.get("mm_max:" + s.id);
            double mn = oldMin == null ? val.value : Math.min(oldMin, val.value);
            double mx = oldMax == null ? val.value : Math.max(oldMax, val.value);
            peaks.put("mm_min:" + s.id, mn);
            peaks.put("mm_max:" + s.id, mx);
            minTexts.put(s.id, Layout.formatValue(mn, val.unit, s.convert, s.decimals));
            maxTexts.put(s.id, Layout.formatValue(mx, val.unit, s.convert, s.decimals));
        }
    }

    private void sampleSeries(Layout.Chart ch, String key, double numeric, int maxPoints, long nowMs) {
        if (ch.historyMinutes > 0) {
            long windowMs = ch.historyMinutes * 60000L;
            long bucketMs = Math.max(1000L, windowMs / MAX_BUCKETS);
            long bucket = nowMs / bucketMs;
            TimedSeries ts = timed.get(key);
            if (ts == null) {
                ts = new TimedSeries();
                timed.put(key, ts);
            }
            ts.add(bucket, numeric);
        } else {
            ArrayList<Double> list = histories.get(key);
            if (list == null) {
                list = new ArrayList<>();
                histories.put(key, list);
            }
            Long last = histTick.get(key);
            if (last == null || nowMs - last >= 900 || nowMs < last) {
                histTick.put(key, nowMs);
                list.add(numeric);
                while (list.size() > maxPoints) list.remove(0);
            }
        }
    }

    private List<Double> lineDataKey(String key, Layout.Chart ch) {
        List<Double> out = new ArrayList<>();
        if (ch.historyMinutes > 0) {
            TimedSeries ts = timed.get(key);
            if (ts != null) for (int i = 0; i < ts.size; i++) out.add(ts.values[i]);
        } else {
            ArrayList<Double> h = histories.get(key);
            if (h != null) out.addAll(h);
        }
        return out;
    }

    List<Double> lineData(String cardId, Layout.Chart ch) {
        return lineDataKey(widgetKey(cardId, ch.id), ch);
    }

    List<Double> lineData2(String cardId, Layout.Chart ch) {
        return lineDataKey(widgetKey(cardId, ch.id) + ":2", ch);
    }

    List<Double> spark(String sensorId) {
        ArrayList<Double> sp = sparks.get(sensorId);
        return sp == null ? new ArrayList<>() : sp;
    }

    WidgetState widget(String cardId, String chartId) {
        return widgets.get(widgetKey(cardId, chartId));
    }

    String minText(Layout.SensorSpec s) {
        String v = minTexts.get(s.id);
        return v == null ? "--" : v;
    }

    String maxText(Layout.SensorSpec s) {
        String v = maxTexts.get(s.id);
        return v == null ? "--" : v;
    }
}
