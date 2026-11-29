using System.Runtime.InteropServices;

namespace WinNtf.App;

/// <summary>
/// Minimal Win32 interop for the zero-focus Floating Dock:
/// extended styles, physical-pixel placement, mouse polling, monitor topology and fullscreen state.
/// </summary>
internal static class NativeMethods
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_EX_APPWINDOW = 0x00040000;

    public const int WM_MOUSEACTIVATE = 0x0021;
    public const int MA_NOACTIVATE = 3;
    public const int WM_DPICHANGED = 0x02E0;
    public const int WM_WINDOWPOSCHANGING = 0x0046;

    public const int VK_LBUTTON = 0x01;

    public const int SWP_NOSIZE = 0x0001;
    public const int SWP_NOMOVE = 0x0002;
    public const int SWP_NOZORDER = 0x0004;
    public const int SWP_NOACTIVATE = 0x0010;
    public const int SWP_SHOWWINDOW = 0x0040;
    public const int SWP_FRAMECHANGED = 0x0020;

    public static readonly IntPtr HWND_TOPMOST = new(-1);

    public const int EdgeBarThicknessPx = 6;
    public const int EdgeBarLengthPx = 30;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPOS
    {
        public IntPtr Hwnd;
        public IntPtr HwndInsertAfter;
        public int X;
        public int Y;
        public int Cx;
        public int Cy;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public int Size;
        public RECT Monitor;
        public RECT Work;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr deviceContext, ref RECT rect, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int left, int top, int width, int height, int flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr window, out RECT rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr deviceContext, IntPtr clipRect, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFOEX info);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE state);

    public enum QUERY_USER_NOTIFICATION_STATE
    {
        NotPresent = 1,
        Busy = 2,
        RunningD3dFullScreen = 3,
        PresentationMode = 4,
        AcceptsNotifications = 5
    }

    public static int GetExtendedStyle(IntPtr window) => GetWindowLongPtr(window, GWL_EXSTYLE).ToInt32();

    public static void SetToolWindowNoActivate(IntPtr window)
    {
        var style = GetWindowLongPtr(window, GWL_EXSTYLE).ToInt64();
        style = (style | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW;
        SetWindowLongPtr(window, GWL_EXSTYLE, new IntPtr(style));
        SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public static bool MoveWindow(IntPtr window, int left, int top) =>
        SetWindowPos(window, HWND_TOPMOST, left, top, 0, 0, SWP_NOACTIVATE | SWP_NOSIZE);

    public static bool MoveAndSizeWindow(IntPtr window, int left, int top, int width, int height) =>
        SetWindowPos(window, HWND_TOPMOST, left, top, width, height, SWP_NOACTIVATE);

    public static bool GetRect(IntPtr window, out RECT rect) => GetWindowRect(window, out rect);

    public static bool GetCursor(out POINT point) => GetCursorPos(out point);

    public static bool IsLeftButtonDown => (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;

    public static double DpiScale(IntPtr window)
    {
        var dpi = window == IntPtr.Zero ? 96u : GetDpiForWindow(window);
        return dpi <= 0 ? 1.0 : dpi / 96.0;
    }

    public static bool IsFullscreenBusy()
    {
        if (SHQueryUserNotificationState(out var state) != 0)
        {
            return false;
        }

        return state is QUERY_USER_NOTIFICATION_STATE.NotPresent
            or QUERY_USER_NOTIFICATION_STATE.Busy
            or QUERY_USER_NOTIFICATION_STATE.RunningD3dFullScreen
            or QUERY_USER_NOTIFICATION_STATE.PresentationMode;
    }

    public static List<WinNtf.Core.Positioning.MonitorWorkArea> GetMonitorWorkAreas()
    {
        var monitors = new List<WinNtf.Core.Positioning.MonitorWorkArea>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr deviceContext, ref RECT rect, IntPtr data) =>
        {
            var info = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>(), Device = string.Empty };
            if (GetMonitorInfoW(monitor, ref info))
            {
                monitors.Add(new WinNtf.Core.Positioning.MonitorWorkArea(
                    info.Device,
                    info.Work.Left,
                    info.Work.Top,
                    info.Work.Width,
                    info.Work.Height,
                    (info.Flags & 1) != 0));
            }

            return true;
        }, IntPtr.Zero);

        return monitors;
    }
}
