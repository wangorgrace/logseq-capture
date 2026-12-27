using System.Runtime.InteropServices;

namespace LogseqSync.Desktop;

internal static class DesktopLayer
{
    private const uint WallpaperHostMessage = 0x052C;
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const int WS_CHILD = 0x40000000;
    private const int WS_CLIPSIBLINGS = 0x04000000;
    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_LAYERED = 0x00080000;
    private const uint LWA_ALPHA = 0x00000002;
    private static readonly IntPtr HwndBottom = new(1);
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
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
        if (defViewParent == IntPtr.Zero)
            return IntPtr.Zero;
        // 只接受可见且铺满主屏的 WorkerW：explorer 还有 135x37 的隐藏流式 WorkerW，挂上去窗口永远不可见
        var host = IntPtr.Zero;
        var after = defViewParent;
        while (true)
        {
            var candidate = FindWindowEx(IntPtr.Zero, after, "WorkerW", null);
            if (candidate == IntPtr.Zero)
                break;
            if (IsWindowVisible(candidate) && CoversPrimaryScreen(candidate))
            {
                host = candidate;
                break;
            }
            after = candidate;
        }
        if (host == IntPtr.Zero && FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            host = progman;
        return host;
    }

    private static bool CoversPrimaryScreen(IntPtr windowHandle) =>
        GetWindowRect(windowHandle, out var rect) &&
        rect.Left <= 0 && rect.Top <= 0 &&
        rect.Right >= GetSystemMetrics(0) && rect.Bottom >= GetSystemMetrics(1);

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
        // Win11 的 Progman/WorkerW 没有重定向表面：普通子窗口不会被合成，需 WS_CHILD + WS_EX_LAYERED 才有自己的表面显示
        SetWindowLong(windowHandle, GWL_STYLE,
            (GetWindowLong(windowHandle, GWL_STYLE) | WS_CHILD | WS_CLIPSIBLINGS) & ~WS_POPUP);
        SetWindowLong(windowHandle, GWL_EXSTYLE,
            GetWindowLong(windowHandle, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        // 分层窗口整窗 alpha=255（保证被合成）；透明区域靠 SetWindowRgn 把窗体裁成卡片形状
        SetLayeredWindowAttributes(windowHandle, 0, 255, 0x00000002);
        return PositionWith(windowHandle, monitor, SWP_FRAMECHANGED);
    }

    public static bool Position(IntPtr windowHandle, DesktopMonitor monitor) =>
        PositionWith(windowHandle, monitor, 0);

    public static void SetOpacity(IntPtr windowHandle, byte alpha) =>
        SetLayeredWindowAttributes(windowHandle, 0, alpha, 0x00000002);

    private static bool PositionWith(IntPtr windowHandle, DesktopMonitor monitor, uint extraFlags) =>
        SetWindowPos(windowHandle, InsertAfter(windowHandle), monitor.Bounds.X, monitor.Bounds.Y,
            monitor.Bounds.Width, monitor.Bounds.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW | extraFlags);

    // Progman 同时承载图标（SHELLDLL_DefView）与 Wallpaper Engine 的动态壁纸 WorkerW：
    // 插到 DefView 正后方才是壁纸之上、图标之下；HWND_BOTTOM 会被壁纸盖住。
    // 独立 WorkerW 宿主（经典桌面层）里没有 DefView，放到宿主最前即可。
    private static IntPtr InsertAfter(IntPtr windowHandle)
    {
        var host = GetAncestor(windowHandle, GA_PARENT);
        if (host == IntPtr.Zero)
            return HwndBottom;
        var defView = FindWindowEx(host, IntPtr.Zero, "SHELLDLL_DefView", null);
        return defView != IntPtr.Zero ? defView : IntPtr.Zero; // HWND_TOP
    }

    // 子窗口挂接关系用 GetAncestor(GA_PARENT) 判断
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

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr windowHandle, uint colorKey, byte alpha, uint flags);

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
    private static extern bool GetWindowRect(IntPtr windowHandle, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref NativeRect rect, IntPtr flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);
}
