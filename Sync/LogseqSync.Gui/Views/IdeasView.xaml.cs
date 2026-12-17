using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using LogseqSync.Core;

namespace LogseqSync.Gui.Views;

public partial class IdeasView : UserControl
{
    private Func<LogseqSyncService>? _serviceFactory;
    private Action? _onWroteToTududi;
    private readonly ObservableCollection<IdeaRow> _ideas = new();
    private bool _autoLoadDone;

    internal sealed record IdeaRow(string Id, string Date, string Text, string? BlockUuid, bool Parked)
    {
        public string JournalDate => Date;
        public string Preview => SingleLine(Text);

        private static string SingleLine(string text) =>
            text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
    }

    internal sealed record ProjectChoice(TududiProject? Project)
    {
        public string Name => Project?.Name ?? "无项目";
        public override string ToString() => Name;
    }

    internal sealed record TaskChoice(TududiTask? Task)
    {
        public string Name => Task?.Name ?? "请选择任务";
        public override string ToString() => Name;
    }

    internal sealed record ParentTaskChoice(TududiTask? Task)
    {
        public string Name => Task?.Name ?? "独立任务";
        public override string ToString() => Name;
    }

    public IdeasView()
    {
        InitializeComponent();
        IdeasList.ItemsSource = _ideas;
        SincePicker.SelectedDate = LogseqSyncService.DefaultIdeasSince(DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);
        UntilPicker.SelectedDate = DateTime.Today;
        TaskDue.SelectedDate = DateTime.Today;
        TaskPriority.ItemsSource = new[] { "不设置", "low", "medium", "high" };
        TaskPriority.SelectedIndex = 0;
        PopulateProjects(Array.Empty<TududiProject>());
        PopulateTasks(Array.Empty<TududiTask>());
        UpdateDestinationPanels();

        LoadButton.Click += LoadButton_Click;
        IdeasList.SelectionChanged += IdeasList_SelectionChanged;
        TaskRadio.Checked += Destination_Checked;
        CommentRadio.Checked += Destination_Checked;
        NoteRadio.Checked += Destination_Checked;
        ParkRadio.Checked += Destination_Checked;
        TaskButton.Click += CreateTaskButton_Click;
        CommentButton.Click += AddCommentButton_Click;
        NoteButton.Click += CreateNoteButton_Click;
        ParkButton.Click += ParkButton_Click;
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
            _ = LoadAsync();
        }
    }

    private void Destination_Checked(object sender, RoutedEventArgs e) => UpdateDestinationPanels();

    private void UpdateDestinationPanels()
    {
        if (TaskPanel is null || CommentPanel is null || NotePanel is null || ParkPanel is null
            || TaskRadio is null || CommentRadio is null || NoteRadio is null || ParkRadio is null)
            return;

        TaskPanel.Visibility = TaskRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        CommentPanel.Visibility = CommentRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        NotePanel.Visibility = NoteRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ParkPanel.Visibility = ParkRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void LoadButton_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        if (!LoadButton.IsEnabled)
            return;

        var showParked = ShowParkedCheck.IsChecked == true;
        if (!showParked && (SincePicker.SelectedDate is null || UntilPicker.SelectedDate is null))
        {
            ShowNotice("加载想法", "请选择起止日期", NoticeTone.Warning);
            return;
        }

        LoadButton.IsEnabled = false;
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
                if (showParked)
                {
                    var parked = await svc.ListParkedAsync();
                    _ideas.Clear();
                    foreach (var p in parked)
                        _ideas.Add(new IdeaRow(
                            p.Id,
                            "待考虑 " + (p.ParkedAt.Length >= 10 ? p.ParkedAt[..10] : p.ParkedAt),
                            p.Text,
                            p.BlockUuid,
                            true));
                    StatusText.Text = $"已加载 {parked.Count} 条待考虑";
                }
                else
                {
                    var ideas = await svc.ListIdeasAsync(
                        DateOnly.FromDateTime(SincePicker.SelectedDate!.Value),
                        DateOnly.FromDateTime(UntilPicker.SelectedDate!.Value));
                    _ideas.Clear();
                    foreach (var idea in ideas)
                        _ideas.Add(new IdeaRow(idea.BlockUuid, idea.JournalDate, idea.Text, idea.BlockUuid, false));
                    StatusText.Text = $"已加载 {ideas.Count} 条想法";
                }
                IdeasList.SelectedIndex = _ideas.Count > 0 ? 0 : -1;
                if (_ideas.Count == 0)
                    Prefill("");
                EmptyHint.Visibility = _ideas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                ShowError("加载想法失败", ex);
            }

            await LoadProjectsAsync(svc);
            await LoadTasksAsync(svc);
        }
        finally
        {
            LoadButton.IsEnabled = true;
        }
    }

    private LogseqSyncService GetService() =>
        _serviceFactory?.Invoke() ?? throw new SyncException("尚未初始化同步服务");

    private async Task LoadProjectsAsync(LogseqSyncService svc)
    {
        try
        {
            PopulateProjects(await svc.ListProjectsAsync());
        }
        catch (Exception ex)
        {
            PopulateProjects(Array.Empty<TududiProject>());
            ShowError("加载项目失败", ex);
        }
    }

    private async Task LoadTasksAsync(LogseqSyncService svc)
    {
        try
        {
            PopulateTasks(await svc.ListAssignableTasksAsync());
        }
        catch (Exception ex)
        {
            PopulateTasks(Array.Empty<TududiTask>());
            ShowError("加载任务失败", ex);
        }
    }

    private void PopulateProjects(IReadOnlyList<TududiProject> projects)
    {
        foreach (var combo in new[] { TaskProject, NoteProject })
        {
            combo.Items.Clear();
            combo.Items.Add(new ProjectChoice(null));
            foreach (var project in projects)
                combo.Items.Add(new ProjectChoice(project));
            combo.SelectedIndex = 0;
        }
    }

    private void PopulateTasks(IReadOnlyList<TududiTask> tasks)
    {
        CommentTask.Items.Clear();
        CommentTask.Items.Add(new TaskChoice(null));
        TaskParent.Items.Clear();
        TaskParent.Items.Add(new ParentTaskChoice(null));
        foreach (var task in tasks)
        {
            CommentTask.Items.Add(new TaskChoice(task));
            TaskParent.Items.Add(new ParentTaskChoice(task));
        }
        CommentTask.SelectedIndex = 0;
        TaskParent.SelectedIndex = 0;
    }

    private void IdeasList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IdeasList.SelectedItem is IdeaRow row)
            Prefill(row.Text);
    }

    private void Prefill(string text)
    {
        TaskTitle.Text = text;
        TaskNote.Text = "";
        CommentBody.Text = text;
        NoteTitle.Text = text;
        NoteContent.Text = text;
    }

    private IdeaRow? SelectedRow => IdeasList.SelectedItem as IdeaRow;

    private void RemoveIdea(IdeaRow row)
    {
        var index = _ideas.IndexOf(row);
        if (index < 0)
            return;

        _ideas.RemoveAt(index);
        EmptyHint.Visibility = _ideas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_ideas.Count == 0)
        {
            IdeasList.SelectedIndex = -1;
            Prefill("");
            return;
        }

        var next = Math.Min(index, _ideas.Count - 1);
        IdeasList.SelectedIndex = next;
        Prefill(_ideas[next].Text);
    }

    private async void CreateTaskButton_Click(object sender, RoutedEventArgs e)
    {
        var row = SelectedRow;
        if (row is null)
        {
            ShowSelectIdea();
            return;
        }

        string? due = null;
        if (TaskDueEnabled.IsChecked == true)
        {
            if (TaskDue.SelectedDate is null)
            {
                ShowNotice("创建任务", "请选择截止日期", NoticeTone.Warning);
                return;
            }
            due = TaskDue.SelectedDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        TaskButton.IsEnabled = false;
        try
        {
            var svc = GetService();
            var project = (TaskProject.SelectedItem as ProjectChoice)?.Project;
            var parentTask = (TaskParent.SelectedItem as ParentTaskChoice)?.Task?.Uid;
            var priority = TaskPriority.SelectedIndex <= 0 ? null : TaskPriority.SelectedItem as string;
            var created = await svc.PromoteAsync(
                row.BlockUuid,
                new PromoteRequest(TaskTitle.Text, project?.Name, due, priority, TaskNote.Text, parentTask));
            await FinishRowAsync(svc, row, $"已创建任务：{created.Name}");
        }
        catch (Exception ex)
        {
            ShowError("创建任务失败", ex);
        }
        finally
        {
            TaskButton.IsEnabled = true;
        }
    }

    private async void AddCommentButton_Click(object sender, RoutedEventArgs e)
    {
        var row = SelectedRow;
        if (row is null)
        {
            ShowSelectIdea();
            return;
        }
        if ((CommentTask.SelectedItem as TaskChoice)?.Task is not { } task)
        {
            ShowNotice("添加评论", "请先选择目标任务", NoticeTone.Warning);
            return;
        }

        CommentButton.IsEnabled = false;
        try
        {
            var svc = GetService();
            await svc.CommentAsync(row.BlockUuid, task.Uid, CommentBody.Text);
            await FinishRowAsync(svc, row, "已添加评论");
        }
        catch (Exception ex)
        {
            ShowError("添加评论失败", ex);
        }
        finally
        {
            CommentButton.IsEnabled = true;
        }
    }

    private async void CreateNoteButton_Click(object sender, RoutedEventArgs e)
    {
        var row = SelectedRow;
        if (row is null)
        {
            ShowSelectIdea();
            return;
        }

        NoteButton.IsEnabled = false;
        try
        {
            var svc = GetService();
            var project = (NoteProject.SelectedItem as ProjectChoice)?.Project;
            var created = await svc.CreateNoteAsync(row.BlockUuid, NoteTitle.Text, NoteContent.Text, project?.Name);
            await FinishRowAsync(svc, row, $"已创建笔记：{created.Title}");
        }
        catch (Exception ex)
        {
            ShowError("创建笔记失败", ex);
        }
        finally
        {
            NoteButton.IsEnabled = true;
        }
    }

    private async Task FinishRowAsync(LogseqSyncService svc, IdeaRow row, string status)
    {
        RemoveIdea(row);
        if (row.Parked)
        {
            try
            {
                await svc.UnparkAsync(row.Id);
            }
            catch (Exception ex)
            {
                ShowError("更新待考虑失败", ex);
            }
        }
        StatusText.Text = status;
        _onWroteToTududi?.Invoke();
    }

    private async void ParkButton_Click(object sender, RoutedEventArgs e)
    {
        var row = SelectedRow;
        if (row is null)
        {
            ShowSelectIdea();
            return;
        }
        if (row.Parked)
        {
            ShowNotice("放入待考虑", "该想法已在待考虑中", NoticeTone.Warning);
            return;
        }

        ParkButton.IsEnabled = false;
        try
        {
            var svc = GetService();
            await svc.ParkAsync(row.BlockUuid, null, "logseq");
            RemoveIdea(row);
            StatusText.Text = "已放入待考虑";
        }
        catch (Exception ex)
        {
            ShowError("放入待考虑失败", ex);
        }
        finally
        {
            ParkButton.IsEnabled = true;
        }
    }

    private void ShowSelectIdea() => ShowNotice("整理想法", "请先选择一条想法", NoticeTone.Warning);

    private void ShowNotice(string title, string message, NoticeTone tone) =>
        NoticeDialog.Show(Window.GetWindow(this), title, message, tone);

    private void ShowError(string title, Exception ex) =>
        NoticeDialog.Show(Window.GetWindow(this), title, ex.Message, NoticeTone.Error);
}
