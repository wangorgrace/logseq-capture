using LogseqSync.Core;

namespace LogseqSync.Gui;

public sealed class CompletedTab : UserControl
{
    private readonly Func<LogseqSyncService> _serviceFactory;

    private readonly Button _refreshButton = new() { Text = "刷新", AutoSize = true };
    private readonly Label _statusLabel = new() { AutoSize = true, Anchor = AnchorStyles.Left };

    private readonly ListBox _tasksList = new() { Dock = DockStyle.Fill };
    private readonly List<CompletedTaskItem> _tasks = new();
    private bool _autoLoadDone;

    private readonly TextBox _noteBox = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill,
    };
    private readonly TextBox _summaryBox = new()
    {
        Multiline = true,
        AcceptsReturn = true,
        ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill,
    };
    private readonly Button _writeBackButton = new() { Text = "写回 Logseq", AutoSize = true };

    public CompletedTab(Func<LogseqSyncService> serviceFactory)
    {
        _serviceFactory = serviceFactory ?? throw new ArgumentNullException(nameof(serviceFactory));

        BuildLayout();

        _refreshButton.Click += RefreshButton_Click;
        _tasksList.SelectedIndexChanged += TasksList_SelectedIndexChanged;
        _writeBackButton.Click += WriteBackButton_Click;
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(8),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 8),
        };
        top.Controls.Add(_refreshButton);
        top.Controls.Add(_statusLabel);
        root.Controls.Add(top, 0, 0);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var listPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 8, 0) };
        listPanel.Controls.Add(_tasksList);
        content.Controls.Add(listPanel, 0, 0);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
            Margin = new Padding(0),
        };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        right.Controls.Add(new Label { Text = "备注", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        right.Controls.Add(_noteBox, 1, 0);
        right.Controls.Add(new Label { Text = "总结", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        right.Controls.Add(_summaryBox, 1, 1);
        right.Controls.Add(_writeBackButton, 1, 2);

        content.Controls.Add(right, 1, 0);
        root.Controls.Add(content, 0, 1);
        Controls.Add(root);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && !_autoLoadDone)
        {
            _autoLoadDone = true;
            _ = RefreshAsync();
        }
    }

    private async void RefreshButton_Click(object? sender, EventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (!_refreshButton.Enabled)
            return;
        _refreshButton.Enabled = false;
        try
        {
            LogseqSyncService svc;
            try
            {
                svc = _serviceFactory();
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
                _tasks.AddRange(result.Tasks);
                _tasksList.BeginUpdate();
                _tasksList.Items.Clear();
                foreach (var task in result.Tasks)
                    _tasksList.Items.Add($"{task.Name} · {task.JournalDate}");
                _tasksList.EndUpdate();
                _tasksList.SelectedIndex = result.Tasks.Count > 0 ? 0 : -1;
                if (result.Tasks.Count == 0)
                    _noteBox.Text = "";
                _statusLabel.Text = $"待回写 {result.Tasks.Count} 项";

                if (result.Skipped.Count > 0)
                {
                    var details = string.Join(
                        Environment.NewLine,
                        result.Skipped.Select(s => $"{s.Identifier}：{s.Reason}"));
                    MessageBox.Show(this, details, "部分任务被跳过", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                ShowError("加载待回写任务失败", ex);
            }
        }
        finally
        {
            _refreshButton.Enabled = true;
        }
    }

    private void TasksList_SelectedIndexChanged(object? sender, EventArgs e)
    {
        var index = _tasksList.SelectedIndex;
        _noteBox.Text = index >= 0 && index < _tasks.Count ? _tasks[index].Note : "";
    }

    private async void WriteBackButton_Click(object? sender, EventArgs e)
    {
        var index = _tasksList.SelectedIndex;
        if (index < 0 || index >= _tasks.Count || string.IsNullOrWhiteSpace(_summaryBox.Text))
        {
            MessageBox.Show(this, "请选择任务并填写总结", "写回 Logseq", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var item = _tasks[index];
        _writeBackButton.Enabled = false;
        _refreshButton.Enabled = false;
        try
        {
            var svc = _serviceFactory();
            await svc.WriteBackAsync(item.TaskUid, _summaryBox.Text);
            var currentIndex = _tasks.IndexOf(item);
            if (currentIndex >= 0)
            {
                _tasks.RemoveAt(currentIndex);
                _tasksList.Items.RemoveAt(currentIndex);
            }
            _tasksList.SelectedIndex = -1;
            _noteBox.Text = "";
            _summaryBox.Text = "";
            _statusLabel.Text = $"已写回：{item.Name}";
        }
        catch (Exception ex)
        {
            ShowError("写回 Logseq 失败", ex);
        }
        finally
        {
            _writeBackButton.Enabled = true;
            _refreshButton.Enabled = true;
        }
    }

    private void ShowError(string title, Exception ex) =>
        MessageBox.Show(this, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
}
