using System.Windows;
using LogseqSync.Core;

namespace LogseqSync.Desktop;

public partial class App : System.Windows.Application
{
    private Mutex? _mutex;
    private DesktopController? _controller;
    private DesktopWindowManager? _windowManager;
    private TrayApplication? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, "LogseqSync.Desktop.SingleInstance", out bool first);
        if (!first)
        {
            _mutex.Dispose();
            _mutex = null;
            Shutdown();
            return;
        }

        var settingsStore = new DesktopSettingsStore();
        _controller = new DesktopController(new ConfigStore(), settingsStore);
        _windowManager = new DesktopWindowManager(_controller);
        _tray = new TrayApplication(_controller, settingsStore, ExitApplication);
        _controller.Start();
        _windowManager.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup();
        if (_mutex is not null)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
                // 继续释放，避免退出卡住
            }
            try
            {
                _mutex.Dispose();
            }
            catch
            {
            }
            _mutex = null;
        }
        base.OnExit(e);
    }

    private void ExitApplication()
    {
        Cleanup();
        System.Windows.Application.Current?.Shutdown();
    }

    private void Cleanup()
    {
        try
        {
            _windowManager?.Dispose();
        }
        catch
        {
        }
        _windowManager = null;
        try
        {
            _controller?.Dispose();
        }
        catch
        {
        }
        _controller = null;
        try
        {
            _tray?.Dispose();
        }
        catch
        {
        }
        _tray = null;
    }
}
