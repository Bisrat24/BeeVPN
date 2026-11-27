using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace BeeVPN
{
    public partial class MainWindow : Window
    {
        private readonly TunnelProcessManager _tunnelManager;
        private readonly WintunTunnelManager _wintunTunnel;
        private readonly DispatcherTimer _statsTimer;
        private readonly DispatcherTimer _connectTimeoutTimer;
        private DateTime _connectTime;
        private int _selectedMode = 0; // 0 = Psiphon, 1 = Cloudflare
        private bool _isConnected = false;
        private bool _isConnecting = false;
        private bool _isSplitTunnel = false;
        private bool _fullTunnel = false;
        private bool _fullTunnelFallback = false;
        private bool _isIntentionalStop = false;
        private bool _suppressOptionSave = false;
        private bool _isExiting = false;
        private bool _autoFallbackUsed = false;
        private System.Threading.Tasks.Task? _stopTask;

        private long _rxBytes = 0;
        private long _txBytes = 0;
        private int _measuredLatency = -1;
        private DateTime _lastLatencyCheck = DateTime.MinValue;

        // Rolling latency history for the server-card sparkline (max 20 samples).
        private readonly Queue<int> _latencySamples = new Queue<int>();

        // Raw log entries kept so the level filter can re-render the RichTextBox.
        private readonly List<(string Tag, string Message, string Line)> _logEntries = new List<(string, string, string)>();

        // System Tray Components
        private readonly Forms.NotifyIcon _notifyIcon;
        private readonly Forms.ContextMenuStrip _trayMenu;
        private readonly Forms.ToolStripMenuItem _menuItemOpen;
        private readonly Forms.ToolStripMenuItem _menuItemToggleConnect;
        private readonly Forms.ToolStripMenuItem _menuItemFastProfile;
        private readonly Forms.ToolStripMenuItem _menuItemStatus;
        private readonly Forms.ToolStripMenuItem _menuItemExit;

        private long _lastTickerRx = 0;
        private long _lastTickerTx = 0;
        private DateTime _lastTickerTime = DateTime.MinValue;

        public MainWindow()
        {
            InitializeComponent();

            _tunnelManager = new TunnelProcessManager();
            _tunnelManager.LogMessage += OnTunnelLog;
            _tunnelManager.PortsReady += OnPortsReady;
            _tunnelManager.TunnelConnected += OnTunnelConnected;
            _tunnelManager.BytesTransferred += OnBytesTransferred;
            _tunnelManager.TunnelDisconnected += OnTunnelDisconnected;
            _tunnelManager.RegionsAvailable += OnRegionsAvailable;

            _wintunTunnel = new WintunTunnelManager();
            _wintunTunnel.LogMessage += OnTunnelLog;
            _wintunTunnel.Failed += OnWintunFailed;

            _statsTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _statsTimer.Tick += StatsTimer_Tick;

            _connectTimeoutTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(45)
            };
            _connectTimeoutTimer.Tick += ConnectTimeoutTimer_Tick;

            _isSplitTunnel = SplitTunnelManager.Settings.IsSplitTunnel;
            _fullTunnel = SplitTunnelManager.Settings.FullTunnel;
            chkFullTunnel.IsChecked = _fullTunnel;
            UpdateSplitTunnelUi();
            UpdateFullTunnelUi();
            InitializeConnectionOptions();

            // Initialize System Tray Menu
            _trayMenu = new Forms.ContextMenuStrip();
            _menuItemOpen = new Forms.ToolStripMenuItem("🐝 Open BeeVPN") { Font = new Font(Forms.Control.DefaultFont, System.Drawing.FontStyle.Bold) };
            _menuItemOpen.Click += (s, e) => RestoreFromTray();

            _menuItemToggleConnect = new Forms.ToolStripMenuItem("Connect");
            _menuItemToggleConnect.Click += (s, e) => Dispatcher.Invoke(() => BtnToggleVpn_Click(this, new RoutedEventArgs()));

            _menuItemStatus = new Forms.ToolStripMenuItem("Status: Disconnected") { Enabled = false };

            _menuItemFastProfile = new Forms.ToolStripMenuItem("⚡ Fast Protocols (OSSH+TLS)") { Checked = SplitTunnelManager.Settings.FastProtocols };
            _menuItemFastProfile.Click += (s, e) => Dispatcher.Invoke(() =>
            {
                bool next = !_menuItemFastProfile.Checked;
                _menuItemFastProfile.Checked = next;
                comboProtocol.SelectedIndex = next ? 0 : 1;
            });

            _menuItemExit = new Forms.ToolStripMenuItem("Exit");
            _menuItemExit.Click += (s, e) => Dispatcher.Invoke(ExitApplication);

            _trayMenu.Items.Add(_menuItemOpen);
            _trayMenu.Items.Add(new Forms.ToolStripSeparator());
            _trayMenu.Items.Add(_menuItemToggleConnect);
            _trayMenu.Items.Add(_menuItemFastProfile);
            _trayMenu.Items.Add(_menuItemStatus);
            _trayMenu.Items.Add(new Forms.ToolStripSeparator());
            _trayMenu.Items.Add(_menuItemExit);

            // Initialize System Tray Icon
            _notifyIcon = new Forms.NotifyIcon
            {
                ContextMenuStrip = _trayMenu,
                Visible = true,
                Text = "BeeVPN - Disconnected"
            };

            string icoPath = Path.Combine(AppContext.BaseDirectory, "app_icon.ico");
            if (File.Exists(icoPath))
            {
                try
                {
                    _notifyIcon.Icon = new Icon(icoPath);
                }
                catch
                {
                    _notifyIcon.Icon = SystemIcons.Shield;
                }
            }
            else
            {
                _notifyIcon.Icon = SystemIcons.Shield;
            }

            _notifyIcon.DoubleClick += (s, e) => RestoreFromTray();
            _notifyIcon.MouseClick += (s, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left)
                {
                    RestoreFromTray();
                }
            };

            // Recover Internet Settings captured before a crash or forced termination
            WintunTunnelManager.CleanupStaleState();
            ProxyManager.RestoreBackupIfAny();
            DnsManager.RestoreBackupIfAny();
            ProxyManager.CleanOrphanedProxy();

            UpdateUiState();
            AppendLog("CORE", "BeeVPN Windows Edition initialized.");
            AppendLog("CORE", "Pre-seeded broker tactics & 405 verified servers active.");

            if (HasCommandLineArg("--autoconnect"))
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    AppendLog("UI", "Elevated restart detected. Reconnecting...");
                    ConnectVpn();
                }), DispatcherPriority.Background);
            }
        }

        private static bool HasCommandLineArg(string arg)
        {
            foreach (string value in Environment.GetCommandLineArgs())
            {
                if (string.Equals(value, arg, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                DragMove();
            }
        }

        private void BtnMinimize_Click(object sender, RoutedEventArgs e)
        {
            MinimizeToTray();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            MinimizeToTray();
        }

        private void MinimizeToTray()
        {
            Hide();
            _notifyIcon.ShowBalloonTip(
                1200,
                "BeeVPN Docked to Tray",
                "BeeVPN is running in the background. Click the bee icon to reopen.",
                Forms.ToolTipIcon.Info
            );
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
            Topmost = true;
            Topmost = false;
            Focus();
        }

        private void ExitApplication()
        {
            if (_isExiting) return;

            if (_isConnected || _isConnecting)
            {
                var result = System.Windows.MessageBox.Show(
                    "A VPN tunnel is currently active. Disconnect and exit BeeVPN?",
                    "BeeVPN Exit",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question
                );
                if (result != MessageBoxResult.Yes) return;
            }

            _isExiting = true;
            DisconnectVpn();

            // DisconnectVpn tears the Wintun stack down in the background; stop the
            // core synchronously here so exiting the window cannot orphan it.
            try { if (_wintunTunnel.IsBusy) _wintunTunnel.Stop(); } catch { }
            try { _tunnelManager.Stop(); } catch { }

            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _trayMenu.Dispose();
            System.Windows.Application.Current.Shutdown();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_isExiting)
            {
                // Alt+F4 and the system menu behave like the close button: dock to
                // the tray. Only ExitApplication shuts the app down.
                e.Cancel = true;
                MinimizeToTray();
                return;
            }
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            try { if (_wintunTunnel.IsBusy) _wintunTunnel.Stop(); } catch { }
            try { _tunnelManager.Stop(); } catch { }

            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _trayMenu.Dispose();
            base.OnClosed(e);
        }

        private void ComboMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;

            _selectedMode = comboMode.SelectedIndex;
            if (_selectedMode == 0)
            {
                UpdateServerCard();
                cardAppRouting.Visibility = Visibility.Visible;
                AppendLog("UI", "Selected mode: Psiphon Circumvention (Global Bypass)");
            }
            else
            {
                tvServerTitle.Text = "Cloudflare DNS (1.1.1.1)";
                tvServerSub.Text = "DNS only - your IP traffic is NOT tunneled";
                cardAppRouting.Visibility = Visibility.Collapsed;
                AppendLog("UI", "Selected mode: Cloudflare DNS (1.1.1.1 Fast)");
            }
            UpdateOptionAvailability();
        }

        private void InitializeConnectionOptions()
        {
            _suppressOptionSave = true;

            comboRegion.Items.Clear();
            comboRegion.Items.Add(CreateOptionItem("Auto (Fastest)"));
            foreach (string region in TunnelProcessManager.GetEmbeddedRegions())
            {
                comboRegion.Items.Add(CreateOptionItem(region));
            }

            string savedRegion = SplitTunnelManager.Settings.EgressRegion;
            comboRegion.SelectedIndex = 0;
            if (!string.IsNullOrEmpty(savedRegion))
            {
                foreach (var item in comboRegion.Items)
                {
                    if (item is ComboBoxItem option &&
                        string.Equals(option.Content as string, savedRegion, StringComparison.OrdinalIgnoreCase))
                    {
                        comboRegion.SelectedItem = option;
                        break;
                    }
                }
            }

            comboProtocol.SelectedIndex = SplitTunnelManager.Settings.FastProtocols ? 0 : 1;
            _suppressOptionSave = false;

            UpdateServerCard();
            UpdateOptionAvailability();
        }

        private static ComboBoxItem CreateOptionItem(string text)
        {
            return new ComboBoxItem
            {
                Content = text,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xFF, 0xFF)),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x22, 0x22, 0x22))
            };
        }

        private string GetSelectedRegion()
        {
            if (comboRegion.SelectedItem is ComboBoxItem item &&
                item.Content is string text &&
                !string.Equals(text, "Auto (Fastest)", StringComparison.Ordinal))
            {
                return text;
            }
            return "";
        }

        private bool IsFastProfileSelected()
        {
            return comboProtocol.SelectedIndex == 0;
        }

        private void UpdateServerCard()
        {
            if (_selectedMode != 0) return;

            string region = GetSelectedRegion();
            if (string.IsNullOrEmpty(region))
            {
                tvServerTitle.Text = "Psiphon Fleet (Auto)";
                tvServerSub.Text = "Global obfuscated circumvention network";
            }
            else
            {
                tvServerTitle.Text = $"Psiphon Fleet ({region})";
                tvServerSub.Text = $"Exit region pinned to {region}";
            }
        }

        private void UpdateOptionAvailability()
        {
            bool canEdit = _selectedMode == 0 && !_isConnected && !_isConnecting;
            comboRegion.IsEnabled = canEdit;
            // Full-device mode forces TCP-only tunneling, so the profile choice
            // would not change what the core actually uses.
            comboProtocol.IsEnabled = canEdit && !_fullTunnel;
            comboProtocol.Opacity = comboProtocol.IsEnabled ? 1.0 : 0.45;
            comboProtocol.ToolTip = _fullTunnel
                ? "Full-device tunnel always uses TCP-only protocols."
                : null;
            chkFullTunnel.IsEnabled = !_isConnected && !_isConnecting;

            // Keep the settings dialog options consistent with main-view availability.
            if (chkSettingsFullTunnel != null)
            {
                bool settingsEditable = !_isConnected && !_isConnecting;
                chkSettingsFullTunnel.IsEnabled = settingsEditable;
                chkSettingsSplitTunnel.IsEnabled = settingsEditable;
                chkSettingsFast.IsEnabled = settingsEditable && !_fullTunnel;
                comboSettingsRegion.IsEnabled = canEdit;
            }
        }

        private void ChkFullTunnel_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressOptionSave || !IsLoaded) return;

            _fullTunnel = chkFullTunnel.IsChecked == true;
            if (_fullTunnel)
            {
                _isSplitTunnel = false;
                SplitTunnelManager.Settings.IsSplitTunnel = false;
            }
            SplitTunnelManager.Settings.FullTunnel = _fullTunnel;
            SplitTunnelManager.SaveSettings();
            UpdateFullTunnelUi();
            UpdateSplitTunnelUi();
            UpdateOptionAvailability();

            AppendLog("UI", _fullTunnel
                ? "Full-device tunnel enabled: all apps will route through Wintun (requires Administrator)."
                : "Full-device tunnel disabled: traffic uses the Windows system proxy or split tunnel.");
        }

        private void UpdateFullTunnelUi()
        {
            if (tvFullTunnelHint != null)
            {
                bool admin = ElevationHelper.IsAdministrator;
                if (!_fullTunnel)
                {
                    tvFullTunnelHint.Text = "Routes every app through the encrypted tunnel via Wintun.";
                    tvFullTunnelHint.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x66, 0x66, 0x66));
                }
                else if (admin)
                {
                    tvFullTunnelHint.Text = "All apps tunneled over TCP; DNS is proxied, other UDP is dropped.";
                    tvFullTunnelHint.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76));
                }
                else
                {
                    tvFullTunnelHint.Text = "Administrator approval will be requested on connect.";
                    tvFullTunnelHint.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xB8, 0x00));
                }
            }

            cardAppRouting.IsEnabled = !_fullTunnel;
            cardAppRouting.Opacity = _fullTunnel ? 0.4 : 1.0;
        }

        private void ComboRegion_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressOptionSave || !IsLoaded) return;

            string region = GetSelectedRegion();
            SplitTunnelManager.Settings.EgressRegion = region;
            SplitTunnelManager.SaveSettings();

            AppendLog("UI", string.IsNullOrEmpty(region)
                ? "Exit region: Auto (fastest available)"
                : $"Exit region: {region}");
            UpdateServerCard();
        }

        private void ComboProtocol_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressOptionSave || !IsLoaded) return;

            bool fast = IsFastProfileSelected();
            SplitTunnelManager.Settings.FastProtocols = fast;
            SplitTunnelManager.SaveSettings();

            AppendLog("UI", fast
                ? "Protocol profile: Fast (OSSH + TLS-OSSH, tactics disabled). May fail on heavily filtered networks."
                : "Protocol profile: Compatible (all protocols, slower fallback under filtering).");
        }

        private void OnRegionsAvailable(List<string> regions)
        {
            Dispatcher.Invoke(() =>
            {
                var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in comboRegion.Items)
                {
                    if (item is ComboBoxItem option &&
                        option.Content is string text &&
                        !string.Equals(text, "Auto (Fastest)", StringComparison.Ordinal))
                    {
                        existing.Add(text);
                    }
                }

                foreach (string region in regions)
                {
                    if (existing.Add(region))
                    {
                        comboRegion.Items.Add(CreateOptionItem(region));
                    }
                }
            });
        }

        private void BtnToggleVpn_Click(object sender, RoutedEventArgs e)
        {
            if (_isConnected || _isConnecting)
            {
                DisconnectVpn();
            }
            else
            {
                ConnectVpn();
            }
        }

        private void ConnectVpn(bool isAutomaticRetry = false)
        {
            if (!isAutomaticRetry) _autoFallbackUsed = false;

            if (_selectedMode == 0 && _fullTunnel && !ElevationHelper.IsAdministrator)
            {
                AppendLog("TUN", "Full-device tunnel needs administrator rights. Requesting elevation...");

                App.ReleaseInstanceMutex();

                if (ElevationHelper.RelaunchElevated(new[] { "--autoconnect" }))
                {
                    _isExiting = true;
                    _notifyIcon.Visible = false;
                    _notifyIcon.Dispose();
                    _trayMenu.Dispose();
                    System.Windows.Application.Current.Shutdown();
                    return;
                }

                App.ReacquireInstanceMutex();
                AppendLog("ERROR", "Elevation was declined. Disable full-device tunnel or restart BeeVPN as Administrator.");
                _notifyIcon.ShowBalloonTip(
                    3000,
                    "Administrator Required",
                    "Approve the UAC prompt to use the full-device tunnel.",
                    Forms.ToolTipIcon.Warning
                );
                return;
            }

            if (_stopTask != null && !_stopTask.IsCompleted)
            {
                AppendLog("WARN", "Previous tunnel is still shutting down. Try again in a moment.");
                return;
            }

            _isConnecting = true;
            _isConnected = false;
            _isIntentionalStop = false;
            _fullTunnelFallback = false;
            _rxBytes = 0;
            _txBytes = 0;
            _measuredLatency = -1;
            ResetLatencySparkline();
            _connectTime = DateTime.MinValue;
            _lastLatencyCheck = DateTime.MinValue;
            _connectTimeoutTimer.Stop();

            UpdateUiState();

            if (_selectedMode == 0)
            {
                string region = GetSelectedRegion();
                bool fast = IsFastProfileSelected();
                AppendLog("CORE", "Starting Psiphon Circumvention Mode (Speed Optimized)...");
                if (!string.IsNullOrEmpty(region))
                {
                    AppendLog("CORE", $"Exit region pinned to {region}.");
                }
                if (fast)
                {
                    AppendLog("CORE", "Protocol profile: Fast (OSSH + TLS-OSSH).");
                }
                if (_fullTunnel)
                {
                    AppendLog("TUN", "Full-device tunnel requested; the Wintun adapter starts once the core is connected.");
                }
                _tunnelManager.Start(region, fast, _fullTunnel);
                _connectTimeoutTimer.Start();
            }
            else
            {
                AppendLog("CORE", "Starting Cloudflare DNS Mode (Fast DNS Resolver)...");
                AppendLog("DNS", "Configuring network DNS resolvers (1.1.1.1, 1.0.0.1)...");

                bool ok = DnsManager.SetCloudflareDns();
                if (ok)
                {
                    _isConnected = true;
                    _isConnecting = false;
                    _connectTime = DateTime.Now;
                    _statsTimer.Start();
                    AppendLog("DNS", "DNS-only mode active via Cloudflare 1.1.1.1. General traffic is direct and NOT tunneled.");
                    UpdateUiState();
                    _notifyIcon.ShowBalloonTip(
                        3000,
                        "BeeVPN DNS Only",
                        "DNS resolver is active (1.1.1.1). Your IP traffic is NOT tunneled.",
                        Forms.ToolTipIcon.Info
                    );
                }
                else
                {
                    _isConnecting = false;
                    AppendLog("ERROR", "Failed to configure DNS. Please run BeeVPN as Administrator.");
                    UpdateUiState();
                }
            }
        }

        private void DisconnectVpn()
        {
            bool wasActive = _isConnected || _isConnecting;
            _isIntentionalStop = true;
            _connectTimeoutTimer.Stop();
            AppendLog("CORE", "Disconnecting tunnel...");

            if (_selectedMode == 0)
            {
                if (_wintunTunnel.IsBusy)
                {
                    // Removing hundreds of bypass routes can take seconds; keep the UI
                    // responsive and stop the core only after the TUN is torn down.
                    _stopTask = System.Threading.Tasks.Task.Run(() =>
                    {
                        try { _wintunTunnel.Stop(); } catch { }
                        try { _tunnelManager.Stop(); } catch { }
                    });
                }
                else
                {
                    _tunnelManager.Stop();
                }

                if (ProxyManager.IsProxyActive)
                {
                    ProxyManager.DisableSystemProxy();
                }
            }
            else
            {
                DnsManager.ResetDns();
            }

            _isConnected = false;
            _isConnecting = false;
            _measuredLatency = -1;
            ResetLatencySparkline();
            _statsTimer.Stop();

            AppendLog("STATUS", "Tunnel disconnected. Device traffic restored to normal.");
            UpdateUiState();

            if (wasActive)
            {
                _notifyIcon.ShowBalloonTip(
                    3000,
                    "BeeVPN Disconnected",
                    "Tunnel disconnected. Device traffic restored to normal.",
                    Forms.ToolTipIcon.Warning
                );
            }
        }

        private void OnTunnelConnected(string region, string protocol)
        {
            Dispatcher.Invoke(() =>
            {
                if (_isIntentionalStop) return;

                // Update server cards with resolved region and protocol
                tvServerTitle.Text = $"Psiphon Fleet ({region})";
                tvServerSub.Text = $"Connected via {protocol}";

                if (_isConnected)
                {
                    AppendLog("STATUS", $"Tunnel routed via {region} ({protocol}).");
                    return;
                }

                _connectTimeoutTimer.Stop();
                _isConnected = true;
                _isConnecting = false;
                _isIntentionalStop = false;
                _connectTime = DateTime.Now;
                _lastLatencyCheck = DateTime.MinValue;
                _statsTimer.Start();

                if (_fullTunnel)
                {
                    if (ProxyManager.IsProxyActive)
                    {
                        ProxyManager.DisableSystemProxy();
                    }
                    AppendLog("TUN", "Core connected. Starting full-device tunnel...");
                    TryStartFullTunnel();
                }
                else if (!_isSplitTunnel && _tunnelManager.HttpPort > 0)
                {
                    ProxyManager.EnableSystemProxy("127.0.0.1", _tunnelManager.HttpPort);
                    AppendLog("PROXY", $"Windows System Proxy active on 127.0.0.1:{_tunnelManager.HttpPort} (apps that honor system proxy settings)");
                }
                else
                {
                    if (ProxyManager.IsProxyActive)
                    {
                        ProxyManager.DisableSystemProxy();
                    }
                    AppendLog("ROUTING", "Split Tunnel active: general PC traffic bypassed. Selected apps route via SOCKS5.");
                }

                AppendLog("STATUS", $"CONNECTED! Encrypted tunnel online (Region: {region}, Proto: {protocol}).");

                if (_isSplitTunnel && !_fullTunnel &&
                    SplitTunnelManager.Settings.AutoLaunchSelected &&
                    SplitTunnelManager.Settings.SelectedApps.Count > 0 &&
                    _tunnelManager.SocksPort > 0)
                {
                    int launched = SplitTunnelManager.LaunchSelectedApps(
                        _tunnelManager.SocksPort, _tunnelManager.HttpPort);
                    AppendLog("ROUTING", $"Auto-launched {launched} selected app(s) through the BeeVPN proxy.");
                }

                UpdateUiState();

                _notifyIcon.ShowBalloonTip(
                    3000,
                    "BeeVPN Connected",
                    $"Encrypted tunnel online and routing traffic ({region} via {protocol}).",
                    Forms.ToolTipIcon.Info
                );
            });
        }

        private void OnPortsReady(int socksPort, int httpPort)
        {
            Dispatcher.Invoke(() =>
            {
                tvDialogSocksInfo.Text = $"SOCKS5: 127.0.0.1:{socksPort} | HTTP: {httpPort}";

                if (_isConnected)
                {
                    if (_fullTunnel && !_fullTunnelFallback)
                    {
                        TryStartFullTunnel();
                    }
                    else if (!_isSplitTunnel && !ProxyManager.IsProxyActive && httpPort > 0)
                    {
                        ProxyManager.EnableSystemProxy("127.0.0.1", httpPort);
                        AppendLog("PROXY", $"Windows System Proxy active on 127.0.0.1:{httpPort} (apps that honor system proxy settings)");
                    }
                }
            });
        }

        private void TryStartFullTunnel()
        {
            if (!_fullTunnel || _fullTunnelFallback || _wintunTunnel.IsBusy) return;

            int socksPort = _tunnelManager.SocksPort;
            if (socksPort <= 0) return;

            _ = StartFullTunnelAsync(socksPort, GetSelectedRegion(), _tunnelManager.CorePid);
        }

        private async System.Threading.Tasks.Task StartFullTunnelAsync(int socksPort, string region, int corePid)
        {
            AppendLog("TUN", "Starting full-device tunnel (Wintun + tun2socks)...");

            bool started = await System.Threading.Tasks.Task.Run(() => _wintunTunnel.Start(socksPort, region, corePid));

            if (_isIntentionalStop || !_isConnected)
            {
                if (started)
                {
                    try { _wintunTunnel.Stop(); } catch { }
                }
                return;
            }

            if (started)
            {
                if (ProxyManager.IsProxyActive)
                {
                    ProxyManager.DisableSystemProxy();
                }
                AppendLog("TUN", "Full-device tunnel active: all apps are routed through BeeVPN.");
                UpdateUiState();
                return;
            }

            _fullTunnelFallback = true;
            AppendLog("WARN", "Full-device tunnel could not start. Falling back to Windows system proxy mode.");

            if (_tunnelManager.HttpPort > 0)
            {
                ProxyManager.EnableSystemProxy("127.0.0.1", _tunnelManager.HttpPort);
                AppendLog("PROXY", $"System proxy enabled on 127.0.0.1:{_tunnelManager.HttpPort} as a fallback.");
            }

            UpdateUiState();
            _notifyIcon.ShowBalloonTip(
                4000,
                "Full Tunnel Unavailable",
                "BeeVPN fell back to system proxy mode. Run BeeVPN as Administrator for full-device tunneling.",
                Forms.ToolTipIcon.Warning
            );
        }

        private void OnWintunFailed(string reason)
        {
            Dispatcher.Invoke(() =>
            {
                if (_isIntentionalStop || !_isConnected) return;

                AppendLog("TUN", $"ERROR: {reason}. Disconnecting so traffic is not left stranded.");
                DisconnectVpn();
                _notifyIcon.ShowBalloonTip(
                    3000,
                    "BeeVPN Tunnel Lost",
                    "The full-device tunnel stopped. Network settings were restored.",
                    Forms.ToolTipIcon.Error
                );
            });
        }

        private void OnBytesTransferred(long received, long sent)
        {
            // In full-tunnel mode the Wintun totals include these same bytes; adding
            // them here double-counted throughput and raised the dispatcher per chunk.
            if (_fullTunnel && !_fullTunnelFallback) return;

            Dispatcher.Invoke(() =>
            {
                _rxBytes += received;
                _txBytes += sent;
                tvDownload.Text = FormatTraffic(_rxBytes);
                tvUpload.Text = FormatTraffic(_txBytes);
            });
        }

        private static string FormatTraffic(long bytes)
        {
            if (bytes <= 0) return "0.0 MB";
            if (bytes < 1024 * 1024)
                return $"{bytes / 1024.0:F1} KB";
            if (bytes < 1024 * 1024 * 1024)
                return $"{bytes / (1024.0 * 1024.0):F1} MB";
            return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
        }

        private void OnTunnelDisconnected()
        {
            Dispatcher.Invoke(() =>
            {
                if (!_isIntentionalStop && (_isConnected || _isConnecting))
                {
                    DisconnectVpn();
                }
            });
        }

        private void OnTunnelLog(string tag, string message)
        {
            Dispatcher.Invoke(() =>
            {
                AppendLog(tag, message);
            });
        }

        private static string FormatSpeed(long bytesPerSec)
        {
            if (bytesPerSec <= 0) return "0.0 KB/s";
            if (bytesPerSec < 1024 * 1024)
                return $"{bytesPerSec / 1024.0:F1} KB/s";
            return $"{bytesPerSec / (1024.0 * 1024.0):F1} MB/s";
        }

        private void BtnToggleLogs_Click(object sender, RoutedEventArgs e)
        {
            if (borderTerminal.Visibility == Visibility.Visible)
            {
                borderTerminal.Visibility = Visibility.Collapsed;
                btnToggleLogs.Content = "Show";
            }
            else
            {
                borderTerminal.Visibility = Visibility.Visible;
                btnToggleLogs.Content = "Hide";
                txtLogs.ScrollToEnd();
            }
        }

        private void StatsTimer_Tick(object? sender, EventArgs e)
        {
            if (_connectTime != DateTime.MinValue)
            {
                var elapsed = DateTime.Now - _connectTime;
                tvDuration.Text = string.Format("{0:D2}:{1:D2}:{2:D2}", (int)elapsed.TotalHours, elapsed.Minutes, elapsed.Seconds);
            }

            if (_isConnected && _fullTunnel && !_fullTunnelFallback)
            {
                var (rx, tx) = _wintunTunnel.GetTotalBytes();
                if (rx > _rxBytes) _rxBytes = rx;
                if (tx > _txBytes) _txBytes = tx;
            }

            tvDownload.Text = FormatTraffic(_rxBytes);
            tvUpload.Text = FormatTraffic(_txBytes);

            double deltaSec = _lastTickerTime > DateTime.MinValue ? (DateTime.Now - _lastTickerTime).TotalSeconds : 1.0;
            if (deltaSec > 0.4 && _isConnected)
            {
                long rxDelta = _rxBytes - _lastTickerRx;
                long txDelta = _txBytes - _lastTickerTx;
                if (rxDelta < 0) rxDelta = 0;
                if (txDelta < 0) txDelta = 0;
                long rxSpeed = (long)(rxDelta / deltaSec);
                long txSpeed = (long)(txDelta / deltaSec);
                tvDownloadSpeed.Text = $"↓ {FormatSpeed(rxSpeed)}";
                tvUploadSpeed.Text = $"↑ {FormatSpeed(txSpeed)}";
            }
            else if (!_isConnected)
            {
                tvDownloadSpeed.Text = "↓ 0.0 KB/s";
                tvUploadSpeed.Text = "↑ 0.0 KB/s";
            }
            _lastTickerRx = _rxBytes;
            _lastTickerTx = _txBytes;
            _lastTickerTime = DateTime.Now;

            if (_isConnected)
            {
                string shortMode = _selectedMode == 0 ? (_fullTunnel ? "Full Tunnel" : "Psiphon") : "DNS Only";
                string tip = $"BeeVPN: {shortMode} (↓{FormatTraffic(_rxBytes)} ↑{FormatTraffic(_txBytes)})";
                if (tip.Length < 64) _notifyIcon.Text = tip;
            }

            if ((DateTime.Now - _lastLatencyCheck).TotalSeconds >= 5)
            {
                _lastLatencyCheck = DateTime.Now;
                int mode = _selectedMode;
                int socksPort = _tunnelManager.SocksPort;
                System.Threading.Tasks.Task.Run(() =>
                {
                    int ms = mode == 0
                        ? (socksPort > 0 ? ProbeLatencyViaSocks(socksPort) : -1)
                        : ProbeDirectLatency();

                    Dispatcher.Invoke(() =>
                    {
                        _measuredLatency = ms;
                        if (_isConnected)
                        {
                            if (ms > 0)
                            {
                                _latencySamples.Enqueue(ms);
                                while (_latencySamples.Count > 20) _latencySamples.Dequeue();

                                if (ms < 90)
                                {
                                    tvLatency.Text = $"● {ms} ms (Fast)";
                                    tvLatency.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76));
                                }
                                else if (ms < 190)
                                {
                                    tvLatency.Text = $"● {ms} ms (Good)";
                                    tvLatency.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xB8, 0x00));
                                }
                                else
                                {
                                    tvLatency.Text = $"● {ms} ms (Slow)";
                                    tvLatency.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x52, 0x52));
                                }
                            }
                            else
                            {
                                tvLatency.Text = "○ Measuring";
                                tvLatency.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x88, 0x88, 0x88));
                            }
                            UpdateLatencySparkline(ms);
                        }
                    });
                });
            }
        }

        private void ConnectTimeoutTimer_Tick(object? sender, EventArgs e)
        {
            _connectTimeoutTimer.Stop();
            if (!_isConnecting) return;

            // One automatic escalation from the fast profile to full protocol
            // support; heavy filtering or tactics can make OSSH-only stall.
            if (IsFastProfileSelected() && !_autoFallbackUsed)
            {
                _autoFallbackUsed = true;
                comboProtocol.SelectedIndex = 1; // Compatible (all protocols)
                AppendLog("WARN", "Fast profile did not establish in 45s; retrying once with Compatible protocols.");
                DisconnectVpn();
                ConnectVpn(isAutomaticRetry: true);
                return;
            }

            AppendLog("ERROR", "Connection timed out after 45 seconds. Check your network and try again.");
            DisconnectVpn();
            _notifyIcon.ShowBalloonTip(
                3000,
                "BeeVPN Connection Failed",
                _fullTunnel
                    ? "Full-device mode uses TCP-only protocols, which some networks block. Try again or disable Full-device tunnel."
                    : "Could not reach the Psiphon network. Try again or switch to Cloudflare DNS mode.",
                Forms.ToolTipIcon.Warning
            );
        }

        // BeeVPN itself is not inside the tunnel, so a direct socket would report
        // pre-tunnel latency; measure through the local SOCKS proxy instead.
        private static int ProbeLatencyViaSocks(int socksPort)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                using var tcp = new System.Net.Sockets.TcpClient();
                if (!tcp.ConnectAsync("127.0.0.1", socksPort).Wait(3000)) return -1;

                using var stream = tcp.GetStream();
                stream.ReadTimeout = 3000;
                stream.WriteTimeout = 3000;

                stream.Write(new byte[] { 0x05, 0x01, 0x00 }, 0, 3);
                var greeting = ReadExactly(stream, 2);
                if (greeting[0] != 0x05 || greeting[1] != 0x00) return -1;

                // CONNECT 1.1.1.1:443
                stream.Write(new byte[] { 0x05, 0x01, 0x00, 0x01, 1, 1, 1, 1, 0x01, 0xBB }, 0, 10);
                var reply = ReadExactly(stream, 4);
                if (reply[0] != 0x05 || reply[1] != 0x00) return -1;

                int skip;
                if (reply[3] == 0x01)
                {
                    skip = 6;
                }
                else if (reply[3] == 0x04)
                {
                    skip = 18;
                }
                else if (reply[3] == 0x03)
                {
                    var len = ReadExactly(stream, 1);
                    skip = len[0] + 2;
                }
                else
                {
                    return -1;
                }

                ReadExactly(stream, skip);
                sw.Stop();
                return (int)sw.ElapsedMilliseconds;
            }
            catch
            {
                return -1;
            }
        }

        private static int ProbeDirectLatency()
        {
            try
            {
                var sw = Stopwatch.StartNew();
                using var tcp = new System.Net.Sockets.TcpClient();
                if (!tcp.ConnectAsync("1.1.1.1", 53).Wait(1500)) return -1;
                sw.Stop();
                return (int)sw.ElapsedMilliseconds;
            }
            catch
            {
                return -1;
            }
        }

        private static byte[] ReadExactly(Stream stream, int count)
        {
            var buffer = new byte[count];
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(buffer, read, count - read);
                if (n <= 0) throw new IOException("Unexpected end of stream");
                read += n;
            }
            return buffer;
        }

        #region Settings Dialog

        private void BtnSettings_Click(object sender, RoutedEventArgs e)
        {
            chkSettingsFast.IsChecked = IsFastProfileSelected();
            chkSettingsFullTunnel.IsChecked = _fullTunnel;
            chkSettingsSplitTunnel.IsChecked = _isSplitTunnel;
            chkSettingsFast.IsEnabled = !_fullTunnel;

            comboSettingsRegion.Items.Clear();
            comboSettingsRegion.Items.Add(CreateOptionItem("Auto (Fastest)"));
            foreach (var item in comboRegion.Items)
            {
                if (item is ComboBoxItem option &&
                    option.Content is string text &&
                    !string.Equals(text, "Auto (Fastest)", StringComparison.Ordinal))
                {
                    comboSettingsRegion.Items.Add(CreateOptionItem(text));
                }
            }

            string current = GetSelectedRegion();
            string target = string.IsNullOrEmpty(current) ? "Auto (Fastest)" : current;
            comboSettingsRegion.SelectedIndex = 0;
            foreach (var item in comboSettingsRegion.Items)
            {
                if (item is ComboBoxItem option &&
                    string.Equals(option.Content as string, target, StringComparison.OrdinalIgnoreCase))
                {
                    comboSettingsRegion.SelectedItem = option;
                    break;
                }
            }

            dialogSettings.Visibility = Visibility.Visible;
        }

        private void BtnCloseSettings_Click(object sender, RoutedEventArgs e)
        {
            dialogSettings.Visibility = Visibility.Collapsed;
        }

        private void ChkSettingsFullTunnel_Checked(object sender, RoutedEventArgs e)
        {
            if (chkSettingsSplitTunnel != null)
                chkSettingsSplitTunnel.IsChecked = false;
            if (chkSettingsFast != null)
                chkSettingsFast.IsEnabled = false;
        }

        private void ChkSettingsSplitTunnel_Checked(object sender, RoutedEventArgs e)
        {
            if (chkSettingsFullTunnel != null)
                chkSettingsFullTunnel.IsChecked = false;
            if (chkSettingsFast != null)
                chkSettingsFast.IsEnabled = true;
        }

        private string GetSettingsRegion()
        {
            if (comboSettingsRegion.SelectedItem is ComboBoxItem item &&
                item.Content is string text &&
                !string.Equals(text, "Auto (Fastest)", StringComparison.Ordinal))
            {
                return text;
            }
            return "";
        }

        private void BtnSaveSettings_Click(object sender, RoutedEventArgs e)
        {
            bool fast = chkSettingsFast.IsChecked == true;
            bool full = chkSettingsFullTunnel.IsChecked == true;
            bool split = chkSettingsSplitTunnel.IsChecked == true;
            if (full && split) split = false;
            string region = GetSettingsRegion();

            SplitTunnelManager.Settings.FastProtocols = fast;
            SplitTunnelManager.Settings.FullTunnel = full;
            SplitTunnelManager.Settings.IsSplitTunnel = split;
            SplitTunnelManager.Settings.EgressRegion = region;
            SplitTunnelManager.SaveSettings();

            _fullTunnel = full;
            _isSplitTunnel = split;

            // Reflect the saved values in the main controls without re-saving per control.
            _suppressOptionSave = true;
            comboProtocol.SelectedIndex = fast ? 0 : 1;
            string regionTarget = string.IsNullOrEmpty(region) ? "Auto (Fastest)" : region;
            foreach (var item in comboRegion.Items)
            {
                if (item is ComboBoxItem option &&
                    string.Equals(option.Content as string, regionTarget, StringComparison.OrdinalIgnoreCase))
                {
                    comboRegion.SelectedItem = option;
                    break;
                }
            }
            chkFullTunnel.IsChecked = full;
            _suppressOptionSave = false;

            _menuItemFastProfile.Checked = fast;
            UpdateFullTunnelUi();
            UpdateSplitTunnelUi();
            UpdateServerCard();
            UpdateUiState();

            dialogSettings.Visibility = Visibility.Collapsed;
            AppendLog("UI", "Settings saved.");
        }

        private void CardServer_Click(object sender, MouseButtonEventArgs e)
        {
            if (!comboRegion.IsEnabled) return;
            comboRegion.Focus();
            comboRegion.IsDropDownOpen = true;
        }

        #endregion

        #region Split Tunneling & App Routing

        private ObservableCollection<AppPickerEntry> _allSplitApps = new ObservableCollection<AppPickerEntry>();
        private bool _splitAppsLoading = false;

        private void CardAppRouting_Click(object sender, MouseButtonEventArgs e)
        {
            if (rbSplitTunnel != null && rbFullTunnel != null)
            {
                if (_isSplitTunnel) rbSplitTunnel.IsChecked = true;
                else rbFullTunnel.IsChecked = true;
            }
            if (chkAutoLaunchSelected != null)
                chkAutoLaunchSelected.IsChecked = SplitTunnelManager.Settings.AutoLaunchSelected;
            if (_allSplitApps.Count == 0) LoadSplitApps();
            else ApplyAppFilter();
            dialogSplitTunnel.Visibility = Visibility.Visible;
        }

        private void LoadSplitApps()
        {
            if (_splitAppsLoading) return;
            _splitAppsLoading = true;
            lstSplitApps.ItemsSource = null;
            Task.Run(() =>
            {
                try { return SplitTunnelManager.DiscoverInstalledApps(); }
                catch { return new List<AppPickerEntry>(); }
            }).ContinueWith(t => Dispatcher.Invoke(() =>
            {
                _allSplitApps = new ObservableCollection<AppPickerEntry>(t.Result);
                _splitAppsLoading = false;
                ApplyAppFilter();
            }));
        }

        private void ApplyAppFilter()
        {
            if (lstSplitApps == null) return;
            string query = (txtAppSearch?.Text ?? "").Trim();
            IEnumerable<AppPickerEntry> items = _allSplitApps;
            if (query.Length > 0)
            {
                items = items.Where(a =>
                    a.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    a.ExePath.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            lstSplitApps.ItemsSource = items.ToList();
            UpdateSelectedCount();
        }

        private void UpdateSelectedCount()
        {
            if (tvSelectedCount != null)
                tvSelectedCount.Text = _allSplitApps.Count(a => a.IsSelected) + " apps selected";
        }

        private void AppSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyAppFilter();
        }

        private void BtnSelectAllApps_Click(object sender, RoutedEventArgs e)
        {
            foreach (var app in lstSplitApps.ItemsSource?.Cast<AppPickerEntry>() ?? Enumerable.Empty<AppPickerEntry>())
                app.IsSelected = true;
            lstSplitApps.ItemsSource = null;
            ApplyAppFilter();
        }

        private void BtnClearApps_Click(object sender, RoutedEventArgs e)
        {
            foreach (var app in _allSplitApps) app.IsSelected = false;
            lstSplitApps.ItemsSource = null;
            ApplyAppFilter();
        }

        private void PersistSelectedApps()
        {
            SplitTunnelManager.Settings.SelectedApps = _allSplitApps
                .Where(a => a.IsSelected)
                .Select(a => new SelectedApp { Name = a.Name, ExePath = a.ExePath })
                .ToList();
            if (chkAutoLaunchSelected != null)
                SplitTunnelManager.Settings.AutoLaunchSelected = chkAutoLaunchSelected.IsChecked == true;
            SplitTunnelManager.SaveSettings();
        }

        private void BtnLaunchSelected_Click(object sender, RoutedEventArgs e)
        {
            if (_tunnelManager.SocksPort <= 0)
            {
                System.Windows.MessageBox.Show("Please connect BeeVPN first so the local SOCKS proxy is active.", "BeeVPN", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            PersistSelectedApps();
            if (SplitTunnelManager.Settings.SelectedApps.Count == 0)
            {
                System.Windows.MessageBox.Show("Select at least one app first.", "BeeVPN", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            int launched = SplitTunnelManager.LaunchSelectedApps(
                _tunnelManager.SocksPort, _tunnelManager.HttpPort);
            AppendLog("ROUTING", $"Launched {launched} selected app(s) through the BeeVPN proxy.");
        }

        private void BtnCloseSplitDialog_Click(object sender, RoutedEventArgs e)
        {
            dialogSplitTunnel.Visibility = Visibility.Collapsed;
        }

        private void RbTunnelMode_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            panelSplitApps.IsEnabled = rbSplitTunnel.IsChecked == true;
        }

        private void BtnSaveSplitDialog_Click(object sender, RoutedEventArgs e)
        {
            _isSplitTunnel = rbSplitTunnel.IsChecked == true;
            if (_isSplitTunnel)
            {
                _fullTunnel = false;
                chkFullTunnel.IsChecked = false;
                SplitTunnelManager.Settings.FullTunnel = false;
                UpdateFullTunnelUi();
            }
            PersistSelectedApps();
            SplitTunnelManager.SaveSettings(_isSplitTunnel);
            UpdateSplitTunnelUi();
            UpdateOptionAvailability();
            dialogSplitTunnel.Visibility = Visibility.Collapsed;

            AppendLog("UI", $"App routing updated: {(_isSplitTunnel ? "Split Tunnel (Specific apps only)" : "Full Tunnel (all apps that use the system proxy)")}");

            if (_isConnected && _selectedMode == 0 && !_fullTunnel)
            {
                if (_isSplitTunnel)
                {
                    if (ProxyManager.IsProxyActive)
                    {
                        ProxyManager.DisableSystemProxy();
                    }
                    AppendLog("PROXY", "System proxy disabled. Specific apps only route through tunnel.");
                }
                else if (_tunnelManager.HttpPort > 0)
                {
                    ProxyManager.EnableSystemProxy("127.0.0.1", _tunnelManager.HttpPort);
                    AppendLog("PROXY", $"Windows System Proxy re-enabled on 127.0.0.1:{_tunnelManager.HttpPort}");
                }
            }
        }

        private void UpdateSplitTunnelUi()
        {
            if (tvAppRoutingSub != null)
            {
                if (_isSplitTunnel)
                {
                    tvAppRoutingSub.Text = "Split Tunnel: Specific apps only";
                    tvAppRoutingSub.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76));
                }
                else
                {
                    tvAppRoutingSub.Text = "All apps using system proxy (click to customize)";
                    tvAppRoutingSub.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xB8, 0x00));
                }
            }
        }

        private void BtnRouteTelegram_Click(object sender, RoutedEventArgs e)
        {
            if (_tunnelManager.SocksPort <= 0)
            {
                System.Windows.MessageBox.Show("Please connect BeeVPN first so the local SOCKS proxy is active.", "BeeVPN", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool ok = SplitTunnelManager.LaunchTelegram(_tunnelManager.SocksPort);
            if (ok)
            {
                AppendLog("ROUTING", $"Telegram proxy link sent (127.0.0.1:{_tunnelManager.SocksPort}). Click Enable in Telegram.");
            }
            else
            {
                System.Windows.MessageBox.Show($"Could not open Telegram URI. You can manually enter SOCKS5 proxy in Telegram: 127.0.0.1 port {_tunnelManager.SocksPort}", "BeeVPN", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void BtnLaunchChrome_Click(object sender, RoutedEventArgs e)
        {
            if (_tunnelManager.SocksPort <= 0)
            {
                System.Windows.MessageBox.Show("Please connect BeeVPN first so the local proxy is active.", "BeeVPN", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool ok = SplitTunnelManager.LaunchChrome(_tunnelManager.SocksPort);
            if (ok)
            {
                AppendLog("ROUTING", $"Google Chrome launched with isolated tunnel profile (SOCKS5 127.0.0.1:{_tunnelManager.SocksPort}).");
            }
            else
            {
                System.Windows.MessageBox.Show("Google Chrome was not found at default installation paths.", "BeeVPN", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnLaunchEdge_Click(object sender, RoutedEventArgs e)
        {
            if (_tunnelManager.SocksPort <= 0)
            {
                System.Windows.MessageBox.Show("Please connect BeeVPN first so the local proxy is active.", "BeeVPN", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool ok = SplitTunnelManager.LaunchEdge(_tunnelManager.SocksPort);
            if (ok)
            {
                AppendLog("ROUTING", $"Microsoft Edge launched with isolated tunnel profile (SOCKS5 127.0.0.1:{_tunnelManager.SocksPort}).");
            }
            else
            {
                System.Windows.MessageBox.Show("Microsoft Edge was not found at default paths.", "BeeVPN", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnLaunchBrave_Click(object sender, RoutedEventArgs e)
        {
            if (_tunnelManager.SocksPort <= 0)
            {
                System.Windows.MessageBox.Show("Please connect BeeVPN first so the local proxy is active.", "BeeVPN", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool ok = SplitTunnelManager.LaunchBrave(_tunnelManager.SocksPort);
            if (ok)
            {
                AppendLog("ROUTING", $"Brave Browser launched with isolated tunnel profile (SOCKS5 127.0.0.1:{_tunnelManager.SocksPort}).");
            }
            else
            {
                System.Windows.MessageBox.Show("Brave Browser was not found at default paths.", "BeeVPN", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnBrowseCustomApp_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Add Application (.exe) to the BeeVPN app list",
                Filter = "Executables (*.exe)|*.exe|All Files (*.*)|*.*"
            };

            if (dlg.ShowDialog() == true)
            {
                string path = dlg.FileName;
                var existing = _allSplitApps.FirstOrDefault(a =>
                    string.Equals(a.ExePath, path, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    existing.IsSelected = true;
                }
                else
                {
                    _allSplitApps.Add(new AppPickerEntry
                    {
                        Name = Path.GetFileNameWithoutExtension(path),
                        ExePath = path,
                        IsSelected = true
                    });
                }
                lstSplitApps.ItemsSource = null;
                ApplyAppFilter();
                AppendLog("ROUTING", $"Added {Path.GetFileName(path)} to the split-tunnel app list.");
            }
        }

        private void BtnCopySocks_Click(object sender, RoutedEventArgs e)
        {
            if (_tunnelManager.SocksPort > 0)
            {
                System.Windows.Clipboard.SetText($"127.0.0.1:{_tunnelManager.SocksPort}");
                AppendLog("UI", $"Copied SOCKS5 endpoint (127.0.0.1:{_tunnelManager.SocksPort}) to clipboard.");
            }
            else
            {
                System.Windows.MessageBox.Show("Connect to Psiphon to obtain an active local SOCKS5 proxy port.", "BeeVPN", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        #endregion

        private void BtnCopyLogs_Click(object sender, RoutedEventArgs e)
        {
            var text = new TextRange(txtLogs.Document.ContentStart, txtLogs.Document.ContentEnd).Text;
            System.Windows.Clipboard.SetText(text);
            AppendLog("UI", "Logs copied to clipboard.");
        }

        private void BtnClearLogs_Click(object sender, RoutedEventArgs e)
        {
            _logEntries.Clear();
            txtLogs.Document.Blocks.Clear();
            AppendLog("SYS", "Logs cleared.");
        }

        private void LogFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RenderLogs();
        }

        private void AppendLog(string tag, string msg)
        {
            string time = DateTime.Now.ToString("HH:mm:ss");
            string line = $"[{time}] {tag,-7} {msg}";
            _logEntries.Add((tag, msg, line));
            while (_logEntries.Count > 1000) _logEntries.RemoveAt(0);

            try
            {
                string logFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BeeVPN", "beevpn.log");
                File.AppendAllText(logFile, line + Environment.NewLine);
            }
            catch {}

            string filter = (logFilter?.SelectedItem as ComboBoxItem)?.Content as string ?? "All";
            if (txtLogs != null && LogPassesFilter(tag, filter))
            {
                txtLogs.Document.Blocks.Add(CreateLogParagraph(tag, line));
                while (txtLogs.Document.Blocks.Count > 1000)
                    txtLogs.Document.Blocks.Remove(txtLogs.Document.Blocks.FirstBlock);
                txtLogs.ScrollToEnd();
            }
        }

        private void RenderLogs()
        {
            if (txtLogs == null) return;

            string filter = (logFilter?.SelectedItem as ComboBoxItem)?.Content as string ?? "All";
            var document = txtLogs.Document;
            document.Blocks.Clear();

            foreach (var entry in _logEntries)
            {
                if (LogPassesFilter(entry.Tag, filter))
                    document.Blocks.Add(CreateLogParagraph(entry.Tag, entry.Line));
            }
            txtLogs.ScrollToEnd();
        }

        private static Paragraph CreateLogParagraph(string tag, string line)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 1) };
            paragraph.Inlines.Add(new Run(line) { Foreground = LogBrushForTag(tag) });
            return paragraph;
        }

        private static bool LogPassesFilter(string tag, string filter)
        {
            string t = (tag ?? "").ToUpperInvariant();
            return filter switch
            {
                "Warn" => t == "WARN",
                "Error" => t == "ERROR",
                "Info" => t != "WARN" && t != "ERROR",
                _ => true
            };
        }

        private static SolidColorBrush LogBrushForTag(string tag)
        {
            string t = (tag ?? "").ToUpperInvariant();
            if (t == "ACTIVE" || t == "STATUS")
                return new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76));
            if (t == "WARN" || t == "ERROR")
                return new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x52, 0x52));
            return new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xB0, 0xB0, 0xB0));
        }

        private void UpdateUiState()
        {
            comboMode.IsEnabled = !_isConnected && !_isConnecting;
            UpdateOptionAvailability();

            if (_isConnected)
            {
                bool dnsOnly = _selectedMode != 0;
                borderStatusBadge.Background = new SolidColorBrush(dnsOnly
                    ? System.Windows.Media.Color.FromRgb(0x2E, 0x25, 0x0E)
                    : System.Windows.Media.Color.FromRgb(0x0E, 0x2E, 0x1A));
                borderStatusBadge.BorderBrush = new SolidColorBrush(dnsOnly
                    ? System.Windows.Media.Color.FromRgb(0x5A, 0x48, 0x1A)
                    : System.Windows.Media.Color.FromRgb(0x1B, 0x5E, 0x36));
                tvStatusBadge.Text = dnsOnly ? "●  DNS ONLY" : "●  CONNECTED";
                tvStatusBadge.Foreground = new SolidColorBrush(dnsOnly
                    ? System.Windows.Media.Color.FromRgb(0xFF, 0xB8, 0x00)
                    : System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76));

                tvConnectionState.Text = dnsOnly ? "DNS-ONLY MODE (NOT A VPN)" : "PSIPHON ACTIVE";
                tvConnectionState.Foreground = new SolidColorBrush(dnsOnly
                    ? System.Windows.Media.Color.FromRgb(0xFF, 0xB8, 0x00)
                    : System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76));

                bool fullTunnelActive = _selectedMode == 0 && _wintunTunnel.IsActive;

                tvHint.Text = _selectedMode == 0
                    ? (fullTunnelActive
                        ? "All device traffic is encrypted and routed through the tunnel"
                        : _isSplitTunnel ? "Split tunnel active: selected apps routed" : "Traffic is encrypted and securely routed")
                    : "DNS only (1.1.1.1) - your IP address and traffic are NOT hidden";
                tvLatency.Text = _measuredLatency > 0 ? $"● {_measuredLatency} ms" : "○ Measuring";
                tvLatency.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76));

                UpdatePowerButton(true, false);

                // Update System Tray
                string connectedLabel = _selectedMode == 0
                    ? (fullTunnelActive ? "Connected (Full Tunnel)" : "Connected (Psiphon)")
                    : "DNS Only (traffic direct)";
                _notifyIcon.Text = $"BeeVPN: {connectedLabel}";
                _menuItemToggleConnect.Text = "Disconnect";
                _menuItemStatus.Text = $"Status: {connectedLabel}";
            }
            else if (_isConnecting)
            {
                borderStatusBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2E, 0x25, 0x0E));
                borderStatusBadge.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x5A, 0x48, 0x1A));
                tvStatusBadge.Text = "⏳  CONNECTING...";
                tvStatusBadge.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xB8, 0x00));

                tvConnectionState.Text = _selectedMode == 0 ? "SECURING TUNNEL..." : "CONFIGURING DNS...";
                tvConnectionState.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xB8, 0x00));

                tvHint.Text = _selectedMode == 0 ? "Negotiating handshake with server fleet..." : "Applying Cloudflare 1.1.1.1 DNS resolvers...";
                tvLatency.Text = "○ Probing";
                tvLatency.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xB8, 0x00));

                UpdatePowerButton(false, true);

                // Update System Tray
                _notifyIcon.Text = "BeeVPN: Connecting...";
                _menuItemToggleConnect.Text = "Cancel";
                _menuItemStatus.Text = "Status: Connecting...";
            }
            else
            {
                borderStatusBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x26, 0x15, 0x15));
                borderStatusBadge.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4A, 0x1E, 0x1E));
                tvStatusBadge.Text = "○  DISCONNECTED";
                tvStatusBadge.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x52, 0x52));

                tvConnectionState.Text = "DISCONNECTED";
                tvConnectionState.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x77, 0x77, 0x77));

                tvHint.Text = "Select network mode and click Connect";
                tvLatency.Text = "○ Idle";
                tvLatency.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x66, 0x66, 0x66));

                tvDuration.Text = "00:00:00";
                tvDownload.Text = "0.0 MB";
                tvUpload.Text = "0.0 MB";

                UpdatePowerButton(false, false);

                // Update System Tray
                _notifyIcon.Text = "BeeVPN - Disconnected";
                _menuItemToggleConnect.Text = "Connect";
                _menuItemStatus.Text = "Status: Disconnected";
            }
            UpdateProtectionScope();
        }

        private void UpdateProtectionScope()
        {
            if (tvProtectionScope == null) return;
            if (!_isConnected && !_isConnecting)
            {
                tvProtectionScope.Text = "Select a network mode and connect";
                return;
            }
            if (_selectedMode != 0)
            {
                tvProtectionScope.Text = "DNS only - your IP traffic is NOT tunneled";
                return;
            }
            if (_fullTunnel && _wintunTunnel.IsActive)
            {
                tvProtectionScope.Text = "Full-device tunnel - all apps routed";
                return;
            }
            if (_fullTunnelFallback)
            {
                tvProtectionScope.Text = "System proxy fallback - apps that ignore proxies bypass BeeVPN";
                return;
            }
            tvProtectionScope.Text = _isSplitTunnel
                ? $"Split tunnel - {SplitTunnelManager.Settings.SelectedApps.Count} selected app(s), launched via proxy"
                : "System proxy - apps honouring Windows proxy settings";
        }

        private void BtnCopyInfo_Click(object sender, RoutedEventArgs e)
        {
            var sb = new StringBuilder();
            sb.AppendLine("BeeVPN connection summary");
            sb.AppendLine($"Mode: {(_selectedMode == 0 ? "Psiphon" : "DNS only")}");
            string region = GetSelectedRegion();
            sb.AppendLine($"Region: {(string.IsNullOrEmpty(region) ? "Auto (fastest)" : region)}");
            sb.AppendLine($"Profile: {(IsFastProfileSelected() ? "Fast (OSSH+TLS)" : "Compatible")}");
            sb.AppendLine($"State: {tvConnectionState.Text}");
            sb.AppendLine($"Duration: {tvDuration.Text}");
            sb.AppendLine($"Download: {tvDownload.Text} ({tvDownloadSpeed.Text})");
            sb.AppendLine($"Upload: {tvUpload.Text} ({tvUploadSpeed.Text})");
            sb.AppendLine($"Latency: {tvLatency.Text}");
            sb.AppendLine($"Routing: {tvProtectionScope.Text}");

            try
            {
                System.Windows.Clipboard.SetText(sb.ToString());
                AppendLog("UI", "Connection summary copied to clipboard.");
            }
            catch
            {
                System.Windows.MessageBox.Show("Could not access the clipboard.", "BeeVPN", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void UpdatePowerButton(bool connected, bool connecting)
        {
            var template = btnToggleVpn.Template;
            if (template == null) return;

            var btnBody = template.FindName("btnBody", btnToggleVpn) as System.Windows.Shapes.Ellipse;
            var glowRing = template.FindName("glowRing", btnToggleVpn) as System.Windows.Shapes.Ellipse;
            var btnText = template.FindName("btnText", btnToggleVpn) as TextBlock;
            var btnIcon = template.FindName("btnIcon", btnToggleVpn) as TextBlock;

            if (btnBody == null || btnText == null || btnIcon == null) return;

            if (connected)
            {
                btnText.Text = "DISCONNECT";
                btnIcon.Text = "🛡️";

                btnBody.Fill = new LinearGradientBrush(
                    System.Windows.Media.Color.FromRgb(0x00, 0xC8, 0x53),
                    System.Windows.Media.Color.FromRgb(0x00, 0x96, 0x24),
                    new System.Windows.Point(0, 0),
                    new System.Windows.Point(1, 1)
                );

                btnBody.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76),
                    Opacity = 0.5,
                    BlurRadius = 18,
                    ShadowDepth = 2
                };

                if (glowRing != null)
                {
                    StopConnectingGlow(glowRing);
                    glowRing.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x0A, 0x21, 0x14));
                    glowRing.Stroke = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x13, 0x48, 0x2B));
                }
            }
            else if (connecting)
            {
                btnText.Text = "CANCEL";
                btnIcon.Text = "⏳";

                btnBody.Fill = new LinearGradientBrush(
                    System.Windows.Media.Color.FromRgb(0xFF, 0xB8, 0x00),
                    System.Windows.Media.Color.FromRgb(0xCC, 0x85, 0x00),
                    new System.Windows.Point(0, 0),
                    new System.Windows.Point(1, 1)
                );

                btnBody.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = System.Windows.Media.Color.FromRgb(0xFF, 0xB8, 0x00),
                    Opacity = 0.5,
                    BlurRadius = 18,
                    ShadowDepth = 2
                };

                if (glowRing != null)
                {
                    var pulse = new DoubleAnimation
                    {
                        From = 0.3,
                        To = 1.0,
                        Duration = TimeSpan.FromSeconds(1.1),
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever
                    };
                    glowRing.BeginAnimation(UIElement.OpacityProperty, pulse);
                    glowRing.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x21, 0x1B, 0x05));
                    glowRing.Stroke = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4A, 0x3B, 0x0B));
                }
            }
            else
            {
                btnText.Text = "CONNECT";
                btnIcon.Text = "⚡";

                btnBody.Fill = new LinearGradientBrush(
                    System.Windows.Media.Color.FromRgb(0xFF, 0xA7, 0x00),
                    System.Windows.Media.Color.FromRgb(0xE6, 0x7E, 0x00),
                    new System.Windows.Point(0, 0),
                    new System.Windows.Point(1, 1)
                );

                btnBody.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = System.Windows.Media.Color.FromRgb(0xFF, 0xA7, 0x00),
                    Opacity = 0.4,
                    BlurRadius = 16,
                    ShadowDepth = 2
                };

                if (glowRing != null)
                {
                    StopConnectingGlow(glowRing);
                    glowRing.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1A, 0x15, 0x05));
                    glowRing.Stroke = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x33, 0x27, 0x0A));
                }
            }
        }

        private static void StopConnectingGlow(System.Windows.Shapes.Ellipse glowRing)
        {
            glowRing.BeginAnimation(UIElement.OpacityProperty, null);
            glowRing.Opacity = 1.0;
        }

        private void ResetLatencySparkline()
        {
            _latencySamples.Clear();
            if (latencySparkline != null) latencySparkline.Points.Clear();
        }

        private void UpdateLatencySparkline(int currentMs)
        {
            if (latencySparkline == null) return;

            var points = new System.Windows.Media.PointCollection();
            int[] samples = _latencySamples.ToArray();
            if (samples.Length > 0)
            {
                int min = samples.Min();
                int max = samples.Max();
                double span = Math.Max(1, max - min);
                double step = samples.Length > 1 ? 90.0 / (samples.Length - 1) : 0.0;
                for (int i = 0; i < samples.Length; i++)
                {
                    double x = samples.Length > 1 ? i * step : 45.0;
                    double y = 24.0 - ((samples[i] - min) / span) * 22.0 - 1.0;
                    points.Add(new System.Windows.Point(x, y));
                }
            }
            latencySparkline.Points = points;

            int latency = currentMs > 0 ? currentMs : _measuredLatency;
            latencySparkline.Stroke = latency > 0 && latency < 90
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76))
                : latency > 0 && latency < 190
                    ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xB8, 0x00))
                    : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x52, 0x52));
        }
    }
}
