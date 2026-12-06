package com.beevpn;

import android.app.Activity;
import android.content.Intent;
import android.content.SharedPreferences;
import android.net.VpnService;
import android.os.Build;
import android.os.Bundle;
import android.os.SystemClock;

/**
 * Invisible helper behind the widget sliding ON/OFF switch.
 * Handles the one-time VPN permission prompt when required, toggles the tunnel,
 * gives immediate slider feedback, and exits without flashing MainActivity.
 */
public class WidgetToggleActivity extends Activity {

    private static final int REQUEST_VPN_PERMISSION = 3101;
    private static final long DEBOUNCE_MS = 600L;
    private static long sLastTapMs = 0L;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        overridePendingTransition(0, 0);
        super.onCreate(savedInstanceState);

        long now = SystemClock.elapsedRealtime();
        if (now - sLastTapMs < DEBOUNCE_MS) {
            finishSilent();
            return;
        }
        sLastTapMs = now;

        if (BeeVpnService.isRunning() || BeeVpnService.isConnecting()) {
            BeeVpnWidget.showOptimisticTransition(this, false);
            Intent stop = new Intent(this, BeeVpnService.class);
            stop.setAction(BeeVpnService.ACTION_DISCONNECT);
            startService(stop);
            finishSilent();
            return;
        }

        // Reconcile stale widget display before prompting/connecting.
        BeeVpnWidget.refreshAll(this);

        Intent prepare = VpnService.prepare(this);
        if (prepare != null) {
            startActivityForResult(prepare, REQUEST_VPN_PERMISSION);
            return;
        }
        startTunnel();
        finishSilent();
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode == REQUEST_VPN_PERMISSION && resultCode == RESULT_OK) {
            startTunnel();
        } else {
            BeeVpnWidget.refreshAll(this);
        }
        finishSilent();
    }

    private void startTunnel() {
        BeeVpnWidget.showOptimisticTransition(this, true);
        SharedPreferences prefs = getSharedPreferences("beevpn_prefs", MODE_PRIVATE);
        Intent connect = new Intent(this, BeeVpnService.class);
        connect.setAction(BeeVpnService.ACTION_CONNECT);
        connect.putExtra(BeeVpnService.EXTRA_MODE,
                prefs.getInt("selected_mode", BeeVpnService.MODE_PSIPHON));
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            startForegroundService(connect);
        } else {
            startService(connect);
        }
    }

    private void finishSilent() {
        finish();
        overridePendingTransition(0, 0);
    }
}
