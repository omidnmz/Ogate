using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;

namespace Ogate
{
    internal sealed class AdapterInfo
    {
        public string Name, Description;
        public NetworkInterfaceType Type;
        public bool Up, LooksLikeVpn;
    }

    /// <summary>Network adapters, and which of them count as "VPN".</summary>
    internal static class Adapters
    {
        private static readonly string[] VpnHints = { "vpn", "tap-", "tap adapter", "tap-windows", "wintun", "wireguard", "openvpn", "anyconnect", "fortinet", "forticlient", "globalprotect", "pangp", "nordlynx", "proton", "outline", "zerotier", "tailscale", "hamachi", "softether", "l2tp", "pptp", "sstp", "ikev2", "v2ray", "xray", "sing-box", "singbox", "clash", "hiddify", "nekoray", "tun2socks", "meta tunnel", "warp", "cloudflare" };

        public static List<AdapterInfo> All()
        {
            var list = new List<AdapterInfo>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                string all = (ni.Name + " " + ni.Description).ToLowerInvariant();
                list.Add(new AdapterInfo
                {
                    Name = ni.Name, Description = ni.Description, Type = ni.NetworkInterfaceType,
                    Up = ni.OperationalStatus == OperationalStatus.Up,
                    LooksLikeVpn = ni.NetworkInterfaceType == NetworkInterfaceType.Ppp || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel && !all.Contains("teredo") && !all.Contains("isatap") && !all.Contains("6to4")
                                   || VpnHints.Any(h => all.Contains(h))
                });
            }
            return list;
        }

        /// <summary>Adapters the user marked as VPN, or the auto-detected ones if the user never chose.</summary>
        public static bool IsVpn(AdapterInfo a, Settings s) =>
            s.VpnAdapters != null && s.VpnAdapters.Count > 0
                ? s.VpnAdapters.Contains(a.Name, StringComparer.OrdinalIgnoreCase)
                : a.LooksLikeVpn;

        /// <summary>Every adapter that is NOT a VPN (Wi-Fi, Ethernet, hotspot, …), also the ones that are currently disconnected.</summary>
        public static List<string> NonVpnNames(Settings s) =>
            All().Where(a => !IsVpn(a, s)).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();

        public static bool AnyVpnUp(Settings s) => All().Any(a => a.Up && IsVpn(a, s));
    }
}
