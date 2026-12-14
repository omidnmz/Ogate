using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Ogate
{
    internal sealed class Conn
    {
        public string Proto;          // TCP / TCP6 / UDP / UDP6
        public IPAddress LocalIp, RemoteIp;
        public int LocalPort, RemotePort;
        public string State;
        public int Pid;
        public bool IsInternet;       // remote is a public address
        public long BytesIn = -1, BytesOut = -1; // -1 = unknown
        public string Key;
        public int ViaPid = -1;
        public string ProxyName;       // >=0: this is a loopback connection to a local proxy owned by ViaPid

        // raw values used for EStats calls
        internal uint RawState, RawLocal4, RawRemote4, RawLocalPort, RawRemotePort, LocalScope, RemoteScope;
        internal byte[] RawLocal6, RawRemote6;
    }

    internal sealed class AppInfo
    {
        public string Path;           // full exe path (or a pseudo name like "System")
        public string Name;
        public SortedSet<int> Pids = new SortedSet<int>();
        public List<Conn> Conns = new List<Conn>();
        public double RateIn, RateOut;  // bytes/sec
        public long TotalIn, TotalOut;  // since Ogate started
        public int InternetConns => Conns.Count(c => c.IsInternet && c.RemotePort != 0);
        public int ProxyConns => Conns.Count(c => c.ViaPid >= 0);
        public string ProxyVia;         // name of the local proxy this app goes through (xray, v2ray…)
        public bool IsProxyServer;      // this app is a local proxy that other apps go through
        public bool Online => InternetConns > 0 || ProxyVia != null;
    }

    /// <summary>Takes snapshots of all TCP/UDP endpoints, grouped by application.</summary>
    internal sealed class ConnectionScanner
    {
        private readonly Dictionary<int, string> _pidPath = new Dictionary<int, string>();
        private readonly HashSet<string> _estatsEnabled = new HashSet<string>();
        private Dictionary<string, (long inB, long outB)> _lastBytes = new Dictionary<string, (long, long)>();
        private readonly Dictionary<string, (long inB, long outB)> _appTotals = new Dictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase);
        private DateTime _lastScan = DateTime.MinValue;
        public bool StatsAvailable { get; private set; } = true;

        public List<AppInfo> Scan()
        {
            var conns = new List<Conn>();
            var loop = new List<Conn>();
            var listeners = new Dictionary<int, int>();   // local port -> pid
            ReadTcp4(conns, loop, listeners);
            ReadTcp6(conns, loop, listeners);
            // a loopback connection from app A to a port that another process B listens on: A talks through B (local proxy)
            foreach (var c in loop)
                if (listeners.TryGetValue(c.RemotePort, out int owner) && owner != c.Pid && c.Pid > 4) { c.ViaPid = owner; conns.Add(c); }
            ReadUdp(conns, Native.AF_INET);
            ReadUdp(conns, Native.AF_INET6);

            var now = DateTime.UtcNow;
            double secs = _lastScan == DateTime.MinValue ? 0 : (now - _lastScan).TotalSeconds;
            _lastScan = now;

            var newBytes = new Dictionary<string, (long, long)>();
            var apps = new Dictionary<string, AppInfo>(StringComparer.OrdinalIgnoreCase);
            var livePids = new HashSet<int>();

            foreach (var c in conns)
            {
                livePids.Add(c.Pid);
                if (c.Pid == 0) continue;   // "System Idle" = closed connections in TIME_WAIT
                if (c.Proto.StartsWith("TCP") && c.State == "ESTABLISHED") ReadStats(c);

                string path = ResolvePath(c.Pid);
                if (!apps.TryGetValue(path, out var app))
                {
                    app = new AppInfo { Path = path, Name = NiceName(path, c.Pid) };
                    apps[path] = app;
                }
                app.Pids.Add(c.Pid);
                app.Conns.Add(c);

                if (c.BytesIn >= 0)
                {
                    newBytes[c.Key] = (c.BytesIn, c.BytesOut);
                    if (_lastBytes.TryGetValue(c.Key, out var prev))
                    {
                        long dIn = Math.Max(0, c.BytesIn - prev.inB), dOut = Math.Max(0, c.BytesOut - prev.outB);
                        if (secs > 0) { app.RateIn += dIn / secs; app.RateOut += dOut / secs; }
                        Accumulate(path, dIn, dOut);
                    }
                    else
                    {
                        Accumulate(path, c.BytesIn, c.BytesOut);
                    }
                }
            }
            _lastBytes = newBytes;
            _estatsEnabled.IntersectWith(newBytes.Keys.Concat(conns.Select(c => c.Key)));
            foreach (var pid in _pidPath.Keys.ToList()) if (!livePids.Contains(pid)) _pidPath.Remove(pid);

            foreach (var a in apps.Values)
                if (_appTotals.TryGetValue(a.Path, out var t)) { a.TotalIn = t.inB; a.TotalOut = t.outB; }

            // resolve proxy owners: only count it as "through a proxy" when that proxy really talks to the internet
            var byPid = new Dictionary<int, AppInfo>();
            foreach (var a in apps.Values) foreach (var pid in a.Pids) byPid[pid] = a;
            foreach (var a in apps.Values)
            {
                foreach (var c in a.Conns.Where(c => c.ViaPid >= 0).ToList())
                {
                    if (byPid.TryGetValue(c.ViaPid, out var proxy) && proxy.InternetConns > 0 && proxy != a)
                    {
                        a.ProxyVia = proxy.Name.Split(new[] { "  —  " }, StringSplitOptions.None)[0];
                        proxy.IsProxyServer = true;
                        c.ProxyName = a.ProxyVia;
                    }
                    else a.Conns.Remove(c);
                }
            }

            return apps.Values.ToList();
        }

        private void Accumulate(string path, long dIn, long dOut)
        {
            _appTotals.TryGetValue(path, out var t);
            _appTotals[path] = (t.inB + dIn, t.outB + dOut);
        }

        private string ResolvePath(int pid)
        {
            if (pid == 0) return "System Idle";
            if (pid == 4) return "System";
            if (_pidPath.TryGetValue(pid, out var p)) return p;
            p = Native.GetProcessPath(pid);
            if (string.IsNullOrEmpty(p))
            {
                try { p = System.Diagnostics.Process.GetProcessById(pid).ProcessName + " (pid " + pid + ")"; }
                catch { p = "pid " + pid; }
            }
            _pidPath[pid] = p;
            return p;
        }

        private static string NiceName(string path, int pid)
        {
            if (path.IndexOf('\\') < 0) return path;
            var name = Path.GetFileNameWithoutExtension(path);
            try
            {
                var desc = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(desc) && !desc.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return name + "  —  " + desc.Trim();
            }
            catch { }
            return name;
        }

        // ------------------------------------------------------------ tables

        private static readonly string[] TcpStates =
            { "?", "CLOSED", "LISTEN", "SYN_SENT", "SYN_RCVD", "ESTABLISHED", "FIN_WAIT1", "FIN_WAIT2", "CLOSE_WAIT", "CLOSING", "LAST_ACK", "TIME_WAIT", "DELETE_TCB" };

        private static int Port(uint raw) => (int)(((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF));

        private static IntPtr GetTable(bool tcp, int af, int cls)
        {
            int size = 0;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                IntPtr buf = size > 0 ? Marshal.AllocHGlobal(size) : IntPtr.Zero;
                uint r = tcp ? Native.GetExtendedTcpTable(buf, ref size, false, af, cls, 0)
                             : Native.GetExtendedUdpTable(buf, ref size, false, af, cls, 0);
                if (r == 0 && buf != IntPtr.Zero) return buf;
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                if (r != Native.ERROR_INSUFFICIENT_BUFFER && r != 0) return IntPtr.Zero;
                size += 4096;
            }
            return IntPtr.Zero;
        }

        private static void ReadTcp4(List<Conn> list, List<Conn> loop, Dictionary<int, int> listeners)
        {
            IntPtr buf = GetTable(true, Native.AF_INET, Native.TCP_TABLE_OWNER_PID_ALL);
            if (buf == IntPtr.Zero) return;
            try
            {
                int n = Marshal.ReadInt32(buf);
                IntPtr row = buf + 4;
                for (int i = 0; i < n; i++, row += 24)
                {
                    uint st = (uint)Marshal.ReadInt32(row, 0);
                    uint la = (uint)Marshal.ReadInt32(row, 4), lp = (uint)Marshal.ReadInt32(row, 8);
                    uint ra = (uint)Marshal.ReadInt32(row, 12), rp = (uint)Marshal.ReadInt32(row, 16);
                    int pid = Marshal.ReadInt32(row, 20);
                    if (st == 2 /*LISTEN*/)
                    {
                        var lip = new IPAddress(la);
                        if (la == 0 || IPAddress.IsLoopback(lip)) listeners[Port(lp)] = pid;
                        continue;
                    }
                    if (ra == 0) continue;
                    var remote = new IPAddress(ra);
                    bool isLoop = IPAddress.IsLoopback(remote);
                    if (isLoop && st != 5) continue;
                    var c = new Conn
                    {
                        Proto = "TCP", LocalIp = new IPAddress(la), LocalPort = Port(lp), RemoteIp = remote, RemotePort = Port(rp),
                        State = st < TcpStates.Length ? TcpStates[st] : st.ToString(), Pid = pid,
                        RawState = st, RawLocal4 = la, RawRemote4 = ra, RawLocalPort = lp, RawRemotePort = rp
                    };
                    c.IsInternet = IpUtil.IsPublic(remote);
                    c.Key = $"T4|{la}|{lp}|{ra}|{rp}|{pid}";
                    (isLoop ? loop : list).Add(c);
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private static void ReadTcp6(List<Conn> list, List<Conn> loop, Dictionary<int, int> listeners)
        {
            IntPtr buf = GetTable(true, Native.AF_INET6, Native.TCP_TABLE_OWNER_PID_ALL);
            if (buf == IntPtr.Zero) return;
            try
            {
                int n = Marshal.ReadInt32(buf);
                IntPtr row = buf + 4;
                for (int i = 0; i < n; i++, row += 56)
                {
                    var l = new byte[16]; var r = new byte[16];
                    Marshal.Copy(row, l, 0, 16);
                    uint lscope = (uint)Marshal.ReadInt32(row, 16), lp = (uint)Marshal.ReadInt32(row, 20);
                    Marshal.Copy(row + 24, r, 0, 16);
                    uint rscope = (uint)Marshal.ReadInt32(row, 40), rp = (uint)Marshal.ReadInt32(row, 44);
                    uint st = (uint)Marshal.ReadInt32(row, 48);
                    int pid = Marshal.ReadInt32(row, 52);
                    var remote = new IPAddress(r);
                    if (st == 2)
                    {
                        var lip = new IPAddress(l);
                        if (lip.Equals(IPAddress.IPv6Any) || IPAddress.IsLoopback(lip)) listeners[Port(lp)] = pid;
                        continue;
                    }
                    if (remote.Equals(IPAddress.IPv6Any)) continue;
                    bool isLoop = IPAddress.IsLoopback(remote) || (remote.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(remote.MapToIPv4()));
                    if (isLoop && st != 5) continue;
                    if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
                    var c = new Conn
                    {
                        Proto = "TCP6", LocalIp = new IPAddress(l), LocalPort = Port(lp), RemoteIp = remote, RemotePort = Port(rp),
                        State = st < TcpStates.Length ? TcpStates[st] : st.ToString(), Pid = pid,
                        RawState = st, RawLocal6 = l, RawRemote6 = r, RawLocalPort = lp, RawRemotePort = rp, LocalScope = lscope, RemoteScope = rscope
                    };
                    c.IsInternet = IpUtil.IsPublic(remote);
                    c.Key = $"T6|{BitConverter.ToString(l)}|{lp}|{BitConverter.ToString(r)}|{rp}|{pid}";
                    (isLoop ? loop : list).Add(c);
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>UDP sockets: Windows does not expose the remote side, so only the local endpoint is known.</summary>
        private static void ReadUdp(List<Conn> list, int af)
        {
            IntPtr buf = GetTable(false, af, Native.UDP_TABLE_OWNER_PID);
            if (buf == IntPtr.Zero) return;
            try
            {
                int n = Marshal.ReadInt32(buf);
                int rowSize = af == Native.AF_INET ? 12 : 28;
                IntPtr row = buf + 4;
                for (int i = 0; i < n; i++, row += rowSize)
                {
                    IPAddress local; uint lp; int pid;
                    if (af == Native.AF_INET)
                    {
                        local = new IPAddress((uint)Marshal.ReadInt32(row, 0));
                        lp = (uint)Marshal.ReadInt32(row, 4); pid = Marshal.ReadInt32(row, 8);
                    }
                    else
                    {
                        var l = new byte[16]; Marshal.Copy(row, l, 0, 16);
                        local = new IPAddress(l);
                        lp = (uint)Marshal.ReadInt32(row, 20); pid = Marshal.ReadInt32(row, 24);
                    }
                    if (IPAddress.IsLoopback(local)) continue;
                    if (local.AddressFamily == AddressFamily.InterNetworkV6 && local.IsIPv6LinkLocal) continue;
                    list.Add(new Conn
                    {
                        Proto = af == Native.AF_INET ? "UDP" : "UDP6", LocalIp = local, LocalPort = Port(lp),
                        RemoteIp = null, RemotePort = 0, State = "", Pid = pid,
                        Key = $"U{af}|{local}|{lp}|{pid}"
                    });
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        // ------------------------------------------------------------ bytes per connection

        private void ReadStats(Conn c)
        {
            if (!StatsAvailable) return;
            IntPtr rw = Marshal.AllocHGlobal(4);
            IntPtr rod = Marshal.AllocHGlobal(Native.TCP_ESTATS_DATA_ROD_v0_SIZE);
            try
            {
                Marshal.WriteInt32(rw, 1); // EnableCollection = TRUE (BOOLEAN, first byte)
                uint r;
                if (c.Proto == "TCP")
                {
                    var row = new Native.MIB_TCPROW { State = c.RawState, LocalAddr = c.RawLocal4, LocalPort = c.RawLocalPort, RemoteAddr = c.RawRemote4, RemotePort = c.RawRemotePort };
                    if (_estatsEnabled.Add(c.Key))
                    {
                        r = Native.SetPerTcpConnectionEStats(ref row, Native.TcpConnectionEstatsData, rw, 0, 1, 0);
                        if (r == 5 /*ACCESS_DENIED*/) { StatsAvailable = false; return; }
                    }
                    r = Native.GetPerTcpConnectionEStats(ref row, Native.TcpConnectionEstatsData, IntPtr.Zero, 0, 0, IntPtr.Zero, 0, 0, rod, 0, (uint)Native.TCP_ESTATS_DATA_ROD_v0_SIZE);
                }
                else
                {
                    var row = new Native.MIB_TCP6ROW { State = c.RawState, LocalAddr = c.RawLocal6, LocalScopeId = c.LocalScope, LocalPort = c.RawLocalPort, RemoteAddr = c.RawRemote6, RemoteScopeId = c.RemoteScope, RemotePort = c.RawRemotePort };
                    if (_estatsEnabled.Add(c.Key))
                    {
                        r = Native.SetPerTcp6ConnectionEStats(ref row, Native.TcpConnectionEstatsData, rw, 0, 1, 0);
                        if (r == 5) { StatsAvailable = false; return; }
                    }
                    r = Native.GetPerTcp6ConnectionEStats(ref row, Native.TcpConnectionEstatsData, IntPtr.Zero, 0, 0, IntPtr.Zero, 0, 0, rod, 0, (uint)Native.TCP_ESTATS_DATA_ROD_v0_SIZE);
                }
                if (r == 0)
                {
                    c.BytesOut = Marshal.ReadInt64(rod, 0);
                    c.BytesIn = Marshal.ReadInt64(rod, 16);
                }
            }
            catch { /* stats are best effort */ }
            finally { Marshal.FreeHGlobal(rw); Marshal.FreeHGlobal(rod); }
        }
    }
}
