/*
DS4Windows
Copyright (C) 2023  Travis Nickles

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
*/

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DS4WinWPF.DS4Forms
{
    /// <summary>
    /// Colors the native (OS-drawn) title bar via the DWM API, since WPF's
    /// Window.Background/Foreground properties have no effect on the
    /// system-drawn caption/min/max/close buttons.
    ///
    /// DWMWA_CAPTION_COLOR / DWMWA_TEXT_COLOR only take effect on
    /// Windows 11 (build 22000+). On older Windows, only the immersive
    /// dark mode flag applies, which still gives a dark caption with
    /// white text using the OS default dark color, just not our exact
    /// custom hex value.
    /// </summary>
    public static class TitleBarHelper
    {
        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;

        /// <summary>
        /// Applies a custom-colored title bar to the given window, matching
        /// whatever theme (Default/Light or Dark) is currently active.
        /// Call this from an OnSourceInitialized override (or after the
        /// window's handle exists), not from the constructor directly, and
        /// again any time the app's theme changes at runtime.
        /// </summary>
        public static void ApplyDarkTitleBar(Window window, Color captionColor, Color textColor, bool useDarkMode = true)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            int useImmersiveDarkMode = useDarkMode ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useImmersiveDarkMode, sizeof(int));

            int captionColorRef = ToColorRef(captionColor);
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColorRef, sizeof(int));

            int textColorRef = ToColorRef(textColor);
            DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textColorRef, sizeof(int));
        }

        // Win32 COLORREF is 0x00BBGGRR, the reverse byte order of typical RGB
        private static int ToColorRef(Color c)
        {
            return c.R | (c.G << 8) | (c.B << 16);
        }

        /// <summary>
        /// Resolves the app's current theme colors (BackgroundColor /
        /// ForegroundColor from Application.Current.Resources, dark/light
        /// from DS4Windows.Global.UseCurrentTheme) and applies them to the
        /// given window's title bar. Call from OnSourceInitialized (window
        /// must already have a handle) on every popup Window in the app so
        /// its title bar matches the main window instead of the OS default
        /// white/light caption.
        /// </summary>
        public static void ApplyCurrentAppTheme(Window window)
        {
            Color captionColor = Colors.White;
            Color textColor = Colors.Black;
            if (Application.Current.Resources["BackgroundColor"] is SolidColorBrush bgBrush)
            {
                captionColor = bgBrush.Color;
            }
            if (Application.Current.Resources["ForegroundColor"] is SolidColorBrush fgBrush)
            {
                textColor = fgBrush.Color;
            }

            bool useDarkMode = DS4Windows.Global.UseCurrentTheme == DS4Windows.AppThemeChoice.Dark;
            ApplyDarkTitleBar(window, captionColor, textColor, useDarkMode);
        }
    }
}
