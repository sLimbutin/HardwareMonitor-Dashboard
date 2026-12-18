package com.hardwaremonitor.android;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

import java.io.File;
import java.io.FileInputStream;

/** Starts the dashboard after a tablet reboot when "Start on tablet boot" is enabled on the PC. */
public final class BootReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context context, Intent intent) {
        try {
            if (intent == null || !Intent.ACTION_BOOT_COMPLETED.equals(intent.getAction())) return;
            File cache = new File(context.getFilesDir(), "layout-cache.json");
            if (!cache.exists() || cache.length() <= 0) return;
            byte[] buf = new byte[(int) Math.min(cache.length(), 4L * 1024 * 1024)];
            FileInputStream in = new FileInputStream(cache);
            int off = 0, n;
            try {
                while (off < buf.length && (n = in.read(buf, off, buf.length - off)) > 0) off += n;
            } finally {
                try { in.close(); } catch (Exception ignored) { }
            }
            Layout l = Layout.parse(new String(buf, 0, off, "UTF-8"));
            if (!l.startOnBoot) return;
            Intent start = new Intent(context, MainActivity.class);
            start.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            context.startActivity(start);
        } catch (Exception ignored) { }
    }
}
