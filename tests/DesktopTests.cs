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

    private static void Drag(QuotaPopupForm popup, string action, Point screen)
    {
        var point = popup.PointToClient(screen);
        typeof(QuotaPopupForm).GetMethod("OnMouse" + action, BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(popup, new object[] { new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0) });
        Application.DoEvents();
    }

    private static int BackgroundAlpha(QuotaPopupForm popup)
    {
        using (var bitmap = new Bitmap(popup.Width, popup.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
        using (var graphics = Graphics.FromImage(bitmap))
        {
            typeof(QuotaPopupForm).GetMethod("DrawContents", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(popup, new object[] { graphics });
            return bitmap.GetPixel(popup.Width / 2, popup.Height / 9).A;
        }
    }

    private static void TestFontSelection()
    {
        var settings = new AppSettings { Language = "zh", GlassEnabled = false };
        Check(!settings.UseGenshinFont && LocalFont.TryLoad(null) == null, "Default typeface");
        using (var popup = new QuotaPopupForm())
        {
            int saves = 0;
            popup.SettingsChanged += delegate { saves++; };
            popup.ApplySettings(settings);
            popup.ShowPreviewPage(1);
            Click(popup, 350, 464);
            if (LocalFont.FindPath() == null)
            {
                Check(!settings.UseGenshinFont && popup.LabelFamily == null && saves == 0 &&
                    Field<bool>(popup, "_fontUnavailable"), "Missing font fallback");
                settings.UseGenshinFont = true;
                popup.ApplySettings(settings);
                Check(!settings.UseGenshinFont && popup.LabelFamily == null, "Persisted font missing");
                Console.WriteLine("Missing font fallback passed.");
                return;
            }
            Check(settings.UseGenshinFont && popup.LabelFamily != null && saves == 1, "Select local font");
            BackgroundAlpha(popup);
            using (var icon = RingIconFactory.Create(77, true, ThemePalette.FromSettings(settings), false, popup.LabelFamily))
                Check(icon.Width > 0, "Custom tray label");
            Click(popup, 260, 464);
            Check(!settings.UseGenshinFont && popup.LabelFamily == null && saves == 2, "Restore system font");
            Click(popup, 350, 464);
            Click(popup, 350, 36);
            Check(!settings.UseGenshinFont && popup.LabelFamily == null && saves == 4, "Reset typeface");
            Console.WriteLine("Local font selection, rendering and reset passed.");
        }
    }

    private static void TestPopupSliders(bool glass)
    {
        var settings = new AppSettings { Language = "zh", GlassEnabled = glass, UseGenshinFont = glass && LocalFont.FindPath() != null };
        var saves = 0;
        using (var popup = new QuotaPopupForm())
        {
            popup.SettingsChanged += delegate { saves++; };
            popup.ApplySettings(settings);
            popup.ShowPreviewPage(2);
            var work = Screen.PrimaryScreen.WorkingArea;
            var anchor = new Rectangle(work.Left + work.Width / 2 - 2, work.Bottom, 4, 4);
            popup.ShowCenteredAbove(anchor);
            Application.DoEvents();
            var initial = popup.Bounds;
            var scale = Field<float>(popup, "_dpiScale");
            Func<int, int, Point> at = (x, y) => new Point(initial.X + (int)Math.Round(x * scale),
                initial.Y + (int)Math.Round(y * scale));
            Drag(popup, "Down", at(281, 120));
            foreach (int x in new[] { 386, 386, 176, 281 })
            {
                Drag(popup, "Move", at(x, 120));
                int percent = x == 386 ? 120 : x == 176 ? 80 : 100;
                var expected = GraphicsExtensions.ScaleSize(new Size(420, 590), scale * percent / 100f);
                Check(settings.PopupScalePercent == percent && popup.ClientSize == expected, "Live size mismatch");
                Check(saves == 0, "Drag must not persist intermediate values");
            }
            Drag(popup, "Up", at(281, 120));
            Check(saves == 1 && popup.Bounds == initial, "Scale commit or positioning failed");
            if (!glass) return;
            Drag(popup, "Down", at(177, 347));
            Check(BackgroundAlpha(popup) == 13, "5% background");
            Drag(popup, "Move", at(386, 347));
            Check(BackgroundAlpha(popup) == 242, "95% background");
            Drag(popup, "Move", at(176, 347));
            Check(BackgroundAlpha(popup) == 13 && saves == 1, "Repeated opacity drag");
            Drag(popup, "Up", at(176, 347));
            Check(saves == 2 && settings.GlassOpacityPercent == 5, "Opacity commit");
        }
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
            TestFontSelection();
            TestPopupSliders(false);
            TestPopupSliders(true);
            Console.WriteLine("Desktop lifecycle, settings, live scaling and glass opacity passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
