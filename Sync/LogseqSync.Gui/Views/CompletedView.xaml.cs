using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using LogseqSync.Core;

namespace LogseqSync.Gui.Views;

public partial class CompletedView : UserControl
{
    private Func<LogseqSyncService>? _serviceFactory;
    private Action? _onWroteToTududi;
    private readonly ObservableCollection<CompletedTaskItem> _tasks = new();
    private bool _autoLoadDone;
    private bool _writeBackInProgress;

    public CompletedView()
    {
        InitializeComponent();
        TasksList.ItemsSource = _tasks;

        RefreshButton.Click += RefreshButton_Click;
        TasksList.SelectionChanged += TasksList_SelectionChanged;
        WriteBackButton.Click += WriteBackButton_Click;
        IsVisibleChanged += OnIsVisibleChanged;
    }

    public void Initialize(Func<LogseqSyncService> serviceFactory, Action onWroteToTududi)
    {
        _serviceFactory = serviceFactory ?? throw new ArgumentNullException(nameof(serviceFactory));
        _onWroteToTududi = onWroteToTududi ?? throw new ArgumentNullException(nameof(onWroteToTududi));
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && !_autoLoadDone && _serviceFactory is not null)
        {
            _autoLoadDone = true;
            _ = RefreshAsync();
        }
    }

    private LogseqSyncService GetService() =>
        _serviceFactory?.Invoke() ?? throw new SyncException("尚未初始化同步服务");

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (!RefreshButton.IsEnabled || _writeBackInProgress)
            return;

        RefreshButton.IsEnabled = false;
        try
        {
            LogseqSyncService svc;
            try
            {
                svc = GetService();
            }
            catch (Exception ex)
            {
                ShowError("加载失败", ex);
                return;
            }

            try
            {
                var result = await svc.ListCompletedAsync();
                _tasks.Clear();
                foreach (var task in result.Tasks)
                    _tasks.Add(task);
                TasksList.SelectedIndex = _tasks.Count > 0 ? 0 : -1;
                EmptyHint.Visibility = _tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (_tasks.Count == 0)
                    NoteBox.Text = "";
                StatusText.Text = $"待回写 {result.Tasks.Count} 项";

                if (result.Skipped.Count > 0)
                {
                    var details = string.Join(
                        Environment.NewLine,
                        result.Skipped.Select(s => $"{s.Identifier}：{s.Reason}"));
                    NoticeDialog.Show(Window.GetWindow(this), "部分任务被跳过", details, NoticeTone.Warning);
                }
            }
            catch (Exception ex)
            {
                ShowError("加载待回写任务失败", ex);
            }
        }
        finally
        {
            RefreshButton.IsEnabled = !_writeBackInProgress;
        }
    }

    private void TasksList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        NoteBox.Text = (TasksList.SelectedItem as CompletedTaskItem)?.Note ?? "";
    }

    private async void WriteBackButton_Click(object sender, RoutedEventArgs e)
    {
        if (TasksList.SelectedItem is not CompletedTaskItem item || string.IsNullOrWhiteSpace(SummaryBox.Text))
        {
            NoticeDialog.Show(Window.GetWindow(this), "写回 Logseq", "请选择任务并填写总结", NoticeTone.Warning);
            return;
        }

        var summary = SummaryBox.Text;
        _writeBackInProgress = true;
        WriteBackButton.IsEnabled = false;
        RefreshButton.IsEnabled = false;
        try
        {
            var svc = GetService();
            await svc.WriteBackAsync(item.TaskUid, summary);
            var currentIndex = _tasks.IndexOf(item);
            if (currentIndex >= 0)
                _tasks.RemoveAt(currentIndex);
            EmptyHint.Visibility = _tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TasksList.SelectedIndex = -1;
            NoteBox.Text = "";
            SummaryBox.Text = "";
            StatusText.Text = $"已写回：{item.Name}";
            _onWroteToTududi?.Invoke();
        }
        catch (Exception ex)
        {
            ShowError("写回 Logseq 失败", ex);
        }
        finally
        {
            _writeBackInProgress = false;
            WriteBackButton.IsEnabled = true;
            RefreshButton.IsEnabled = true;
        }
    }

    private void ShowError(string title, Exception ex) =>
        NoticeDialog.Show(Window.GetWindow(this), title, ex.Message, NoticeTone.Error);
}
