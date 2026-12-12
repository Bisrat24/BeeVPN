package com.beevpn;

import android.app.PendingIntent;
import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.os.PowerManager;
import android.view.View;
import android.widget.RemoteViews;

/**
 * 4x1 status widget with sliding ON/OFF switch.
 * State transitions bypass throttling and screen-off skipping so the widget
 * never remains stuck on ON after disconnect, revoke, or process termination.
 */
public class BeeVpnWidget extends AppWidgetProvider {

    private static final String WIDGET_STATE_PREFS = "beevpn_widget_state";
    private static final String KEY_LAST_UPDATE = "last_update";
    private static final String KEY_LAST_CONNECTED = "last_connected";
    private static final String KEY_LAST_CONNECTING = "last_connecting";
    private static final String KEY_LAST_MODE = "last_mode";
    private static final long STATS_THROTTLE_MS = 1000L;

    @Override
    public void onReceive(Context context, Intent intent) {
        if (intent == null) return;
        String action = intent.getAction();
        if (BeeVpnService.ACTION_STATUS_UPDATE.equals(action)) {
            onServiceStatusChanged(context,
                    intent.getBooleanExtra(BeeVpnService.EXTRA_IS_CONNECTED, false),
                    intent.getBooleanExtra(BeeVpnService.EXTRA_IS_CONNECTING, false),
                    intent.getIntExtra(BeeVpnService.EXTRA_ACTIVE_MODE, BeeVpnService.MODE_PSIPHON),
                    false);
            return;
        }
        if (Intent.ACTION_SCREEN_ON.equals(action)) {
            refreshAll(context);
            return;
        }
        super.onReceive(context, intent);
    }

    @Override
    public void onUpdate(Context context, AppWidgetManager appWidgetManager, int[] appWidgetIds) {
        updateAppWidget(context, appWidgetManager, appWidgetIds);
    }

    /** Immediate, unthrottled redraw used on disconnect, connect, boot, or wake. */
    public static void refreshAll(Context context) {
        if (context == null) return;
        AppWidgetManager manager = AppWidgetManager.getInstance(context);
        if (manager == null) return;
        int[] ids = manager.getAppWidgetIds(new ComponentName(context, BeeVpnWidget.class));
        if (ids != null && ids.length > 0) {
            updateAppWidget(context, manager, ids);
        }
    }

    /**
     * Direct in-process status notification from BeeVpnService.
     * Periodic speed/latency ticks respect STATS_THROTTLE_MS and screen-off checks;
     * connection state changes always render immediately.
     */
    public static void onServiceStatusChanged(Context context, boolean connected, boolean connecting,
                                              int mode, boolean force) {
        if (context == null) return;

        SharedPreferences state = context.getSharedPreferences(WIDGET_STATE_PREFS, Context.MODE_PRIVATE);
        boolean prevConnected = state.getBoolean(KEY_LAST_CONNECTED, false);
        boolean prevConnecting = state.getBoolean(KEY_LAST_CONNECTING, false);
        int prevMode = state.getInt(KEY_LAST_MODE, BeeVpnService.MODE_PSIPHON);

        boolean stateChanged = force
                || (connected != prevConnected)
                || (connecting != prevConnecting)
                || (mode != prevMode);

        if (!stateChanged) {
            PowerManager pm = (PowerManager) context.getSystemService(Context.POWER_SERVICE);
            if (pm != null && !pm.isInteractive()) return;

            long now = System.currentTimeMillis();
            if (now - state.getLong(KEY_LAST_UPDATE, 0L) < STATS_THROTTLE_MS) return;
        }

        state.edit()
                .putLong(KEY_LAST_UPDATE, System.currentTimeMillis())
                .putBoolean(KEY_LAST_CONNECTED, connected)
                .putBoolean(KEY_LAST_CONNECTING, connecting)
                .putInt(KEY_LAST_MODE, mode)
                .apply();

        refreshAll(context);
    }

    /** Instant visual transition on tap before the foreground service finishes toggling. */
    public static void showOptimisticTransition(Context context, boolean targetConnecting) {
        if (context == null) return;
        AppWidgetManager manager = AppWidgetManager.getInstance(context);
        if (manager == null) return;
        int[] ids = manager.getAppWidgetIds(new ComponentName(context, BeeVpnWidget.class));
        if (ids == null || ids.length == 0) return;

        SharedPreferences snap = context.getSharedPreferences(BeeVpnService.PREF_SNAPSHOT, Context.MODE_PRIVATE);
        int mode = snap.getInt(BeeVpnService.SNAP_MODE, BeeVpnService.MODE_PSIPHON);
        render(context, manager, ids, false, targetConnecting, true, 0, 0, -1, mode);
    }

    private static void updateAppWidget(Context context, AppWidgetManager manager, int[] ids) {
        SharedPreferences snap = context.getSharedPreferences(
                BeeVpnService.PREF_SNAPSHOT, Context.MODE_PRIVATE);
        boolean snapConnected = snap.getBoolean(BeeVpnService.SNAP_CONNECTED, false);
        boolean snapConnecting = snap.getBoolean(BeeVpnService.SNAP_CONNECTING, false);
        long rxSpeed = snap.getLong(BeeVpnService.SNAP_RX_SPEED, 0);
        long txSpeed = snap.getLong(BeeVpnService.SNAP_TX_SPEED, 0);
        int latency = snap.getInt(BeeVpnService.SNAP_LATENCY, -1);
        int mode = snap.getInt(BeeVpnService.SNAP_MODE, BeeVpnService.MODE_PSIPHON);

        // Reconcile snapshot against live service & OS VPN state so crash/force-stop
        // never leaves the widget stuck on ON.
        boolean serviceRunning = BeeVpnService.isRunning();
        boolean serviceConnecting = BeeVpnService.isConnecting();
        boolean connected = snapConnected && serviceRunning;
        boolean connecting = snapConnecting && serviceConnecting;

        if (!serviceRunning && !serviceConnecting) {
            if (snapConnected || snapConnecting) {
                snap.edit()
                        .putBoolean(BeeVpnService.SNAP_CONNECTED, false)
                        .putBoolean(BeeVpnService.SNAP_CONNECTING, false)
                        .putLong(BeeVpnService.SNAP_RX_SPEED, 0)
                        .putLong(BeeVpnService.SNAP_TX_SPEED, 0)
                        .putInt(BeeVpnService.SNAP_LATENCY, -1)
                        .apply();
            }
            connected = false;
            connecting = false;
            rxSpeed = 0;
            txSpeed = 0;
            latency = -1;
        } else if (serviceRunning) {
            connected = true;
            connecting = false;
            mode = BeeVpnService.getCurrentMode();
        } else {
            connected = false;
            connecting = true;
            mode = BeeVpnService.getCurrentMode();
        }

        // Guard against stale widget prefs after state reconciliation.
        context.getSharedPreferences(WIDGET_STATE_PREFS, Context.MODE_PRIVATE).edit()
                .putBoolean(KEY_LAST_CONNECTED, connected)
                .putBoolean(KEY_LAST_CONNECTING, connecting)
                .putInt(KEY_LAST_MODE, mode)
                .apply();

        render(context, manager, ids, connected, connecting, false, rxSpeed, txSpeed, latency, mode);
    }

    private static void render(Context context, AppWidgetManager manager, int[] ids,
                               boolean connected, boolean connecting, boolean transitional,
                               long rxSpeed, long txSpeed, int latency, int mode) {
        RemoteViews views = new RemoteViews(context.getPackageName(), R.layout.widget_layout);

        int dotRes;
        int trackRes;
        int stateText;
        int stateColor;
        if (connected) {
            boolean dnsOnly = mode == BeeVpnService.MODE_CLOUDFLARE;
            dotRes = dnsOnly ? R.drawable.widget_dot_gold : R.drawable.widget_dot_green;
            trackRes = dnsOnly ? R.drawable.widget_track_dns : R.drawable.widget_track_on;
            stateText = dnsOnly ? R.string.widget_state_dns : R.string.widget_state_protected;
            stateColor = dnsOnly ? R.color.bee_gold : R.color.status_connected;
            views.setViewVisibility(R.id.widget_thumb_off, View.GONE);
            views.setViewVisibility(R.id.widget_thumb_mid, View.GONE);
            views.setViewVisibility(R.id.widget_thumb_on, View.VISIBLE);
            views.setViewVisibility(R.id.widget_toggle_label_off, View.GONE);
            views.setViewVisibility(R.id.widget_toggle_label_on, View.VISIBLE);
        } else if (connecting || transitional) {
            dotRes = R.drawable.widget_dot_gold;
            trackRes = R.drawable.widget_track_connecting;
            int phase = BeeVpnService.getPhase();
            stateText = connecting
                    ? (phase == BeeVpnService.PHASE_RECONNECTING ? R.string.widget_state_reconnecting
                            : (phase == BeeVpnService.PHASE_WAITING_NETWORK ? R.string.widget_state_waiting
                                    : R.string.widget_state_connecting))
                    : R.string.widget_state_stopping;
            stateColor = R.color.bee_gold;
            views.setViewVisibility(R.id.widget_thumb_off, View.GONE);
            views.setViewVisibility(R.id.widget_thumb_mid, View.VISIBLE);
            views.setViewVisibility(R.id.widget_thumb_on, View.GONE);
            views.setViewVisibility(R.id.widget_toggle_label_off, View.GONE);
            views.setViewVisibility(R.id.widget_toggle_label_on, View.GONE);
        } else {
            dotRes = R.drawable.widget_dot_red;
            trackRes = R.drawable.widget_track_off;
            stateText = R.string.widget_state_off;
            stateColor = R.color.text_dim;
            views.setViewVisibility(R.id.widget_thumb_off, View.VISIBLE);
            views.setViewVisibility(R.id.widget_thumb_mid, View.GONE);
            views.setViewVisibility(R.id.widget_thumb_on, View.GONE);
            views.setViewVisibility(R.id.widget_toggle_label_off, View.VISIBLE);
            views.setViewVisibility(R.id.widget_toggle_label_on, View.GONE);
        }

        views.setTextViewText(R.id.widget_state, context.getString(stateText));
        views.setTextColor(R.id.widget_state, context.getResources().getColor(stateColor));
        views.setInt(R.id.widget_status_dot, "setBackgroundResource", dotRes);
        views.setInt(R.id.widget_toggle, "setBackgroundResource", trackRes);

        Intent toggleIntent = new Intent(context, WidgetToggleActivity.class);
        toggleIntent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_NO_ANIMATION);
        PendingIntent togglePending = PendingIntent.getActivity(
                context, 1, toggleIntent,
                PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        views.setOnClickPendingIntent(R.id.widget_toggle, togglePending);

        if (connected) {
            views.setTextViewText(R.id.widget_down_speed, "DL " + BeeVpnService.formatSpeed(rxSpeed));
            views.setTextViewText(R.id.widget_up_speed, "UL " + BeeVpnService.formatSpeed(txSpeed));
            if (latency > 0) {
                int colorRes = latency < 90 ? R.color.status_connected
                        : (latency < 190 ? R.color.bee_gold : R.color.status_disconnected);
                views.setTextViewText(R.id.widget_latency, latency + " ms");
                views.setTextColor(R.id.widget_latency, context.getResources().getColor(colorRes));
            } else {
                views.setTextViewText(R.id.widget_latency, "Idle");
                views.setTextColor(R.id.widget_latency, context.getResources().getColor(R.color.text_gray));
            }
        } else if (connecting || transitional) {
            views.setTextViewText(R.id.widget_down_speed, "DL 0.0 KB/s");
            views.setTextViewText(R.id.widget_up_speed, "UL 0.0 KB/s");
            views.setTextViewText(R.id.widget_latency, connecting ? "Connecting" : "Stopping");
            views.setTextColor(R.id.widget_latency, context.getResources().getColor(R.color.bee_gold));
        } else {
            views.setTextViewText(R.id.widget_down_speed, "DL 0.0 KB/s");
            views.setTextViewText(R.id.widget_up_speed, "UL 0.0 KB/s");
            views.setTextViewText(R.id.widget_latency, "Off");
            views.setTextColor(R.id.widget_latency, context.getResources().getColor(R.color.text_dim));
        }

        Intent open = new Intent(context, MainActivity.class);
        PendingIntent pi = PendingIntent.getActivity(
                context, 0, open, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        views.setOnClickPendingIntent(R.id.widget_root, pi);

        manager.updateAppWidget(ids, views);
    }

    /** Clears cached snapshot state when the OS restarts after boot or package update. */
    public static void clearSnapshot(Context context) {
        if (context == null) return;
        context.getSharedPreferences(BeeVpnService.PREF_SNAPSHOT, Context.MODE_PRIVATE).edit()
                .putBoolean(BeeVpnService.SNAP_CONNECTED, false)
                .putBoolean(BeeVpnService.SNAP_CONNECTING, false)
                .putLong(BeeVpnService.SNAP_DURATION, 0)
                .putLong(BeeVpnService.SNAP_RX_BYTES, 0)
                .putLong(BeeVpnService.SNAP_TX_BYTES, 0)
                .putLong(BeeVpnService.SNAP_RX_SPEED, 0)
                .putLong(BeeVpnService.SNAP_TX_SPEED, 0)
                .putInt(BeeVpnService.SNAP_LATENCY, -1)
                .commit();
        refreshAll(context);
    }
}
