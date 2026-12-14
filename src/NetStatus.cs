using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace Ogate
{
    internal sealed class NetState
    {
        public bool Online;
        public string Via = "";      // adapter that carries internet traffic right now
        public bool ViaVpn;
        public bool VpnUp;        // any VPN adapter connected
        public DateTime Checked = DateTime.Now;
    }

    internal static class NetStatus
    {
        private static readonly string[] VpnHints = { "vpn", "tap-", "tap adapter", "tun", "wintun", "wireguard", "openvpn", "anyconnect", "fortinet", "forticlient", "globalprotect", "pangp", "nordlynx", "proton", "outline", "zerotier", "tailscale", "hamachi", "softether", "ppp", "l2tp", "pptp", "sstp", "ikev2" };

        public static async Task<NetState> CheckAsync(IList<string> probes)
        {
            var st = new NetState();
            DescribeRoute(st);
            if (!NetworkInterface.GetIsNetworkAvailable()) return st;

            var tasks = probes.Select(Probe).ToList();
            while (tasks.Count > 0)
            {
                var done = await Task.WhenAny(tasks).ConfigureAwait(false);
                tasks.Remove(done);
                if (done.Result) { st.Online = true; break; }
            }
            st.Checked = DateTime.Now;
            return st;
        }

        private static async Task<bool> Probe(string hostPort)
        {
            try
            {
                int i = hostPort.LastIndexOf(':');
                string host = hostPort.Substring(0, i);
                int port = int.Parse(hostPort.Substring(i + 1));
                using (var c = new TcpClient(IPAddress.TryParse(host, out var ip) ? ip.AddressFamily : AddressFamily.InterNetwork))
                {
                    var connect = IPAddress.TryParse(host, out ip) ? c.ConnectAsync(ip, port) : c.ConnectAsync(host, port);
                    var winner = await Task.WhenAny(connect, Task.Delay(3000)).ConfigureAwait(false);
                    if (winner != connect) return false;
                    await connect.ConfigureAwait(false);
                    return c.Connected;
                }
            }
            catch { return false; }
        }

        private static void DescribeRoute(NetState st)
        {
            try
            {
                uint dest = BitConverter.ToUInt32(IPAddress.Parse("8.8.8.8").GetAddressBytes(), 0);
                if (Native.GetBestInterface(dest, out uint idx) != 0) return;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    IPv4InterfaceProperties p4 = null;
                    try { p4 = ni.GetIPProperties().GetIPv4Properties(); } catch { }
                    if (p4 == null || p4.Index != idx) continue;
                    st.Via = ni.Name;
                    string all = (ni.Name + " " + ni.Description).ToLowerInvariant();
                    st.ViaVpn = ni.NetworkInterfaceType == NetworkInterfaceType.Ppp
                                || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel
                                || VpnHints.Any(h => all.Contains(h));
                    return;
                }
            }
            catch { }
        }
    }
}
