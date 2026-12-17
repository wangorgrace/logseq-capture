using LogseqSync.Core;
using LogseqSync.Core.Clients;

namespace LogseqSync.Tests;

public sealed class FakeTududiClient : ITududiClient
{
    public List<TududiProject> Projects { get; } = [];
    public List<TududiTask> Tasks { get; } = [];
    public List<NewTask> CreatedTasks { get; } = [];
    public List<(string TaskUid, string Body, CreatedComment Result)> CreatedComments { get; } = [];
    public List<(NewNote Note, CreatedNote Result)> CreatedNotes { get; } = [];
    public List<string> ListProjectsCalls { get; } = [];
    public List<string> ListTasksCalls { get; } = [];
    public List<string> GetTaskCalls { get; } = [];

    public Func<IReadOnlyList<TududiProject>>? OnListProjects { get; set; }
    public Func<IReadOnlyList<TududiTask>>? OnListTasks { get; set; }
    public Func<string, TududiTask?>? OnGetTask { get; set; }
    public Func<NewTask, CreatedTask>? OnCreateTask { get; set; }
    public Func<string, string, CreatedComment>? OnCreateComment { get; set; }
    public Func<NewNote, CreatedNote>? OnCreateNote { get; set; }

    private int _nextTaskId = 1;
    private int _nextTaskUid = 1;

    public Task<IReadOnlyList<TududiProject>> ListProjectsAsync(CancellationToken ct = default)
    {
        ListProjectsCalls.Add("ListProjects");
        return Task.FromResult(OnListProjects?.Invoke() ?? (IReadOnlyList<TududiProject>)Projects.ToList());
    }

    public Task<IReadOnlyList<TududiTask>> ListTasksAsync(CancellationToken ct = default)
    {
        ListTasksCalls.Add("ListTasks");
        return Task.FromResult(OnListTasks?.Invoke() ?? (IReadOnlyList<TududiTask>)Tasks.ToList());
    }

    public Task<TududiTask?> GetTaskAsync(string idOrUid, CancellationToken ct = default)
    {
        GetTaskCalls.Add(idOrUid);
        if (OnGetTask is not null)
            return Task.FromResult(OnGetTask(idOrUid));
        return Task.FromResult(Tasks.FirstOrDefault(t =>
            t.Uid == idOrUid || t.Id.ToString() == idOrUid));
    }

    public Task<CreatedTask> CreateTaskAsync(NewTask task, CancellationToken ct = default)
    {
        CreatedTasks.Add(task);
        var created = OnCreateTask?.Invoke(task)
            ?? new CreatedTask($"task-uid-{_nextTaskUid++}", _nextTaskId++, task.Name);
        if (OnCreateTask is null)
            Tasks.Add(new TududiTask(created.Uid, created.Id, created.Name, task.Note, "pending", task.ProjectId));
        return Task.FromResult(created);
    }

    public Task<CreatedComment> CreateCommentAsync(string taskUid, string body, CancellationToken ct = default)
    {
        var created = OnCreateComment?.Invoke(taskUid, body)
            ?? new CreatedComment($"comment-uid-{Guid.NewGuid():N}", taskUid);
        CreatedComments.Add((taskUid, body, created));
        return Task.FromResult(created);
    }

    public Task<CreatedNote> CreateNoteAsync(NewNote note, CancellationToken ct = default)
    {
        var created = OnCreateNote?.Invoke(note)
            ?? new CreatedNote($"note-uid-{Guid.NewGuid():N}", note.Title);
        CreatedNotes.Add((note, created));
        return Task.FromResult(created);
    }
}

public sealed class FakeLogseqClient : ILogseqClient
{
    public string GraphName { get; set; } = "test-graph";
    public Dictionary<string, LogseqBlock> Blocks { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<DateOnly, List<LogseqBlock>> Journals { get; } = [];
    public List<DateOnly> JournalRequests { get; } = [];
    public List<string> GetBlockCalls { get; } = [];
    public List<(string BlockUuid, string PropertyName, string Value)> UpsertedProperties { get; } = [];
    public List<(string BlockUuid, string PropertyName)> RemovedProperties { get; } = [];
    public List<(string ParentBlockUuid, string Content, string NewUuid)> InsertedChildren { get; } = [];

    public Func<string>? OnGetGraphName { get; set; }
    public Func<string, LogseqBlock?>? OnGetBlock { get; set; }
    public Func<DateOnly, IReadOnlyList<LogseqBlock>>? OnGetJournal { get; set; }
    public Action<string, string, string>? OnUpsertProperty { get; set; }
    public Action<string, string>? OnRemoveProperty { get; set; }
    public Func<string, string, string>? OnInsertChild { get; set; }

    public Task<string> GetCurrentGraphNameAsync(CancellationToken ct = default) =>
        Task.FromResult(OnGetGraphName?.Invoke() ?? GraphName);

    public Task<LogseqBlock?> GetBlockAsync(string blockUuid, CancellationToken ct = default)
    {
        GetBlockCalls.Add(blockUuid);
        if (OnGetBlock is not null)
            return Task.FromResult(OnGetBlock(blockUuid));
        return Task.FromResult(Blocks.TryGetValue(blockUuid, out var block) ? block : null);
    }

    public Task<IReadOnlyList<LogseqBlock>> GetJournalTopLevelBlocksAsync(DateOnly date, CancellationToken ct = default)
    {
        JournalRequests.Add(date);
        if (OnGetJournal is not null)
            return Task.FromResult(OnGetJournal(date));
        return Task.FromResult(
            Journals.TryGetValue(date, out var blocks) ? (IReadOnlyList<LogseqBlock>)blocks.ToList() : []);
    }

    public Task UpsertBlockPropertyAsync(string blockUuid, string propertyName, string value, CancellationToken ct = default)
    {
        UpsertedProperties.Add((blockUuid, propertyName, value));
        OnUpsertProperty?.Invoke(blockUuid, propertyName, value);
        if (OnUpsertProperty is null && Blocks.TryGetValue(blockUuid, out var block))
        {
            var props = new Dictionary<string, string>(block.Properties, StringComparer.OrdinalIgnoreCase)
            {
                [propertyName] = value,
            };
            Blocks[blockUuid] = block with { Properties = props };
        }
        return Task.CompletedTask;
    }

    public Task RemoveBlockPropertyAsync(string blockUuid, string propertyName, CancellationToken ct = default)
    {
        RemovedProperties.Add((blockUuid, propertyName));
        if (OnRemoveProperty is not null)
        {
            OnRemoveProperty(blockUuid, propertyName);
            return Task.CompletedTask;
        }
        if (Blocks.TryGetValue(blockUuid, out var block))
        {
            var props = new Dictionary<string, string>(block.Properties, StringComparer.OrdinalIgnoreCase);
            foreach (var key in props.Keys.Where(k => string.Equals(k, propertyName, StringComparison.OrdinalIgnoreCase)).ToList())
                props.Remove(key);
            Blocks[blockUuid] = block with { Properties = props };
        }
        return Task.CompletedTask;
    }

    public Task<string> InsertChildBlockAsync(string parentBlockUuid, string content, CancellationToken ct = default)
    {
        var newUuid = OnInsertChild is not null
            ? OnInsertChild(parentBlockUuid, content)
            : Guid.NewGuid().ToString();
        InsertedChildren.Add((parentBlockUuid, content, newUuid));
        if (OnInsertChild is null && Blocks.TryGetValue(parentBlockUuid, out var parent))
        {
            var child = new LogseqBlock(newUuid, content, new Dictionary<string, string>(), [], parent.JournalDate);
            Blocks[parentBlockUuid] = parent with { Children = [.. parent.Children, child] };
            Blocks[newUuid] = child;
        }
        return Task.FromResult(newUuid);
    }
}

public sealed class FakeSyncLock : ISyncLock
{
    public int AcquireCount { get; private set; }
    public Func<CancellationToken, Task<IDisposable>>? OnAcquire { get; set; }

    public Task<IDisposable> AcquireAsync(CancellationToken ct = default)
    {
        AcquireCount++;
        if (OnAcquire is not null)
            return OnAcquire(ct);
        return Task.FromResult<IDisposable>(new EmptyDisposable());
    }

    private sealed class EmptyDisposable : IDisposable
    {
        public void Dispose() { }
    }
}
