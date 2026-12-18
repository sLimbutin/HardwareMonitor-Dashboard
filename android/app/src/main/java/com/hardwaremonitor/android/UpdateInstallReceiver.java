package com.hardwaremonitor.android;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageInstaller;
import android.widget.Toast;

/** Receives the result from the Android package installer. */
public final class UpdateInstallReceiver extends BroadcastReceiver {
    @SuppressWarnings("deprecation")
    @Override
    public void onReceive(Context context, Intent intent) {
        if (intent == null) return;
        int status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE);
        if (status == PackageInstaller.STATUS_PENDING_USER_ACTION) {
            Intent confirm = intent.getParcelableExtra(Intent.EXTRA_INTENT);
            if (confirm != null) {
                confirm.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
                try { context.startActivity(confirm); } catch (Exception ignored) { }
            }
            Toast.makeText(context, Loc.t("Confirm the update install."), Toast.LENGTH_LONG).show();
        } else if (status == PackageInstaller.STATUS_SUCCESS) {
            try { UpdateInstaller.cachedApk(context).delete(); } catch (Exception ignored) { }
            Toast.makeText(context, Loc.t("Update installed."), Toast.LENGTH_LONG).show();
        } else {
            String msg = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE);
            String text = Loc.t("Could not install the update.");
            if (msg != null && !msg.trim().isEmpty()) text += " (" + msg.trim() + ")";
            Toast.makeText(context, text, Toast.LENGTH_LONG).show();
        }
    }
}
