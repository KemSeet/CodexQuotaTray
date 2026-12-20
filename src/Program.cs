using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

namespace CodexQuotaTray
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            WaitForPreviousVersion(args);
            bool createdNew;
            using (var request = new EventWaitHandle(false, EventResetMode.AutoReset, "CodexQuotaTray.ShowSettings"))
            using (var mutex = new Mutex(true, "CodexQuotaTray.SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    if (args.Length == 0) request.Set();
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApplicationContext(request));
                GC.KeepAlive(mutex);
            }
        }

        private static void WaitForPreviousVersion(string[] args)
        {
            if (args == null || args.Length != 2 || !string.Equals(args[0], "--wait-for-pid", StringComparison.OrdinalIgnoreCase)) return;
            int processId;
            if (!int.TryParse(args[1], out processId) || processId <= 0) return;
            try
            {
                using (var process = Process.GetProcessById(processId)) process.WaitForExit(30000);
            }
            catch
            {
            }
        }
    }
}
