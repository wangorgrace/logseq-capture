using System.IO;
using System.Windows;
using System.Windows.Controls;
using LogseqSync.Core;

namespace LogseqSync.Desktop;

public partial class SettingsWindow : Window
{
    private static readonly ContentOption[] ContentOptions =
    [
        new(DesktopContent.None, "不显示"),
        new(DesktopContent.TodayTasks, "今日任务"),
        new(DesktopContent.EisenhowerMatrix, "艾森豪威尔矩阵"),
        new(DesktopContent.Both, "两者"),
    ];

    private readonly DesktopSettingsStore _store;
    private readonly DesktopController _controller;
    private bool _allowClose;

    public SettingsWindow(DesktopSettingsStore store, DesktopController controller)
    {
        InitializeComponent();
        _store = store;
        _controller = controller;
        BuildRows();
    }

    internal void AllowClose() => _allowClose = true;

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        BuildRows();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    private void BuildRows()
    {
        MonitorItems.Items.Clear();
        var settings = _store.Load();
        foreach (var monitor in Monitors.All())
        {
            MonitorItems.Items.Add(new MonitorRow(monitor, DesktopSettingsStore.EffectiveContent(settings, monitor.DeviceName, monitor.IsPrimary)));
        }
    }

    private void Combo_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not MonitorRow row)
            return;
        combo.SelectedValue = row.SelectedValue;
        row.Ready = true;
    }

    private void Combo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not MonitorRow row || !row.Ready)
            return;
        if (combo.SelectedValue is DesktopContent content)
            SaveMonitorContent(row.Monitor.DeviceName, content);
    }

    private void SaveMonitorContent(string deviceName, DesktopContent content)
    {
        var settings = _store.Load();
        settings.Monitors[deviceName] = content;
        try
        {
            _store.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 设置文件写失败时保留内存中的界面选择，不让窗口崩溃
        }
        _controller.ReloadSettings();
    }

    private sealed record ContentOption(DesktopContent Value, string Label);

    private sealed class MonitorRow
    {
        public MonitorRow(DesktopMonitor monitor, DesktopContent selectedValue)
        {
            Monitor = monitor;
            SelectedValue = selectedValue;
            Title = (monitor.IsPrimary ? "主屏 · " : "") + monitor.DeviceName;
            Detail = $"{monitor.Bounds.Width}×{monitor.Bounds.Height}";
        }

        public DesktopMonitor Monitor { get; }
        public DesktopContent SelectedValue { get; }
        public string Title { get; }
        public string Detail { get; }
        public IReadOnlyList<ContentOption> Options => ContentOptions;
        public bool Ready { get; set; }
    }
}
