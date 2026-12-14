using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Ogate
{
    /// <summary>Main window: a WebView2 (Edge) page rendered from ui.html, fed with JSON state every scan.</summary>
    internal sealed class MainForm : Form
    {
        private readonly Controller _ctl;
        private readonly WebView2 _web;
        private bool _ready;
        private List<AppInfo> _apps = new List<AppInfo>();
        private NetState _net = new NetState();
        private readonly HashSet<string> _extra = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // apps added by hand (not connected now)
        private readonly HashSet<string> _iconsSent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        private static readonly ConcurrentDictionary<string, string> RDns = new ConcurrentDictionary<string, string>();

        private static readonly Dictionary<int, string> PortNames = new Dictionary<int, string>
        {
            {20,"ftp-data"},{21,"ftp"},{22,"ssh"},{23,"telnet"},{25,"smtp"},{53,"dns"},{80,"http"},{110,"pop3"},{123,"ntp"},{143,"imap"},
            {443,"https"},{465,"smtps"},{587,"smtp"},{853,"dns-over-tls"},{993,"imaps"},{995,"pop3s"},{1194,"openvpn"},{1701,"l2tp"},
            {1723,"pptp"},{3389,"rdp"},{3478,"stun"},{5222,"xmpp"},{5228,"google push"},{5223,"apple push"},{8080,"http-alt"},{8443,"https-alt"},
            {51820,"wireguard"},{500,"ike"},{4500,"ipsec"},{1080,"socks"},{9050,"tor"},{9001,"tor"},{3306,"mysql"},{5432,"postgres"}
        };

        public MainForm(Controller ctl)
        {
            _ctl = ctl;
            Text = "Ogate";
            Icon = Icons.Make(Color.FromArgb(46, 204, 113));
            BackColor = Color.FromArgb(15, 17, 21);
            StartPosition = FormStartPosition.CenterScreen;
            float k = DeviceDpi / 96f;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min((int)(1280 * k), wa.Width - 40), Math.Min((int)(800 * k), wa.Height - 40));
            MinimumSize = new Size((int)(860 * k), (int)(520 * k));

            _web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = BackColor };
            Controls.Add(_web);
            Init();
        }

        private async void Init()
        {
            try
            {
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                string arch = Environment.Is64BitProcess ? "win-x64" : "win-x86";
                string loaderDir = Path.Combine(exeDir, "runtimes", arch, "native");
                if (File.Exists(Path.Combine(loaderDir, "WebView2Loader.dll"))) CoreWebView2Environment.SetLoaderDllFolderPath(loaderDir);

                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Settings.Dir, "WebView2"));
                await _web.EnsureCoreWebView2Async(env);
                var s = _web.CoreWebView2.Settings;
                s.AreDevToolsEnabled = false;
                s.AreDefaultContextMenusEnabled = false;
                s.IsStatusBarEnabled = false;
                s.IsZoomControlEnabled = true;
                _web.CoreWebView2.WebMessageReceived += OnMessage;
                _web.CoreWebView2.NavigateToString(LoadHtml());
            }
            catch (Exception ex)
            {
                Controls.Remove(_web);
                var lbl = new LinkLabel
                {
                    Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.White, LinkColor = Color.DeepSkyBlue,
                    Font = new Font("Segoe UI", 11f),
                    Text = "Ogate needs Microsoft Edge WebView2 Runtime to show this window.\n\nClick here to download it, install, then open Ogate again.\n\n(" + ex.Message + ")"
                };
                lbl.LinkArea = new LinkArea(lbl.Text.IndexOf("Click here"), 10);
                lbl.LinkClicked += (o, e) => Process.Start("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
                Controls.Add(lbl);
            }
        }

        private static string LoadHtml()
        {
            using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("Ogate.ui.html"))
            using (var r = new StreamReader(st)) return r.ReadToEnd();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
            base.OnFormClosing(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) Push();
        }

        // ------------------------------------------------------------------ state → page

        public void ShowData(List<AppInfo> apps, NetState net)
        {
            _apps = apps; _net = net ?? _net;
            if (Visible) Push();
        }

        private void Post(object o)
        {
            if (!_ready || _web.CoreWebView2 == null) return;
            try { _web.CoreWebView2.PostWebMessageAsJson(Json.Serialize(o)); } catch { }
        }

        private void Push()
        {
            if (!_ready) return;
            var set = _ctl.Settings;
            var list = _apps.Where(a => a.Path != "System Idle").ToList();
            foreach (var r in set.Rules)
                if (!list.Any(a => string.Equals(a.Path, r.Path, StringComparison.OrdinalIgnoreCase)))
                    list.Add(new AppInfo { Path = r.Path, Name = Path.GetFileNameWithoutExtension(r.Path) });

            foreach (var p in _extra)
                if (!list.Any(a => string.Equals(a.Path, p, StringComparison.OrdinalIgnoreCase)))
                    list.Add(new AppInfo { Path = p, Name = Path.GetFileNameWithoutExtension(p) });

            var icons = new Dictionary<string, string>();
            foreach (var a in list)
                if (_iconsSent.Add(a.Path)) { var i = IconData(a.Path); if (i != null) icons[a.Path] = i; }

            var proxy = list.FirstOrDefault(a => a.IsProxyServer);
            var adapters = Adapters.All();
            Post(new Dictionary<string, object>
            {
                ["type"] = "state",
                ["online"] = _net.Online,
                ["via"] = _net.Via,
                ["viaVpn"] = _net.ViaVpn,
                ["vpnUp"] = _ctl.VpnUp,
                ["proxy"] = proxy == null ? null : Short(proxy.Name),
                ["firewallOn"] = _ctl.FirewallOn,
                ["autostart"] = _ctl.AutostartOn,
                ["badge"] = set.ShowBadge,
                ["showLan"] = set.ShowLan,
                ["vpnOnlyCount"] = set.Rules.Count(r => r.Enabled && r.VpnOnly && r.Mode != RuleMode.Block),
                ["icons"] = icons,
                ["adapters"] = adapters.Select(d => new Dictionary<string, object>
                {
                    ["name"] = d.Name, ["desc"] = d.Description, ["up"] = d.Up, ["auto"] = d.LooksLikeVpn, ["vpn"] = Adapters.IsVpn(d, set)
                }).ToList(),
                ["apps"] = list.Select(a => AppJson(a, set.Find(a.Path))).ToList()
            });
        }

        public static string Bytes(long b)
        {
            if (b <= 0) return "0";
            if (b < 1024) return b + " B";
            if (b < 1024 * 1024) return (b / 1024.0).ToString("0.#") + " KB";
            if (b < 1024L * 1024 * 1024) return (b / 1048576.0).ToString("0.#") + " MB";
            return (b / 1073741824.0).ToString("0.##") + " GB";
        }

        private static string Short(string name) => name.Split(new[] { "  —  " }, StringSplitOptions.None)[0];

        private Dictionary<string, object> AppJson(AppInfo a, AppRule rule)
        {
            var parts = a.Name.Split(new[] { "  —  " }, StringSplitOptions.None);
            return new Dictionary<string, object>
            {
                ["path"] = a.Path,
                ["name"] = parts[0],
                ["desc"] = parts.Length > 1 ? parts[1] : "",
                ["online"] = a.Online,
                ["inet"] = a.InternetConns,
                ["prox"] = a.ProxyConns,
                ["proxyVia"] = a.ProxyVia,
                ["isProxy"] = a.IsProxyServer,
                ["rin"] = a.RateIn, ["rout"] = a.RateOut, ["tin"] = a.TotalIn, ["tout"] = a.TotalOut,
                ["controllable"] = Firewall.CanControl(a.Path),
                ["rule"] = rule == null ? null : new Dictionary<string, object>
                {
                    ["mode"] = rule.Mode, ["allowed"] = rule.Allowed, ["allowLan"] = rule.AllowLan, ["vpnOnly"] = rule.VpnOnly, ["error"] = rule.LastError
                },
                ["conns"] = a.Conns
                    .Where(c => c.RemotePort != 0 || _ctl.Settings.ShowLan)
                    .OrderBy(c => c.ViaPid >= 0 ? 1 : c.IsInternet ? 0 : 2).ThenBy(c => c.RemoteIp?.ToString())
                    .Take(400)
                    .Select(c => new Dictionary<string, object>
                    {
                        ["proto"] = c.Proto,
                        ["ip"] = c.RemoteIp?.ToString() ?? "(UDP)",
                        ["host"] = c.RemoteIp != null && c.IsInternet ? HostName(c.RemoteIp) : "",
                        ["port"] = c.RemotePort,
                        ["svc"] = PortNames.TryGetValue(c.RemotePort, out var pn) ? pn : "",
                        ["state"] = c.State == "ESTABLISHED" ? "" : c.State,
                        ["bin"] = c.BytesIn, ["bout"] = c.BytesOut,
                        ["scope"] = c.ViaPid >= 0 ? "proxy" : c.IsInternet ? "inet" : "lan",
                        ["via"] = c.ProxyName
                    }).ToList()
            };
        }

        private static string IconData(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (var ico = Icon.ExtractAssociatedIcon(path))
                using (var bmp = new Bitmap(ico.ToBitmap(), 32, 32))
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
                }
            }
            catch { return null; }
        }

        private static string HostName(IPAddress ip)
        {
            var key = ip.ToString();
            if (RDns.TryGetValue(key, out var name)) return name;
            RDns[key] = "";
            Task.Run(async () =>
            {
                try
                {
                    var t = Dns.GetHostEntryAsync(ip);
                    if (await Task.WhenAny(t, Task.Delay(4000)) == t && t.Result.HostName != key) RDns[key] = t.Result.HostName;
                }
                catch { }
            });
            return "";
        }

        // ------------------------------------------------------------------ page → actions

        private void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            Dictionary<string, object> m;
            try { m = Json.Deserialize<Dictionary<string, object>>(e.WebMessageAsJson); } catch { return; }
            string cmd = m.TryGetValue("cmd", out var c) ? c as string : null;
            try
            {
                switch (cmd)
                {
                    case "ready": _ready = true; _iconsSent.Clear(); Push(); break;
                    case "setRule": SetRule(m); break;
                    case "showLan": _ctl.Settings.ShowLan = m["on"] is bool b && b; _ctl.Settings.Save(); Push(); break;
                    case "whois": Process.Start("https://bgp.he.net/ip/" + IPAddress.Parse((string)m["ip"])); break;
                    case "adapters": break;
                    case "setAdapters":
                        _ctl.SetVpnAdapters(((System.Collections.IEnumerable)m["names"]).Cast<object>().Select(o => o.ToString()).ToList());
                        Post(new { type = "toast", text = "کارت‌های VPN ذخیره شد و قوانین به‌روز شدند." });
                        break;
                    case "autostart":
                        if (!_ctl.ToggleAutostart(out var err)) Post(new { type = "toast", text = "تغییر اجرای خودکار ممکن نشد: " + err, kind = "err" });
                        Push(); break;
                    case "badge": _ctl.ToggleBadge(); Push(); break;
                    case "wf": Process.Start("wf.msc"); break;
                    case "reset":
                        break;
                    case "resetAll":
                        int n = _ctl.ResetAll();
                        Post(new { type = "saved", text = $"{n} قانون فایروال حذف شد؛ همهٔ برنامه‌ها آزادند." });
                        break;
                    case "hide": Hide(); break;
                    case "pick":
                        using (var dlg = new OpenFileDialog { Title = "Choose the program (.exe)", Filter = "Programs (*.exe)|*.exe", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
                        {
                            if (dlg.ShowDialog(this) == DialogResult.OK)
                            {
                                var known = _apps.Select(a => a.Path).FirstOrDefault(x => string.Equals(x, dlg.FileName, StringComparison.OrdinalIgnoreCase))
                                            ?? _ctl.Settings.Rules.Select(r => r.Path).FirstOrDefault(x => string.Equals(x, dlg.FileName, StringComparison.OrdinalIgnoreCase));
                                if (known == null) _extra.Add(dlg.FileName);
                                Push();
                                Post(new { type = "picked", path = known ?? dlg.FileName });
                            }
                        }
                        break;
                    case "exit": _ctl.Exit(); break;
                }
            }
            catch (Exception ex) { Post(new { type = "toast", text = ex.Message, kind = "err" }); }
        }

        private void SetRule(Dictionary<string, object> m)
        {
            string path = (string)m["path"];
            string mode = (string)m["mode"];
            var allowed = m.TryGetValue("allowed", out var al) && al is System.Collections.IEnumerable en
                ? en.Cast<object>().Select(o => o.ToString().Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();
            bool allowLan = m.TryGetValue("allowLan", out var lan) && lan is bool lb && lb;
            bool vpnOnly = m.TryGetValue("vpnOnly", out var v) && v is bool vb && vb;

            AppRule rule = null;
            switch (mode)
            {
                case "block": rule = new AppRule { Path = path, Mode = RuleMode.Block, Enabled = true }; break;
                case "vpn": rule = new AppRule { Path = path, Mode = RuleMode.Any, Enabled = true, AllowLan = allowLan, VpnOnly = true, Allowed = allowed }; break;
                case "list":
                    var bad = allowed.Where(a => !IpUtil.TryParseRange(a, out _) && !IpUtil.LooksLikeDomain(a)).ToList();
                    if (bad.Count > 0) { Post(new { type = "toast", text = "این موارد قابل فهم نیستند: " + string.Join("، ", bad), kind = "err" }); return; }
                    rule = new AppRule { Path = path, Mode = RuleMode.AllowList, Enabled = true, AllowLan = allowLan, VpnOnly = vpnOnly, Allowed = allowed };
                    break;
            }
            var msg = _ctl.SetRule(path, rule);
            Post(new { type = "saved", text = msg.text, kind = msg.kind });
        }
    }
}
