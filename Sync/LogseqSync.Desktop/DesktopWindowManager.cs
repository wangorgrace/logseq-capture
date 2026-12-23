using System.Windows;
using LogseqSync.Core;

namespace LogseqSync.Desktop;

public sealed class DesktopWindowManager : IDisposable
{
    private readonly DesktopController _controller;
    private readonly Dictionary<string, DesktopWindow> _windows = new();
    private bool _disposed;

    public DesktopWindowManager(DesktopController controller) => _controller = controller;

    public void Start()
    {
        Refresh();
        _controller.Changed += OnChanged;
    }

    private void OnChanged()
    {
        if (_disposed)
            return;
        System.Windows.Application.Current.Dispatcher.Invoke(Refresh);
    }

    public void Refresh()
    {
        if (_disposed)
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
                    window.Close();
                }
                continue;
            }

            // 按设备名保留窗口；分辨率/位置变化则重建
            if (window is null || window.Monitor.Bounds != monitor.Bounds)
            {
                window?.Close();
                window = new DesktopWindow(monitor);
                _windows[monitor.DeviceName] = window;
                window.Show();
            }
            window.ShowContent(content, _controller.Snapshot, _controller.StatusText);
        }

        foreach (var stale in _windows.Where(pair => !seen.Contains(pair.Key)).ToArray())
        {
            _windows.Remove(stale.Key);
            stale.Value.Close();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _controller.Changed -= OnChanged;
        foreach (var window in _windows.Values)
            window.Close();
        _windows.Clear();
    }
}
