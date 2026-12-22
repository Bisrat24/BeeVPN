# 🐝 BeeVPN

**BeeVPN** is a high-performance, anti-censorship, cross-platform VPN client for **Android** and **Windows**, powered by the Psiphon circumvention engine and Cloudflare encrypted DNS (DoT).

Designed for speed, resilience against deep-packet inspection (DPI), and modern user ergonomics, BeeVPN provides both full-device tunneling and granular split-tunnel application routing.

> **Current release: v1.8.5 (Android) / v1.7.6 (Windows)** — see [What's new in v1.8.5](#-whats-new-in-v185) and the [CHANGELOG](CHANGELOG.md).

## 🆕 What's new in v1.8.5

- **Stealth (corporate) protocol profile (Android):** a third profile in Settings keeps Psiphon server tactics enabled for fronting/inproxy/broker settings, starts on `FRONTED-MEEK-OSSH`, `FRONTED-MEEK-HTTP-OSSH`, `FRONTED-MEEK-QUIC-OSSH`, and `TLS-OSSH`, and restricts TLS to modern `Chrome-131/133/138`, `Safari-16`, and `Firefox-148` profiles. It never applies the app-level Fast→Compatible fallback and retries persistently until manually stopped.
- **Quieter bootstrap:** in Stealth mode, remote and obfuscated server-list configs keep only the S3 URL and drop the three third-party mirror hostnames.
- **Profile preference & diagnostics:** `fast_protocols` is replaced by `protocol_profile` (Compatible / Fast / Stealth) with one-time migration; Settings and the copied connection summary show Stealth, and `ConnectedServer` logs include the negotiated `TLSProfile`.
- **Scope:** Stealth reduces network-level tells; it cannot hide BeeVPN from corporate MDM/endpoint management, and fronted/inproxy paths may still be blocked or slow on a given network.

### What's new in v1.8.4

- **Persistent retry until manual stop (Android):** slow or high-latency networks never cause BeeVPN to stop trying automatically. After Fast profile (`22s`) escalates to Compatible mode, `EstablishTunnelTimeoutSeconds=0` and unbounded backoff retries (`2s`–`15s` cap) keep dialing until connected or manually stopped.
- **Slow-network health probe protection:** extended SOCKS latency probe timeout (`3s → 6s`), suppressed probe failures whenever download bytes are actively flowing, and raised silent-probe teardown threshold (`2 → 4` failures) so slow links are never prematurely dropped.
- **Core exit recovery:** if `psiphon-tunnel-core` exits unexpectedly while a connection is active, `onExiting()` triggers automatic recovery.

### What's new in v1.8.3

- **2× faster reconnects & non-blocking startup (Android):** skipped redundant BoltDB re-seeding of all 405 embedded servers once already seeded for the active `versionCode` (benchmark: ~4.25s → ~2.08s) and moved core initialization off the main UI thread (`BeeVpn-CoreStart`).
- **QUIC-OSSH & throughput tuning:** added `QUIC-OSSH` to the Fast protocol profile (supported by 232/405 servers vs 68 for TLS), set `TunnelPoolSize=1`, widened `ConnectionWorkerPoolSize=16` with `50ms` worker staggering, increased `SSHChannelWindowSize=4MB`, lowered Fast fallback escalation from 30s to 16s, and raised VPN `tun0`/tun2socks MTU from `1400` to `1500`.
- **Pre-warmed Cloudflare DoT DNS:** replaced 8 per-thread cold TLS sockets with a shared pre-warmed `DnsOverTls` pool (`1.1.1.1` / `1.0.0.1`), coalesced length+payload writes with `TCP_NODELAY`, tightened timeouts (`1200ms` connect / `1500ms` read / `1000ms` UDP), and bounded DNS cache size.

### What's new in v1.8.2

- **Truthful connection state (Android):** the dashboard, notification, and widget now show `Reconnecting` and `Waiting for network` instead of claiming `Protected` while Psiphon rebuilds its tunnel.
- **Health-based auto-recovery:** two failed tunnel probes trigger an in-place Psiphon reconnect, further failures rebuild the tunnel with backoff, and a bridge crash recovers instead of hard-disconnecting.
- **Non-destructive connect:** the Fast → Compatible protocol fallback is now per-attempt and no longer rewrites your saved profile; the 30s watchdog skips offline periods and retries in place without restarting the service.

---

## 🆕 What's new in v1.8.1

- **Android UI refresh:** the widget is now a two-row 4×1 with brand, live state (`Protected` / `DNS only` / `Off`), the ON/OFF switch, and DL/UL/ping; the dashboard gets a power-icon control, a combined network + exit-region card, and icon-led stat labels.

---

## 🆕 What's new in v1.8.0

- **4×1 Widget ON/OFF sliding switch & instant sync (Android):** replaced the static pill button with a responsive sliding track+thumb switch (slate OFF, amber transitioning, green/gold ON), isolated `WidgetToggleActivity` task affinity so widget taps never flash the main app, bypassed throttling and screen-off skipping on state transitions, reconciled stale snapshots against live service state, and added `SCREEN_ON`/`MY_PACKAGE_REPLACED` refreshes so the widget never stays stuck on `ON`.
- **In-app GitHub Releases updater (Android):** checks `Bisrat24/BeeVPN` GitHub Releases from the navigation drawer (`NEW` badge on silent 24h check) or Settings, previews release notes and APK size, downloads with live progress, verifies package identity, and installs cleanly via Android `PackageInstaller`.
- **Android UI polish:** surfaced live exit region (`PSIPHON · DE`) on the main dashboard, removed redundant `DL`/`UL` stat prefixes, added vector icons in Settings/Logs replacing prototype `"APP"`/`"← BACK"` text, consolidated duplicate protocol controls, and added smooth backdrop fade animations to the drawer.

### What's new in v1.7.6

- **Windows proxy activation fix:** eliminated event race between `OnPortsReady` and `OnTunnelConnected` where Windows System Proxy failed to enable on connect.
- **Dynamic core notice parsing:** added handlers for `ConnectedServerRegion` and `ActiveTunnel` protocol notices to dynamically capture exit regions (e.g., DE, NL) and protocols (TLS-OSSH).
- **Settings conflict sanitization:** `SplitTunnelManager` now enforces mutual exclusivity between Wintun Full Tunnel and App Split Tunnel, repairing legacy configurations where both flags were active.
- **Chromium DNS leak protection:** appended `--host-resolver-rules="MAP * ~NOTFOUND , EXCLUDE 127.0.0.1"` when launching Chrome, Edge, or Brave via split tunnel to prevent ISP DNS leaks.
- **Fresh Windows release deployment:** terminated stale desktop background locks and deployed v1.7.6 binaries to `BeeVPN-Windows/`.

### What's new in v1.7.5

- **Windows split tunnel enhancements:** Start Menu shortcuts are now scanned for user-installed desktop apps; uninstaller/updater executables are automatically filtered out.
- **Isolated browser coexistence:** launching isolated Chrome/Edge/Brave instances through the proxy now works seamlessly even when the normal un-proxied browser is already running.
- **Settings mutual exclusivity:** Full Tunnel and Split Tunnel options in the Windows Settings modal now enforce mutual exclusivity and automatically adjust Fast-profile availability.
- **Android battery & privacy protections:** widget redraws are paused while the screen is off via `PowerManager.isInteractive()`; status broadcasts are scoped with `setPackage()` to prevent telemetry sniffing; boot receiver is properly exported for OS delivery.

### What's new in v1.7.4

- **Widget on/off toggle:** the 4×1 widget now controls the VPN directly — tap **ON**/**OFF** to connect or disconnect without opening BeeVPN. Speed and latency stay visible.

### What's new in v1.7.3

- **Windows split-tunnel app picker:** choose from a searchable list of installed apps, persist selections, and launch them through BeeVPN's proxy — automatically on connect if desired.
- Routing is applied **when BeeVPN launches the app**; already-running apps are not rerouted. See [Security Notes](#-security-notes--limitations).

### What's new in v1.7.2

- **Android UI, three layers:** the dashboard now shows only the network choice, connect button and a compact stats strip. Configuration and diagnostics moved to a slide-out drawer with separate **Settings** and **Logs** screens.
- **4×1 home-screen widget:** live download speed, upload speed and latency at a glance; tap it to open BeeVPN.
- **Sparklines and colored logs:** a 20-sample latency graph on both platforms, and color-coded log consoles with level filters.
- **Windows polish:** animated connecting glow, resizable window bounds and a consolidated Settings dialog.

### What's new in v1.7.1

- **UI polish on both platforms:** amber DNS-only badges, clearer layout hierarchy, larger touch targets, accessibility names and localized labels.
- **Small but useful features:** live exit-region picker, mode-aware Quick Settings tile, launcher shortcuts, one-tap connection-summary copy, explicit protection-scope line, version display, and battery/always-on helpers.
- **Adaptive Android launcher icon** (Android 13+ themed icons) and landscape support.

### What's new in v1.7.0

- **Privacy fix:** DNS-only mode now captures resolvers hardcoded inside apps (1.1.1.1, 8.8.8.8 and IPv6 equivalents) instead of letting those queries go direct.
- **Reliability:** failed connections now fall back from the Fast (OSSH/TLS-OSSH) profile to Compatible protocols automatically after 45 s, once per attempt.
- **Honest labeling:** Cloudflare DNS mode is clearly shown as **DNS only** — it does not hide your IP or tunnel general traffic.
- **Sturdier service lifecycle:** explicit disconnects survive Android service restarts; the Quick Settings tile reflects live state.
- **Build tooling:** location-independent Android build script with optional release signing and version read from the manifest.

---

## ⚡ Key Highlights & Speed Optimizations

- **Instantaneous Handshake (~1–2s TTR):** Uses the *Fast Protocol Profile* (`OSSH` + `TLS-OSSH`) by default, bypassing lengthy WebRTC STUN UDP timeouts on restrictive networks and cellular carriers.
- **Dual-Tunnel Pooling (`TunnelPoolSize: 2`):** Multiplexes high-concurrency TCP streams across parallel encrypted tunnels, eliminating Head-of-Line (HoL) blocking during video streaming and downloads.
- **Sub-Millisecond In-Memory DNS Caching (LRU):** Answers repeat domain lookups locally in `<0.5 ms`, slashing web browsing latency.
- **TCP MSS Clamping (1360):** Enforces optimal MTU/MSS sizes on Wintun and tun2socks to eliminate IP packet fragmentation on cellular (4G/5G) and broadband networks.
- **Live Speedometer:** Displays real-time download and upload transfer rates (`↓ MB/s`, `↑ KB/s`) alongside cumulative session bandwidth and duration.
- **Adaptive Protocol Fallback:** A stalled Fast-profile connection automatically retries once with Compatible protocols after 45 s; the change is logged and persisted.
- **TTL-Aware DNS Caching:** Cached answers honour the record's TTL (30–180 s window) and are keyed by question only, so EDNS0 variation does not defeat the cache.
- **Color-Graded Latency Monitor:** Dynamic live ping indicator (`● Fast <90ms`, `● Good <190ms`, `● Slow`).
- **HibernatorX-Style Split Tunneling (Android):** 3-mode kernel packet filter (*Route All*, *Tunnel Only Selected*, *Bypass Selected*) with categorical app tabs (*User*, *System*, *Selected*, *All*).
- **Windows Wintun Kernel Driver:** Clean, full-device L3 TAP tunneling with automatic fallback to Windows system proxy.
- **Android Quick Settings Tile:** Connect and disconnect with a single tap from the Android notification shade.
- **Ergonomic UI:** Kinetic breathing glow animations on the central power button and collapsible live log consoles.

---

## 📂 Project Structure

```
Psiphon/
├── beevpn_app/                 # Android Native Application
│   ├── AndroidManifest.xml     # Permissions, activities, and Quick Settings tile
│   ├── res/                    # Dark theme layouts, vector drawables, strings
│   └── src/com/beevpn/
│       ├── BeeVpnService.java      # VpnService, Psiphon core bindings, DoT worker
│       ├── BeeVpnTileService.java  # Android Quick Settings Tile integration
│       ├── BeeVpnWidget.java       # 4x1 home-screen speed/latency widget
│       ├── MainActivity.java       # Minimal dashboard and slide-out navigation
│       ├── SettingsActivity.java   # Region, protocol, app routing and preferences
│       ├── LogsActivity.java       # Stats and color-coded log console
│       ├── LatencySparkline.java   # 20-sample latency graph view
│       └── LogManager.java         # Thread-safe cyclic logging facility
├── beevpn_windows/             # Windows WPF Desktop Application (.NET 9)
│   ├── BeeVpnWindows.csproj    # C# Project configuration
│   ├── MainWindow.xaml         # Frameless dark XAML UI with custom chrome
│   ├── MainWindow.xaml.cs      # UI controller, tray icon, live ticker
│   ├── TunSocksBridge.cs       # Local SOCKS5 bridge with LRU DNS cache
│   ├── TunnelProcessManager.cs # Psiphon core process lifecycle manager
│   ├── WintunTunnelManager.cs  # Wintun adapter driver & routing controller
│   └── SplitTunnelManager.cs   # App proxy routing & persistence
├── BeeVPN-Windows/             # Standalone Windows Release Distribution
├── build_beevpn.ps1            # Android build, zipalign & signing (debug or release)
├── CHANGELOG.md                # Detailed release notes and version history
├── SECURITY.md                 # Trust model, release signing, known limitations
└── README.md                   # This documentation
```

---

## 🛠️ Building from Source

### Android (`BeeVpn.apk`)

**Prerequisites:** PowerShell on Windows with bundled local tools in `tools/` (AAPT2, ECJ, D8, Uber-APK-Signer, Java JRE).

Run the automated build script (works from any checkout location — paths are derived from the script, and the version is read from `AndroidManifest.xml`):
```powershell
powershell -ExecutionPolicy Bypass -File ".\build_beevpn.ps1"
```
The output signed APK will be generated at `./BeeVpn.apk`. By default it is signed with the local Android **debug** key — suitable for development only.

For a distributable build, supply a release keystore (arguments or environment variables):
```powershell
powershell -ExecutionPolicy Bypass -File ".\build_beevpn.ps1" -Release `
    -Keystore "C:\secure\beevpn.jks" -StorePass "<password>" -KeyAlias "beevpn"
```
Equivalent environment variables: `BEEVPN_KEYSTORE`, `BEEVPN_STOREPASS`, `BEEVPN_KEYALIAS`. Keep these secrets out of the repository.

### Windows (`BeeVPN.exe`)

**Prerequisites:** .NET 9.0 SDK or newer.

Build the Release binary:
```powershell
dotnet build beevpn_windows/BeeVpnWindows.csproj -c Release
```
The compiled single-executable and dependencies will be built to `beevpn_windows/bin/Release/net9.0-windows/`. The `Version` property in `BeeVpnWindows.csproj` is the single source of truth for the Windows build and matches the Android manifest.

---

## 🔐 Security Notes & Limitations

BeeVPN is a circumvention client, not an anonymity tool. Please read [SECURITY.md](SECURITY.md) before relying on it in a high-risk environment. In particular:

- **Cloudflare DNS mode is DNS-only.** It encrypts DNS queries but leaves your IP address and all other traffic direct. The UI labels this mode `DNS ONLY` deliberately. Use Psiphon mode for actual tunneling.
- **Full tunneling on Windows requires Administrator.** Without elevation the app falls back to the Windows system proxy, and apps that ignore proxy settings are not tunneled.
- **UDP is limited.** The tunneled path supports DNS over TCP/DoT; other UDP (QUIC/WebRTC) is dropped so it cannot leak outside the tunnel. Some apps fall back to TCP more slowly than others.
- **Split tunneling is best-effort on Windows.** The desktop "split tunnel" launches selected apps with proxy settings or environment variables; it is not kernel-level per-app enforcement.
- **Logs stay local.** The in-app consoles are in-memory only and are never uploaded by BeeVPN itself. Be careful when copying them into third-party tools.

---

## 📄 License & Third Party Notices

This project incorporates components from:
- **Psiphon Inc.** (`psiphon-tunnel-core`, `libgojni`, `libtun2socks`) under the terms of the GPLv3.
- **Wintun** (`wintun.dll`) by Jason A. Donenfeld under the terms of the MIT License.
See [`beevpn_windows/THIRD_PARTY_NOTICES.md`](file:///c:/Users/Bisrat/Documents/APPS/Psiphon/beevpn_windows/THIRD_PARTY_NOTICES.md) for full licensing information.
