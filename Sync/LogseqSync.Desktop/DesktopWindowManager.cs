using System.Windows;
using System.Windows.Threading;
using LogseqSync.Core;
using Microsoft.Win32;

namespace LogseqSync.Desktop;

public sealed class DesktopWindowManager : IDisposable
{
    private readonly DesktopController _controller;
    private readonly Dictionary<string, DesktopWindow> _windows = new();
    private readonly DispatcherTimer _watchdog = new() { Interval = TimeSpan.FromSeconds(5) };
    private IntPtr _host;
    private bool _disposed;

    public DesktopWindowManager(DesktopController controller)
    {
        _controller = controller;
        _watchdog.Tick += (_, _) => SafeRefresh();
    }

    public void Start()
    {
        _watchdog.Start();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SafeRefresh();
        _controller.Changed += OnChanged;
    }

    private void OnChanged()
    {
        if (_disposed)
            return;
        try
        {
            System.Windows.Application.Current?.Dispatcher.Invoke(SafeRefresh);
        }
        catch
        {
            // Dispatcher 可能在退出过程中已关闭
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => OnChanged();

    private void SafeRefresh()
    {
        if (_disposed)
            return;
        try
        {
            Refresh();
        }
        catch
        {
            // 系统事件/看门狗回调不能让 UI 线程崩溃，下一个周期重试
        }
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        RecoverWindows();
        // 桌面层宿主不可用时绝不建顶层窗口（会盖住桌面/闪一下），等看门狗下轮重新查找
        if (!DesktopLayer.IsValidHost(_host))
            return;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var monitor in Monitors.All())
        {
            seen.Add(monitor.DeviceName);
            var content = _controller.ContentFor(monitor);
            _windows.TryGetValue(monitor.DeviceName, out var window);

            if (content == DesktopContent.None)
            {
                if (window is not null)
                {
                    _windows.Remove(monitor.DeviceName);
                    CloseQuietly(window);
                }
                continue;
            }

            // 按设备名保留窗口；分辨率/位置/DPI 变化则重建
            if (window is null || window.Monitor.Bounds != monitor.Bounds ||
                window.DpiScale != DesktopLayer.GetScale(monitor.Bounds))
            {
                if (window is not null)
                    CloseQuietly(window);
                window = new DesktopWindow(monitor);
                // 先建句柄并挂进桌面层，挂不上就不 Show，避免无宿主时弹出全屏顶层窗口
                if (!window.EnsureHandle() || !window.Attach(_host))
                {
                    CloseQuietly(window);
                    continue;
                }
                window.Show();
                // Show 后重新定位/确认 Z 序与层级样式
                window.Attach(_host);
                _windows[monitor.DeviceName] = window;
            }
            window.ShowContent(content, _controller.Snapshot, _controller.StatusText, _controller.CardStyle());
        }

        foreach (var stale in _windows.Where(pair => !seen.Contains(pair.Key)).ToArray())
        {
            _windows.Remove(stale.Key);
            CloseQuietly(stale.Value);
        }
    }

    // 看门狗：host 失效则重新查找；窗口未挂载则重挂，挂不上就移除并在本轮按屏重建
    private void RecoverWindows()
    {
        if (!DesktopLayer.IsValidHost(_host))
            _host = DesktopLayer.FindHost();

        foreach (var (device, window) in _windows.ToArray())
        {
            if (DesktopLayer.IsAttached(window.Handle, _host))
            {
                // 每轮看门狗重申 Z 序与位置（Wallpaper Engine/explorer 可能重排子窗口）
                DesktopLayer.Position(window.Handle, window.Monitor);
                continue;
            }
            if (window.Attach(_host))
                continue;
            _windows.Remove(device);
            CloseQuietly(window);
        }
    }

    private static void CloseQuietly(DesktopWindow window)
    {
        try
        {
            window.Close();
        }
        catch
        {
            // 窗口可能已被 explorer 重启销毁
        }
        try
        {
            window.Dispose();
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _watchdog.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _controller.Changed -= OnChanged;
        foreach (var window in _windows.Values)
            CloseQuietly(window);
        _windows.Clear();
    }
}
