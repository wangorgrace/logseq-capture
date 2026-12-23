using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LogseqSync.Core;
using Panel = System.Windows.Controls.Panel;
using Brush = System.Windows.Media.Brush;
using Orientation = System.Windows.Controls.Orientation;

namespace LogseqSync.Desktop;

internal partial class DesktopWindow : Window
{
    private static readonly string[] Weekdays = ["一", "二", "三", "四", "五", "六", "日"];
    private const double IconReserve = 160;
    private const double RightReserve = 48;

    public DesktopMonitor Monitor { get; }

    private IntPtr _hwnd;

    internal DesktopWindow(DesktopMonitor monitor)
    {
        Monitor = monitor;
        InitializeComponent();
        // WPF 以 DIP 定位：按目标显示器缩放把物理像素屏面积换算成 DIP，Loaded 后 Attach 再用物理像素精确覆盖
        var scale = DesktopLayer.GetScale(monitor.Bounds);
        Left = monitor.Bounds.X / scale;
        Top = monitor.Bounds.Y / scale;
        Width = monitor.Bounds.Width / scale;
        Height = monitor.Bounds.Height / scale;
        Loaded += OnLoaded;
        DpiChanged += (_, _) => Reposition();
        Closed += (_, _) => _hwnd = IntPtr.Zero;
    }

    internal IntPtr Handle => _hwnd;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
    }

    internal bool Attach(IntPtr host)
    {
        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;
        return _hwnd != IntPtr.Zero && DesktopLayer.Attach(_hwnd, Monitor, host);
    }

    private void Reposition()
    {
        if (_hwnd == IntPtr.Zero || Dispatcher.HasShutdownStarted)
            return;
        // WPF 处理完 WM_DPICHANGED 后，再按物理像素重新铺满该屏
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            if (_hwnd != IntPtr.Zero)
                DesktopLayer.Position(_hwnd, Monitor);
        }));
    }

    internal void ShowContent(DesktopContent content, DesktopSnapshot? snapshot, string? statusText)
    {
        ContentHost.Children.Clear();
        ContentHost.Children.Add(snapshot is null ? EmptyHint() : View(content, snapshot));
        StatusLine.Text = statusText;
        StatusLine.Visibility = statusText is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private UIElement View(DesktopContent content, DesktopSnapshot snapshot)
    {
        FrameworkElement view = content switch
        {
            DesktopContent.TodayTasks => TodayCard(snapshot, 480),
            DesktopContent.EisenhowerMatrix => Matrix(snapshot, 420),
            DesktopContent.Both => Both(snapshot),
            _ => EmptyHint(),
        };
        // 全限定：实例方法里简单名 HorizontalAlignment 会按 Color-Color 规则绑到本类实例属性
        view.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        return view;
    }

    private static TextBlock EmptyHint() => Text("无待显示内容", 17, "InkSubtleBrush");

    private Border TodayCard(DesktopSnapshot snapshot, double width)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var card = NewCard(width);
        var stack = new StackPanel();
        stack.Children.Add(Text(DateHeader(today), 13, "InkSubtleBrush"));
        var title = Text("今日任务", 22, "InkBrush", FontWeights.SemiBold);
        title.Margin = new Thickness(0, 2, 0, 12);
        stack.Children.Add(title);

        var limited = DesktopSnapshotBuilder.Limit(snapshot.TodayTasks, 8);
        if (limited.Items.Count == 0)
        {
            stack.Children.Add(Text("无", 17, "InkSubtleBrush"));
        }
        else
        {
            foreach (var task in limited.Items)
            {
                var row = new TextBlock
                {
                    FontSize = 17,
                    Foreground = Brush("InkMutedBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, 0, 6),
                };
                row.Inlines.Add(new Run("☐ " + task.Name));
                if (task.DueDate is { } due && due < today)
                    row.Inlines.Add(new Run("  " + due.ToString("M-d", CultureInfo.InvariantCulture))
                    {
                        Foreground = Brush("WarningBrush"),
                    });
                stack.Children.Add(row);
            }
        }
        AddOverflow(stack, limited.HiddenCount);
        card.Child = stack;
        return card;
    }

    private UniformGrid Matrix(DesktopSnapshot snapshot, double cellWidth)
    {
        var grid = new UniformGrid { Rows = 2, Columns = 2 };
        grid.Children.Add(Quadrant("重要·紧急", snapshot.DoNow, cellWidth));
        grid.Children.Add(Quadrant("重要·不紧急", snapshot.Schedule, cellWidth));
        grid.Children.Add(Quadrant("不重要·紧急", snapshot.Delegate, cellWidth));
        grid.Children.Add(Quadrant("不重要·不紧急", snapshot.Eliminate, cellWidth));
        return grid;
    }

    private Border Quadrant(string title, IReadOnlyList<DesktopTaskItem> items, double width)
    {
        var card = NewCard(width);
        card.Margin = new Thickness(8);
        var stack = new StackPanel();
        var head = Text(title, 16, "InkBrush", FontWeights.SemiBold);
        head.Margin = new Thickness(0, 0, 0, 10);
        stack.Children.Add(head);

        var limited = DesktopSnapshotBuilder.Limit(items, 4);
        if (limited.Items.Count == 0)
        {
            stack.Children.Add(Text("无", 16, "InkSubtleBrush"));
        }
        else
        {
            foreach (var task in limited.Items)
            {
                var row = Text(task.Name, 16, "InkMutedBrush");
                row.Margin = new Thickness(0, 0, 0, 5);
                stack.Children.Add(row);
            }
        }
        AddOverflow(stack, limited.HiddenCount);
        card.Child = stack;
        return card;
    }

    private Panel Both(DesktopSnapshot snapshot)
    {
        var available = ActualWidth > 0 ? ActualWidth - IconReserve - RightReserve : Monitor.Bounds.Width;
        var total = Math.Min(1400, Math.Max(640, available));
        var todayWidth = Math.Round(total / 3.0);
        var cellWidth = Math.Round((total - todayWidth - 32) / 2.0);

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(TodayCard(snapshot, todayWidth));
        var matrix = Matrix(snapshot, cellWidth);
        matrix.Margin = new Thickness(16, 0, 0, 0);
        matrix.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(matrix);
        return panel;
    }

    private static Border NewCard(double width) => new()
    {
        Width = width,
        Background = Brush("Surface1Brush"),
        BorderBrush = Brush("HairlineBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(20, 16, 20, 18),
    };

    private static void AddOverflow(Panel panel, int hidden)
    {
        if (hidden <= 0)
            return;
        var text = Text($"+{hidden} 项未显示", 13, "InkSubtleBrush");
        text.Margin = new Thickness(0, 4, 0, 0);
        panel.Children.Add(text);
    }

    private static string DateHeader(DateOnly date) =>
        $"{date.Month}月{date.Day}日 周{Weekdays[((int)date.DayOfWeek + 6) % 7]}";

    private static TextBlock Text(string value, double size, string color, FontWeight? weight = null)
    {
        var block = new TextBlock
        {
            Text = value,
            FontSize = size,
            Foreground = Brush(color),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (weight is not null)
            block.FontWeight = weight.Value;
        return block;
    }

    private static Brush Brush(string key) => (Brush)System.Windows.Application.Current.FindResource(key);
}
