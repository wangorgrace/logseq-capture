using System.Globalization;
using LogseqSync.Core;

namespace LogseqSync.Gui;

public sealed class IdeasTab : UserControl
{
    private readonly Func<LogseqSyncService> _serviceFactory;

    private readonly DateTimePicker _sincePicker = new() { Format = DateTimePickerFormat.Short, Width = 110 };
    private readonly DateTimePicker _untilPicker = new() { Format = DateTimePickerFormat.Short, Width = 110 };
    private readonly Button _loadButton = new() { Text = "加载想法", AutoSize = true };
    private readonly Label _statusLabel = new() { AutoSize = true, Anchor = AnchorStyles.Left };

    private readonly ListBox _ideasList = new() { Dock = DockStyle.Fill };
    private readonly List<IdeaBlock> _ideas = new();
    private bool _autoLoadDone;

    private readonly RadioButton _taskRadio = new() { Text = "新建任务", AutoSize = true, Checked = true };
    private readonly RadioButton _commentRadio = new() { Text = "加到已有任务的评论", AutoSize = true };
    private readonly RadioButton _noteRadio = new() { Text = "新建笔记", AutoSize = true };

    private readonly Panel _taskPanel = new() { Dock = DockStyle.Fill };
    private readonly Panel _commentPanel = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Panel _notePanel = new() { Dock = DockStyle.Fill, Visible = false };

    private readonly TextBox _taskTitle = new();
    private readonly ComboBox _taskProject = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly DateTimePicker _taskDue = new()
    {
        Format = DateTimePickerFormat.Short,
        ShowCheckBox = true,
        Checked = false,
    };
    private readonly ComboBox _taskPriority = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _taskNote = MultilineBox();
    private readonly Button _taskButton = new() { Text = "创建任务", AutoSize = true };

    private readonly ComboBox _commentTask = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _commentBody = MultilineBox();
    private readonly Button _commentButton = new() { Text = "添加评论", AutoSize = true };

    private readonly TextBox _noteTitle = new();
    private readonly TextBox _noteContent = MultilineBox();
    private readonly ComboBox _noteProject = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Button _noteButton = new() { Text = "创建笔记", AutoSize = true };

    public IdeasTab(Func<LogseqSyncService> serviceFactory)
    {
        _serviceFactory = serviceFactory ?? throw new ArgumentNullException(nameof(serviceFactory));

        _sincePicker.Value = LogseqSyncService.DefaultIdeasSince(DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);
        _untilPicker.Value = DateTime.Today;
        _taskPriority.Items.AddRange(new object[] { "不设置", "low", "medium", "high" });
        _taskPriority.SelectedIndex = 0;
        PopulateProjects(Array.Empty<TududiProject>());
        PopulateTasks(Array.Empty<TududiTask>());

        BuildLayout();

        _loadButton.Click += LoadButton_Click;
        _ideasList.SelectedIndexChanged += IdeasList_SelectedIndexChanged;
        _taskRadio.CheckedChanged += DestinationCheckedChanged;
        _commentRadio.CheckedChanged += DestinationCheckedChanged;
        _noteRadio.CheckedChanged += DestinationCheckedChanged;
        _taskButton.Click += CreateTaskButton_Click;
        _commentButton.Click += AddCommentButton_Click;
        _noteButton.Click += CreateNoteButton_Click;

        UpdateDestinationPanels();
    }

    private static TextBox MultilineBox() => new()
    {
        Multiline = true,
        ScrollBars = ScrollBars.Vertical,
    };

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
        top.Controls.Add(new Label { Text = "从", AutoSize = true, Anchor = AnchorStyles.Left });
        top.Controls.Add(_sincePicker);
        top.Controls.Add(new Label { Text = "到", AutoSize = true, Anchor = AnchorStyles.Left });
        top.Controls.Add(_untilPicker);
        top.Controls.Add(_loadButton);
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
        listPanel.Controls.Add(_ideasList);
        content.Controls.Add(listPanel, 0, 0);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
        };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var radios = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 8),
        };
        radios.Controls.Add(_taskRadio);
        radios.Controls.Add(_commentRadio);
        radios.Controls.Add(_noteRadio);
        right.Controls.Add(radios, 0, 0);

        var panels = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
        panels.Controls.Add(_notePanel);
        panels.Controls.Add(_commentPanel);
        panels.Controls.Add(_taskPanel);
        right.Controls.Add(panels, 0, 1);

        BuildTaskPanel();
        BuildCommentPanel();
        BuildNotePanel();

        content.Controls.Add(right, 1, 0);
        root.Controls.Add(content, 0, 1);
        Controls.Add(root);
    }

    private void BuildTaskPanel()
    {
        var form = CreateForm();
        AddField(form, "标题", _taskTitle);
        AddField(form, "项目", _taskProject);
        AddField(form, "截止日期", _taskDue);
        AddField(form, "优先级", _taskPriority);
        AddField(form, "备注", _taskNote, 140);
        AddButton(form, _taskButton);
        _taskPanel.Controls.Add(form);
    }

    private void BuildCommentPanel()
    {
        var form = CreateForm();
        AddField(form, "任务", _commentTask);
        AddField(form, "评论内容", _commentBody, 140);
        AddButton(form, _commentButton);
        _commentPanel.Controls.Add(form);
    }

    private void BuildNotePanel()
    {
        var form = CreateForm();
        AddField(form, "标题", _noteTitle);
        AddField(form, "内容", _noteContent, 140);
        AddField(form, "项目", _noteProject);
        AddButton(form, _noteButton);
        _notePanel.Controls.Add(form);
    }

    private static TableLayoutPanel CreateForm()
    {
        var form = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            AutoSize = true,
            Padding = new Padding(8),
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return form;
    }

    private static void AddField(TableLayoutPanel form, string label, Control control, int? height = null)
    {
        var row = form.RowCount++;
        form.RowStyles.Add(height.HasValue
            ? new RowStyle(SizeType.Absolute, height.Value)
            : new RowStyle(SizeType.AutoSize));
        if (height.HasValue)
            control.Dock = DockStyle.Fill;
        else
            control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        form.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        form.Controls.Add(control, 1, row);
    }

    private static void AddButton(TableLayoutPanel form, Button button)
    {
        var row = form.RowCount++;
        form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        form.Controls.Add(button, 1, row);
    }

    private void UpdateDestinationPanels()
    {
        _taskPanel.Visible = _taskRadio.Checked;
        _commentPanel.Visible = _commentRadio.Checked;
        _notePanel.Visible = _noteRadio.Checked;
        if (_taskPanel.Visible) _taskPanel.BringToFront();
        else if (_commentPanel.Visible) _commentPanel.BringToFront();
        else if (_notePanel.Visible) _notePanel.BringToFront();
    }

    private void DestinationCheckedChanged(object? sender, EventArgs e) => UpdateDestinationPanels();

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && !_autoLoadDone)
        {
            _autoLoadDone = true;
            _ = LoadAsync();
        }
    }

    private async void LoadButton_Click(object? sender, EventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        if (!_loadButton.Enabled)
            return;
        _loadButton.Enabled = false;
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
                var ideas = await svc.ListIdeasAsync(
                    DateOnly.FromDateTime(_sincePicker.Value),
                    DateOnly.FromDateTime(_untilPicker.Value));
                _ideas.Clear();
                _ideas.AddRange(ideas);
                _ideasList.BeginUpdate();
                _ideasList.Items.Clear();
                foreach (var idea in ideas)
                    _ideasList.Items.Add($"{idea.JournalDate} · {SingleLine(idea.Text)}");
                _ideasList.EndUpdate();
                _ideasList.SelectedIndex = ideas.Count > 0 ? 0 : -1;
                if (ideas.Count == 0)
                    Prefill("");
                _statusLabel.Text = $"已加载 {ideas.Count} 条想法";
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
            _loadButton.Enabled = true;
        }
    }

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
        foreach (var combo in new[] { _taskProject, _noteProject })
        {
            combo.BeginUpdate();
            combo.Items.Clear();
            combo.Items.Add("无项目");
            foreach (var project in projects)
                combo.Items.Add(project);
            combo.DisplayMember = "Name";
            combo.SelectedIndex = 0;
            combo.EndUpdate();
        }
    }

    private void PopulateTasks(IReadOnlyList<TududiTask> tasks)
    {
        _commentTask.BeginUpdate();
        _commentTask.Items.Clear();
        _commentTask.Items.Add("请选择任务");
        foreach (var task in tasks)
            _commentTask.Items.Add(task);
        _commentTask.DisplayMember = "Name";
        _commentTask.SelectedIndex = 0;
        _commentTask.EndUpdate();
    }

    private void IdeasList_SelectedIndexChanged(object? sender, EventArgs e)
    {
        var index = _ideasList.SelectedIndex;
        if (index >= 0 && index < _ideas.Count)
            Prefill(_ideas[index].Text);
    }

    private void Prefill(string text)
    {
        _taskTitle.Text = text;
        _taskNote.Text = "";
        _commentBody.Text = text;
        _noteTitle.Text = text;
        _noteContent.Text = text;
    }

    private IdeaBlock? SelectedIdea
    {
        get
        {
            var index = _ideasList.SelectedIndex;
            return index >= 0 && index < _ideas.Count ? _ideas[index] : null;
        }
    }

    private void RemoveIdea(IdeaBlock idea)
    {
        var index = _ideas.IndexOf(idea);
        if (index < 0)
            return;

        _ideas.RemoveAt(index);
        _ideasList.Items.RemoveAt(index);
        if (_ideas.Count == 0)
        {
            _ideasList.SelectedIndex = -1;
            Prefill("");
            return;
        }

        var next = Math.Min(index, _ideas.Count - 1);
        _ideasList.SelectedIndex = next;
        Prefill(_ideas[next].Text);
    }

    private async void CreateTaskButton_Click(object? sender, EventArgs e)
    {
        var idea = SelectedIdea;
        if (idea is null)
        {
            ShowSelectIdea();
            return;
        }

        _taskButton.Enabled = false;
        try
        {
            var svc = _serviceFactory();
            var project = _taskProject.SelectedItem as TududiProject;
            var priority = _taskPriority.SelectedIndex <= 0 ? null : _taskPriority.SelectedItem as string;
            var due = _taskDue.Checked
                ? _taskDue.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : null;
            var created = await svc.PromoteAsync(
                idea.BlockUuid,
                new PromoteRequest(_taskTitle.Text, project?.Name, due, priority, _taskNote.Text));
            RemoveIdea(idea);
            _statusLabel.Text = $"已创建任务：{created.Name}";
        }
        catch (Exception ex)
        {
            ShowError("创建任务失败", ex);
        }
        finally
        {
            _taskButton.Enabled = true;
        }
    }

    private async void AddCommentButton_Click(object? sender, EventArgs e)
    {
        var idea = SelectedIdea;
        if (idea is null)
        {
            ShowSelectIdea();
            return;
        }
        if (_commentTask.SelectedItem is not TududiTask task)
        {
            MessageBox.Show(this, "请先选择目标任务", "添加评论", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _commentButton.Enabled = false;
        try
        {
            var svc = _serviceFactory();
            await svc.CommentAsync(idea.BlockUuid, task.Uid, _commentBody.Text);
            RemoveIdea(idea);
            _statusLabel.Text = "已添加评论";
        }
        catch (Exception ex)
        {
            ShowError("添加评论失败", ex);
        }
        finally
        {
            _commentButton.Enabled = true;
        }
    }

    private async void CreateNoteButton_Click(object? sender, EventArgs e)
    {
        var idea = SelectedIdea;
        if (idea is null)
        {
            ShowSelectIdea();
            return;
        }

        _noteButton.Enabled = false;
        try
        {
            var svc = _serviceFactory();
            var project = _noteProject.SelectedItem as TududiProject;
            var created = await svc.CreateNoteAsync(
                idea.BlockUuid, _noteTitle.Text, _noteContent.Text, project?.Name);
            RemoveIdea(idea);
            _statusLabel.Text = $"已创建笔记：{created.Title}";
        }
        catch (Exception ex)
        {
            ShowError("创建笔记失败", ex);
        }
        finally
        {
            _noteButton.Enabled = true;
        }
    }

    private void ShowSelectIdea() =>
        MessageBox.Show(this, "请先选择一条想法", "整理想法", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private void ShowError(string title, Exception ex) =>
        MessageBox.Show(this, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);

    private static string SingleLine(string text) =>
        text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
}
