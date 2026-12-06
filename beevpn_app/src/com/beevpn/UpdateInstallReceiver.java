package com.beevpn;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageInstaller;
import android.widget.Toast;

/** Handles Android PackageInstaller session results for in-app GitHub updates. */
public class UpdateInstallReceiver extends BroadcastReceiver {

    @Override
    public void onReceive(Context context, Intent intent) {
        if (intent == null) return;
        int status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE);
        String message = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE);

        if (status == PackageInstaller.STATUS_PENDING_USER_ACTION) {
            Intent confirmIntent = intent.getParcelableExtra(Intent.EXTRA_INTENT);
            if (confirmIntent != null) {
                confirmIntent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
                try {
                    context.startActivity(confirmIntent);
                } catch (Exception e) {
                    Toast.makeText(context,
                            "Unable to open installer prompt: " + e.getMessage(),
                            Toast.LENGTH_LONG).show();
                }
            }
            return;
        }

        GitHubUpdater.cleanupCachedApk(context);

        if (status == PackageInstaller.STATUS_SUCCESS) {
            GitHubUpdater.clearPendingUpdateBadge(context);
            Toast.makeText(context, "BeeVPN updated successfully.", Toast.LENGTH_SHORT).show();
            return;
        }

        if (status == PackageInstaller.STATUS_FAILURE_ABORTED) {
            Toast.makeText(context, "Update cancelled.", Toast.LENGTH_SHORT).show();
            return;
        }

        String detail = message != null ? message : "Install failed";
        if (detail.contains("INCOMPATIBLE") || detail.contains("SIGNATURE")) {
            detail = "Signing key differs from installed APK. Uninstall current build or open GitHub Releases.";
        }
        LogManager.log("UPDATE", "APK install failed (" + status + "): " + detail);
        Toast.makeText(context, "Update failed: " + detail, Toast.LENGTH_LONG).show();
    }
}
