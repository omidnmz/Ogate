using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ogate
{
    /// <summary>Owns the tray icon, the corner badge, the main window, the timers and the rules.</summary>
    internal sealed class Controller : ApplicationContext
    {
        public readonly Settings Settings = Settings.Load();
        public readonly ConnectionScanner Scanner = new ConnectionScanner();
        public bool FirewallOn { get; private set; } = true;
        public bool AutostartOn { get; private set; }
        /// <summary>A VPN adapter is connected, or a local proxy (xray, v2ray…) is carrying traffic.</summary>
        public bool VpnUp => _net.VpnUp || _apps.Any(a => a.IsProxyServer);

        private readonly NotifyIcon _tray;
        private readonly Badge _badge;
        private readonly ContextMenuStrip _menu;
        private readonly ToolStripMenuItem _miBadge, _miAutostart;
        private MainForm _main;
        private readonly Timer _scanTimer, _netTimer, _refreshTimer, _adapterTimer;
        private NetState _net = new NetState { Online = false };
        private bool _netChecking;
        private List<AppInfo> _apps = new List<AppInfo>();
        private readonly Dictionary<Color, Icon> _iconCache = new Dictionary<Color, Icon>();
        private readonly Control _ui = new Control();

        private static readonly Color Green = Color.FromArgb(46, 204, 113), Blue = Color.FromArgb(52, 152, 219), Red = Color.FromArgb(231, 76, 60), Orange = Color.FromArgb(243, 156, 18), Gray = Color.Gray;

        public Controller(bool startHidden)
        {
            _ui.CreateControl();

            _menu = new ContextMenuStrip();
            _menu.Items.Add("Open Ogate", null, (s, e) => ShowMain());
            _miBadge = new ToolStripMenuItem("Show corner badge", null, (s, e) => ToggleBadge()) { Checked = Settings.ShowBadge };
            _menu.Items.Add(_miBadge);
            _miAutostart = new ToolStripMenuItem("Start with Windows", null, (s, e) => { if (!ToggleAutostart(out var err)) MessageBox.Show("Could not change the startup task:\n" + err, "Ogate"); });
            _menu.Items.Add(_miAutostart);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add("Remove ALL Ogate rules (emergency reset)", null, (s, e) =>
            {
                if (MessageBox.Show("Remove every firewall rule Ogate created? All apps will be able to use the network again.", "Ogate", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    MessageBox.Show($"Removed {ResetAll()} firewall rule(s).", "Ogate");
            });
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add("Exit (rules stay active)", null, (s, e) => Exit());
            _menu.Opening += (s, e) => _miAutostart.Checked = AutostartOn = Autostart.IsEnabled();
            AutostartOn = Autostart.IsEnabled();

            _tray = new NotifyIcon { Icon = IconFor(Gray), Text = "Ogate", Visible = true, ContextMenuStrip = _menu };
            _tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowMain(); };

            _badge = new Badge(_menu);
            _badge.Activated2 += (s, e) => ShowMain();
            _badge.Moved += (s, e) => { Settings.BadgeX = _badge.Left; Settings.BadgeY = _badge.Top; Settings.Save(); };
            if (Settings.BadgeX >= 0) { _badge.Location = new Point(Settings.BadgeX, Settings.BadgeY); _badge.EnsureOnScreen(); }
            else _badge.PlaceDefault();
            if (Settings.ShowBadge) _badge.Show();

            _scanTimer = new Timer { Interval = 2000 };
            _scanTimer.Tick += (s, e) => ScanNow();
            _netTimer = new Timer { Interval = 5000 };
            _netTimer.Tick += (s, e) => CheckNet();
            _refreshTimer = new Timer { Interval = 15 * 60 * 1000 };
            _refreshTimer.Tick += (s, e) => ReapplyAll(onlyDomains: true);

            _adapterTimer = new Timer { Interval = 3000 };
            _adapterTimer.Tick += (s, e) => { _adapterTimer.Stop(); ReapplyAll(onlyDomains: true); CheckNet(); };
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (s, e) =>
                _ui.BeginInvoke((Action)(() => { _adapterTimer.Stop(); _adapterTimer.Start(); }));

            FirewallOn = Firewall.IsFirewallOn();
            try
            {
                if (Firewall.RemoveLegacy() > 0) { Settings.Save(); }   // rules from the old "NetGate" name are re-created below under the new name
                var old = new System.Diagnostics.ProcessStartInfo("schtasks.exe", "/Delete /F /TN \"NetGate\"") { CreateNoWindow = true, UseShellExecute = false };
                System.Diagnostics.Process.Start(old)?.WaitForExit(5000);
            }
            catch { }
            ReapplyAll(onlyDomains: false);

            ScanNow();
            CheckNet();
            _scanTimer.Start(); _netTimer.Start(); _refreshTimer.Start();

            if (!startHidden) ShowMain();
        }

        // ------------------------------------------------------------------ periodic work

        private void ScanNow()
        {
            try { _apps = Scanner.Scan(); } catch { return; }
            UpdateIndicators();
            if (_main != null && !_main.IsDisposed) _main.ShowData(_apps, _net);
        }

        private async void CheckNet()
        {
            if (_netChecking) return;
            _netChecking = true;
            try
            {
                var probes = Settings.Probes.ToList();
                var st = await Task.Run(() => NetStatus.CheckAsync(probes));
                var vpnUp = await Task.Run(() => Adapters.All().Where(a => a.Up && Adapters.IsVpn(a, Settings)).Select(a => a.Name).ToList());
                st.ViaVpn = vpnUp.Contains(st.Via, StringComparer.OrdinalIgnoreCase);
                st.VpnUp = vpnUp.Count > 0;
                _net = st;
                FirewallOn = Firewall.IsFirewallOn();
                UpdateIndicators();
            }
            catch { }
            finally { _netChecking = false; }
        }

        private void UpdateIndicators()
        {
            int talking = _apps.Count(a => a.Online && !a.IsProxyServer);
            double down = _apps.Sum(a => a.RateIn), up = _apps.Sum(a => a.RateOut);
            Color c; string text;
            if (_net.Online)
            {
                c = _net.ViaVpn ? Blue : Green;
                text = $"Online{(_net.ViaVpn ? " · VPN" : "")} · {talking} apps";
                if (down + up >= 1024) text += $" · ↓{Ogate.MainForm.Bytes((long)down)}/s ↑{Ogate.MainForm.Bytes((long)up)}/s";
            }
            else
            {
                c = Red;
                text = "Offline";
            }
            int locked = Settings.Rules.Count(r => r.Enabled && r.VpnOnly && r.Mode != RuleMode.Block);
            var proxy = _apps.FirstOrDefault(a => a.IsProxyServer);
            if (_net.Online && proxy != null && !_net.ViaVpn) { c = Blue; text = $"Online · via {proxy.Name.Split(new[] { "  —  " }, StringSplitOptions.None)[0]} · {talking} apps"; }
            if (locked > 0 && !VpnUp)
            {
                c = Orange;
                text = $"VPN OFF · {locked} VPN-only app(s) cut off" + (_net.Online ? " · others online" : "");
            }
            if (!FirewallOn) text += " · firewall OFF";
            _badge.SetState(text, c);
            _tray.Icon = IconFor(c);
            var tip = $"Ogate — {(_net.Online ? "online" : "offline")}{(_net.Via != "" ? " via " + _net.Via : "")}, {talking} apps on the internet";
            _tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        }

        private Icon IconFor(Color c)
        {
            if (!_iconCache.TryGetValue(c, out var i)) _iconCache[c] = i = Icons.Make(c);
            return i;
        }

        // ------------------------------------------------------------------ rules

        /// <summary>Writes (or removes, when rule is null) the rule of one app. Returns a message for the user.</summary>
        public (string text, string kind) SetRule(string path, AppRule rule)
        {
            (string, string) result = ("قانون اعمال شد.", null);
            try
            {
                var old = Settings.Find(path);
                if (old != null) Settings.Rules.Remove(old);
                if (rule == null) { Firewall.Remove(path); result = ("قانون حذف شد؛ برنامه آزاد است.", null); }
                else
                {
                    Firewall.Apply(rule, Adapters.NonVpnNames(Settings));
                    Settings.Rules.Add(rule);
                    if (!string.IsNullOrEmpty(rule.LastError)) result = ("قانون اعمال شد، با هشدار:\n" + rule.LastError, "warn");
                }
                Settings.Save();
                if (!FirewallOn) result = ("فایروال ویندوز برای این شبکه خاموش است؛ تا روشنش نکنید قانون اثری ندارد.", "warn");
            }
            catch (Exception ex) { result = ("تغییر قانون فایروال ممکن نشد:\n" + ex.Message, "err"); }
            ScanNow();
            return result;
        }

        private void ReapplyAll(bool onlyDomains)
        {
            var nonVpn = Adapters.NonVpnNames(Settings);
            string ifKey = string.Join("|", nonVpn);
            var rules = Settings.Rules.Where(r => r.Enabled && (!onlyDomains
                || (r.Mode == RuleMode.AllowList && r.Allowed.Any(IpUtil.LooksLikeDomain))
                || (r.VpnOnly && r.Mode != RuleMode.Block && r.LastInterfaces != ifKey))).ToList();
            if (rules.Count == 0) return;
            Task.Run(() =>
            {
                foreach (var r in rules)
                {
                    try { Firewall.Apply(r, nonVpn); } catch (Exception ex) { r.LastError = ex.Message; }
                }
            }).ContinueWith(_ => _ui.BeginInvoke((Action)(() => { Settings.Save(); ScanNow(); })));
        }

        public void SetVpnAdapters(List<string> names)
        {
            Settings.VpnAdapters = names ?? new List<string>();
            Settings.Save();
            ReapplyAll(onlyDomains: true);
            CheckNet();
        }

        public int ResetAll()
        {
            int n = Firewall.RemoveAll();
            Settings.Rules.Clear();
            Settings.Save();
            ScanNow();
            return n;
        }

        // ------------------------------------------------------------------ UI

        private void ShowMain()
        {
            if (_main == null || _main.IsDisposed) _main = new MainForm(this);
            _main.ShowData(_apps, _net);
            _main.Show();
            if (_main.WindowState == FormWindowState.Minimized) _main.WindowState = FormWindowState.Normal;
            _main.Activate();
            _main.ShowData(_apps, _net);
        }

        public void ToggleBadge()
        {
            Settings.ShowBadge = !Settings.ShowBadge;
            _miBadge.Checked = Settings.ShowBadge;
            if (Settings.ShowBadge) { _badge.EnsureOnScreen(); _badge.Show(); } else _badge.Hide();
            Settings.Save();
        }

        public bool ToggleAutostart(out string err)
        {
            bool want = !Autostart.IsEnabled();
            bool ok = Autostart.Set(want, out err);
            AutostartOn = Autostart.IsEnabled();
            return ok;
        }

        public void Exit()
        {
            _scanTimer.Stop(); _netTimer.Stop(); _refreshTimer.Stop();
            _tray.Visible = false;
            _tray.Dispose();
            _badge.Close();
            if (_main != null && !_main.IsDisposed) _main.Dispose();
            ExitThread();
        }
    }
}
