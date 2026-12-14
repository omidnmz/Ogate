using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace Ogate
{
    /// <summary>
    /// Writes Ogate's rules into Windows Defender Firewall (via the HNetCfg COM API).
    /// Firewall rules apply on every adapter (Wi-Fi, Ethernet, VPN tunnel) and keep working when Ogate is closed.
    /// Windows evaluates Block before Allow, so "allow only X" is written as "block everything except X".
    /// </summary>
    internal static class Firewall
    {
        public const string Group = "Ogate";
        private const int NET_FW_ACTION_BLOCK = 0;
        private const int NET_FW_RULE_DIR_IN = 1, NET_FW_RULE_DIR_OUT = 2;
        private const int NET_FW_IP_PROTOCOL_ANY = 256;
        private const int NET_FW_PROFILE2_ALL = 0x7FFFFFFF;

        private static dynamic Policy() => Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));

        private static string RuleName(string path, string dir) => $"Ogate {dir}: {path}";

        public static bool CanControl(string path) => path != null && path.Contains("\\") && System.IO.File.Exists(path);

        /// <summary>Builds the RemoteAddresses value that must be BLOCKED. Returns null when nothing has to be blocked.</summary>
        public static string BuildBlockedAddresses(AppRule rule, out List<string> warnings)
        {
            warnings = new List<string>();
            if (rule.Mode == RuleMode.Block) return "*";

            var allowed = new List<IpRange>();
            var entries = rule.Allowed.ToList();
            if (rule.AllowLan) entries.AddRange(IpUtil.PrivateRanges);
            foreach (var e in entries)
            {
                if (IpUtil.TryParseRange(e, out var r)) { allowed.Add(r); continue; }
                if (IpUtil.LooksLikeDomain(e))
                {
                    try
                    {
                        var ips = Dns.GetHostAddresses(e.Trim());
                        foreach (var ip in ips)
                        {
                            var v = IpUtil.ToBig(ip, out bool v6);
                            allowed.Add(new IpRange { Lo = v, Hi = v, V6 = v6 });
                        }
                        if (ips.Length == 0) warnings.Add($"{e}: no address found");
                    }
                    catch (Exception ex) { warnings.Add($"{e}: {ex.Message}"); }
                    continue;
                }
                warnings.Add($"\"{e}\" is not an IP, range, CIDR or domain");
            }

            var blocked = IpUtil.Complement(allowed, false).Concat(IpUtil.Complement(allowed, true)).Select(IpUtil.Format).ToList();
            if (blocked.Count == 0) return null;
            return string.Join(",", blocked);
        }

        private static readonly string[] AllDirs = { "out", "in", "vpn-out", "vpn-in" };

        /// <param name="nonVpnAdapters">Adapter names that are NOT a VPN; used for "VPN only" rules.</param>
        public static void Apply(AppRule rule, IList<string> nonVpnAdapters)
        {
            Remove(rule.Path);
            rule.LastError = null;
            rule.LastApplied = null;
            rule.LastInterfaces = null;
            if (!rule.Enabled) return;
            if (!CanControl(rule.Path)) { rule.LastError = "Executable not found"; return; }

            var warnings = new List<string>();
            var policy = Policy();

            // 1) address rule (kill switch or allow-list), on every adapter
            if (rule.Mode == RuleMode.Block || rule.Mode == RuleMode.AllowList)
            {
                var remote = BuildBlockedAddresses(rule, out var w);
                warnings.AddRange(w);
                if (remote != null)
                {
                    AddRule(policy, rule, "out", remote, null,
                        rule.Mode == RuleMode.Block ? "Ogate kill switch" : "Ogate allow-list (blocks everything except the allowed addresses)");
                    AddRule(policy, rule, "in", remote, null, "Ogate");
                    rule.LastApplied = remote;
                }
            }

            // 2) "VPN only": block the app on every non-VPN adapter. If the VPN drops, traffic falls back to Wi-Fi/Ethernet and hits this rule.
            if (rule.VpnOnly && rule.Mode != RuleMode.Block)
            {
                if (nonVpnAdapters == null || nonVpnAdapters.Count == 0)
                    warnings.Add("No non-VPN adapters found, VPN-only rule not created");
                else
                {
                    string remote = "*";
                    if (rule.AllowLan)
                    {
                        var lan = IpUtil.PrivateRanges.Select(x => { IpUtil.TryParseRange(x, out var r); return r; }).ToList();
                        remote = string.Join(",", IpUtil.Complement(lan, false).Concat(IpUtil.Complement(lan, true)).Select(IpUtil.Format));
                    }
                    var ifs = nonVpnAdapters.Cast<object>().ToArray();
                    AddRule(policy, rule, "vpn-out", remote, ifs, "Ogate VPN-only: blocked on non-VPN adapters (" + string.Join(", ", nonVpnAdapters) + ")");
                    AddRule(policy, rule, "vpn-in", remote, ifs, "Ogate VPN-only");
                    rule.LastInterfaces = string.Join("|", nonVpnAdapters);
                }
            }
            if (warnings.Count > 0) rule.LastError = string.Join("; ", warnings);
        }

        private static void AddRule(dynamic policy, AppRule rule, string dir, string remote, object[] interfaces, string description)
        {
            dynamic r = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
            r.Name = RuleName(rule.Path, dir);
            r.Description = description;
            r.Grouping = Group;
            r.ApplicationName = rule.Path;
            r.Protocol = NET_FW_IP_PROTOCOL_ANY;
            r.Direction = dir.EndsWith("out") ? NET_FW_RULE_DIR_OUT : NET_FW_RULE_DIR_IN;
            r.Action = NET_FW_ACTION_BLOCK;
            r.Profiles = NET_FW_PROFILE2_ALL;
            if (remote != "*") r.RemoteAddresses = remote;
            if (interfaces != null) r.Interfaces = interfaces;
            r.Enabled = true;
            policy.Rules.Add(r);
        }

        public static void Remove(string path)
        {
            var policy = Policy();
            foreach (var dir in AllDirs)
            {
                var name = RuleName(path, dir);
                for (int i = 0; i < 20; i++)
                {
                    try { var _ = policy.Rules.Item(name); } catch { break; }
                    policy.Rules.Remove(name);
                }
            }
        }

        /// <summary>Deletes every firewall rule Ogate ever created (emergency reset).</summary>
        public static int RemoveAll() => RemoveGroup(Group) + RemoveGroup(LegacyGroup);

        /// <summary>The app was called "NetGate" before 0.4; its rules are cleaned up on first start.</summary>
        public const string LegacyGroup = "NetGate";
        public static int RemoveLegacy() => RemoveGroup(LegacyGroup);

        private static int RemoveGroup(string group)
        {
            var policy = Policy();
            var names = new List<string>();
            foreach (dynamic r in (IEnumerable)policy.Rules)
            {
                try { if ((string)r.Grouping == group) names.Add((string)r.Name); } catch { }
            }
            foreach (var n in names.Distinct())
                for (int i = 0; i < 20; i++)
                {
                    try { var _ = policy.Rules.Item(n); } catch { break; }
                    policy.Rules.Remove(n);
                }
            return names.Count;
        }

        /// <summary>Windows Firewall must be on for rules to have any effect.</summary>
        public static bool IsFirewallOn()
        {
            try
            {
                var p = Policy();
                int current = (int)p.CurrentProfileTypes;
                foreach (var prof in new[] { 1, 2, 4 })
                {
                    if ((current & prof) == 0) continue;
                    object on = ((object)p).GetType().InvokeMember("FirewallEnabled", System.Reflection.BindingFlags.GetProperty, null, (object)p, new object[] { prof });
                    if (on is bool b && !b) return false;
                }
                return true;
            }
            catch { return true; }
        }
    }
}
