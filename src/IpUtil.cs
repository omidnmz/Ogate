using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Numerics;

namespace Ogate
{
    internal struct IpRange
    {
        public BigInteger Lo, Hi;
        public bool V6;
    }

    internal static class IpUtil
    {
        public static readonly string[] PrivateRanges =
        {
            "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16", "100.64.0.0/10", "224.0.0.0/4", "255.255.255.255",
            "fc00::/7", "fe80::/10", "ff00::/8"
        };

        private static List<IpRange> _private;

        public static bool IsPublic(IPAddress ip)
        {
            if (ip == null || IPAddress.IsLoopback(ip)) return false;
            if (_private == null)
                _private = PrivateRanges.Select(s => { TryParseRange(s, out var r); return r; }).ToList();
            var v = ToBig(ip, out bool v6);
            foreach (var r in _private)
                if (r.V6 == v6 && v >= r.Lo && v <= r.Hi) return false;
            return true;
        }

        public static BigInteger ToBig(IPAddress ip, out bool v6)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            v6 = ip.AddressFamily == AddressFamily.InterNetworkV6;
            var b = ip.GetAddressBytes();               // big-endian
            var le = b.Reverse().Concat(new byte[] { 0 }).ToArray(); // little-endian, unsigned
            return new BigInteger(le);
        }

        public static IPAddress FromBig(BigInteger v, bool v6)
        {
            int len = v6 ? 16 : 4;
            var le = v.ToByteArray();
            var b = new byte[len];
            for (int i = 0; i < len && i < le.Length; i++) b[len - 1 - i] = le[i];
            return new IPAddress(b);
        }

        /// <summary>Parses "1.2.3.4", "1.2.3.0/24", "1.2.3.4-1.2.3.9" and the IPv6 forms of these.</summary>
        public static bool TryParseRange(string s, out IpRange r)
        {
            r = default;
            s = (s ?? "").Trim();
            if (s.Length == 0) return false;
            try
            {
                int dash = s.IndexOf('-');
                int slash = s.IndexOf('/');
                if (dash > 0)
                {
                    if (!IPAddress.TryParse(s.Substring(0, dash).Trim(), out var a) || !IPAddress.TryParse(s.Substring(dash + 1).Trim(), out var b)) return false;
                    var lo = ToBig(a, out bool v6a); var hi = ToBig(b, out bool v6b);
                    if (v6a != v6b) return false;
                    if (lo > hi) { var t = lo; lo = hi; hi = t; }
                    r = new IpRange { Lo = lo, Hi = hi, V6 = v6a };
                    return true;
                }
                if (slash > 0)
                {
                    if (!IPAddress.TryParse(s.Substring(0, slash).Trim(), out var a)) return false;
                    if (!int.TryParse(s.Substring(slash + 1).Trim(), out int prefix)) return false;
                    var v = ToBig(a, out bool v6);
                    int bits = v6 ? 128 : 32;
                    if (prefix < 0 || prefix > bits) return false;
                    var size = BigInteger.One << (bits - prefix);
                    var lo = v / size * size;
                    r = new IpRange { Lo = lo, Hi = lo + size - 1, V6 = v6 };
                    return true;
                }
                if (IPAddress.TryParse(s, out var ip))
                {
                    var v = ToBig(ip, out bool v6);
                    r = new IpRange { Lo = v, Hi = v, V6 = v6 };
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static bool LooksLikeDomain(string s)
        {
            s = (s ?? "").Trim();
            if (TryParseRange(s, out _)) return false;
            return s.Contains('.') && s.Any(char.IsLetter) && !s.Contains('/') && !s.Contains(':') && !s.Contains(' ');
        }

        /// <summary>Returns everything NOT covered by <paramref name="allowed"/> for one address family.</summary>
        public static List<IpRange> Complement(IEnumerable<IpRange> allowed, bool v6)
        {
            var max = (BigInteger.One << (v6 ? 128 : 32)) - 1;
            var sorted = allowed.Where(a => a.V6 == v6).OrderBy(a => a.Lo).ToList();
            var result = new List<IpRange>();
            BigInteger next = 0;
            foreach (var a in sorted)
            {
                if (a.Lo > next) result.Add(new IpRange { Lo = next, Hi = a.Lo - 1, V6 = v6 });
                if (a.Hi + 1 > next) next = a.Hi + 1;
            }
            if (next <= max) result.Add(new IpRange { Lo = next, Hi = max, V6 = v6 });
            return result;
        }

        public static string Format(IpRange r)
        {
            var lo = FromBig(r.Lo, r.V6).ToString();
            return r.Lo == r.Hi ? lo : lo + "-" + FromBig(r.Hi, r.V6);
        }
    }
}
