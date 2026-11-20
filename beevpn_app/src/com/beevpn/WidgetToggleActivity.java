package com.beevpn;

import android.app.Activity;
import android.content.Intent;
import android.content.SharedPreferences;
import android.net.VpnService;
import android.os.Build;
import android.os.Bundle;

/**
 * Invisible helper behind the widget on/off toggle. It performs the one-time
 * VPN permission request if needed, then starts or stops the tunnel and exits,
 * so the widget tap never opens the full app.
 */
public class WidgetToggleActivity extends Activity {

    private static final int REQUEST_VPN_PERMISSION = 3101;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        if (BeeVpnService.isRunning() || BeeVpnService.isConnecting()) {
            Intent stop = new Intent(this, BeeVpnService.class);
            stop.setAction(BeeVpnService.ACTION_DISCONNECT);
            startService(stop);
            finish();
            return;
        }

        Intent prepare = VpnService.prepare(this);
        if (prepare != null) {
            startActivityForResult(prepare, REQUEST_VPN_PERMISSION);
            return;
        }
        startTunnel();
        finish();
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode == REQUEST_VPN_PERMISSION && resultCode == RESULT_OK) {
            startTunnel();
        }
        finish();
    }

    private void startTunnel() {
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
}
