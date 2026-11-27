package com.beevpn;

import android.app.PendingIntent;
import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.os.PowerManager;
import android.widget.RemoteViews;

/** 4x1 status widget. Updated by service status broadcasts, throttled to ~2s. */
public class BeeVpnWidget extends AppWidgetProvider {

    private static final String WIDGET_STATE_PREFS = "beevpn_widget_state";
    private static final String KEY_LAST_UPDATE = "last_update";
    private static final long THROTTLE_MS = 2000L;

    @Override
    public void onReceive(Context context, Intent intent) {
        if (intent == null || !BeeVpnService.ACTION_STATUS_UPDATE.equals(intent.getAction())) {
            super.onReceive(context, intent);
            return;
        }

        // Avoid battery drain while the device screen is off
        PowerManager pm = (PowerManager) context.getSystemService(Context.POWER_SERVICE);
        if (pm != null && !pm.isInteractive()) return;

        SharedPreferences state = context.getSharedPreferences(WIDGET_STATE_PREFS, Context.MODE_PRIVATE);
        long now = System.currentTimeMillis();
        if (now - state.getLong(KEY_LAST_UPDATE, 0L) < THROTTLE_MS) return;
        state.edit().putLong(KEY_LAST_UPDATE, now).apply();

        AppWidgetManager manager = AppWidgetManager.getInstance(context);
        int[] ids = manager.getAppWidgetIds(new ComponentName(context, BeeVpnWidget.class));
        if (ids != null && ids.length > 0) updateAppWidget(context, manager, ids);
    }

    @Override
    public void onUpdate(Context context, AppWidgetManager appWidgetManager, int[] appWidgetIds) {
        updateAppWidget(context, appWidgetManager, appWidgetIds);
    }

    private static void updateAppWidget(Context context, AppWidgetManager manager, int[] ids) {
        SharedPreferences snap = context.getSharedPreferences(
                BeeVpnService.PREF_SNAPSHOT, Context.MODE_PRIVATE);
        boolean connected = snap.getBoolean(BeeVpnService.SNAP_CONNECTED, false);
        boolean connecting = snap.getBoolean(BeeVpnService.SNAP_CONNECTING, false);
        long rxSpeed = snap.getLong(BeeVpnService.SNAP_RX_SPEED, 0);
        long txSpeed = snap.getLong(BeeVpnService.SNAP_TX_SPEED, 0);
        int latency = snap.getInt(BeeVpnService.SNAP_LATENCY, -1);
        int mode = snap.getInt(BeeVpnService.SNAP_MODE, BeeVpnService.MODE_PSIPHON);

        RemoteViews views = new RemoteViews(context.getPackageName(), R.layout.widget_layout);

        int dotRes = connected
                ? (mode == BeeVpnService.MODE_CLOUDFLARE
                        ? R.drawable.widget_dot_gold : R.drawable.widget_dot_green)
                : (connecting ? R.drawable.widget_dot_gold : R.drawable.widget_dot_red);
        views.setInt(R.id.widget_status_dot, "setBackgroundResource", dotRes);

        // One-tap on/off control. The helper activity handles the VPN permission
        // prompt on first connect and decides connect vs disconnect itself.
        Intent toggleIntent = new Intent(context, WidgetToggleActivity.class);
        PendingIntent togglePending = PendingIntent.getActivity(
                context, 1, toggleIntent,
                PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        views.setOnClickPendingIntent(R.id.widget_toggle, togglePending);
        boolean active = connected || connecting;
        views.setTextViewText(R.id.widget_toggle, active ? "ON" : "OFF");
        views.setInt(R.id.widget_toggle, "setBackgroundResource",
                active ? R.drawable.widget_toggle_on : R.drawable.widget_toggle_off);

        views.setTextViewText(R.id.widget_down_speed, "DL " + BeeVpnService.formatSpeed(rxSpeed));
        views.setTextViewText(R.id.widget_up_speed, "UL " + BeeVpnService.formatSpeed(txSpeed));
        if (latency > 0) {
            int color = latency < 90 ? 0xFF10B981 : (latency < 190 ? 0xFFFBBF24 : 0xFFEF4444);
            views.setTextViewText(R.id.widget_latency, latency + " ms");
            views.setTextColor(R.id.widget_latency, color);
        } else {
            views.setTextViewText(R.id.widget_latency, "Idle");
            views.setTextColor(R.id.widget_latency, 0xFF94A3B8);
        }

        Intent open = new Intent(context, MainActivity.class);
        PendingIntent pi = PendingIntent.getActivity(
                context, 0, open, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        views.setOnClickPendingIntent(R.id.widget_root, pi);

        manager.updateAppWidget(ids, views);
    }
}
