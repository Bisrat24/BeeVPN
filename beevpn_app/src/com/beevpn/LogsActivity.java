package com.beevpn;

import android.app.Activity;
import android.content.BroadcastReceiver;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.os.Build;
import android.os.Bundle;
import android.text.SpannableStringBuilder;
import android.text.SpannableString;
import android.text.Spanned;
import android.text.style.ForegroundColorSpan;
import android.view.View;
import android.widget.Button;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import java.util.Locale;

/** Full log console, session traffic totals and latency history. */
public class LogsActivity extends Activity {

    private static final String PREF_NAME = "beevpn_prefs";
    private static final String KEY_REGION = "egress_region";

    private static final int FILTER_ALL = 0;
    private static final int FILTER_INFO = 1;
    private static final int FILTER_WARN = 2;

    private TextView mTvLogs;
    private ScrollView mScrollLogs;
    private Button mBtnToggleLogs;
    private Button mBtnFilterAll;
    private Button mBtnFilterInfo;
    private Button mBtnFilterWarn;
    private TextView mTvDownload;
    private TextView mTvUpload;
    private TextView mTvServerTitle;
    private TextView mTvServerSub;
    private LatencySparkline mSparkline;

    private int mFilter = FILTER_ALL;
    private boolean mLogsVisible = true;

    private final BroadcastReceiver mLogReceiver = new BroadcastReceiver() {
        @Override
        public void onReceive(Context context, Intent intent) {
            if (intent == null) return;
            String action = intent.getAction();
            if (LogManager.ACTION_NEW_LOG.equals(action)) {
                renderLogs();
            } else if (BeeVpnService.ACTION_STATUS_UPDATE.equals(action)) {
                long rxBytes = intent.getLongExtra(BeeVpnService.EXTRA_RX_BYTES, 0);
                long txBytes = intent.getLongExtra(BeeVpnService.EXTRA_TX_BYTES, 0);
                setText(mTvDownload, "DL " + BeeVpnService.formatBytes(rxBytes));
                setText(mTvUpload, "UL " + BeeVpnService.formatBytes(txBytes));
                int latency = intent.getIntExtra(BeeVpnService.EXTRA_LATENCY, -1);
                if (mSparkline != null && latency > 0) mSparkline.addSample(latency);
                updateServerInfo(intent.getIntExtra(BeeVpnService.EXTRA_ACTIVE_MODE,
                        BeeVpnService.MODE_PSIPHON));
            }
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_logs);
        LogManager.init(this);

        View btnBack = findViewById(R.id.btn_back);
        if (btnBack != null) btnBack.setOnClickListener(v -> finish());

        mTvLogs = findViewById(R.id.tv_logs);
        mScrollLogs = findViewById(R.id.scroll_logs);
        mBtnToggleLogs = findViewById(R.id.btn_toggle_logs);
        mBtnFilterAll = findViewById(R.id.btn_filter_all);
        mBtnFilterInfo = findViewById(R.id.btn_filter_info);
        mBtnFilterWarn = findViewById(R.id.btn_filter_warn);
        mTvDownload = findViewById(R.id.tv_download);
        mTvUpload = findViewById(R.id.tv_upload);
        mTvServerTitle = findViewById(R.id.tv_server_title);
        mTvServerSub = findViewById(R.id.tv_server_sub);
        mSparkline = findViewById(R.id.latency_sparkline);

        if (mBtnToggleLogs != null) {
            mBtnToggleLogs.setOnClickListener(v -> {
                if (mScrollLogs == null) return;
                mLogsVisible = !mLogsVisible;
                mScrollLogs.setVisibility(mLogsVisible ? View.VISIBLE : View.GONE);
                mBtnToggleLogs.setText(mLogsVisible ? "HIDE" : "SHOW");
                if (mLogsVisible) scrollToBottom();
            });
        }

        if (mBtnFilterAll != null) mBtnFilterAll.setOnClickListener(v -> setFilter(FILTER_ALL));
        if (mBtnFilterInfo != null) mBtnFilterInfo.setOnClickListener(v -> setFilter(FILTER_INFO));
        if (mBtnFilterWarn != null) mBtnFilterWarn.setOnClickListener(v -> setFilter(FILTER_WARN));

        View btnCopy = findViewById(R.id.btn_copy_logs);
        if (btnCopy != null) {
            btnCopy.setOnClickListener(v -> {
                ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
                if (cm != null) {
                    CharSequence text = mTvLogs != null ? mTvLogs.getText() : "";
                    cm.setPrimaryClip(ClipData.newPlainText("BeeVPN Logs", text.toString()));
                    Toast.makeText(this, "Logs copied to clipboard", Toast.LENGTH_SHORT).show();
                }
            });
        }
        View btnClear = findViewById(R.id.btn_clear_logs);
        if (btnClear != null) {
            btnClear.setOnClickListener(v -> {
                LogManager.clear();
                renderLogs();
            });
        }

        renderLogs();
    }

    @Override
    protected void onResume() {
        super.onResume();
        IntentFilter filter = new IntentFilter();
        filter.addAction(LogManager.ACTION_NEW_LOG);
        filter.addAction(BeeVpnService.ACTION_STATUS_UPDATE);
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(mLogReceiver, filter, 4);
        else registerReceiver(mLogReceiver, filter);
        renderLogs();
        updateServerInfo(BeeVpnService.getCurrentMode());
    }

    @Override
    protected void onPause() {
        super.onPause();
        try {
            unregisterReceiver(mLogReceiver);
        } catch (Exception ignored) {}
    }

    private void setFilter(int filter) {
        mFilter = filter;
        setChip(mBtnFilterAll, filter == FILTER_ALL);
        setChip(mBtnFilterInfo, filter == FILTER_INFO);
        setChip(mBtnFilterWarn, filter == FILTER_WARN);
        renderLogs();
    }

    private void setChip(Button button, boolean active) {
        if (button == null) return;
        button.setBackgroundResource(active
                ? R.drawable.chip_tab_active : R.drawable.chip_tab_inactive);
        button.setTextColor(resolveColor(active ? R.color.bee_gold : R.color.text_dim));
    }

    private int resolveColor(int resId) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M) return getColor(resId);
        return getResources().getColor(resId);
    }

    private void renderLogs() {
        if (mTvLogs == null) return;
        String all = LogManager.getAllLogs();
        String[] lines = all.split("\n");
        SpannableStringBuilder sb = new SpannableStringBuilder();
        for (String line : lines) {
            if (line == null || line.isEmpty()) continue;
            if (!matchesFilter(line)) continue;
            sb.append(colorize(line));
            sb.append('\n');
        }
        mTvLogs.setText(sb);
        scrollToBottom();
    }

    private SpannableString colorize(String line) {
        SpannableString span = new SpannableString(line);
        int start = line.indexOf(']') + 1;
        while (start < line.length() && Character.isWhitespace(line.charAt(start))) start++;
        int end = start;
        while (end < line.length() && !Character.isWhitespace(line.charAt(end))) end++;
        if (start >= end) return span;

        String tag = line.substring(start, end).toUpperCase(Locale.US);
        int color;
        if ("ACTIVE".equals(tag) || "STATUS".equals(tag)) {
            color = resolveColor(R.color.status_connected);
        } else if ("WARN".equals(tag) || "ERROR".equals(tag) || "ALERT".equals(tag)) {
            color = resolveColor(R.color.status_disconnected);
        } else {
            color = resolveColor(R.color.text_dim);
        }
        span.setSpan(new ForegroundColorSpan(color), start, end, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
        return span;
    }

    private boolean matchesFilter(String line) {
        if (mFilter == FILTER_ALL) return true;
        String tag = extractTag(line);
        boolean isWarn = "WARN".equals(tag) || "ERROR".equals(tag) || "ALERT".equals(tag);
        return mFilter == FILTER_WARN ? isWarn : !isWarn;
    }

    private static String extractTag(String line) {
        int start = line.indexOf(']') + 1;
        while (start < line.length() && Character.isWhitespace(line.charAt(start))) start++;
        int end = start;
        while (end < line.length() && !Character.isWhitespace(line.charAt(end))) end++;
        return start < end ? line.substring(start, end).toUpperCase(Locale.US) : "";
    }

    private void scrollToBottom() {
        if (mScrollLogs != null) {
            mScrollLogs.post(() -> mScrollLogs.fullScroll(View.FOCUS_DOWN));
        }
    }

    private void updateServerInfo(int mode) {
        SharedPreferences prefs = getSharedPreferences(PREF_NAME, MODE_PRIVATE);
        String region = prefs.getString(KEY_REGION, "");
        if (mode == BeeVpnService.MODE_CLOUDFLARE) {
            setText(mTvServerTitle, "Cloudflare DNS (1.1.1.1)");
            setText(mTvServerSub, "Encrypted DNS (DoT) with UDP fallback");
        } else if (region == null || region.isEmpty()) {
            setText(mTvServerTitle, "Psiphon Fleet (Auto)");
            setText(mTvServerSub, "Global obfuscated circumvention network");
        } else {
            setText(mTvServerTitle, "Psiphon Fleet (" + region + ")");
            setText(mTvServerSub, "Exit region pinned to " + region);
        }
    }

    private static void setText(TextView tv, String text) {
        if (tv != null) tv.setText(text);
    }
}
