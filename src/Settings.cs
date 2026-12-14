using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Ogate
{
    internal static class RuleMode
    {
        public const string Block = "block";          // kill switch: no internet at all for this app
        public const string AllowList = "allowlist";  // only the listed IPs / ranges / domains are reachable
        public const string Any = "any";              // no address limit (used together with VpnOnly)
    }

    [DataContract]
    internal sealed class AppRule
    {
        [DataMember] public string Path;
        [DataMember] public string Mode;
        [DataMember] public List<string> Allowed = new List<string>();
        [DataMember] public bool AllowLan = true;
        [DataMember] public bool Enabled = true;
        [DataMember] public bool VpnOnly;          // block this app on every non-VPN adapter (Wi-Fi, Ethernet…)
        [DataMember] public string LastApplied;   // the remote-address list last written to the firewall
        [DataMember] public string LastError;
        [DataMember] public string LastInterfaces; // non-VPN adapters the VPN-only rule was written for

        public string Describe()
        {
            if (!Enabled) return "Off";
            if (Mode == RuleMode.Block) return "Blocked";
            string vpn = VpnOnly ? "VPN only" : "";
            if (Mode == RuleMode.Any) return vpn + (VpnOnly && AllowLan ? " + LAN" : "");
            return (VpnOnly ? vpn + ", " : "") + "Only " + (Allowed.Count == 0 ? "(nothing)" : string.Join(", ", Allowed.Take(3)) + (Allowed.Count > 3 ? $" +{Allowed.Count - 3}" : "")) + (AllowLan ? " + LAN" : "");
        }
    }

    [DataContract]
    internal sealed class Settings
    {
        [DataMember] public List<AppRule> Rules = new List<AppRule>();
        [DataMember] public bool ShowBadge = true;
        [DataMember] public int BadgeX = -1, BadgeY = -1;
        [DataMember] public bool ShowLan = false;
        [DataMember] public bool ShowUdp = false;
        [DataMember] public List<string> Probes = new List<string>();
        [DataMember] public List<string> VpnAdapters = new List<string>(); // empty = auto-detect

        public static readonly string Dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Ogate");
        public static string FilePath => System.IO.Path.Combine(Dir, "settings.json");

        public AppRule Find(string path) => Rules.FirstOrDefault(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));

        public static Settings Load()
        {
            Settings s = null;
            try
            {
                string legacy = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetGate", "settings.json");
                string from = File.Exists(FilePath) ? FilePath : File.Exists(legacy) ? legacy : null;   // migrate from the old "NetGate" name
                if (from != null)
                    using (var f = File.OpenRead(from))
                        s = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(f);
            }
            catch { }
            s = s ?? new Settings();
            s.Rules = s.Rules ?? new List<AppRule>();
            foreach (var r in s.Rules) r.Allowed = r.Allowed ?? new List<string>();
            s.VpnAdapters = s.VpnAdapters ?? new List<string>();
            if (s.Probes == null || s.Probes.Count == 0)
                s.Probes = new List<string> { "1.1.1.1:443", "8.8.8.8:443", "9.9.9.9:443", "www.msftconnecttest.com:80" };
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var tmp = FilePath + ".tmp";
                using (var f = File.Create(tmp))
                    new DataContractJsonSerializer(typeof(Settings)).WriteObject(f, this);
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch { }
        }
    }
}
