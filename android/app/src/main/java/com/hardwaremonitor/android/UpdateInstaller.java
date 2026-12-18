package com.hardwaremonitor.android;

import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageInstaller;
import android.net.Uri;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.provider.Settings;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.security.MessageDigest;

/** Downloads the release APK and asks Android to install it through PackageInstaller. */
final class UpdateInstaller {
    static final String ACTION_INSTALL_RESULT = "com.hardwaremonitor.android.INSTALL_RESULT";
    static final String EXTRA_SESSION_ID = "session_id";

    interface Progress {
        void onProgress(long done, long total);
    }

    interface Callback {
        void onDone(File apk, String error);
    }

    private UpdateInstaller() { }

    static File cachedApk(Context ctx) {
        return new File(ctx.getCacheDir(), "HardwareMonitor-update.apk");
    }

    private static boolean isAllowedUrl(String value) {
        try {
            URL u = new URL(value);
            String p = u.getProtocol();
            String h = u.getHost();
            if ("https".equalsIgnoreCase(p)) return true;
            if ("http".equalsIgnoreCase(p) && h != null) {
                String lh = h.toLowerCase(java.util.Locale.ROOT);
                // Local mock servers for tests only.
                return "localhost".equals(lh) || "127.0.0.1".equals(lh) || "10.0.2.2".equals(lh);
            }
        } catch (Exception ignored) { }
        return false;
    }

    private static void deleteQuiet(File f) {
        try { if (f != null && f.exists()) f.delete(); } catch (Exception ignored) { }
    }

    private static String hex(byte[] data) {
        StringBuilder sb = new StringBuilder(data.length * 2);
        for (byte b : data) sb.append(String.format(java.util.Locale.ROOT, "%02x", b & 0xff));
        return sb.toString();
    }

    static void download(final Context ctx, final String url, final long expectedSize, final String expectedSha256,
                         final Progress progress, final Callback cb) {
        final Handler main = new Handler(Looper.getMainLooper());
        new Thread(new Runnable() {
            @Override public void run() {
                File out = cachedApk(ctx);
                File tmp = new File(ctx.getCacheDir(), "HardwareMonitor-update.apk.part");
                String error = null;
                boolean ok = false;
                try {
                    if (!isAllowedUrl(url)) throw new IllegalArgumentException("Invalid update URL");
                    deleteQuiet(tmp);
                    deleteQuiet(out);
                    HttpURLConnection conn = null;
                    try {
                        URL u = new URL(url);
                        conn = (HttpURLConnection) u.openConnection();
                        conn.setInstanceFollowRedirects(true);
                        conn.setConnectTimeout(15000);
                        conn.setReadTimeout(30000);
                        conn.setRequestProperty("User-Agent", "HardwareMonitorAndroid");
                        int code = conn.getResponseCode();
                        if (code != 200) throw new IOException("HTTP " + code);
                        long total = conn.getContentLengthLong();
                        if (total <= 0) total = expectedSize;
                        MessageDigest md = MessageDigest.getInstance("SHA-256");
                        InputStream in = conn.getInputStream();
                        FileOutputStream fos = new FileOutputStream(tmp);
                        try {
                            byte[] buf = new byte[65536];
                            long done = 0;
                            long lastReport = 0;
                            int n;
                            while ((n = in.read(buf)) > 0) {
                                fos.write(buf, 0, n);
                                md.update(buf, 0, n);
                                done += n;
                                long now = SystemClock.elapsedRealtime();
                                if (now - lastReport >= 120 || (total > 0 && done >= total)) {
                                    lastReport = now;
                                    final long fd = done, ft = total;
                                    main.post(new Runnable() {
                                        @Override public void run() { progress.onProgress(fd, ft); }
                                    });
                                }
                            }
                            fos.flush();
                            try { fos.getFD().sync(); } catch (Exception ignored) { }
                        } finally {
                            try { fos.close(); } catch (Exception ignored) { }
                            try { in.close(); } catch (Exception ignored) { }
                        }
                        if (expectedSize > 0 && tmp.length() != expectedSize)
                            throw new IOException("The update file has the wrong size");
                        if (expectedSha256 != null && !expectedSha256.isEmpty()) {
                            String actual = hex(md.digest());
                            if (!actual.equalsIgnoreCase(expectedSha256))
                                throw new IOException("The update file checksum does not match");
                        }
                        if (!tmp.renameTo(out)) throw new IOException("Could not save the update file");
                        ok = true;
                    } finally {
                        if (conn != null) conn.disconnect();
                    }
                } catch (Exception e) {
                    error = e.getMessage() == null ? e.getClass().getSimpleName() : e.getMessage();
                    deleteQuiet(tmp);
                }
                final boolean success = ok;
                final File file = success ? out : null;
                final String err = error;
                main.post(new Runnable() {
                    @Override public void run() { cb.onDone(file, err); }
                });
            }
        }, "update-download").start();
    }

    static boolean canInstall(Context ctx) {
        if (Build.VERSION.SDK_INT >= 26) return ctx.getPackageManager().canRequestPackageInstalls();
        return true;
    }

    static void openInstallPermissionSettings(Context ctx) {
        if (Build.VERSION.SDK_INT < 26) return;
        try {
            Intent i = new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + ctx.getPackageName()));
            i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            ctx.startActivity(i);
        } catch (Exception ignored) { }
    }

    static void install(Context ctx, File apk) throws Exception {
        if (apk == null || !apk.exists() || apk.length() <= 0) throw new IOException("The update file is missing");
        PackageInstaller installer = ctx.getPackageManager().getPackageInstaller();
        PackageInstaller.SessionParams params = new PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL);
        params.setSize(apk.length());
        int sessionId = installer.createSession(params);
        try {
            PackageInstaller.Session session = installer.openSession(sessionId);
            try {
                try (InputStream in = new FileInputStream(apk);
                     OutputStream out = session.openWrite("base.apk", 0, apk.length())) {
                    byte[] buf = new byte[65536];
                    int n;
                    while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
                    session.fsync(out);
                }
                Intent intent = new Intent(ctx, UpdateInstallReceiver.class);
                intent.setAction(ACTION_INSTALL_RESULT);
                intent.putExtra(EXTRA_SESSION_ID, sessionId);
                int flags = PendingIntent.FLAG_UPDATE_CURRENT;
                if (Build.VERSION.SDK_INT >= 31) flags |= PendingIntent.FLAG_MUTABLE;
                PendingIntent pending = PendingIntent.getBroadcast(ctx, sessionId, intent, flags);
                session.commit(pending.getIntentSender());
            } finally {
                try { session.close(); } catch (Exception ignored) { }
            }
        } catch (Exception e) {
            try { installer.abandonSession(sessionId); } catch (Exception ignored) { }
            throw e;
        }
    }
}
