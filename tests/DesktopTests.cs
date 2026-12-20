using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using CodexQuotaTray;

internal static class DesktopTests
{
    private static void Check(bool pass, string message)
    {
        if (!pass) throw new InvalidOperationException(message);
    }

    private static T Field<T>(object target, string name)
    {
        return (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
    }

    private static void Click(QuotaPopupForm popup, int x, int y)
    {
        typeof(QuotaPopupForm).GetMethod("OnMouseUp", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(popup, new object[] { new MouseEventArgs(MouseButtons.Left, 1, x, y, 0) });
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            var settings = new AppSettings();
            Check(settings.StartAtLogin && settings.FollowDesktop && settings.HideWidgetOnClose &&
                settings.HideTrayOnClose, "Default settings");
            const string package = @"C:\Program Files\WindowsApps\OpenAI.Codex_26.1.0.0_x64__test\app\";
            Check(CodexDesktop.IsDesktopImage(package + "ChatGPT.exe"), "Desktop image");
            Check(CodexDesktop.IsDesktopImage(package + "Codex.exe"), "Earlier desktop image");
            Check(!CodexDesktop.IsDesktopImage(package + @"resources\codex.exe"), "Bundled CLI");
            Check(!CodexDesktop.IsDesktopImage(@"C:\tools\codex.exe"), "Standalone CLI");
            Check(!CodexDesktop.IsDesktopImage(@"C:\WindowsApps\OpenAI.ChatGPT_123\app\ChatGPT.exe"), "Other package");
            Check(!CodexDesktop.IsDesktopImage(@"C:\temp\app\Codex.exe"), "Unrelated executable");
            Console.WriteLine("Desktop identity and default settings passed.");
            if (args.Length == 0) return 0;
            if (args[0] != "--live") return 2;

            // Test only. Do not write the real startup key or inspect live sessions.
            Environment.SetEnvironmentVariable("CODEX_HOME", Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Console.WriteLine("Desktop image: " + (CodexDesktop.FindImage() ?? "none"));
            bool desktop = false;
            bool startup = false;
            settings.GlassEnabled = false;
            settings.Language = "zh";
            using (var signal = new AutoResetEvent(false))
            using (var host = new TrayApplicationContext(signal, settings, delegate { return desktop; },
                delegate(bool enabled) { startup = enabled; }))
            {
                Check(startup && Field<TraySession>(host, "_session") == null, "Cold standby");
                for (int i = 0; i < 3; i++)
                {
                    desktop = true;
                    host.CheckDesktop();
                    Application.DoEvents();
                    var session = Field<TraySession>(host, "_session");
                    var meter = Field<TaskbarWidgetForm>(session, "_widget");
                    var tray = Field<NotifyIcon>(session, "_notifyIcon");
                    Check(session.Active && tray.Visible && meter.Visible, "Wake");
                    desktop = false;
                    host.CheckDesktop();
                    Application.DoEvents();
                    Check(Field<TraySession>(host, "_session") == null && meter.IsDisposed && !tray.Visible,
                        "Standby after closing the final desktop window");
                }
                settings.HideTrayOnClose = false;
                host.CheckDesktop();
                var idle = Field<TraySession>(host, "_session");
                Check(!idle.Active && Field<NotifyIcon>(idle, "_notifyIcon").Visible &&
                    !Field<TaskbarWidgetForm>(idle, "_widget").Visible &&
                    !Field<System.Windows.Forms.Timer>(idle, "_refreshTimer").Enabled &&
                    !Field<System.Windows.Forms.Timer>(idle, "_widgetGuardTimer").Enabled, "Tray only");
                settings.HideTrayOnClose = true;
                host.CheckDesktop();
                signal.Set();
                host.CheckDesktop();
                var popup = Field<QuotaPopupForm>(Field<TraySession>(host, "_session"), "_popup");
                Check(popup.Visible && Field<bool>(popup, "_showStartup"), "Manual reopen");
                popup.Hide();
                host.CheckDesktop();
                Check(Field<TraySession>(host, "_session") == null, "Back to standby");
                host.ExitThread();
            }

            using (var popup = new QuotaPopupForm())
            {
                popup.ApplySettings(settings);
                popup.ShowPreviewPage(2);
                Click(popup, 300, 40);
                Check(Field<bool>(popup, "_showStartup"), "Settings navigation");
                Click(popup, 370, 120);
                Click(popup, 370, 200);
                Click(popup, 370, 280);
                Check(!settings.StartAtLogin && !settings.FollowDesktop && settings.HideWidgetOnClose, "Disable follow");
                Click(popup, 370, 200);
                Click(popup, 370, 280);
                Click(popup, 370, 360);
                Check(settings.FollowDesktop && !settings.HideWidgetOnClose && !settings.HideTrayOnClose, "Idle controls");
            }
            Console.WriteLine("Wake, standby, manual reopen, tray-only mode and settings passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
