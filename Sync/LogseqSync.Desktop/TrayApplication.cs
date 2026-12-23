using System.Windows.Forms;
using LogseqSync.Core;

namespace LogseqSync.Desktop;

public sealed class TrayApplication : IDisposable
{
    private readonly DesktopController _controller;
    private readonly DesktopSettingsStore _settingsStore;
    private readonly ContextMenuStrip _menu;
    private readonly NotifyIcon _tray;
    private SettingsWindow? _settingsWindow;
    private bool _disposed;

    public TrayApplication(DesktopController controller, DesktopSettingsStore settingsStore)
    {
        _controller = controller;
        _settingsStore = settingsStore;

        _menu = new ContextMenuStrip();
        _menu.Items.Add("打开设置", null, (_, _) => OpenSettings());
        _menu.Items.Add("立即刷新", null, (_, _) => _ = _controller.RefreshNowAsync());
        _menu.Items.Add(CreateStartupItem());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("退出", null, (_, _) => Exit());

        _tray = new NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "tududi 桌面视图",
            Visible = true,
            ContextMenuStrip = _menu,
        };
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_settingsWindow is not null)
        {
            _settingsWindow.AllowClose();
            _settingsWindow.Close();
            _settingsWindow = null;
        }
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
    }

    private ToolStripMenuItem CreateStartupItem()
    {
        bool enabled;
        try
        {
            enabled = StartupRegistration.IsEnabled();
        }
        catch
        {
            enabled = false;
        }

        var item = new ToolStripMenuItem("开机启动") { CheckOnClick = true, Checked = enabled };
        item.Click += (_, _) =>
        {
            try
            {
                StartupRegistration.SetEnabled(item.Checked);
            }
            catch
            {
                item.Checked = !item.Checked;
            }
        };
        return item;
    }

    private void OpenSettings()
    {
        if (_disposed)
            return;
        _settingsWindow ??= new SettingsWindow(_settingsStore, _controller);
        if (!_settingsWindow.IsVisible)
            _settingsWindow.Show();
        if (_settingsWindow.WindowState == System.Windows.WindowState.Minimized)
            _settingsWindow.WindowState = System.Windows.WindowState.Normal;
        _settingsWindow.Activate();
    }

    private void Exit()
    {
        Dispose();
        System.Windows.Application.Current.Shutdown();
    }
}
