using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Ogate
{
    internal static class Native
    {
        public const int AF_INET = 2;
        public const int AF_INET6 = 23;
        public const int TCP_TABLE_OWNER_PID_ALL = 5;
        public const int UDP_TABLE_OWNER_PID = 1;
        public const int ERROR_INSUFFICIENT_BUFFER = 122;

        [DllImport("iphlpapi.dll", SetLastError = true)]
        public static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, uint reserved);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        public static extern uint GetExtendedUdpTable(IntPtr pUdpTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, uint reserved);

        [DllImport("iphlpapi.dll")]
        public static extern uint GetBestInterface(uint dwDestAddr, out uint pdwBestIfIndex);

        // ---- TCP extended statistics (bytes in/out per connection, needs admin) ----
        public const int TcpConnectionEstatsData = 1;
        public const int TCP_ESTATS_DATA_ROD_v0_SIZE = 96; // sizeof(TCP_ESTATS_DATA_ROD_v0) on x86 and x64

        [StructLayout(LayoutKind.Sequential)]
        public struct MIB_TCPROW
        {
            public uint State, LocalAddr, LocalPort, RemoteAddr, RemotePort;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MIB_TCP6ROW
        {
            public uint State;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] LocalAddr;
            public uint LocalScopeId, LocalPort;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] RemoteAddr;
            public uint RemoteScopeId, RemotePort;
        }

        [DllImport("iphlpapi.dll")]
        public static extern uint SetPerTcpConnectionEStats(ref MIB_TCPROW row, int estatsType, IntPtr rw, uint rwVersion, uint rwSize, uint offset);

        [DllImport("iphlpapi.dll")]
        public static extern uint GetPerTcpConnectionEStats(ref MIB_TCPROW row, int estatsType,
            IntPtr rw, uint rwVersion, uint rwSize, IntPtr ros, uint rosVersion, uint rosSize, IntPtr rod, uint rodVersion, uint rodSize);

        [DllImport("iphlpapi.dll")]
        public static extern uint SetPerTcp6ConnectionEStats(ref MIB_TCP6ROW row, int estatsType, IntPtr rw, uint rwVersion, uint rwSize, uint offset);

        [DllImport("iphlpapi.dll")]
        public static extern uint GetPerTcp6ConnectionEStats(ref MIB_TCP6ROW row, int estatsType,
            IntPtr rw, uint rwVersion, uint rwSize, IntPtr ros, uint rosVersion, uint rosSize, IntPtr rod, uint rodVersion, uint rodSize);

        // ---- process image path ----
        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder exeName, ref int size);

        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr h);

        public static string GetProcessPath(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr handle);
    }
}
