using System;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CodexQuotaTray
{
    internal static class LoginStartup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "CodexQuotaTray";

        internal static void Apply(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                var command = "\"" + Application.ExecutablePath + "\" --startup";
                if (!enabled) key.DeleteValue(ValueName, false);
                else if (!string.Equals(key.GetValue(ValueName) as string, command, StringComparison.OrdinalIgnoreCase))
                    key.SetValue(ValueName, command, RegistryValueKind.String);
            }
        }
    }

    // Keep the Windows message loop alive without constructing the UI in standby.
    internal sealed class TrayApplicationContext : ApplicationContext
    {
        private readonly System.Windows.Forms.Timer _timer;
        private readonly EventWaitHandle _showSettings;
        private readonly AppSettings _settings;
        private readonly Func<bool> _desktopRunning;
        private readonly Action<bool> _setStartup;
        private bool _startupEnabled;
        private TraySession _session;

        public TrayApplicationContext(EventWaitHandle showSettings)
            : this(showSettings, AppSettings.Load(), CodexDesktop.IsRunning, LoginStartup.Apply)
        {
        }

        internal TrayApplicationContext(EventWaitHandle showSettings, AppSettings settings,
            Func<bool> desktopRunning, Action<bool> setStartup)
        {
            _showSettings = showSettings;
            _settings = settings;
            _desktopRunning = desktopRunning;
            _setStartup = setStartup;
            ApplyStartup();
            _timer = new System.Windows.Forms.Timer { Interval = 2000 };
            _timer.Tick += delegate { CheckDesktop(); };
            CheckDesktop();
            _timer.Start();
        }

        private void ApplyStartup()
        {
            try
            {
                _setStartup(_settings.StartAtLogin);
                _startupEnabled = _settings.StartAtLogin;
            }
            catch (Exception ex)
            {
                _settings.StartAtLogin = _startupEnabled;
                MessageBox.Show((_settings.IsEnglish ? "Could not change login startup." :
                    "无法更改登录自启设置。") + Environment.NewLine + ex.Message,
                    "CodexQuotaTray", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void SaveSettings()
        {
            if (_settings.StartAtLogin != _startupEnabled) ApplyStartup();
            try { _settings.Save(); }
            catch (Exception ex)
            {
                MessageBox.Show((_settings.IsEnglish ? "Could not save settings." :
                    "无法保存设置。") + Environment.NewLine + ex.Message,
                    "CodexQuotaTray", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        internal void CheckDesktop()
        {
            // Finish user-initiated updates before tearing down their owner windows.
            if (_session != null && _session.UpdateBusy) return;
            var openSettings = _showSettings.WaitOne(0);
            var active = !_settings.FollowDesktop || _desktopRunning();
            var needInterface = active || openSettings || !_settings.HideTrayOnClose ||
                (_settings.WidgetVisible && !_settings.HideWidgetOnClose);

            if (_session != null && (_session.Active != active || (!needInterface && !_session.PopupVisible)))
            {
                _session.Dispose();
                _session = null;
            }
            if (_session == null && needInterface)
                _session = new TraySession(_settings, active, SaveSettings, ExitThread);
            if (openSettings) _session.ShowStartupSettings();
        }

        protected override void ExitThreadCore()
        {
            _timer.Dispose();
            if (_session != null) _session.Dispose();
            _session = null;
            base.ExitThreadCore();
        }
    }
}
