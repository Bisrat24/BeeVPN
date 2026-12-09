package com.beevpn;

import android.app.Activity;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.net.VpnService;
import android.os.Build;
import android.os.Bundle;
import android.util.TypedValue;
import android.view.View;
import android.widget.AdapterView;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.Toast;

import java.util.Locale;

/**
 * Minimal dashboard: mode selection, connect button, compact live stats and the
 * slide-out navigation drawer. All configuration lives in SettingsActivity and
 * the log console in LogsActivity.
 */
public class MainActivity extends Activity {

    private static final int REQUEST_VPN_PERMISSION = 2024;
    private static final String PREF_NAME = "beevpn_prefs";
    private static final String KEY_MODE = "selected_mode";

    private TextView mTvStatusBadge;
    private TextView mTvConnectionState;
    private TextView mTvHint;
    private TextView mTvProtectionScope;
    private TextView mTvDuration;
    private TextView mTvDownloadSpeed;
    private TextView mTvUploadSpeed;
    private TextView mTvLatency;
    private TextView mTvExitRegion;
    private TextView mTvDrawerVersion;
    private TextView mTvUpdateBadge;
    private Button mBtnToggleVpn;
    private Spinner mSpinnerMode;
    private android.animation.ObjectAnimator mPulseAnimator;

    private View mDrawerContent;
    private View mDrawerPanel;
    private View mBackdrop;
    private boolean mDrawerOpen = false;
    private float mDrawerWidthPx;

    private int mSelectedMode = BeeVpnService.MODE_PSIPHON;
    private int mActiveMode = BeeVpnService.MODE_PSIPHON;
    private String mStatusNotice = null;
    private String mConnectedRegion = "";

    private final BroadcastReceiver mStatusReceiver = new BroadcastReceiver() {
        @Override
        public void onReceive(Context context, Intent intent) {
            if (intent == null || !BeeVpnService.ACTION_STATUS_UPDATE.equals(intent.getAction())) return;
            boolean isConnected = intent.getBooleanExtra(BeeVpnService.EXTRA_IS_CONNECTED, false);
            boolean isConnecting = intent.getBooleanExtra(BeeVpnService.EXTRA_IS_CONNECTING, false);
            int latency = intent.getIntExtra(BeeVpnService.EXTRA_LATENCY, -1);
            mActiveMode = intent.getIntExtra(BeeVpnService.EXTRA_ACTIVE_MODE, mSelectedMode);
            mStatusNotice = intent.getStringExtra(BeeVpnService.EXTRA_NOTICE);
            String region = intent.getStringExtra(BeeVpnService.EXTRA_CONNECTED_REGION);
            mConnectedRegion = region == null ? "" : region;
            updateUiState(isConnected, isConnecting,
                    intent.getStringExtra(BeeVpnService.EXTRA_STATUS_MSG),
                    intent.getLongExtra(BeeVpnService.EXTRA_DURATION, 0),
                    intent.getLongExtra(BeeVpnService.EXTRA_RX_SPEED, 0),
                    intent.getLongExtra(BeeVpnService.EXTRA_TX_SPEED, 0),
                    latency);
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_main);
        LogManager.init(this);

        mTvStatusBadge = findViewById(R.id.tv_status_badge);
        mTvConnectionState = findViewById(R.id.tv_connection_state);
        mTvHint = findViewById(R.id.tv_hint);
        mTvProtectionScope = findViewById(R.id.tv_protection_scope);
        mTvDuration = findViewById(R.id.tv_duration);
        mTvDownloadSpeed = findViewById(R.id.tv_download_speed);
        mTvUploadSpeed = findViewById(R.id.tv_upload_speed);
        mTvLatency = findViewById(R.id.tv_latency);
        mTvExitRegion = findViewById(R.id.tv_exit_region);
        mTvDrawerVersion = findViewById(R.id.tv_drawer_version);
        mTvUpdateBadge = findViewById(R.id.tv_update_badge);
        mBtnToggleVpn = findViewById(R.id.btn_toggle_vpn);
        mSpinnerMode = findViewById(R.id.spinner_mode);

        mDrawerContent = findViewById(R.id.drawer_content);
        mDrawerPanel = findViewById(R.id.drawer_panel);
        mBackdrop = findViewById(R.id.drawer_backdrop);
        mDrawerWidthPx = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, 280,
                getResources().getDisplayMetrics());

        SharedPreferences prefs = getSharedPreferences(PREF_NAME, MODE_PRIVATE);
        mSelectedMode = prefs.getInt(KEY_MODE, BeeVpnService.MODE_PSIPHON);

        setupModeSpinner();
        if (mBtnToggleVpn != null) mBtnToggleVpn.setOnClickListener(v -> toggleVpn());
        setupDrawer();

        if (Build.VERSION.SDK_INT >= 33) {
            if (checkSelfPermission("android.permission.POST_NOTIFICATIONS") != PackageManager.PERMISSION_GRANTED) {
                requestPermissions(new String[]{"android.permission.POST_NOTIFICATIONS"}, 101);
            }
        }

        syncActiveMode();
        updateUiState(BeeVpnService.isRunning(), BeeVpnService.isConnecting(),
                null, 0, 0, 0, -1);
        showVersion();
        handleShortcutIntent(getIntent());

        GitHubUpdater.cleanupCachedApk(this);
        updateUpdateBadge(GitHubUpdater.hasCachedUpdate(this));
        GitHubUpdater.checkSilentlyIfDue(this, (available, tag) ->
                runOnUiThread(() -> updateUpdateBadge(available)));
    }

    private void showVersion() {
        String version = GitHubUpdater.getCurrentVersionName(this);
        if (mTvDrawerVersion != null) {
            mTvDrawerVersion.setText("v" + version);
        }
    }

    private void updateUpdateBadge(boolean available) {
        if (mTvUpdateBadge != null) {
            mTvUpdateBadge.setVisibility(available ? View.VISIBLE : View.GONE);
        }
    }

    private void setupDrawer() {
        View btnMenu = findViewById(R.id.btn_menu);
        if (btnMenu != null) btnMenu.setOnClickListener(v -> setDrawerOpen(!mDrawerOpen));
        if (mBackdrop != null) mBackdrop.setOnClickListener(v -> setDrawerOpen(false));

        View btnSettings = findViewById(R.id.btn_settings);
        if (btnSettings != null) {
            btnSettings.setOnClickListener(v -> {
                setDrawerOpen(false);
                startActivity(new Intent(this, SettingsActivity.class));
            });
        }
        View btnLogs = findViewById(R.id.btn_logs);
        if (btnLogs != null) {
            btnLogs.setOnClickListener(v -> {
                setDrawerOpen(false);
                startActivity(new Intent(this, LogsActivity.class));
            });
        }
        View btnUpdates = findViewById(R.id.btn_check_updates);
        if (btnUpdates != null) {
            btnUpdates.setOnClickListener(v -> {
                setDrawerOpen(false);
                GitHubUpdater.checkAndPrompt(this, () ->
                        updateUpdateBadge(GitHubUpdater.hasCachedUpdate(this)));
            });
        }
    }

    private void setDrawerOpen(boolean open) {
        mDrawerOpen = open;
        if (mDrawerContent != null) {
            mDrawerContent.animate().translationX(open ? mDrawerWidthPx : 0f).setDuration(220).start();
        }
        if (mDrawerPanel != null) {
            mDrawerPanel.animate().translationX(open ? 0f : -mDrawerWidthPx).setDuration(220).start();
        }
        if (mBackdrop != null) {
            mBackdrop.animate().cancel();
            if (open) {
                mBackdrop.setAlpha(0f);
                mBackdrop.setVisibility(View.VISIBLE);
                mBackdrop.animate().alpha(1f).setDuration(220).start();
            } else {
                mBackdrop.animate().alpha(0f).setDuration(220)
                        .withEndAction(() -> {
                            if (!mDrawerOpen && mBackdrop != null) {
                                mBackdrop.setVisibility(View.GONE);
                            }
                        }).start();
            }
        }
    }

    @Override
    public void onBackPressed() {
        if (mDrawerOpen) {
            setDrawerOpen(false);
            return;
        }
        super.onBackPressed();
    }

    private void setupModeSpinner() {
        if (mSpinnerMode == null) return;
        String[] modes = new String[]{
                "1. Psiphon Circumvention (Bypass)",
                "2. Cloudflare DNS (1.1.1.1 Fast)"
        };
        ArrayAdapter<String> adapter = new ArrayAdapter<>(this, R.layout.spinner_item, modes);
        adapter.setDropDownViewResource(R.layout.spinner_dropdown_item);
        mSpinnerMode.setAdapter(adapter);
        mSpinnerMode.setSelection(mSelectedMode);

        mSpinnerMode.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            @Override
            public void onItemSelected(AdapterView<?> parent, View view, int position, long id) {
                mSelectedMode = position;
                getSharedPreferences(PREF_NAME, MODE_PRIVATE).edit().putInt(KEY_MODE, position).apply();
                if (!BeeVpnService.isRunning() && !BeeVpnService.isConnecting()) {
                    mActiveMode = mSelectedMode;
                    updateProtectionScope();
                }
                LogManager.log("UI", "Selected mode: "
                        + (position == 0 ? "Psiphon Circumvention" : "Cloudflare DNS"));
            }

            @Override
            public void onNothingSelected(AdapterView<?> parent) {}
        });
    }

    @Override
    protected void onResume() {
        super.onResume();
        IntentFilter filter = new IntentFilter(BeeVpnService.ACTION_STATUS_UPDATE);
        // 4 == RECEIVER_NOT_EXPORTED (API 33+); all broadcasts come from this app.
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(mStatusReceiver, filter, 4);
        else registerReceiver(mStatusReceiver, filter);
        syncActiveMode();
        SharedPreferences snap = getSharedPreferences(BeeVpnService.PREF_SNAPSHOT, MODE_PRIVATE);
        mConnectedRegion = BeeVpnService.isRunning()
                ? snap.getString(BeeVpnService.SNAP_CONNECTED_REGION, "") : "";
        updateUiState(BeeVpnService.isRunning(), BeeVpnService.isConnecting(),
                null,
                BeeVpnService.isRunning() ? snap.getLong(BeeVpnService.SNAP_DURATION, 0) : 0,
                BeeVpnService.isRunning() ? snap.getLong(BeeVpnService.SNAP_RX_SPEED, 0) : 0,
                BeeVpnService.isRunning() ? snap.getLong(BeeVpnService.SNAP_TX_SPEED, 0) : 0,
                BeeVpnService.isRunning() ? snap.getInt(BeeVpnService.SNAP_LATENCY, -1) : -1);
        updateUpdateBadge(GitHubUpdater.hasCachedUpdate(this));
        BeeVpnWidget.refreshAll(this);
    }

    @Override
    protected void onPause() {
        super.onPause();
        try {
            unregisterReceiver(mStatusReceiver);
        } catch (Exception ignored) {}
        stopConnectPulse();
    }

    private void syncActiveMode() {
        mActiveMode = (BeeVpnService.isRunning() || BeeVpnService.isConnecting())
                ? BeeVpnService.getCurrentMode()
                : mSelectedMode;
    }

    private int resolveColor(int resId) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M) return getColor(resId);
        return getResources().getColor(resId);
    }

    private void toggleVpn() {
        if (BeeVpnService.isRunning() || BeeVpnService.isConnecting()) {
            Intent intent = new Intent(this, BeeVpnService.class);
            intent.setAction(BeeVpnService.ACTION_DISCONNECT);
            startService(intent);
        } else {
            Intent vpnIntent = VpnService.prepare(this);
            if (vpnIntent != null) {
                startActivityForResult(vpnIntent, REQUEST_VPN_PERMISSION);
            } else {
                startVpnService();
            }
        }
    }

    private void startVpnService() {
        Intent intent = new Intent(this, BeeVpnService.class);
        intent.setAction(BeeVpnService.ACTION_CONNECT);
        intent.putExtra(BeeVpnService.EXTRA_MODE, mSelectedMode);
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            startForegroundService(intent);
        } else {
            startService(intent);
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode == REQUEST_VPN_PERMISSION) {
            if (resultCode == RESULT_OK) {
                startVpnService();
            } else {
                Toast.makeText(this, "VPN permission is required to create tunnel", Toast.LENGTH_SHORT).show();
            }
        }
    }

    private void updateUiState(boolean isConnected, boolean isConnecting, String statusMsg,
                               long durationSec, long rxSpeed, long txSpeed, int latency) {
        if (mTvExitRegion != null) {
            if (isConnected) {
                mTvExitRegion.setText(mActiveMode == BeeVpnService.MODE_CLOUDFLARE
                        ? getString(R.string.exit_region_cloudflare)
                        : (mConnectedRegion == null || mConnectedRegion.isEmpty()
                                ? getString(R.string.exit_region_auto)
                                : mConnectedRegion.toUpperCase(Locale.US)));
            } else {
                mTvExitRegion.setText(isConnecting
                        ? getString(R.string.exit_region_negotiating)
                        : getString(R.string.exit_region_auto));
            }
        }
        if (isConnected) {
            stopConnectPulse();
            setButtonState(R.string.disconnect, R.drawable.btn_disconnect_bg);

            boolean dnsOnly = mActiveMode == BeeVpnService.MODE_CLOUDFLARE;
            setBadgeState(dnsOnly ? "DNS ONLY" : getString(R.string.status_connected_desc),
                    dnsOnly ? R.drawable.badge_dns_bg : R.drawable.badge_connected_bg,
                    dnsOnly ? R.color.bee_gold : R.color.status_connected);

            String modeName;
            if (dnsOnly) {
                modeName = statusMsg != null ? statusMsg : "DNS-ONLY MODE";
            } else if (mConnectedRegion != null && !mConnectedRegion.isEmpty()) {
                modeName = "PSIPHON · " + mConnectedRegion.toUpperCase(Locale.US);
            } else {
                modeName = statusMsg != null ? statusMsg : "PSIPHON ACTIVE";
            }
            setText(mTvConnectionState, modeName.toUpperCase(Locale.US),
                    resolveColor(dnsOnly ? R.color.bee_gold : R.color.status_connected));
            setText(mTvHint, dnsOnly
                    ? "DNS encrypted only - your IP traffic is NOT tunneled"
                    : "Traffic is encrypted and securely routed");

            long hrs = durationSec / 3600;
            long mins = (durationSec % 3600) / 60;
            long secs = durationSec % 60;
            setText(mTvDuration, String.format(Locale.US, "%02d:%02d:%02d", hrs, mins, secs));
            setText(mTvDownloadSpeed, BeeVpnService.formatSpeed(rxSpeed));
            setText(mTvUploadSpeed, BeeVpnService.formatSpeed(txSpeed));
            setLatency(latency);
            setModeEnabled(false);
        } else if (isConnecting) {
            startConnectPulse();
            setButtonState("CANCEL", R.drawable.btn_connecting_bg);

            setBadgeState("CONNECTING", R.drawable.badge_status_bg, R.color.bee_gold);
            setText(mTvConnectionState, statusMsg != null ? statusMsg.toUpperCase(Locale.US) : "SECURING TUNNEL...",
                    resolveColor(R.color.bee_gold));
            setText(mTvHint, "Negotiating handshake with server fleet...");
            setText(mTvDuration, "00:00:00");
            setText(mTvDownloadSpeed, "0.0 KB/s");
            setText(mTvUploadSpeed, "0.0 KB/s");
            setText(mTvLatency, "Probing", resolveColor(R.color.bee_gold));
            setModeEnabled(false);
        } else {
            stopConnectPulse();
            mActiveMode = mSelectedMode;
            mConnectedRegion = "";
            setButtonState(R.string.connect, R.drawable.btn_connect_bg);

            setBadgeState(getString(R.string.status_not_connected), R.drawable.badge_status_bg,
                    R.color.status_disconnected);
            setText(mTvConnectionState, "DISCONNECTED", resolveColor(R.color.text_dim));
            setText(mTvHint, getString(R.string.protection_idle));
            setText(mTvDuration, "00:00:00");
            setText(mTvDownloadSpeed, "0.0 KB/s");
            setText(mTvUploadSpeed, "0.0 KB/s");
            setText(mTvLatency, "Idle", resolveColor(R.color.text_dim));
            setModeEnabled(true);
        }
        if (mTvProtectionScope != null) {
            mTvProtectionScope.setVisibility(isConnected ? View.VISIBLE : View.GONE);
        }
        updateProtectionScope();
    }

    private void setButtonState(int textRes, int bgRes) {
        if (mBtnToggleVpn == null) return;
        mBtnToggleVpn.setText(textRes);
        mBtnToggleVpn.setBackgroundResource(bgRes);
    }

    private void setButtonState(String text, int bgRes) {
        if (mBtnToggleVpn == null) return;
        mBtnToggleVpn.setText(text);
        mBtnToggleVpn.setBackgroundResource(bgRes);
    }

    private void setBadgeState(String text, int bgRes, int colorRes) {
        if (mTvStatusBadge == null) return;
        mTvStatusBadge.setText(text);
        mTvStatusBadge.setBackgroundResource(bgRes);
        mTvStatusBadge.setTextColor(resolveColor(colorRes));
    }

    private void setText(TextView tv, String text) {
        if (tv != null) tv.setText(text);
    }

    private void setText(TextView tv, String text, int color) {
        if (tv == null) return;
        tv.setText(text);
        tv.setTextColor(color);
    }

    private void setLatency(int latency) {
        if (mTvLatency == null) return;
        if (latency > 0) {
            if (latency < 90) {
                mTvLatency.setText(latency + " ms Fast");
                mTvLatency.setTextColor(resolveColor(R.color.status_connected));
            } else if (latency < 190) {
                mTvLatency.setText(latency + " ms Good");
                mTvLatency.setTextColor(resolveColor(R.color.bee_gold));
            } else {
                mTvLatency.setText(latency + " ms Slow");
                mTvLatency.setTextColor(resolveColor(R.color.status_disconnected));
            }
        } else {
            mTvLatency.setText("Measuring");
            mTvLatency.setTextColor(resolveColor(R.color.text_dim));
        }
    }

    private void setModeEnabled(boolean enabled) {
        if (mSpinnerMode == null) return;
        mSpinnerMode.setEnabled(enabled);
        mSpinnerMode.setAlpha(enabled ? 1f : 0.45f);
    }

    private void updateProtectionScope() {
        if (mTvProtectionScope == null) return;
        if (mStatusNotice != null && !mStatusNotice.isEmpty()) {
            mTvProtectionScope.setText(mStatusNotice);
            return;
        }
        if (!BeeVpnService.isRunning() && !BeeVpnService.isConnecting()) {
            mTvProtectionScope.setText(R.string.protection_idle);
            return;
        }
        if (mActiveMode == BeeVpnService.MODE_CLOUDFLARE) {
            mTvProtectionScope.setText(R.string.protection_dns);
            return;
        }
        SharedPreferences prefs = getSharedPreferences(PREF_NAME, MODE_PRIVATE);
        int routingMode = prefs.getInt(SettingsActivity.KEY_ROUTING_MODE, -1);
        int count = prefs.getStringSet(SettingsActivity.KEY_SELECTED_PACKAGES, null) == null
                ? 0 : prefs.getStringSet(SettingsActivity.KEY_SELECTED_PACKAGES, null).size();
        if (routingMode == SettingsActivity.ROUTING_ONLY_SELECTED) {
            mTvProtectionScope.setText(getString(R.string.protection_selected, count));
        } else if (routingMode == SettingsActivity.ROUTING_BYPASS_SELECTED) {
            mTvProtectionScope.setText(getString(R.string.protection_bypass, count));
        } else {
            mTvProtectionScope.setText(R.string.protection_all);
        }
    }

    private void handleShortcutIntent(Intent intent) {
        if (intent == null) return;
        if (!intent.getBooleanExtra("com.beevpn.extra.SHORTCUT_CONNECT", false)) return;
        setIntent(new Intent(this, MainActivity.class)); // do not replay after rotation

        int mode = BeeVpnService.MODE_PSIPHON;
        try {
            String rawMode = intent.getStringExtra("com.beevpn.extra.SHORTCUT_MODE");
            mode = Integer.parseInt(rawMode == null ? "0" : rawMode);
        } catch (Exception ignored) {}
        mode = (mode == BeeVpnService.MODE_CLOUDFLARE)
                ? BeeVpnService.MODE_CLOUDFLARE : BeeVpnService.MODE_PSIPHON;

        mSelectedMode = mode;
        getSharedPreferences(PREF_NAME, MODE_PRIVATE).edit().putInt(KEY_MODE, mode).apply();
        if (mSpinnerMode != null) mSpinnerMode.setSelection(mode);
        mActiveMode = mode;
        updateProtectionScope();

        if (BeeVpnService.isRunning() || BeeVpnService.isConnecting()) {
            Toast.makeText(this, "BeeVPN is already active", Toast.LENGTH_SHORT).show();
            return;
        }
        toggleVpn();
    }

    private void startConnectPulse() {
        if (mBtnToggleVpn == null) return;
        if (mPulseAnimator == null) {
            mPulseAnimator = android.animation.ObjectAnimator.ofFloat(mBtnToggleVpn, "scaleX", 1.0f, 1.05f, 1.0f);
            mPulseAnimator.setDuration(1100);
            mPulseAnimator.setRepeatCount(android.animation.ValueAnimator.INFINITE);
            mPulseAnimator.setRepeatMode(android.animation.ValueAnimator.RESTART);
            mPulseAnimator.addUpdateListener(anim -> {
                if (mBtnToggleVpn != null) {
                    float s = (Float) anim.getAnimatedValue();
                    mBtnToggleVpn.setScaleY(s);
                    // Subtle breathing alpha between 1.0 and 0.85 while connecting.
                    float t = (s - 1.0f) / 0.05f;
                    mBtnToggleVpn.setAlpha(1.0f - 0.15f * t);
                }
            });
        }
        if (!mPulseAnimator.isRunning()) mPulseAnimator.start();
    }

    private void stopConnectPulse() {
        if (mPulseAnimator != null && mPulseAnimator.isRunning()) mPulseAnimator.cancel();
        if (mBtnToggleVpn != null) {
            mBtnToggleVpn.setScaleX(1.0f);
            mBtnToggleVpn.setScaleY(1.0f);
            mBtnToggleVpn.setAlpha(1.0f);
        }
    }
}
