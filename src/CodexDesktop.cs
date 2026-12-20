using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace CodexQuotaTray
{
    internal static class CodexDesktop
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int size);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        internal static bool IsDesktopImage(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            var file = Path.GetFileName(path);
            if (!string.Equals(file, "ChatGPT.exe", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(file, "Codex.exe", StringComparison.OrdinalIgnoreCase)) return false;
            var folder = Path.GetDirectoryName(path);
            if (!string.Equals(Path.GetFileName(folder), "app", StringComparison.OrdinalIgnoreCase)) return false;
            var package = Path.GetFileName(Path.GetDirectoryName(folder));
            return !string.IsNullOrEmpty(package) &&
                package.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsRunning()
        {
            return FindImage() != null;
        }

        // Minimized windows keep WS_VISIBLE. Hidden background windows, CLI sessions
        // and child processes without a desktop window must not wake the meter.
        internal static string FindImage()
        {
            const uint queryLimitedInformation = 0x1000;
            const uint owner = 4;
            const int extendedStyle = -20;
            const int toolWindow = 0x80;
            var window = IntPtr.Zero;
            StringBuilder path = null;
            while ((window = FindWindowEx(IntPtr.Zero, window, "Chrome_WidgetWin_1", null)) != IntPtr.Zero)
            {
                if (!IsWindowVisible(window) || GetWindow(window, owner) != IntPtr.Zero) continue;
                if ((GetWindowLong(window, extendedStyle) & toolWindow) != 0) continue;
                uint processId;
                if (GetWindowThreadProcessId(window, out processId) == 0) continue;
                var process = OpenProcess(queryLimitedInformation, false, processId);
                if (process == IntPtr.Zero) continue;
                try
                {
                    if (path == null) path = new StringBuilder(1024);
                    int size = path.Capacity;
                    if (!QueryFullProcessImageName(process, 0, path, ref size)) continue;
                    var image = path.ToString();
                    if (IsDesktopImage(image)) return image;
                }
                finally { CloseHandle(process); }
            }
            return null;
        }
    }
}
