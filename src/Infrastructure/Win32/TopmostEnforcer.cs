using System;
using System.Collections.Generic;
using System.Text;

namespace Glance
{
    /// <summary>
    /// Menjaga Z-order Notch Glance agar tetap berada di atas jendela aplikasi lain
    /// (termasuk Chrome & Discord dalam mode maximized maupun borderless fullscreen)
    /// tanpa mencuri fokus atau menutupi menu sistem Windows / dialog Glance sendiri.
    /// </summary>
    public static class TopmostEnforcer
    {
        private const uint TopmostFlags =
            NativeMethods.SWP_NOMOVE |
            NativeMethods.SWP_NOSIZE |
            NativeMethods.SWP_NOACTIVATE |
            NativeMethods.SWP_NOOWNERZORDER;

        private static readonly HashSet<string> IgnoredSystemClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Shell_TrayWnd",
            "Shell_SecondaryTrayWnd",
            "XamlExplorerHostIslandWindow",
            "XamlExplorerHostIslandWindow_WASDK",
            "Windows.UI.Core.CoreWindow",
            "MultitaskingViewFrame",
            "ForegroundStaging",
            "TaskListThumbnailWnd",
            "TaskSwitcherWnd",
            "NotifyIconOverflowWindow",
            "TopLevelWindowForOverflowXamlIsland",
            "ThumbnailDeviceHelperWnd",
            "EdgeUiInputTopWndClass",
            "Progman",
            "WorkerW",
            "#32768"
        };

        /// <summary>
        /// Mencari HWND jendela aplikasi nyata yang menutupi area notch Glance dari atas dalam Z-order,
        /// atau mengembalikan IntPtr.Zero jika Glance sudah berada paling atas (tidak tertutup).
        /// </summary>
        public static IntPtr FindOccludingWindow(IntPtr hwnd, int visibleHeightPx, uint ownProcessId, out bool lostTopmostFlag)
        {
            lostTopmostFlag = false;
            if (hwnd == IntPtr.Zero) return IntPtr.Zero;

            int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            if ((exStyle & NativeMethods.WS_EX_TOPMOST) == 0)
            {
                lostTopmostFlag = true;
            }

            if (!NativeMethods.GetWindowRect(hwnd, out var myRect))
            {
                return IntPtr.Zero;
            }

            int checkBottom = Math.Min(myRect.Bottom, myRect.Top + Math.Max(40, visibleHeightPx));
            var classBuf = new StringBuilder(128);
            IntPtr prev = NativeMethods.GetWindow(hwnd, NativeMethods.GW_HWNDPREV);
            int guardSteps = 0;

            while (prev != IntPtr.Zero && guardSteps++ < 120)
            {
                if (NativeMethods.IsWindowVisible(prev))
                {
                    NativeMethods.GetWindowThreadProcessId(prev, out uint pid);
                    if (pid != ownProcessId && !IsCloaked(prev))
                    {
                        if (NativeMethods.GetWindowRect(prev, out var prevRect))
                        {
                            int w = prevRect.Right - prevRect.Left;
                            int h = prevRect.Bottom - prevRect.Top;
                            bool overlapsNotch =
                                w > 10 && h > 10 &&
                                prevRect.Left < myRect.Right &&
                                prevRect.Right > myRect.Left &&
                                prevRect.Top < checkBottom &&
                                prevRect.Bottom > myRect.Top;

                            if (overlapsNotch)
                            {
                                classBuf.Clear();
                                int len = NativeMethods.GetClassName(prev, classBuf, classBuf.Capacity);
                                string cls = len > 0 ? classBuf.ToString() : "";
                                if (!IgnoredSystemClasses.Contains(cls))
                                {
                                    return prev;
                                }
                            }
                        }
                    }
                }
                prev = NativeMethods.GetWindow(prev, NativeMethods.GW_HWNDPREV);
            }

            return IntPtr.Zero;
        }

        /// <summary>
        /// Mengembalikan jendela ke puncak Z-order topmost tanpa mengaktifkan/mencuri fokus.
        /// Mengembalikan HWND yang tetap tidak bisa dilampaui (mis. UIAccess OS band) agar
        /// pemanggil tidak mengulang toggle NOTOPMOST->TOPMOST secara sia-sia.
        /// </summary>
        public static IntPtr EnforceTopmost(
            IntPtr hwnd,
            int visibleHeightPx,
            uint ownProcessId,
            bool force,
            IntPtr ignoredUnbeatableOccluder)
        {
            if (hwnd == IntPtr.Zero) return IntPtr.Zero;

            IntPtr occluder = FindOccludingWindow(hwnd, visibleHeightPx, ownProcessId, out bool lostTopmostFlag);
            if (!force && !lostTopmostFlag)
            {
                if (occluder == IntPtr.Zero || occluder == ignoredUnbeatableOccluder)
                {
                    return occluder;
                }
            }

            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0, TopmostFlags);

            IntPtr afterFirst = FindOccludingWindow(hwnd, visibleHeightPx, ownProcessId, out bool stillLost);
            if (afterFirst != IntPtr.Zero || stillLost)
            {
                NativeMethods.SetWindowPos(
                    hwnd,
                    NativeMethods.HWND_NOTOPMOST,
                    0, 0, 0, 0,
                    TopmostFlags | NativeMethods.SWP_NOREDRAW);
                NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0, TopmostFlags);

                return FindOccludingWindow(hwnd, visibleHeightPx, ownProcessId, out _);
            }

            return IntPtr.Zero;
        }

        private static bool IsCloaked(IntPtr hwnd)
        {
            try
            {
                int cloaked = 0;
                int hr = NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out cloaked, sizeof(int));
                return hr == 0 && cloaked != 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
