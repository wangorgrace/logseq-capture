using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using LogseqSync.Core;

namespace LogseqSync.Desktop;

// 桌面层窗口用 WinForms 窗体承载 WPF 视图：Win11 的 Progman/WorkerW 没有重定向表面，
// 普通子窗口（包括 WPF Window）不会被合成，带 WS_EX_LAYERED 的 WinForms 子窗体才会显示。
internal sealed class DesktopWindow : Form
{
    private readonly DesktopView _view;

    public DesktopMonitor Monitor { get; }

    public double DpiScale { get; }

    internal DesktopWindow(DesktopMonitor monitor)
    {
        Monitor = monitor;
        DpiScale = DesktopLayer.GetScale(monitor.Bounds);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = monitor.Bounds;
        BackColor = Color.FromArgb(1, 1, 2);
        _view = new DesktopView(monitor);
        var host = new ElementHost { Dock = DockStyle.Fill, Child = _view };
        Controls.Add(host);
    }

    internal bool EnsureHandle() => Handle != IntPtr.Zero;

    internal bool Attach(IntPtr host) => DesktopLayer.Attach(Handle, Monitor, host);

    internal void ShowContent(DesktopContent content, DesktopSnapshot? snapshot, string? statusText) =>
        _view.ShowContent(content, snapshot, statusText);

    protected override bool ShowWithoutActivation => true;

    // 分层样式写进 CreateParams：WinForms Show()/UpdateStyles 会按 CreateParams 重置 ExStyle
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00080000; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED
            return cp;
        }
    }
}
