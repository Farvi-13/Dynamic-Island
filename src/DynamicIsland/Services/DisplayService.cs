using DynamicIsland.Interop;
using static DynamicIsland.Interop.NativeMethods;

namespace DynamicIsland.Services;

public sealed class DisplayService : IDisplayService
{
    public void PositionAtTopCenterOfPrimary(nint hwnd)
    {
        if (hwnd == 0)
            return;

        // (0,0) always belongs to the primary monitor.
        var monitor = MonitorFromPoint(new POINT(0, 0), MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (monitor == 0 || !GetMonitorInfoW(monitor, ref info))
            return;

        // Actual physical size: WPF has already scaled it for the window's current DPI.
        if (!GetWindowRect(hwnd, out var window))
            return;

        var work = info.rcWork;
        int x = work.Left + (work.Width - window.Width) / 2;
        int y = work.Top;

        if (window.Left == x && window.Top == y)
            return;

        SetWindowPos(hwnd, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }
}
