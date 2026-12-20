using System;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CodexQuotaTray
{
    internal static class AcrylicEffect
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int State;
            public int Flags;
            public int GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int Size;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BlendFunction
        {
            public byte Operation, Flags, SourceAlpha, AlphaFormat;
        }

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr window, ref WindowCompositionAttributeData data);
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr window, int index, int style);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr destination, IntPtr location,
            ref Size size, IntPtr source, ref Point origin, int colorKey, ref BlendFunction blend, int flags);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr screen);
        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr dc, IntPtr bitmap);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr bitmap);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr dc);

        internal static bool Apply(IntPtr window, bool enabled, out bool blurEnabled)
        {
            const int extendedStyle = -20, layered = 0x80000;
            var style = GetWindowLong(window, extendedStyle);
            var next = enabled ? style | layered : style & ~layered;
            if (next != style) SetWindowLong(window, extendedStyle, next);
            var active = enabled && (GetWindowLong(window, extendedStyle) & layered) != 0;
            blurEnabled = SetBackdrop(window, active && TransparencyEnabled());
            return active;
        }

        private static bool TransparencyEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return key == null || Convert.ToInt32(key.GetValue("EnableTransparency", 1)) != 0;
            }
            catch { return false; }
        }

        private static bool SetBackdrop(IntPtr window, bool enabled)
        {
            // Let the compositor blur the desktop. Tint is applied once, in the foreground bitmap.
            var policy = new AccentPolicy { State = enabled ? 4 : 0, Flags = enabled ? 2 : 0,
                GradientColor = enabled ? 0x01000000 : 0 };
            var size = Marshal.SizeOf(typeof(AccentPolicy));
            var pointer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(policy, pointer, false);
                var data = new WindowCompositionAttributeData { Attribute = 19, Data = pointer, Size = size };
                return SetWindowCompositionAttribute(window, ref data) != 0 && enabled;
            }
            catch (EntryPointNotFoundException) { return false; }
            finally { Marshal.FreeHGlobal(pointer); }
        }

        // Use per-pixel alpha so neither text nor controls inherit the background opacity.
        internal static bool Present(IntPtr window, Bitmap frame)
        {
            var dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return false;
            IntPtr bitmap = IntPtr.Zero, previous = IntPtr.Zero;
            try
            {
                bitmap = frame.GetHbitmap(Color.FromArgb(0));
                previous = SelectObject(dc, bitmap);
                var origin = Point.Empty;
                var size = frame.Size;
                var blend = new BlendFunction { SourceAlpha = 255, AlphaFormat = 1 };
                return UpdateLayeredWindow(window, IntPtr.Zero, IntPtr.Zero, ref size, dc, ref origin, 0, ref blend, 2);
            }
            finally
            {
                if (previous != IntPtr.Zero) SelectObject(dc, previous);
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                DeleteDC(dc);
            }
        }

        internal static bool ConfigureRoundedCorners(IntPtr window)
        {
            if (window == IntPtr.Zero) return false;
            try
            {
                const int windowCornerPreference = 33;
                var preference = 2;
                return DwmSetWindowAttribute(window, windowCornerPreference, ref preference, sizeof(int)) == 0;
            }
            catch { return false; }
        }
    }
}
