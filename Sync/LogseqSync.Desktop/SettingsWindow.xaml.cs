using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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

    private static readonly (string Label, Func<CardStyle, string> Get, Action<CardStyle, string> Set)[] ColorSlots =
    [
        ("今日任务", c => c.TodayColor, (c, v) => c.TodayColor = v),
        ("重要·紧急", c => c.DoNowColor, (c, v) => c.DoNowColor = v),
        ("重要·不紧急", c => c.ScheduleColor, (c, v) => c.ScheduleColor = v),
        ("不重要·紧急", c => c.DelegateColor, (c, v) => c.DelegateColor = v),
        ("不重要·不紧急", c => c.EliminateColor, (c, v) => c.EliminateColor = v),
    ];

    private readonly DesktopSettingsStore _store;
    private readonly DesktopController _controller;
    private bool _allowClose;
    private bool _styleReady;
    private bool _suppressStyleSave;

    public SettingsWindow(DesktopSettingsStore store, DesktopController controller)
    {
        InitializeComponent();
        _store = store;
        _controller = controller;
        BuildRows();
        BuildCardStyle();
        _styleReady = true;
    }

    internal void AllowClose() => _allowClose = true;

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        BuildRows();
        BuildCardStyle();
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

    private void BuildCardStyle()
    {
        _suppressStyleSave = true;
        try
        {
            var cards = _store.Load().Cards;
            var opacity = CardStyle.NormalizeOpacity(cards.OpacityPercent);
            OpacitySlider.Value = opacity;
            OpacityValue.Text = $"{opacity}%";
            var defaults = new CardStyle();
            var rows = new List<ColorRow>();
            foreach (var slot in ColorSlots)
            {
                var fallback = slot.Get(defaults);
                var hex = CardStyle.NormalizeColor(slot.Get(cards), fallback);
                rows.Add(new ColorRow(slot.Label, hex, BrushFromHex(hex), slot.Set));
            }
            ColorItems.ItemsSource = rows;
        }
        finally
        {
            _suppressStyleSave = false;
        }
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityValue is null)
            return;
        var percent = CardStyle.NormalizeOpacity((int)Math.Round(e.NewValue));
        OpacityValue.Text = $"{percent}%";
        if (!_styleReady || _suppressStyleSave)
            return;
        SaveCards(cards => cards.OpacityPercent = percent);
    }

    private void ColorButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: ColorRow row })
            return;
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            Color = System.Drawing.ColorTranslator.FromHtml(row.Hex),
        };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
            return;
        var hex = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
        SaveCards(cards => row.Set(cards, hex));
        BuildCardStyle();
    }

    private void SaveCards(Action<CardStyle> mutate)
    {
        var settings = _store.Load();
        mutate(settings.Cards);
        try
        {
            _store.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 设置文件写失败时不让窗口崩溃
        }
        _controller.ReloadSettings();
    }

    private static SolidColorBrush BrushFromHex(string hex)
    {
        var rgb = int.Parse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture);
        return new SolidColorBrush(System.Windows.Media.Color.FromRgb(
            (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }

    private sealed record ColorRow(string Label, string Hex, SolidColorBrush SwatchBrush, Action<CardStyle, string> Set);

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
