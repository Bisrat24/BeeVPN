package com.beevpn;

import android.app.Activity;
import android.app.AlertDialog;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageInfo;
import android.content.pm.PackageInstaller;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;
import android.widget.Toast;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedInputStream;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.util.Locale;

/**
 * Checks GitHub Releases (Bisrat24/BeeVPN) for newer APK versions, downloads
 * with progress tracking, validates package identity, and installs via Android
 * PackageInstaller without needing FileProvider or third-party dependencies.
 */
public final class GitHubUpdater {

    public static final String REPO_RELEASES_WEB = "https://github.com/Bisrat24/BeeVPN/releases";
    private static final String LATEST_API_URL =
            "https://api.github.com/repos/Bisrat24/BeeVPN/releases/latest";
    private static final String RELEASES_LIST_API_URL =
            "https://api.github.com/repos/Bisrat24/BeeVPN/releases?per_page=1";

    private static final String PREFS = "beevpn_updater";
    private static final String KEY_LAST_CHECK_MS = "last_check_ms";
    private static final String KEY_LATEST_TAG = "latest_tag";
    private static final String KEY_LATEST_URL = "latest_url";
    private static final long SILENT_CHECK_INTERVAL_MS = 24L * 60L * 60L * 1000L;
    private static final int TIMEOUT_MS = 10000;
    private static final int MAX_REDIRECTS = 5;

    private GitHubUpdater() {}

    public static final class ReleaseInfo {
        public final String tagName;
        public final String releaseNotes;
        public final String htmlUrl;
        public final String apkDownloadUrl;
        public final long apkSizeBytes;

        ReleaseInfo(String tagName, String releaseNotes, String htmlUrl,
                    String apkDownloadUrl, long apkSizeBytes) {
            this.tagName = tagName;
            this.releaseNotes = releaseNotes;
            this.htmlUrl = htmlUrl;
            this.apkDownloadUrl = apkDownloadUrl;
            this.apkSizeBytes = apkSizeBytes;
        }
    }

    public interface UpdateBadgeCallback {
        void onResult(boolean updateAvailable, String latestTag);
    }

    public static boolean hasCachedUpdate(Context context) {
        SharedPreferences p = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
        String tag = p.getString(KEY_LATEST_TAG, "");
        return !tag.isEmpty() && isNewerVersion(tag, getCurrentVersionName(context));
    }

    public static void clearPendingUpdateBadge(Context context) {
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
                .remove(KEY_LATEST_TAG)
                .remove(KEY_LATEST_URL)
                .apply();
    }

    public static String getCurrentVersionName(Context context) {
        try {
            PackageInfo pi = context.getPackageManager().getPackageInfo(context.getPackageName(), 0);
            return pi.versionName != null ? pi.versionName : "0.0.0";
        } catch (Exception e) {
            return "0.0.0";
        }
    }

    /** Rate-limited silent check on app launch to light up the drawer update badge. */
    public static void checkSilentlyIfDue(final Context context, final UpdateBadgeCallback callback) {
        final SharedPreferences prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
        long now = System.currentTimeMillis();
        if (now - prefs.getLong(KEY_LAST_CHECK_MS, 0L) < SILENT_CHECK_INTERVAL_MS) {
            if (callback != null) {
                boolean has = hasCachedUpdate(context);
                callback.onResult(has, prefs.getString(KEY_LATEST_TAG, ""));
            }
            return;
        }

        final Context appCtx = context.getApplicationContext();
        final String currentVer = getCurrentVersionName(appCtx);
        new Thread(() -> {
            try {
                ReleaseInfo info = fetchLatestRelease(currentVer);
                prefs.edit().putLong(KEY_LAST_CHECK_MS, System.currentTimeMillis()).apply();
                if (info != null && isNewerVersion(info.tagName, currentVer)) {
                    prefs.edit()
                            .putString(KEY_LATEST_TAG, info.tagName)
                            .putString(KEY_LATEST_URL, info.htmlUrl)
                            .apply();
                    if (callback != null) callback.onResult(true, info.tagName);
                } else {
                    clearPendingUpdateBadge(appCtx);
                    if (callback != null) callback.onResult(false, "");
                }
            } catch (Exception ignored) {
                // Silent check never surfaces transient offline errors.
            }
        }, "BeeVpn-UpdateCheck").start();
    }

    /** User-initiated update check with progress dialog and interactive install prompt. */
    public static void checkAndPrompt(final Activity activity, final Runnable onStatusUpdated) {
        if (activity == null || activity.isFinishing()) return;

        final String currentVer = getCurrentVersionName(activity);
        final AlertDialog checkingDialog = new AlertDialog.Builder(activity)
                .setTitle("Checking GitHub")
                .setMessage("Contacting GitHub Releases (v" + currentVer + ")...")
                .setCancelable(true)
                .create();
        checkingDialog.show();

        new Thread(() -> {
            ReleaseInfo info = null;
            String errorMsg = null;
            try {
                info = fetchLatestRelease(currentVer);
                activity.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
                        .putLong(KEY_LAST_CHECK_MS, System.currentTimeMillis())
                        .apply();
            } catch (Exception e) {
                errorMsg = e.getMessage();
            }

            final ReleaseInfo fetched = info;
            final String finalError = errorMsg;
            activity.runOnUiThread(() -> {
                if (activity.isFinishing()) return;
                try { checkingDialog.dismiss(); } catch (Exception ignored) {}

                if (finalError != null) {
                    String hint = BeeVpnService.isRunning()
                            ? "Could not check updates: " + finalError
                            : "Could not reach GitHub. Connect BeeVPN first if GitHub is filtered, then try again.";
                    new AlertDialog.Builder(activity)
                            .setTitle("Update Check Failed")
                            .setMessage(hint + "\n\nDetails: " + finalError)
                            .setPositiveButton("OK", null)
                            .setNeutralButton("Open Releases", (d, w) -> openUrl(activity, REPO_RELEASES_WEB))
                            .show();
                    return;
                }

                if (fetched == null) {
                    clearPendingUpdateBadge(activity);
                    if (onStatusUpdated != null) onStatusUpdated.run();
                    new AlertDialog.Builder(activity)
                            .setTitle("Up to Date")
                            .setMessage("No releases are published yet on GitHub (Bisrat24/BeeVPN). You are running v"
                                    + currentVer + ".")
                            .setPositiveButton("OK", null)
                            .setNeutralButton("View Releases", (d, w) -> openUrl(activity, REPO_RELEASES_WEB))
                            .show();
                    return;
                }

                if (!isNewerVersion(fetched.tagName, currentVer)) {
                    clearPendingUpdateBadge(activity);
                    if (onStatusUpdated != null) onStatusUpdated.run();
                    new AlertDialog.Builder(activity)
                            .setTitle("Up to Date")
                            .setMessage("BeeVPN v" + currentVer + " is the latest release on GitHub ("
                                    + fetched.tagName + ").")
                            .setPositiveButton("OK", null)
                            .setNeutralButton("View Releases", (d, w) -> openUrl(activity, fetched.htmlUrl))
                            .show();
                    return;
                }

                activity.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
                        .putString(KEY_LATEST_TAG, fetched.tagName)
                        .putString(KEY_LATEST_URL, fetched.htmlUrl)
                        .apply();
                if (onStatusUpdated != null) onStatusUpdated.run();

                String sizeText = fetched.apkSizeBytes > 0
                        ? String.format(Locale.US, " (%.1f MB)", fetched.apkSizeBytes / (1024.0 * 1024.0))
                        : "";
                String notes = fetched.releaseNotes != null && !fetched.releaseNotes.trim().isEmpty()
                        ? "\n\n" + fetched.releaseNotes.trim()
                        : "";

                AlertDialog.Builder builder = new AlertDialog.Builder(activity)
                        .setTitle("Update Available: " + fetched.tagName)
                        .setMessage("Installed: v" + currentVer + "\nLatest: " + fetched.tagName
                                + sizeText + notes)
                        .setNegativeButton("Later", null)
                        .setNeutralButton("Open GitHub", (d, w) -> openUrl(activity, fetched.htmlUrl));

                if (!fetched.apkDownloadUrl.isEmpty()) {
                    builder.setPositiveButton("Update Now", (d, w) -> downloadAndInstall(activity, fetched));
                }
                builder.show();
            });
        }, "BeeVpn-UpdateManual").start();
    }

    private static void downloadAndInstall(final Activity activity, final ReleaseInfo info) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O
                && !activity.getPackageManager().canRequestPackageInstalls()) {
            new AlertDialog.Builder(activity)
                    .setTitle("Install Permission Required")
                    .setMessage("Android requires permission for BeeVPN to install updates downloaded from GitHub.")
                    .setPositiveButton("Allow", (d, w) -> {
                        try {
                            Intent perm = new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                                    Uri.parse("package:" + activity.getPackageName()));
                            activity.startActivity(perm);
                        } catch (Exception e) {
                            Toast.makeText(activity, "Open Settings > Apps > Install unknown apps", Toast.LENGTH_LONG).show();
                        }
                    })
                    .setNegativeButton("Cancel", null)
                    .show();
            return;
        }

        final AlertDialog progressDialog = new AlertDialog.Builder(activity)
                .setTitle("Downloading " + info.tagName)
                .setMessage("Starting download...")
                .setCancelable(false)
                .create();
        progressDialog.show();

        new Thread(() -> {
            File cacheApk = new File(activity.getCacheDir(), "beevpn_update.apk");
            try {
                downloadFile(info.apkDownloadUrl, getCurrentVersionName(activity), cacheApk,
                        (downloaded, total) -> activity.runOnUiThread(() -> {
                            if (!progressDialog.isShowing()) return;
                            if (total > 0) {
                                int pct = (int) ((downloaded * 100L) / total);
                                progressDialog.setMessage(String.format(Locale.US,
                                        "Downloading %d%% (%.1f / %.1f MB)",
                                        pct,
                                        downloaded / (1024.0 * 1024.0),
                                        total / (1024.0 * 1024.0)));
                            } else {
                                progressDialog.setMessage(String.format(Locale.US,
                                        "Downloading %.1f MB...", downloaded / (1024.0 * 1024.0)));
                            }
                        }));

                if (info.apkSizeBytes > 0 && cacheApk.length() != info.apkSizeBytes) {
                    throw new IOException("Downloaded size mismatch (" + cacheApk.length()
                            + " vs " + info.apkSizeBytes + " bytes).");
                }

                PackageManager pm = activity.getPackageManager();
                PackageInfo archive = pm.getPackageArchiveInfo(cacheApk.getAbsolutePath(), 0);
                if (archive == null || !activity.getPackageName().equals(archive.packageName)) {
                    throw new IOException("Downloaded file is not a valid BeeVPN APK.");
                }

                activity.runOnUiThread(() -> {
                    if (activity.isFinishing()) return;
                    progressDialog.setMessage("Preparing installer...");
                    try {
                        installApkWithSession(activity, cacheApk);
                    } catch (Exception e) {
                        LogManager.log("UPDATE", "Installer error: " + e.getMessage());
                        Toast.makeText(activity, "Installer failed: " + e.getMessage(), Toast.LENGTH_LONG).show();
                    } finally {
                        try { progressDialog.dismiss(); } catch (Exception ignored) {}
                    }
                });
            } catch (Exception e) {
                cleanupCachedApk(activity);
                activity.runOnUiThread(() -> {
                    try { progressDialog.dismiss(); } catch (Exception ignored) {}
                    if (activity.isFinishing()) return;
                    new AlertDialog.Builder(activity)
                            .setTitle("Download Failed")
                            .setMessage("Could not download " + info.tagName + ": " + e.getMessage())
                            .setPositiveButton("OK", null)
                            .setNeutralButton("Open Browser", (d, w) -> openUrl(activity, info.htmlUrl))
                            .show();
                });
            }
        }, "BeeVpn-DownloadApk").start();
    }

    private static void installApkWithSession(Context context, File apkFile) throws IOException {
        PackageInstaller installer = context.getPackageManager().getPackageInstaller();
        PackageInstaller.SessionParams params =
                new PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL);
        params.setSize(apkFile.length());
        int sessionId = installer.createSession(params);

        PackageInstaller.Session session = null;
        try {
            session = installer.openSession(sessionId);
            try (InputStream in = new FileInputStream(apkFile);
                 OutputStream out = session.openWrite("BeeVPN.apk", 0, apkFile.length())) {
                byte[] buf = new byte[16384];
                int n;
                while ((n = in.read(buf)) >= 0) {
                    out.write(buf, 0, n);
                }
                session.fsync(out);
            }

            Intent intent = new Intent(context, UpdateInstallReceiver.class);
            // 1 << 25 == PendingIntent.FLAG_MUTABLE (API 31+), required by PackageInstaller callbacks.
            int flags = Build.VERSION.SDK_INT >= 31
                    ? (PendingIntent.FLAG_UPDATE_CURRENT | (1 << 25))
                    : PendingIntent.FLAG_UPDATE_CURRENT;
            PendingIntent pending = PendingIntent.getBroadcast(context, sessionId, intent, flags);
            session.commit(pending.getIntentSender());
        } catch (IOException e) {
            if (session != null) session.abandon();
            throw e;
        } finally {
            if (session != null) {
                try { session.close(); } catch (Exception ignored) {}
            }
        }
    }

    public static void cleanupCachedApk(Context context) {
        if (context == null) return;
        try {
            File f = new File(context.getCacheDir(), "beevpn_update.apk");
            if (f.exists()) f.delete();
        } catch (Exception ignored) {}
    }

    private static void openUrl(Context context, String url) {
        try {
            Intent browser = new Intent(Intent.ACTION_VIEW, Uri.parse(url));
            context.startActivity(browser);
        } catch (Exception e) {
            Toast.makeText(context, "Unable to open browser", Toast.LENGTH_SHORT).show();
        }
    }

    private interface ProgressListener {
        void onProgress(long downloaded, long total);
    }

    static ReleaseInfo fetchLatestRelease(String currentVersion) throws Exception {
        HttpURLConnection conn = openWithRedirects(LATEST_API_URL, currentVersion,
                "application/vnd.github+json");
        try {
            int code = conn.getResponseCode();
            if (code == 404) {
                // /releases/latest returns 404 if zero releases exist or only prereleases exist.
                return fetchFirstListedRelease(currentVersion);
            }
            if (code == 403) {
                throw new IOException("GitHub API rate limit reached. Try again later or open Releases.");
            }
            if (code < 200 || code >= 300) {
                throw new IOException("GitHub API returned HTTP " + code);
            }
            return parseReleaseObject(new JSONObject(readUtf8(conn.getInputStream())));
        } finally {
            conn.disconnect();
        }
    }

    private static ReleaseInfo fetchFirstListedRelease(String currentVersion) throws Exception {
        HttpURLConnection conn = openWithRedirects(RELEASES_LIST_API_URL, currentVersion,
                "application/vnd.github+json");
        try {
            int code = conn.getResponseCode();
            if (code == 404) return null;
            if (code == 403) {
                throw new IOException("GitHub API rate limit reached. Try again later or open Releases.");
            }
            if (code < 200 || code >= 300) {
                throw new IOException("GitHub API returned HTTP " + code);
            }
            JSONArray list = new JSONArray(readUtf8(conn.getInputStream()));
            if (list.length() == 0) return null;
            JSONObject first = list.optJSONObject(0);
            return first != null ? parseReleaseObject(first) : null;
        } finally {
            conn.disconnect();
        }
    }

    static ReleaseInfo parseReleaseJson(String json) throws Exception {
        return parseReleaseObject(new JSONObject(json));
    }

    private static ReleaseInfo parseReleaseObject(JSONObject root) throws Exception {
        String tag = root.optString("tag_name", "").trim();
        if (tag.isEmpty()) throw new IOException("Release metadata missing tag_name.");
        String notes = root.optString("body", "");
        String htmlUrl = root.optString("html_url", REPO_RELEASES_WEB);

        String apkUrl = "";
        long apkSize = -1;
        JSONArray assets = root.optJSONArray("assets");
        if (assets != null) {
            for (int i = 0; i < assets.length(); i++) {
                JSONObject asset = assets.optJSONObject(i);
                if (asset == null) continue;
                String name = asset.optString("name", "");
                if (name.toLowerCase(Locale.US).endsWith(".apk")) {
                    String url = asset.optString("browser_download_url", "");
                    if (!url.isEmpty()) {
                        apkUrl = url;
                        apkSize = asset.optLong("size", -1);
                        if ("BeeVpn.apk".equalsIgnoreCase(name)) break;
                    }
                }
            }
        }
        return new ReleaseInfo(tag, notes, htmlUrl, apkUrl, apkSize);
    }

    private static void downloadFile(String fileUrl, String currentVersion, File dest,
                                     ProgressListener listener) throws IOException {
        HttpURLConnection conn = openWithRedirects(fileUrl, currentVersion, "application/octet-stream");
        File tmp = new File(dest.getParentFile(), dest.getName() + ".part");
        try {
            int code = conn.getResponseCode();
            if (code < 200 || code >= 300) {
                throw new IOException("Download failed with HTTP " + code);
            }
            long total = conn.getContentLength();
            long downloaded = 0;
            long lastUiReport = 0;
            try (InputStream in = new BufferedInputStream(conn.getInputStream());
                 OutputStream out = new FileOutputStream(tmp)) {
                byte[] buf = new byte[8192];
                int n;
                while ((n = in.read(buf)) >= 0) {
                    out.write(buf, 0, n);
                    downloaded += n;
                    long now = System.currentTimeMillis();
                    if (listener != null && now - lastUiReport >= 150) {
                        lastUiReport = now;
                        listener.onProgress(downloaded, total);
                    }
                }
            }
            if (listener != null) listener.onProgress(downloaded, total);
            if (dest.exists() && !dest.delete()) {
                throw new IOException("Could not replace temporary APK file.");
            }
            if (!tmp.renameTo(dest)) {
                throw new IOException("Could not finalize downloaded APK file.");
            }
        } finally {
            if (tmp.exists()) tmp.delete();
            conn.disconnect();
        }
    }

    private static HttpURLConnection openWithRedirects(String urlStr, String currentVersion,
                                                     String accept) throws IOException {
        String current = urlStr;
        for (int i = 0; i < MAX_REDIRECTS; i++) {
            HttpURLConnection conn = (HttpURLConnection) new URL(current).openConnection();
            conn.setInstanceFollowRedirects(false);
            conn.setConnectTimeout(TIMEOUT_MS);
            conn.setReadTimeout(TIMEOUT_MS);
            conn.setRequestProperty("User-Agent", "BeeVPN-Android/" + currentVersion);
            if (accept != null) conn.setRequestProperty("Accept", accept);

            int code = conn.getResponseCode();
            if (code == HttpURLConnection.HTTP_MOVED_PERM
                    || code == HttpURLConnection.HTTP_MOVED_TEMP
                    || code == HttpURLConnection.HTTP_SEE_OTHER
                    || code == 307 || code == 308) {
                String location = conn.getHeaderField("Location");
                conn.disconnect();
                if (location == null || location.isEmpty()) {
                    throw new IOException("Redirect without Location header");
                }
                current = new URL(new URL(current), location).toString();
                continue;
            }
            return conn;
        }
        throw new IOException("Too many HTTP redirects");
    }

    private static String readUtf8(InputStream in) throws IOException {
        try (InputStream src = in; ByteArrayOutputStream out = new ByteArrayOutputStream()) {
            byte[] buf = new byte[4096];
            int n;
            while ((n = src.read(buf)) >= 0) {
                out.write(buf, 0, n);
            }
            return new String(out.toByteArray(), "UTF-8");
        }
    }

    /** Returns true if remoteTag (e.g. "v1.8.1") is strictly greater than localVersion ("1.8.0"). */
    public static boolean isNewerVersion(String remoteTag, String localVersion) {
        int[] r = parseVersionTuple(remoteTag);
        int[] l = parseVersionTuple(localVersion);
        int len = Math.max(r.length, l.length);
        for (int i = 0; i < len; i++) {
            int rv = i < r.length ? r[i] : 0;
            int lv = i < l.length ? l[i] : 0;
            if (rv != lv) return rv > lv;
        }
        // Pre-release remote tag (e.g. 1.8.0-beta) does not supersede final 1.8.0.
        boolean remotePre = stripLeadingV(remoteTag).contains("-");
        boolean localPre = stripLeadingV(localVersion).contains("-");
        return !remotePre && localPre;
    }

    private static String stripLeadingV(String version) {
        if (version == null) return "";
        String s = version.trim();
        if (s.startsWith("v") || s.startsWith("V")) s = s.substring(1);
        return s;
    }

    static int[] parseVersionTuple(String version) {
        String core = stripLeadingV(version);
        int dash = core.indexOf('-');
        if (dash >= 0) core = core.substring(0, dash);
        if (core.isEmpty()) return new int[]{0};

        String[] parts = core.split("\\.");
        int[] nums = new int[parts.length];
        for (int i = 0; i < parts.length; i++) {
            String digits = parts[i].replaceAll("[^0-9]", "");
            nums[i] = digits.isEmpty() ? 0 : Integer.parseInt(digits);
        }
        return nums;
    }

    /** Standalone assertion checks executed during build verification. */
    public static void main(String[] args) {
        assertTrue(isNewerVersion("v1.8.1", "1.8.0"), "patch bump should be newer");
        assertTrue(isNewerVersion("v2.0.0", "1.9.9"), "major bump should be newer");
        assertTrue(!isNewerVersion("v1.8.0", "1.8.0"), "same version should not be newer");
        assertTrue(!isNewerVersion("v1.7.6", "1.8.0"), "older version should not be newer");
        assertTrue(!isNewerVersion("v1.8.0-beta", "1.8.0"), "prerelease should not beat final");
        assertTrue(isNewerVersion("v1.8.0", "1.8.0-beta"), "final should beat prerelease");
        System.out.println("GitHubUpdater version comparator self-check passed (6/6 assertions).");
    }

    private static void assertTrue(boolean cond, String msg) {
        if (!cond) throw new AssertionError(msg);
    }
}
