using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Automation;

namespace CodexQuotaTray
{
    internal sealed class TaskbarWidgetForm : Form
    {
        private const int SingleBaseWidth = 106;
        private const int DualBaseWidth = 144;
        private const int BaseHeight = 38;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string windowName);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint command);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr window, int index, int value);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr window, int index, IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(
            IntPtr window,
            IntPtr insertAfter,
            int x,
            int y,
            int width,
            int height,
            uint flags);

        private int _fiveHourRemainingPercent;
        private int _fiveHourTimeRemainingPercent = -1;
        private int _weeklyRemainingPercent;
        private DateTimeOffset? _fiveHourResetsAt;
        private bool _hasWeeklyWindow;
        private bool _active;
        private float _dpiScale = 1f;
        private AppSettings _settings = new AppSettings();
        private ThemePalette _palette;
        private FontFamily _labelFamily;
        private IntPtr _taskbarHandle;
        private bool _hovered;
        private bool _displayEnabled = true;
        private NativeRect _refreshedTaskButtonBounds;
        private NativeRect _refreshedNotificationBounds;
        private IntPtr _refreshedTaskbarHandle;
        private bool _hasRefreshedTaskButtonBounds;
        private bool _hasRefreshedNotificationBounds;
        private int _dynamicAnchorRefreshRunning;

        public TaskbarWidgetForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            _palette = ThemePalette.FromSettings(_settings);
            ClientSize = new Size(SingleBaseWidth, BaseHeight);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = false;
            DoubleBuffered = true;
            BackColor = _palette.Background;
            Cursor = Cursors.Hand;
            SetRoundedRegion();
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                const int WsExToolWindow = 0x00000080;
                const int WsExNoActivate = 0x08000000;
                var parameters = base.CreateParams;
                parameters.ExStyle |= WsExToolWindow | WsExNoActivate;
                return parameters;
            }
        }

        public void ApplyResult(QuotaReadResult result)
        {
            _active = result != null && result.IsCodexRunning && result.Snapshot != null;
            var primary = result == null || result.Snapshot == null ? null : result.Snapshot.FiveHourWindow;
            var weekly = result == null || result.Snapshot == null ? null : result.Snapshot.DisplayWeeklyWindow;
            _fiveHourRemainingPercent = primary == null ? 0 : primary.RemainingPercent;
            _fiveHourTimeRemainingPercent = primary == null ? -1 : primary.TimeRemainingPercent;
            _weeklyRemainingPercent = weekly == null ? 0 : weekly.RemainingPercent;
            _fiveHourResetsAt = primary == null ? null : primary.ResetsAt;
            _hasWeeklyWindow = weekly != null && weekly != primary;
            ApplyScaledSize();
            Reposition();
            Invalidate();
        }

        public void ApplySettings(AppSettings settings, FontFamily labelFamily = null)
        {
            _labelFamily = labelFamily;
            _settings = settings ?? new AppSettings();
            _palette = ThemePalette.FromSettings(_settings);
            BackColor = _palette.Background;
            // Background quota refreshes use BeginInvoke even when the meter starts hidden.
            if (!_settings.WidgetVisible && !IsHandleCreated) CreateHandle();
            ApplyScaledSize();
            Reposition();
            Invalidate();
        }

        public void SetVisible(bool visible)
        {
            _displayEnabled = visible;
            if (visible) EnsureOnTop();
            else Hide();
        }

        public void EnsureOnTop()
        {
            Reposition(true);
        }

        public void RefreshDynamicAnchor()
        {
            if (!_displayEnabled || !_settings.WidgetVisible || IsDisposed) return;
            var readTaskButtons = !_settings.WidgetOnRight;
            if (Interlocked.Exchange(ref _dynamicAnchorRefreshRunning, 1) != 0) return;
            var thread = new Thread(new ThreadStart(delegate
            {
                try
                {
                    var taskbar = FindWindow("Shell_TrayWnd", null);
                    NativeRect taskbarBounds;
                    if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out taskbarBounds)) return;
                    var horizontal = taskbarBounds.Right - taskbarBounds.Left >= taskbarBounds.Bottom - taskbarBounds.Top;
                    var refreshedTaskButtons = new NativeRect();
                    NativeRect refreshedNotifications;
                    var hasTaskButtons = readTaskButtons && TryGetTaskButtonBounds(taskbar, taskbarBounds, horizontal, out refreshedTaskButtons);
                    var hasNotifications = TryGetVisibleNotificationBounds(taskbar, taskbarBounds, horizontal, out refreshedNotifications);
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke(new Action(delegate
                    {
                        if (taskbar != _taskbarHandle || IsDisposed) return;
                        _refreshedTaskbarHandle = taskbar;
                        _hasRefreshedTaskButtonBounds = hasTaskButtons;
                        _refreshedTaskButtonBounds = refreshedTaskButtons;
                        _hasRefreshedNotificationBounds = hasNotifications;
                        _refreshedNotificationBounds = refreshedNotifications;
                        Reposition();
                    }));
                }
                catch (InvalidOperationException) { }
                finally { Interlocked.Exchange(ref _dynamicAnchorRefreshRunning, 0); }
            }));
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public Rectangle GetAnchorBounds()
        {
            NativeRect bounds;
            if (IsHandleCreated && GetWindowRect(Handle, out bounds))
            {
                return Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            }

            return new Rectangle(Left, Top, Width, Height);
        }

        private void Reposition(bool forceZOrder = false)
        {
            if (!_displayEnabled || !_settings.WidgetVisible || IsDisposed) return;
            var taskbar = FindWindow("Shell_TrayWnd", null);
            NativeRect taskbarBounds;
            if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out taskbarBounds))
            {
                if (Visible) Hide();
                return;
            }

            if (!EnsureTaskbarAttachment()) return;

            var taskbarWidth = taskbarBounds.Right - taskbarBounds.Left;
            var taskbarHeight = taskbarBounds.Bottom - taskbarBounds.Top;
            var tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            // Explorer can move the overflow button before TrayNotifyWnd catches up.
            var trayBounds = new NativeRect();
            var hasTray = tray != IntPtr.Zero && GetWindowRect(tray, out trayBounds) &&
                IntersectsTaskbar(trayBounds, taskbarBounds) && trayBounds.Right > trayBounds.Left &&
                trayBounds.Bottom > trayBounds.Top;
            var horizontal = taskbarWidth >= taskbarHeight;
            var icon = _refreshedNotificationBounds;
            var hasIcon = _hasRefreshedNotificationBounds && _refreshedTaskbarHandle == taskbar &&
                IntersectsTaskbar(icon, taskbarBounds);
            var slot = (int)Math.Round(32 * _dpiScale);
            if (hasIcon)
            {
                var iconExtent = horizontal ? icon.Right - icon.Left : icon.Bottom - icon.Top;
                // A combined clock/audio control is wider than a single notification icon.
                slot = Math.Max(slot, Math.Min(iconExtent, (int)Math.Round(48 * _dpiScale)));
            }
            NativeRect taskButtonBounds;
            var hasTaskButtons = _hasRefreshedTaskButtonBounds && _refreshedTaskbarHandle == taskbar &&
                IntersectsTaskbar(_refreshedTaskButtonBounds, taskbarBounds);
            taskButtonBounds = hasTaskButtons ? _refreshedTaskButtonBounds : new NativeRect();
            if (!hasTaskButtons && !_settings.WidgetOnRight)
                hasTaskButtons = TryGetTaskButtonBounds(taskbar, taskbarBounds, taskbarWidth >= taskbarHeight, out taskButtonBounds);

            var gap = (int)Math.Round(8 * _dpiScale);
            var position = CalculatePlacement(
                horizontal ? taskbarBounds.Left : taskbarBounds.Top,
                horizontal ? taskbarBounds.Right : taskbarBounds.Bottom,
                horizontal ? Width : Height,
                hasTaskButtons ? (horizontal ? taskButtonBounds.Left : taskButtonBounds.Top) : (int?)null,
                hasTray ? (horizontal ? trayBounds.Left : trayBounds.Top) : (int?)null,
                hasIcon ? (horizontal ? icon.Left : icon.Top) : (int?)null,
                _settings.WidgetOnRight, gap, slot);
            if (!position.HasValue)
            {
                // No trustworthy edge yet (for example while Explorer is restarting).
                if (Visible) Hide();
                return;
            }
            var x = horizontal ? position.Value : taskbarBounds.Left + Math.Max(0, (taskbarWidth - Width) / 2);
            var y = horizontal ? taskbarBounds.Top + Math.Max(0, (taskbarHeight - Height) / 2) : position.Value;
            if (!Visible)
            {
                Location = new Point(x, y);
                Show();
            }

            NativeRect currentBounds;
            const int extendedStyle = -20;
            const int topMostStyle = 0x00000008;
            var correctlyPlaced = GetWindowRect(Handle, out currentBounds) &&
                currentBounds.Left == x && currentBounds.Top == y &&
                currentBounds.Right - currentBounds.Left == Width &&
                currentBounds.Bottom - currentBounds.Top == Height;
            var alreadyTopMost = (GetWindowLong(Handle, extendedStyle) & topMostStyle) != 0;
            if (correctlyPlaced && alreadyTopMost && !forceZOrder) return;

            const uint noActivate = 0x0010;
            const uint showWindow = 0x0040;
            var topMost = new IntPtr(-1);
            SetWindowPos(
                Handle,
                topMost,
                x,
                y,
                Width,
                Height,
                noActivate | showWindow);
        }

        internal static int? CalculatePlacement(int start, int end, int extent, int? buttons, int? tray,
            int? firstIcon, bool onRight, int gap, int slot)
        {
            if (!onRight && buttons.HasValue && buttons.Value - extent - gap >= start + 4)
                return buttons.Value - extent - gap;

            // Use the earlier edge and leave room for one icon to appear between samples.
            if (!tray.HasValue && !firstIcon.HasValue) return null;
            var edge = Math.Min(tray ?? end, firstIcon ?? end);
            var position = edge - gap - slot - extent;
            return position >= start + 4 ? (int?)position : null;
        }

        private static bool TryGetTaskButtonBounds(
            IntPtr taskbar,
            NativeRect taskbarBounds,
            bool horizontal,
            out NativeRect result)
        {
            result = new NativeRect();
            try
            {
                var root = FindTaskbarAutomationRoot(taskbar);
                if (root == null) return false;

                var buttons = root.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                var found = false;
                var leadingEdge = int.MaxValue;
                for (var index = 0; index < buttons.Count; index++)
                {
                    var current = buttons[index].Current;
                    if (current.IsOffscreen || !IsTaskButton(current.AutomationId)) continue;
                    var bounds = current.BoundingRectangle;
                    if (bounds.IsEmpty || bounds.Width < 4 || bounds.Height < 4 || bounds.Width > 240 || bounds.Height > 240) continue;
                    var candidate = ToNativeRect(bounds);
                    if (!IntersectsTaskbar(candidate, taskbarBounds)) continue;

                    var edge = horizontal ? candidate.Left : candidate.Top;
                    if (edge >= leadingEdge) continue;
                    leadingEdge = edge;
                    result = candidate;
                    found = true;
                }
                return found;
            }
            catch (ElementNotAvailableException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (COMException) { return false; }
        }

        private static bool TryGetVisibleNotificationBounds(
            IntPtr taskbar,
            NativeRect taskbarBounds,
            bool horizontal,
            out NativeRect result)
        {
            result = new NativeRect();
            try
            {
                var root = FindTaskbarAutomationRoot(taskbar);
                if (root == null) return false;

                var filter = new OrCondition(
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon"),
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "NotifyItemIcon"),
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayChevron"));
                // Fetch bounds in the same request instead of querying Explorer for each property.
                var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
                cache.Add(AutomationElement.IsOffscreenProperty);
                cache.Add(AutomationElement.BoundingRectangleProperty);
                AutomationElementCollection buttons;
                using (cache.Activate()) buttons = root.FindAll(TreeScope.Descendants, filter);
                var found = false;
                var leadingEdge = int.MaxValue;
                for (var index = 0; index < buttons.Count; index++)
                {
                    var current = buttons[index].Cached;
                    if (current.IsOffscreen) continue;
                    var bounds = current.BoundingRectangle;
                    if (bounds.IsEmpty || bounds.Width < 4 || bounds.Height < 4 || bounds.Width > 200 || bounds.Height > 200) continue;
                    var candidate = ToNativeRect(bounds);
                    if (!IntersectsTaskbar(candidate, taskbarBounds)) continue;

                    var edge = horizontal ? candidate.Left : candidate.Top;
                    if (edge >= leadingEdge) continue;
                    leadingEdge = edge;
                    result = candidate;
                    found = true;
                }
                return found;
            }
            catch (ElementNotAvailableException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (COMException) { return false; }
        }

        private static AutomationElement FindTaskbarAutomationRoot(IntPtr taskbar)
        {
            var root = AutomationElement.RootElement.FindFirst(
                TreeScope.Children,
                new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_TrayWnd"));
            return root ?? AutomationElement.FromHandle(taskbar);
        }

        private static bool IsTaskButton(string automationId)
        {
            return string.Equals(automationId, "StartButton", StringComparison.Ordinal) ||
                string.Equals(automationId, "SearchButton", StringComparison.Ordinal) ||
                string.Equals(automationId, "TaskViewButton", StringComparison.Ordinal) ||
                string.Equals(automationId, "WidgetsButton", StringComparison.Ordinal) ||
                (!string.IsNullOrEmpty(automationId) && automationId.StartsWith("Appid:", StringComparison.Ordinal));
        }

        private static NativeRect ToNativeRect(System.Windows.Rect bounds)
        {
            return new NativeRect
            {
                Left = (int)Math.Round(bounds.Left),
                Top = (int)Math.Round(bounds.Top),
                Right = (int)Math.Round(bounds.Right),
                Bottom = (int)Math.Round(bounds.Bottom)
            };
        }

        private static bool IntersectsTaskbar(NativeRect candidate, NativeRect taskbar)
        {
            return candidate.Right > taskbar.Left && candidate.Left < taskbar.Right &&
                candidate.Bottom > taskbar.Top && candidate.Top < taskbar.Bottom;
        }

        private bool EnsureTaskbarAttachment()
        {
            const int ownerIndex = -8;
            const uint ownerWindow = 4;

            var taskbar = FindWindow("Shell_TrayWnd", null);
            if (taskbar == IntPtr.Zero) return false;

            var handle = Handle;
            if (_taskbarHandle != taskbar)
            {
                _hasRefreshedTaskButtonBounds = false;
                _hasRefreshedNotificationBounds = false;
            }
            if (GetWindow(handle, ownerWindow) != taskbar)
            {
                SetWindowLongPtr(handle, ownerIndex, taskbar);
                _taskbarHandle = taskbar;
                _dpiScale = GraphicsExtensions.GetDpiScale(handle);
                ApplyScaledSize();
            }
            else _taskbarHandle = taskbar;

            return GetWindow(handle, ownerWindow) == _taskbarHandle;
        }

        private static IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value)
        {
            if (IntPtr.Size == 8) return SetWindowLongPtr64(window, index, value);
            return new IntPtr(SetWindowLong(window, index, value.ToInt32()));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            SetRoundedRegion();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hovered = false;
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _dpiScale = GraphicsExtensions.GetDpiScale(Handle);
            ApplyScaledSize();
            if (_settings.WidgetVisible)
                BeginInvoke(new Action(delegate { EnsureOnTop(); }));
        }

        protected override void WndProc(ref Message message)
        {
            const int DpiChanged = 0x02E0;
            if (message.Msg == DpiChanged)
            {
                var newDpi = message.WParam.ToInt64() & 0xFFFF;
                base.WndProc(ref message);
                _dpiScale = Math.Max(1f, newDpi / 96f);
                ApplyScaledSize();
                BeginInvoke(new Action(delegate { Reposition(); }));
                Invalidate();
                return;
            }
            base.WndProc(ref message);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var graphics = e.Graphics;
            var scale = GetDrawingScale();
            var width = GetBaseWidth();
            var accent = _active ? _palette.QuotaColor(_fiveHourRemainingPercent) : _palette.Faint;
            var weeklyAccent = _active ? _palette.QuotaColor(_weeklyRemainingPercent) : _palette.Faint;
            var background = _hovered ? Blend(_palette.Background, _palette.Primary, _palette.IsLight ? 0.06f : 0.09f) : _palette.Background;
            var border = _hovered ? Blend(_palette.Divider, _palette.Primary, 0.45f) : _palette.Divider;

            var state = graphics.Save();
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.ScaleTransform(scale, scale);
            graphics.Clear(background);
            using (var path = GraphicsExtensions.CreateRoundedPath(new RectangleF(0.5f, 0.5f, width - 1, BaseHeight - 1), 8))
            using (var pen = new Pen(border))
                graphics.DrawPath(pen, path);

            DrawRing(graphics, 23, 28, 3, accent, _active ? _fiveHourRemainingPercent : 0);
            if (_active && _fiveHourTimeRemainingPercent >= 0)
                DrawRing(graphics, 23, 19, 2, _palette.Secondary, _fiveHourTimeRemainingPercent);
            if (_hasWeeklyWindow)
                DrawRing(graphics, 121, 28, 2.5f, weeklyAccent, _active ? _weeklyRemainingPercent : 0);
            graphics.Restore(state);

            // Hint glyphs at the final pixel size, without ClearType colour fringes on small text.
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            var value = _active ? _fiveHourRemainingPercent + "%" : "--%";
            var reset = _active ? FormatResetHours(_fiveHourResetsAt, DateTimeOffset.Now) : "OFFLINE";
            DrawLabel(graphics, value, 72, 11, 60, 18, FontStyle.Bold, _palette.Text);
            DrawLabel(graphics, reset, 72, 28, 60, 12, FontStyle.Regular, _palette.Muted);
            if (_hasWeeklyWindow)
                DrawLabel(graphics, _weeklyRemainingPercent.ToString(CultureInfo.InvariantCulture),
                    121, 19, 24, 12, FontStyle.Bold, _palette.Text);
        }

        private void DrawRing(Graphics graphics, float centerX, float diameter, float thickness, Color color, int percent)
        {
            var ring = new RectangleF(centerX - diameter / 2, (BaseHeight - diameter) / 2, diameter, diameter);
            using (var track = new Pen(_palette.Track, thickness))
                graphics.DrawEllipse(track, ring);
            if (percent <= 0) return;
            using (var fill = new Pen(color, thickness))
            {
                fill.StartCap = fill.EndCap = LineCap.Round;
                if (percent >= 100) graphics.DrawEllipse(fill, ring);
                else graphics.DrawArc(fill, ring, -90, 3.6f * percent);
            }
        }

        private void DrawLabel(Graphics graphics, string text, int centerX, int centerY, int maxWidth,
            int pixels, FontStyle style, Color color)
        {
            var scale = GetDrawingScale();
            var size = (int)Math.Round(pixels * scale * _settings.FontScalePercent / 100f);
            var center = new PointF((int)Math.Round(centerX * scale), (int)Math.Round(centerY * scale));
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.Alignment = format.LineAlignment = StringAlignment.Center;
                format.FormatFlags |= StringFormatFlags.NoWrap;
                for (; size >= 5; size--)
                {
                    using (var font = _labelFamily == null
                        ? new Font("Segoe UI", size, style, GraphicsUnit.Pixel)
                        : new Font(_labelFamily, size, FontStyle.Regular, GraphicsUnit.Pixel))
                    {
                        if (graphics.MeasureString(text, font, PointF.Empty, format).Width > maxWidth * scale && size > 5)
                            continue;
                        graphics.DrawString(text, font, brush, center, format);
                        break;
                    }
                }
            }
        }

        internal static string FormatResetHours(DateTimeOffset? resetsAt, DateTimeOffset now)
        {
            if (!resetsAt.HasValue) return "--H";
            var hours = Math.Max(0d, (resetsAt.Value - now).TotalHours);
            return hours.ToString("0.#", CultureInfo.InvariantCulture) + "H";
        }

        private void SetRoundedRegion()
        {
            using (var path = GraphicsExtensions.CreateRoundedPath(
                new RectangleF(0, 0, Width, Height),
                8f * GetDrawingScale()))
            {
                Region = new Region(path);
            }
        }

        private static Color Blend(Color from, Color to, float amount)
        {
            amount = Math.Max(0f, Math.Min(1f, amount));
            return Color.FromArgb(
                (int)Math.Round(from.A + (to.A - from.A) * amount),
                (int)Math.Round(from.R + (to.R - from.R) * amount),
                (int)Math.Round(from.G + (to.G - from.G) * amount),
                (int)Math.Round(from.B + (to.B - from.B) * amount));
        }

        private float GetDrawingScale()
        {
            return _dpiScale * _settings.WidgetScalePercent / 100f;
        }

        private Size GetScaledSize()
        {
            return GraphicsExtensions.ScaleSize(new Size(GetBaseWidth(), BaseHeight), GetDrawingScale());
        }

        private int GetBaseWidth()
        {
            return _hasWeeklyWindow ? DualBaseWidth : SingleBaseWidth;
        }

        private void ApplyScaledSize()
        {
            if (!IsHandleCreated) return;
            Size = GetScaledSize();
            SetRoundedRegion();
        }
    }
}
