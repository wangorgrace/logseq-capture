using System.Windows;
using LogseqSync.Core;

namespace LogseqSync.Desktop;

public partial class App : System.Windows.Application
{
    private Mutex? _mutex;
    private DesktopController? _controller;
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
        _tray = new TrayApplication(_controller, settingsStore);
        _controller.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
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
