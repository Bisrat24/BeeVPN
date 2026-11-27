using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Win32;

namespace BeeVPN
{
    public class SelectedApp
    {
        public string Name { get; set; } = "";
        public string ExePath { get; set; } = "";
    }

    public class AppPickerEntry
    {
        public string Name { get; set; } = "";
        public string ExePath { get; set; } = "";
        public bool IsSelected { get; set; }
    }

    public class AppSettings
    {
        public bool IsSplitTunnel { get; set; } = false;
        public bool FullTunnel { get; set; } = false;
        public string EgressRegion { get; set; } = "";
        public bool FastProtocols { get; set; } = true;
        public bool AutoLaunchSelected { get; set; } = false;
        public List<SelectedApp> SelectedApps { get; set; } = new List<SelectedApp>();
    }

    public static class SplitTunnelManager
    {
        private static readonly string SettingsFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BeeVPN",
            "settings.json"
        );

        public static AppSettings Settings { get; private set; } = LoadSettings();

        public static AppSettings LoadSettings()
        {
            try
            {
                if (File.Exists(SettingsFile))
                {
                    string json = File.ReadAllText(SettingsFile);
                    var s = JsonSerializer.Deserialize<AppSettings>(json);
                    if (s != null)
                    {
                        s.SelectedApps ??= new List<SelectedApp>();
                        // Mutual exclusivity: FullTunnel (Wintun) vs IsSplitTunnel (App routing).
                        // Clean up legacy configurations where both flags were accidentally enabled.
                        if (s.FullTunnel && s.IsSplitTunnel)
                        {
                            s.FullTunnel = false;
                        }
                        return s;
                    }
                }
            }
            catch {}
            return new AppSettings();
        }

        public static void SaveSettings(bool isSplitTunnel)
        {
            Settings.IsSplitTunnel = isSplitTunnel;
            SaveSettings();
        }

        public static void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
                File.WriteAllText(SettingsFile, JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch {}
        }

        /// <summary>
        /// Builds the picker list from registry uninstall entries plus a few known
        /// executable locations. Store apps and portable exes are not listed; use
        /// "Browse" for those.
        /// </summary>
        public static List<AppPickerEntry> DiscoverInstalledApps()
        {
            var map = new Dictionary<string, AppPickerEntry>(StringComparer.OrdinalIgnoreCase);

            void Add(string name, string exe)
            {
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(exe)) return;
                exe = exe.Trim().Trim('"');
                if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(exe))
                {
                    string fileName = Path.GetFileName(exe).ToLowerInvariant();
                    if (fileName.StartsWith("unins") || fileName.StartsWith("uninstall") ||
                        fileName.StartsWith("setup") || fileName.StartsWith("installer") ||
                        fileName.Contains("crashpad") || fileName.Contains("helper") ||
                        fileName.Contains("update"))
                    {
                        return;
                    }

                    if (!map.ContainsKey(exe))
                        map[exe] = new AppPickerEntry { Name = name.Trim(), ExePath = exe };
                }
            }

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            // Known apps (covers browsers even when uninstall registry entries are sparse).
            Add("Google Chrome", Path.Combine(pf, @"Google\Chrome\Application\chrome.exe"));
            Add("Google Chrome", Path.Combine(pf86, @"Google\Chrome\Application\chrome.exe"));
            Add("Google Chrome", Path.Combine(local, @"Google\Chrome\Application\chrome.exe"));
            Add("Microsoft Edge", Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe"));
            Add("Microsoft Edge", Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe"));
            Add("Brave Browser", Path.Combine(pf, @"BraveSoftware\Brave-Browser\Application\brave.exe"));
            Add("Brave Browser", Path.Combine(local, @"BraveSoftware\Brave-Browser\Application\brave.exe"));
            Add("Telegram Desktop", Path.Combine(local, @"Telegram Desktop\Telegram.exe"));
            Add("Discord", Path.Combine(local, @"Discord\app-1.0.9160\Discord.exe"));
            Add("Visual Studio Code", Path.Combine(local, @"Programs\Microsoft VS Code\Code.exe"));
            Add("Spotify", Path.Combine(local, @"Spotify\Spotify.exe"));

            // Scan Start Menu shortcuts for user-installed applications that omit registry InstallLocations.
            string[] startMenuDirs =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs")
            };
            try
            {
                Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
                dynamic? wsh = shellType != null ? Activator.CreateInstance(shellType) : null;
                if (wsh != null)
                {
                    foreach (var dir in startMenuDirs)
                    {
                        if (!Directory.Exists(dir)) continue;
                        try
                        {
                            foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                            {
                                try
                                {
                                    dynamic sc = wsh.CreateShortcut(lnk);
                                    string target = sc.TargetPath as string ?? "";
                                    if (!string.IsNullOrWhiteSpace(target) &&
                                        target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                                        File.Exists(target))
                                    {
                                        string shortcutName = Path.GetFileNameWithoutExtension(lnk);
                                        Add(shortcutName, target);
                                    }
                                }
                                catch {}
                            }
                        }
                        catch {}
                    }
                }
            }
            catch {}

            string[] hives =
            {
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
                @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };
            foreach (var hive in hives)
            {
                foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
                {
                    try
                    {
                        using var key = root.OpenSubKey(hive);
                        if (key == null) continue;
                        foreach (string subName in key.GetSubKeyNames())
                        {
                            try
                            {
                                using var sub = key.OpenSubKey(subName);
                                if (sub == null) continue;
                                string name = sub.GetValue("DisplayName") as string ?? "";
                                if (string.IsNullOrWhiteSpace(name)) continue;

                                string icon = sub.GetValue("DisplayIcon") as string ?? "";
                                if (!string.IsNullOrWhiteSpace(icon))
                                {
                                    Add(name, icon.Split(',')[0]);
                                    continue;
                                }

                                string install = sub.GetValue("InstallLocation") as string ?? "";
                                if (!string.IsNullOrWhiteSpace(install) && Directory.Exists(install))
                                {
                                    var exe = Directory.GetFiles(install, "*.exe", SearchOption.TopDirectoryOnly)
                                        .OrderByDescending(f => new FileInfo(f).Length)
                                        .FirstOrDefault();
                                    if (exe != null) Add(name, exe);
                                }
                            }
                            catch {}
                        }
                    }
                    catch {}
                }
            }

            // Keep previously selected apps visible even if they vanished from the list.
            foreach (var saved in Settings.SelectedApps)
                Add(saved.Name, saved.ExePath);

            var apps = map.Values
                .Where(a => !a.ExePath.Contains(@"\BeeVPN\", StringComparison.OrdinalIgnoreCase))
                .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var selected = new HashSet<string>(Settings.SelectedApps.Select(s => s.ExePath),
                StringComparer.OrdinalIgnoreCase);
            foreach (var app in apps) app.IsSelected = selected.Contains(app.ExePath);
            return apps;
        }

        public static int LaunchSelectedApps(int socksPort, int httpPort)
        {
            int launched = 0;
            foreach (var app in Settings.SelectedApps)
            {
                if (!File.Exists(app.ExePath)) continue;
                string processName = Path.GetFileNameWithoutExtension(app.ExePath);
                if (processName.Length == 0) continue;

                string file = Path.GetFileName(app.ExePath);
                bool isChromium = file.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase) ||
                                  file.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase) ||
                                  file.Equals("brave.exe", StringComparison.OrdinalIgnoreCase);

                // For non-Chromium apps, avoid duplicate process instances.
                // Chromium browsers run with isolated --user-data-dir profiles and coexist safely.
                if (!isChromium)
                {
                    try
                    {
                        if (Process.GetProcessesByName(processName).Length > 0) continue; // already running
                    }
                    catch {}
                }

                if (file.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase))
                    launched += LaunchChromiumApp(new[] { app.ExePath }, "BeeVPN_Chrome", socksPort) ? 1 : 0;
                else if (file.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase))
                    launched += LaunchChromiumApp(new[] { app.ExePath }, "BeeVPN_Edge", socksPort) ? 1 : 0;
                else if (file.Equals("brave.exe", StringComparison.OrdinalIgnoreCase))
                    launched += LaunchChromiumApp(new[] { app.ExePath }, "BeeVPN_Brave", socksPort) ? 1 : 0;
                else
                    launched += LaunchCustomApp(app.ExePath, socksPort, httpPort) ? 1 : 0;
            }
            return launched;
        }

        public static bool LaunchChrome(int socksPort)
        {
            string[] paths = {
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe")
            };
            return LaunchChromiumApp(paths, "BeeVPN_Chrome", socksPort);
        }

        public static bool LaunchEdge(int socksPort)
        {
            string[] paths = {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe"
            };
            return LaunchChromiumApp(paths, "BeeVPN_Edge", socksPort);
        }

        public static bool LaunchBrave(int socksPort)
        {
            string[] paths = {
                @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"BraveSoftware\Brave-Browser\Application\brave.exe")
            };
            return LaunchChromiumApp(paths, "BeeVPN_Brave", socksPort);
        }

        public static bool LaunchTelegram(int socksPort)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = $"tg://socks?server=127.0.0.1&port={socksPort}",
                    UseShellExecute = true
                };
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool LaunchCustomApp(string exePath, int socksPort, int httpPort)
        {
            try
            {
                if (!File.Exists(exePath)) return false;

                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = false
                };

                psi.EnvironmentVariables["ALL_PROXY"] = $"socks5://127.0.0.1:{socksPort}";
                psi.EnvironmentVariables["HTTP_PROXY"] = $"http://127.0.0.1:{httpPort}";
                psi.EnvironmentVariables["HTTPS_PROXY"] = $"http://127.0.0.1:{httpPort}";
                psi.EnvironmentVariables["NO_PROXY"] = "localhost,127.0.0.1";

                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool LaunchChromiumApp(string[] paths, string profileName, int socksPort)
        {
            foreach (var p in paths)
            {
                if (File.Exists(p))
                {
                    try
                    {
                        string profileDir = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "BeeVPN",
                            "Profiles",
                            profileName
                        );
                        Directory.CreateDirectory(profileDir);

                        var psi = new ProcessStartInfo
                        {
                            FileName = p,
                            Arguments = $"--proxy-server=\"socks5://127.0.0.1:{socksPort}\" --host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE 127.0.0.1\" --user-data-dir=\"{profileDir}\" --no-first-run",
                            UseShellExecute = true
                        };
                        Process.Start(psi);
                        return true;
                    }
                    catch {}
                }
            }
            return false;
        }
    }
}
