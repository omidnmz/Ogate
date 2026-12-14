using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Ogate
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool Has(string flag) => args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));

            // command-line actions used by the installer / uninstaller (no UI)
            if (Has("--uninstall"))
            {
                try { Firewall.RemoveAll(); } catch { }
                try { Autostart.Set(false, out _); } catch { }
                return 0;
            }
            if (Has("--enable-autostart")) return Autostart.Set(true, out _) ? 0 : 1;
            if (Has("--disable-autostart")) return Autostart.Set(false, out _) ? 0 : 1;

            using (var mutex = new Mutex(true, "Global\\Ogate-single-instance", out bool first))
            {
                if (!first)
                {
                    if (!Has("--tray"))
                        MessageBox.Show("Ogate is already running (look for the pill in the corner of the screen or the icon in the tray).", "Ogate");
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Controller(startHidden: Has("--tray")));
            }
            return 0;
        }
    }
}
