# 🐝 BeeVPN Changelog

All notable changes to the BeeVPN project (both Android and Windows platforms) are documented in this file.

---

## [v1.8.5] - 2026-12-22

### 🛡️ Android: Stealth (Corporate) Protocol Profile (`BeeVpnService.java`, `SettingsActivity.java`)
- **Stealth profile:** added a third protocol profile alongside Compatible and Fast. It leaves Psiphon tactics enabled for fronting/inproxy/broker settings, seeds `LimitTunnelProtocols` with `FRONTED-MEEK-OSSH`, `FRONTED-MEEK-HTTP-OSSH`, `FRONTED-MEEK-QUIC-OSSH`, and `TLS-OSSH`, restricts `LimitTLSProfiles` to `Chrome-131`, `Chrome-133`, `Chrome-138`, `Safari-16`, and `Firefox-148`, and uses `EstablishTunnelTimeoutSeconds=0` with persistent retries and no app-level fallback to Compatible.
- **Quieter bootstrap mirrors:** in Stealth, `RemoteServerListURLs` and `ObfuscatedServerListRootURLs` keep only the S3 entry, dropping the three third-party mirror hostnames.
- **Preference migration:** replaced the `fast_protocols` boolean with `protocol_profile` int (Compatible=`0`, Fast=`1`, Stealth=`2`), migrating existing installs once on read; the Settings spinner and "copy connection summary" show Stealth.
- **Diagnostics:** `ConnectedServer` log lines now include the negotiated `TLSProfile` alongside protocol and SNI.
- **Notes:** Android only; Windows remains v1.7.6. Psiphon tactics may refine protocol selection per network; Stealth can be slower and keeps retrying if fronted/inproxy paths are blocked. It does not hide the app or an active `VpnService` from MDM/managed-device telemetry.

---

## [v1.8.4] - 2026-12-14

### 🔄 Android: Persistent Retry & Slow-Network Resilience (`BeeVpnService.java`)
- **Never stop trying unless manually stopped:** removed the hard `stopVpn()` timeout and `MAX_RECOVERY_ATTEMPTS` cap from `onConnectTimeout()` and `recoverTunnel()`. When Fast profile (`22s`) falls back to Compatible mode (`EstablishTunnelTimeoutSeconds=0`), BeeVPN keeps retrying continuously with capped backoff (`2s`–`15s`) until connected, disconnected by the user, or revoked by the OS.
- **Slow-network health-check tolerance:** raised `probeLatencyViaSocks` timeout from `3000ms` to `6000ms`, skipped failure escalation whenever `mRxBytes` increased since the prior check, and raised silent-probe recovery threshold from `2` to `4` consecutive silent failures.
- **Unexpected core exit recovery:** `onExiting()` now triggers `recoverTunnel("core exited", true)` if `PREF_SHOULD_CONNECT` is still active.

---

## [v1.8.3] - 2026-12-14

### ⚡ Android: Connection Speed & Throughput Optimizations (`BeeVpnService.java`)
- **2× faster reconnects & non-blocking startup:** embedded server seeding (`R.raw.servers`, 1.1 MB) is skipped once `psiphon.boltdb` is populated for the active `versionCode` (benchmark: ~4.25s → ~2.08s) and executed off the main UI thread (`BeeVpn-CoreStart`).
- **Expanded Fast profile + Psiphon core tuning:** added `QUIC-OSSH` (`["QUIC-OSSH", "TLS-OSSH", "OSSH"]`), set `TunnelPoolSize=1`, `ConnectionWorkerPoolSize=16`, `StaggerConnectionWorkersPeriod="50ms"`, `ReplayCandidateCount=15`, `SSHChannelWindowSize=4194304` (4 MB), `EstablishTunnelTimeoutSeconds=12`, and shortened Fast → Compatible fallback escalation from 30s to 16s.
- **Full-frame VPN MTU:** raised `tun0` and `tun2socks` MTU from `1400` to `1500` to eliminate extra packet splitting overhead.
- **Pre-warmed Cloudflare DNS-over-TLS:** replaced per-thread `ThreadLocal` DoT handshakes with a shared pre-warmed `ConcurrentLinkedQueue` socket pool (`1.1.1.1` / `1.0.0.1`), coalesced length+payload writes with `setTcpNoDelay(true)`, tightened timeouts (`1200ms` connect / `1500ms` read / `1000ms` UDP), and capped `mDnsCache` at 512 entries.

---

## [v1.8.2] - 2026-12-12

### Android: smoother, self-healing connections
- **Truthful connection phases:** added `PHASE_CONNECTING / CONNECTED / RECONNECTING / WAITING_NETWORK` to status broadcasts and the widget snapshot. `onConnecting` now marks the tunnel as reconnecting, and `onStarted/StoppedWaitingForNetworkConnectivity` surface `Waiting for network` / recovery instead of a stale `Protected`.
- **Health-based recovery:** the 10s SOCKS latency probe now doubles as a liveness check. Two consecutive failures ask Psiphon to reconnect the tunnel without tearing down the TUN; three trigger an in-place core restart with 2s/5s backoff, capped at three attempts before a clean disconnect. A tun2socks bridge crash follows the same recovery path instead of hard-stopping. Recovery attempts reset after 30s of stable traffic.
- **Non-destructive connect:** the Fast → Compatible fallback is per-attempt (`mUseFastProtocols`) and no longer writes `fast_protocols`, so a bad network can't permanently demote the saved profile. Notices are cleared at connect start, the fallback restarts in place instead of stopping and re-starting the service, and the connect watchdog is 30s and skips waiting-for-network periods.
- **Widget:** shows `Reconnecting` / `Waiting` while the tunnel recovers.

### Notes
- Android only; Windows remains v1.7.6. The TUN is kept up during recovery, so apps can stall briefly while Psiphon rebuilds its tunnel.

---

## [v1.8.1] - 2026-12-09

### Android: dashboard & widget UI refresh
- **Two-row 4×1 widget:** row 1 now carries the brand, live state (`Protected` / `DNS only` / `Off`) and the sliding switch; row 2 holds DL/UL/ping. Speed values no longer truncate in 4×1.
- **Widget styling:** track/background colours moved to `@color` resources, gradient widget background, and `widget_info.xml` gained explicit resize bounds.
- **Dashboard power control:** the connect circle now shows a vector power icon with a smaller letter-spaced label.
- **Header cleanup:** version removed from the header (it lives in the drawer); the wordmark stands alone next to the status pill.
- **Network + exit region card:** one card now shows the mode spinner and the resolved exit region (`AUTO` / `NEGOTIATING` / connected region).
- **Stats strip:** DOWN / UP / PING / SESSION labels with small vector icons, 12 sp values, no heavy dividers; the protection-scope line only shows while connected.

### Notes
- Android only; Windows remains v1.7.6.

---

## [v1.8.0] - 2026-12-06

### 📱 Android: widget ON/OFF slider & instant sync
- **Visual ON/OFF sliding switch (`widget_layout.xml`, `BeeVpnWidget.java`):** replaced the static `"ON"`/`"OFF"` pill button with a `RemoteViews`-compatible sliding track+thumb control (left slate `OFF`, centered amber connecting/stopping, right green/gold `ON`).
- **Fixed stale `"ON"` state when VPN is off:** state transitions (`connected`, `connecting`, `mode`) bypass both the stats throttle (lowered to 1s) and screen-off checks, `stopVpnInternal()` commits zeroed stats synchronously and invokes `BeeVpnWidget.refreshAll()` directly, `BeeVpnWidget` reconciles snapshots against live service state, and `BeeVpnService` / `BeeVpnBootReceiver` refresh on `ACTION_SCREEN_ON`, `ACTION_BOOT_COMPLETED`, and `ACTION_MY_PACKAGE_REPLACED`.
- **Zero-flash widget tap (`WidgetToggleActivity.java`, `AndroidManifest.xml`):** isolated task affinity (`android:taskAffinity=""`), disabled activity transitions, added 600ms tap debouncing, and rendered immediate optimistic slider feedback.

### 📱 Android: GitHub Releases self-updater (`GitHubUpdater.java`, `UpdateInstallReceiver.java`)
- Added manual and rate-limited (24h) checks against `https://api.github.com/repos/Bisrat24/BeeVPN/releases/latest` with numeric SemVer comparison.
- Downloads `.apk` release assets to app cache with live progress, verifies size and `com.beevpn` package identity, and installs via `android.content.pm.PackageInstaller` (`REQUEST_INSTALL_PACKAGES`).

### 📱 Android: UI & UX polish (`activity_main.xml`, `activity_settings.xml`, `activity_logs.xml`)
- Surfaced connected exit region (`PSIPHON · <REGION>`) on the main dashboard and removed redundant `DL`/`UL` stat prefixes inside labeled `DOWNLOAD`/`UPLOAD` columns.
- Replaced `"← BACK"` and `"APP"` text placeholders with clean vector icons (`ic_back`, `ic_apps`, `ic_update`), consolidated duplicate protocol profile controls in Settings, added an App Updates card, and animated the drawer backdrop alpha.

---

## [v1.7.6] - 2026-12-06

### 🪟 Windows: connection reliability & proxy routing fixes
- **Windows system proxy activation:** fixed an event race condition where `OnPortsReady` arrived before `OnTunnelConnected`, causing `ProxyManager.EnableSystemProxy()` to be bypassed. Both handlers now ensure the WinINet proxy is registered as soon as the HTTP port and tunnel are ready.
- **Psiphon core notice parsing:** added direct parsing for `ConnectedServerRegion` (`data.serverRegion`) and `ActiveTunnel` (`data.protocol`), allowing dynamic country code and protocol detection without hardcoded fallbacks.
- **Settings conflict sanitization:** `SplitTunnelManager.LoadSettings()` automatically sanitizes conflicted configurations where both `FullTunnel` and `IsSplitTunnel` were `true`, ensuring default circumvention mode works without administrator UAC prompts.
- **Chromium DNS leak prevention:** added `--host-resolver-rules="MAP * ~NOTFOUND , EXCLUDE 127.0.0.1"` to Chromium app launches in split tunnel mode, eliminating local DNS leaks under censorship.
- **Binary deployment:** replaced stale Nov 18 binaries in `BeeVPN-Windows/` with fresh v1.7.6 builds.

---

## [v1.7.5] - 2026-11-27

### 🪟 Windows: split tunnel & app picker enhancements
- **Start Menu shortcut discovery:** `DiscoverInstalledApps` now scans User and Common Start Menu programs, discovering user apps (Slack, Discord, Obsidian, Steam, VS Code, etc.) that omit registry `InstallLocation` keys.
- **Uninstaller & helper filtering:** executables matching `unins*`, `setup*`, `installer*`, `crashpad*`, and `helper*` are automatically excluded from the app picker.
- **Isolated browser coexistence:** launching isolated proxy instances of Chrome, Edge, or Brave now functions even if the standard un-proxied browser is already running on the desktop.
- **Settings modal mutual exclusivity:** checking Full Tunnel automatically unchecks Split Tunnel (and disables Fast Profile), and vice versa.

### 📱 Android: battery, privacy & sync hardening
- **Screen-off widget power saving:** `BeeVpnWidget` skips RemoteViews redraws while the device screen is off (`!pm.isInteractive()`), eliminating battery drain in standby.
- **Telemetry intent scoping:** `BeeVpnService` scopes `ACTION_STATUS_UPDATE` with `intent.setPackage(getPackageName())` so third-party apps cannot sniff real-time speeds, ping, or tunnel state.
- **Boot receiver delivery:** `BeeVpnBootReceiver` has `android:exported="true"` so the system OS broadcast dispatcher can reliably deliver `ACTION_BOOT_COMPLETED`.
- **Settings protocol sync:** toggling the Fast Profile checkbox immediately updates the protocol profile spinner selection.

---

## [v1.7.4] - 2026-11-20

### 🪟 Android widget on/off
- The 4×1 widget now has a green **ON** / grey **OFF** toggle beside the DL/UL speed and latency values. One tap connects or disconnects BeeVPN without opening the app.
- Added `WidgetToggleActivity`, an invisible helper that requests the one-time Android VPN permission if needed, then starts or stops the tunnel.
- Widget text sizes and spacing tightened so speed, latency and the toggle all fit in 4×1.

---

## [v1.7.3] - 2026-11-19

### 🪟 Windows: split-tunnel app picker
- Replaced the five fixed launch shortcuts with a **searchable list of installed applications**. BeeVPN discovers apps from registry uninstall entries and known install paths, with **Browse…** for portable executables.
- Checkboxes select which apps are routed; **Select all**, **Clear**, a live selected count, and **Launch selected** are available in the dialog.
- Selections persist in `settings.json` together with a new **Auto-launch selected apps when the tunnel connects** option.
- Selected browsers get an isolated profile with `--proxy-server`; other apps are started with `ALL_PROXY` / `HTTP_PROXY` / `HTTPS_PROXY` environment variables. Already-running apps are skipped so no duplicate windows open.
- The protection-scope line now reports the number of selected apps.

### Notes
- Routing remains **launch-time only**: BeeVPN cannot retroactively route an app that is already running, and apps that ignore proxy settings are still not covered. The dialog says so explicitly.

---

## [v1.7.2] - 2026-11-19

### 📱 Android: three-layer UI
- **Minimal dashboard:** the main screen now shows only the network choice, connect button, connection state, protection scope and a compact speed/duration/latency strip.
- **Slide-out navigation:** a hamburger menu opens a drawer with **Settings** and **Logs** layers; Back/Escape closes it.
- **Settings layer:** exit region and protocol profile (including live regions), app-routing dialog with tabs/search/batch actions, Fast-profile / auto-reconnect / restore-on-boot preferences, battery and always-on helpers, and copy-connection-summary.
- **Logs layer:** session totals, server info, a 20-sample latency sparkline and a color-coded console with ALL/INFO/WARN filters.

### 🪟 Android: 4×1 home-screen widget
- New `BeeVpnWidget` shows a status dot, download speed, upload speed and latency in a compact 4×1 widget. It reads the existing 1 Hz status snapshot and redraws about every 2 s; tapping it opens BeeVPN.

### 🎨 Polish (both platforms)
- **Connecting visuals:** amber connecting-state button on Android; animated glow ring on Windows.
- **Latency sparkline** on the Windows server card.
- **Responsive sizing:** centered max-width content on Android; resizable Windows window with min/max bounds.
- **Color-coded logs:** SpannableString tag colors plus filters on Android; RichTextBox colored runs plus a level filter on Windows.
- **Settings consolidation:** in-window Settings dialog on Windows; server card opens the region picker on both platforms.
- **Mode switching:** connected notification gains a DNS Mode action; a connect request with a different mode tears down the existing tunnel first.

### Notes
- Windows log console moved from `TextBox` to `RichTextBox`; Copy/Clear behavior was updated accordingly.

---

## [v1.7.1] - 2026-11-18

### 🎨 UI Polish (Android & Windows)
- **Consistent mode colors:** DNS-only mode now uses a dedicated amber badge (new `badge_dns_bg.xml` and `status_dns` colors on Android; matching badge background on Windows) instead of the green "protected" treatment.
- **Better hierarchy & touch targets:** the Android connection-state label now sits below the power button (matching Windows), log action buttons grew from 26 dp to 32 dp, and the app-routing card has a native ripple.
- **Accessibility:** content descriptions on Android logo images and `AutomationProperties.Name` on the Windows icon-only title-bar and power buttons.
- **Localized labels:** hardcoded Android layout strings moved into `strings.xml`.

### ✨ Small Features
- **Live exit regions:** regions discovered from the Psiphon core are now broadcast to the UI and merged into the exit-region picker, instead of being log-only.
- **Mode-aware Quick Settings tile:** the Android tile reads `BeeVPN: DNS only / Traffic direct` when DNS-only mode is selected.
- **Launcher shortcuts:** long-press the BeeVPN icon to launch straight into *Connect (Psiphon)* or *DNS only*.
- **Copy connection summary:** one-tap clipboard copy of mode, region, protocol profile, duration, traffic, latency and routing scope on both platforms.
- **Protection scope line:** an explicit summary under the connect button — *all apps routed* / *N apps tunneled* / *N apps bypassed* / *DNS only* / *system proxy fallback*.
- **Fast→Compatible fallback notice:** the UI now explains when the fast protocol profile was unavailable.
- **Version display, battery and always-on tools:** the Android header shows the installed version; new buttons open battery-optimization exemption and system VPN settings.
- **Adaptive launcher icon:** themed/monochrome icon for Android 13+, with the original vector retained as the pre-26 fallback; portrait lock removed so landscape works.

### 🔁 Lifecycle
- Android reconnects only after a genuine network loss→return transition when a connection was requested; boot restore uses the same persisted flag.

---

## [v1.7.0] - 2026-11-18

### 🛡️ Correctness & Privacy
- **Version metadata synchronized:** Android manifest (`versionCode 6`, `versionName 1.7.0`) and Windows assembly version now match the release notes. The Android build script reads the version directly from the manifest, so it can no longer drift.
- **DNS mode now captures hardcoded resolvers (Android):** routes for `1.1.1.1`, `1.0.0.1`, `8.8.8.8`, `8.8.4.4` (and their IPv6 equivalents) are added to the DNS-mode TUN. Apps that embed their own resolver can no longer silently bypass DNS protection. Exempted DoT/UDP sockets are `protect()`-ed **before** connecting so they cannot be pulled back into the tunnel.
- **DNS cache is TTL-aware and question-keyed:** cached responses now honour the answer record TTL (clamped to 30–180 s) instead of a fixed 180 s, and keys use only QNAME/QTYPE/QCLASS so EDNS0 padding no longer defeats caching.
- **Safe service restart (Android):** a sticky restart with a null intent now reconnects only when a persisted "should connect" flag is set. An explicit disconnect stays disconnected across process death.
- **Adapter-name validation (Windows):** physical adapter names are validated before being written into `netsh` route scripts, closing an injection path from unusual adapter names.

### ⚡ Connection Reliability
- **One-shot Fast → Compatible fallback (both platforms):** a connection that fails to establish within **45 s** (down from 75 s Android / 90 s Windows) automatically retries once with all protocols enabled. The choice is logged and persisted, so there is no retry loop and no silent failure.
- **Lower probe overhead:** the latency probe now runs every 10 s instead of 5 s; each probe opens a tunneled TCP connection, so the old cadence distorted the speedometer under load.
- **Healthier Quick Settings tile (Android):** the tile now listens for status broadcasts while visible, so it no longer shows a stale state right after a tap.

### 🎨 Honest Mode Labeling
- **"Cloudflare DNS" is now clearly labeled DNS-only** on both platforms, with amber status badges and explicit wording that IP traffic is **not** tunneled. Previously the green "DNS ACTIVE" badge and power button implied full VPN protection.

### 🔨 Build & Tooling
- `build_beevpn.ps1` is now location-independent (derived from `$PSScriptRoot`), prints the version it is building, and supports release signing via `-Release` with `-Keystore` / `-StorePass` / `-KeyAlias` (or `BEEVPN_KEYSTORE`, `BEEVPN_STOREPASS`, `BEEVPN_KEYALIAS` environment variables). Debug signing remains the default for local development.

---

## [v1.6.0] - 2026-11-17

### ⚡ Connection Speed & Performance
- **Fast Protocol Profile by Default:** Changed default protocol profile to `Fast (OSSH + TLS-OSSH)` with server tactics disabled on initial connection. Bypasses 25–40s WebRTC STUN UDP timeouts on restrictive networks, dropping average connection time to **1–2 seconds**.
- **Multi-Tunnel Pooling (`TunnelPoolSize: 2`):** Configured Psiphon circumvention engine to multiplex traffic across 2 parallel encrypted tunnels, preventing Head-of-Line (HoL) blocking and maximizing aggregate download/streaming throughput.
- **In-Memory DNS Caching (LRU):** Implemented sub-millisecond in-memory DNS caching for both Windows (`TunSocksBridge.cs`) and Android (`BeeVpnService.java`). Repeat lookups resolve locally in `<0.5 ms` with automatic TTL expiration.
- **Optimized Bridge Buffering:** Increased Windows SOCKS bridge buffer from 32 KB to **64 KB** (`ArrayPool<byte>.Shared.Rent(65536)`), reducing CPU context switches by ~40% on high-speed broadband.
- **TCP MSS Clamping (1360):** Added `--tcp-mss-clamp 1360` to `tun2socks` on Windows to eliminate packet fragmentation on mobile hotspots and carrier LTE/5G networks.

### 🎨 UI & User Experience
- **Live Speedometer:** Both Android and Windows now display instantaneous download and upload transfer rates (`↓ 2.4 MB/s`, `↑ 180 KB/s`) alongside cumulative session bandwidth.
- **Color-Graded Latency Pill:** Real-time round-trip latency now features semantic color coding:
  - Green (`● <90ms (Fast)`)
  - Gold (`● 90–180ms (Good)`)
  - Red (`● >180ms (Slow)`)
- **Connect Button Breathing Glow:** Added smooth hardware-accelerated pulsing glow animation on the central power button during connection negotiation.
- **Collapsible Log Console:** Added `[HIDE]` / `[SHOW]` toggle buttons to both Android and Windows log cards to allow keeping the main dashboard clean and uncluttered.
- **Windows System Tray Menu:** Added quick toggle for `⚡ Fast Protocols (OSSH+TLS)` directly from the taskbar notification area context menu.
- **Android Quick Settings Tile:** Added native `BeeVpnTileService` enabling 1-tap connect and disconnect directly from the Android system notification drawer.

---

## [v1.5.0] - 2026-11-12

### 📱 Android Application
- **HibernatorX-Style Split Tunneling:** Added full 3-mode split tunneling (*Route All Applications*, *Tunnel Only Selected*, *Bypass Selected*).
- **Categorical App Tabs:** Filter installed apps across `User`, `System`, `Selected`, and `All` tabs.
- **Batch Selection Controls:** Added `Select All`, `Invert Selection`, and `Clear` actions with live search filtering.
- **Package Visibility Fix:** Added `<uses-permission android:name="android.permission.QUERY_ALL_PACKAGES" />` and launcher intent queries to resolve Android 11+ third-party app visibility restrictions.

### 💻 Windows Client
- **IPv6 Bypass Leak Prevention:** Added default route blackholing (`::/1`, `8000::/1`) to Wintun tunnel manager.
- **NDIS Adapter Traffic Accounting:** Polled kernel adapter `GetIPStatistics` to accurately track full-device traffic volume.

---

## [v1.4.0] - 2026-11-11

- Added live Download/Upload metrics and 1-second interval ticker.
- Added persistent connection state notifications for Android and Windows system tray.
- Safe proxy and DNS restoration on unexpected application exits.

---

## [v1.3.0] - 2026-11-06

- Added real-time latency measurement via SOCKS loopback probes.
- Integrated Cloudflare encrypted DNS-over-TLS (DoT) resolver mode.
- Added candidate server fleet discovery and region picker.

---

## [v1.0.0] - 2026-11-04

- Initial baseline release of BeeVPN for Android and Windows.
- Integrated Psiphon Circumvention Core v495.
