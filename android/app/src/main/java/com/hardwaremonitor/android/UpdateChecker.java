package com.hardwaremonitor.android;

import android.os.Handler;
import android.os.Looper;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;

/** Checks the public GitHub release feed for a newer version of Hardware Monitor. */
final class UpdateChecker {
    static final String REPO = "sLimbutin/HardwareMonitor-Dashboard";
    static final String LATEST_URL = "https://api.github.com/repos/" + REPO + "/releases/latest";
    static final String RELEASES_URL = "https://github.com/" + REPO + "/releases/latest";

    static final class Result {
        boolean ok;
        boolean updateAvailable;
        String currentVersion = "";
        String latestVersion = "";
        String releaseUrl = RELEASES_URL;
        String apkUrl = "";
        String apkName = "";
        String apkSha256 = "";
        long apkSize = 0;
        String error = "";
    }

    interface Callback {
        void onResult(Result r);
    }

    static void check(final String currentVersion, final Callback cb) {
        final Handler main = new Handler(Looper.getMainLooper());
        new Thread(new Runnable() {
            @Override public void run() {
                Result r = new Result();
                r.currentVersion = currentVersion == null ? "" : currentVersion;
                HttpURLConnection conn = null;
                try {
                    URL url = new URL(LATEST_URL);
                    conn = (HttpURLConnection) url.openConnection();
                    conn.setConnectTimeout(10000);
                    conn.setReadTimeout(10000);
                    conn.setRequestProperty("User-Agent", "HardwareMonitorAndroid/" + r.currentVersion);
                    conn.setRequestProperty("Accept", "application/vnd.github+json");
                    int code = conn.getResponseCode();
                    if (code != 200) {
                        r.error = "HTTP " + code;
                    } else {
                        InputStream in = conn.getInputStream();
                        BufferedReader br = new BufferedReader(new InputStreamReader(in, StandardCharsets.UTF_8));
                        StringBuilder sb = new StringBuilder();
                        String line;
                        while ((line = br.readLine()) != null) sb.append(line);
                        br.close();
                        JSONObject o = new JSONObject(sb.toString());
                        String tag = o.optString("tag_name", "").trim();
                        String html = o.optString("html_url", "").trim();
                        if (tag.isEmpty()) {
                            r.error = "No release tag";
                        } else {
                            r.latestVersion = (tag.startsWith("v") || tag.startsWith("V")) ? tag.substring(1) : tag;
                            r.releaseUrl = html.isEmpty() ? RELEASES_URL : html;
                            JSONArray assets = o.optJSONArray("assets");
                            if (assets != null) {
                                for (int i = 0; i < assets.length(); i++) {
                                    JSONObject a = assets.optJSONObject(i);
                                    if (a == null) continue;
                                    String name = a.optString("name", "").trim();
                                    String assetUrl = a.optString("browser_download_url", "").trim();
                                    if (assetUrl.isEmpty() || !name.toLowerCase(java.util.Locale.ROOT).endsWith(".apk")) continue;
                                    boolean preferred = name.toLowerCase(java.util.Locale.ROOT).startsWith("hardwaremonitorandroid-");
                                    if (!r.apkUrl.isEmpty() && !preferred) continue;
                                    r.apkUrl = assetUrl;
                                    r.apkName = name;
                                    r.apkSize = a.optLong("size", 0);
                                    String digest = a.optString("digest", "").trim();
                                    if (digest.toLowerCase(java.util.Locale.ROOT).startsWith("sha256:"))
                                        r.apkSha256 = digest.substring(7).trim();
                                    if (preferred) break;
                                }
                            }
                            r.updateAvailable = compareVersions(r.latestVersion, r.currentVersion) > 0;
                            r.ok = true;
                        }
                    }
                } catch (Exception e) {
                    r.error = e.getMessage() == null ? e.getClass().getSimpleName() : e.getMessage();
                } finally {
                    if (conn != null) conn.disconnect();
                }
                final Result fr = r;
                main.post(new Runnable() {
                    @Override public void run() { cb.onResult(fr); }
                });
            }
        }, "update-check").start();
    }

    static int compareVersions(String a, String b) {
        int[] pa = parseVersion(a);
        int[] pb = parseVersion(b);
        for (int i = 0; i < 3; i++) {
            if (pa[i] != pb[i]) return pa[i] < pb[i] ? -1 : 1;
        }
        return 0;
    }

    private static int[] parseVersion(String s) {
        int[] parts = new int[3];
        if (s == null || s.trim().isEmpty()) return parts;
        String clean = s.trim();
        if (clean.startsWith("v") || clean.startsWith("V")) clean = clean.substring(1);
        int cut = clean.length();
        for (int i = 0; i < clean.length(); i++) {
            char c = clean.charAt(i);
            if (c == '-' || c == '+' || c == ' ') { cut = i; break; }
        }
        clean = clean.substring(0, cut);
        String[] bits = clean.split("\\.");
        for (int i = 0; i < 3 && i < bits.length; i++) {
            try { parts[i] = Integer.parseInt(bits[i]); } catch (Exception ignored) { }
        }
        return parts;
    }
}
