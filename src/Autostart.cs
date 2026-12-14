using System.Diagnostics;
using System.Windows.Forms;

namespace Ogate
{
    /// <summary>Start with Windows through Task Scheduler ("run with highest privileges" avoids a UAC prompt at every login).</summary>
    internal static class Autostart
    {
        private const string TaskName = "Ogate";

        private static int Run(string args, out string output)
        {
            var psi = new ProcessStartInfo("schtasks.exe", args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            {
                output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit(10000);
                return p.ExitCode;
            }
        }

        public static bool IsEnabled()
        {
            try { return Run($"/Query /TN \"{TaskName}\"", out _) == 0; } catch { return false; }
        }

        public static bool Set(bool on, out string error)
        {
            error = null;
            try
            {
                int code = on
                    ? Run($"/Create /F /TN \"{TaskName}\" /SC ONLOGON /RL HIGHEST /TR \"\\\"{Application.ExecutablePath}\\\" --tray\"", out error)
                    : Run($"/Delete /F /TN \"{TaskName}\"", out error);
                return code == 0;
            }
            catch (System.Exception ex) { error = ex.Message; return false; }
        }
    }
}
