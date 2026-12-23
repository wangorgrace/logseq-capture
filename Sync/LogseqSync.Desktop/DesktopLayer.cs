using System.Runtime.InteropServices;

namespace LogseqSync.Desktop;

internal static class DesktopLayer
{
    private const uint WallpaperHostMessage = 0x052C;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private static readonly IntPtr HwndBottom = new(1);
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private static readonly IntPtr MonitorDefaultToNearest = new(2);
    private const int MdtEffectiveDpi = 0;
    private const uint GA_PARENT = 1;

    public static IntPtr FindHost()
    {
        var progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero)
            return IntPtr.Zero;
        SendMessageTimeout(progman, WallpaperHostMessage, IntPtr.Zero, IntPtr.Zero, 0, 1000, out _);
        var defViewParent = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            if (FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                defViewParent = top;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        var host = defViewParent == IntPtr.Zero
            ? IntPtr.Zero
            : FindWindowEx(IntPtr.Zero, defViewParent, "WorkerW", null);
        if (host == IntPtr.Zero && FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            host = progman;
        return host;
    }

    public static bool IsValidHost(IntPtr host) => host != IntPtr.Zero && IsWindow(host);

    public static bool Attach(IntPtr windowHandle, DesktopMonitor monitor, IntPtr host)
    {
        if (host == IntPtr.Zero || !IsWindow(windowHandle))
            return false;
        // SetParent 返回旧父窗口：无 owner 的新窗口返回 NULL，不能当失败；失败时 GetLastError 非 0
        Marshal.SetLastPInvokeError(0);
        var previousParent = SetParent(windowHandle, host);
        if (previousParent == IntPtr.Zero && Marshal.GetLastPInvokeError() != 0)
            return false;
        // shortcut: 未加 WS_CHILD（WPF 在 HwndSource 建好后改 WS_CHILD 易黑屏），保持屏幕坐标定位同样落在桌面层；Task 6 手工核对显示效果
        SetWindowLong(windowHandle, GWL_EXSTYLE,
            GetWindowLong(windowHandle, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        return Position(windowHandle, monitor);
    }

    public static bool Position(IntPtr windowHandle, DesktopMonitor monitor) =>
        SetWindowPos(windowHandle, HwndBottom, monitor.Bounds.X, monitor.Bounds.Y,
            monitor.Bounds.Width, monitor.Bounds.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);

    // 不加 WS_CHILD 时 GetParent 返回 0，真实挂接关系要用 GetAncestor(GA_PARENT) 判断（实测已核对）
    public static bool IsAttached(IntPtr windowHandle, IntPtr host) =>
        host != IntPtr.Zero && IsWindow(host) && GetAncestor(windowHandle, GA_PARENT) == host && IsWindowVisible(windowHandle);

    // 物理像素屏面积 → DIP 换算比例；失败时按 100% 处理
    public static double GetScale(System.Drawing.Rectangle bounds)
    {
        var rect = new NativeRect { Left = bounds.Left, Top = bounds.Top, Right = bounds.Right, Bottom = bounds.Bottom };
        var monitor = MonitorFromRect(ref rect, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero ||
            GetDpiForMonitor(monitor, MdtEffectiveDpi, out var dpiX, out _) != 0 ||
            dpiX == 0)
            return 1.0;
        return dpiX / 96.0;
    }

    private delegate bool EnumWindowsProc(IntPtr windowHandle, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr windowHandle, uint message, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr child, IntPtr parent);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr windowHandle, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr windowHandle, int index, int value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr windowHandle, IntPtr after,
        int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr windowHandle);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr windowHandle);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr windowHandle, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref NativeRect rect, IntPtr flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);
}
