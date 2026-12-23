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
        _tray = new TrayApplication(_controller, settingsStore);
        _controller.Start();
        _windowManager.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _windowManager?.Dispose();
        _tray?.Dispose();
        _controller?.Dispose();
        if (_mutex is not null)
        {
            _mutex.ReleaseMutex();
            _mutex.Dispose();
            _mutex = null;
        }
        base.OnExit(e);
    }
}
