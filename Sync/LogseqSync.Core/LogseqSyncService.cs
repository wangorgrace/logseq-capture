using System.Globalization;
using System.Text.RegularExpressions;
using LogseqSync.Core.Clients;

namespace LogseqSync.Core;

public sealed class LogseqSyncService
{
    private readonly ITududiClient _tududi;
    private readonly ILogseqClient _logseq;
    private readonly ISyncLock _syncLock;
    private readonly Func<DateOnly> _today;
    private readonly ParkedIdeaStore _parkedStore;

    public LogseqSyncService(
        ITududiClient tududi,
        ILogseqClient logseq,
        ISyncLock syncLock,
        Func<DateOnly>? today = null,
        ParkedIdeaStore? parkedStore = null)
    {
        _tududi = tududi;
        _logseq = logseq;
        _syncLock = syncLock;
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Today));
        _parkedStore = parkedStore ?? new ParkedIdeaStore();
    }

    public static DateOnly DefaultIdeasSince(DateOnly today) => today.AddDays(-13);

    public async Task<IReadOnlyList<IdeaBlock>> ListIdeasAsync(
        DateOnly since, DateOnly until, CancellationToken ct = default)
    {
        if (since > until)
            throw new SyncException("起始日期不能晚于结束日期");

        var ideas = new List<IdeaBlock>();
        for (var date = since; date <= until; date = date.AddDays(1))
        {
            var blocks = await _logseq.GetJournalTopLevelBlocksAsync(date, ct);
            foreach (var block in blocks)
            {
                if (string.IsNullOrWhiteSpace(block.Text))
                    continue;
                if (MarkerProperties.Destinations.Any(name => HasProperty(block, name)) ||
                    HasProperty(block, MarkerProperties.Parked))
                    continue;
                ideas.Add(new IdeaBlock(
                    block.Uuid,
                    date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    block.Text));
            }
        }
        return ideas;
    }

    public Task<IReadOnlyList<TududiProject>> ListProjectsAsync(CancellationToken ct = default) =>
        _tududi.ListProjectsAsync(ct);

    public async Task<IReadOnlyList<TududiTask>> ListAssignableTasksAsync(CancellationToken ct = default)
    {
        var tasks = await _tududi.ListTasksAsync(ct);
        return tasks
            .Where(t => !string.Equals(t.Status, "archived", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public async Task<ListCompletedResult> ListCompletedAsync(CancellationToken ct = default)
    {
        var tasks = await _tududi.ListTasksAsync(ct);
        var projects = await _tududi.ListProjectsAsync(ct);
        var completed = new List<CompletedTaskItem>();
        var skipped = new List<SkippedItem>();

        foreach (var task in tasks)
        {
            if (!string.Equals(task.Status, "completed", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!SourceLink.TryGetBlockUuid(task.Note, out var blockUuid))
                continue;

            var block = await _logseq.GetBlockAsync(blockUuid, ct);
            if (block is null)
            {
                skipped.Add(new SkippedItem(task.Uid, "Logseq 中找不到来源块"));
                continue;
            }
            if (!TryGetPropertyValue(block, MarkerProperties.Task, out var marker) ||
                marker.Trim() != task.Uid)
            {
                skipped.Add(new SkippedItem(task.Uid, "Logseq 块的 tududi-task 标记缺失或不一致"));
                continue;
            }
            if (HasProperty(block, MarkerProperties.Summary) ||
                block.Children.Any(c => c.Text.TrimStart().StartsWith("完成总结（", StringComparison.Ordinal)))
                continue;

            completed.Add(new CompletedTaskItem(
                task.Uid,
                task.Id,
                task.Name,
                block.JournalDate ?? "",
                block.Uuid,
                task.Note,
                projects.FirstOrDefault(p => p.Id == task.ProjectId)?.Name));
        }

        return new ListCompletedResult(completed, skipped);
    }

    public async Task<CreatedTask> PromoteAsync(
        string? blockUuid, PromoteRequest request, CancellationToken ct = default)
    {
        using var lockHandle = await _syncLock.AcquireAsync(ct);

        var hasBlock = !string.IsNullOrWhiteSpace(blockUuid);
        var block = hasBlock ? await EnsureUnprocessedAsync(blockUuid!, ct) : null;

        var title = NormalizeTitle(string.IsNullOrWhiteSpace(request.Title) ? (block?.Text ?? "") : request.Title);
        if (title.Length == 0)
            throw new SyncException("标题不能为空");

        string? priority = null;
        if (request.Priority is not null)
        {
            var normalized = request.Priority.Trim().ToLowerInvariant();
            if (normalized is not ("low" or "medium" or "high"))
                throw new SyncException($"无效的优先级：{request.Priority}");
            priority = normalized;
        }

        string? due = null;
        if (request.DueDate is not null)
        {
            if (!DateOnly.TryParseExact(request.DueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new SyncException($"无效的截止日期：{request.DueDate}");
            due = request.DueDate;
        }

        TududiTask? parent = null;
        if (!string.IsNullOrWhiteSpace(request.ParentTaskIdentifier))
        {
            var parentIdentifier = request.ParentTaskIdentifier.Trim();
            parent = await _tududi.GetTaskAsync(parentIdentifier, ct)
                ?? throw new SyncException($"找不到父任务：{parentIdentifier}");
            if (string.Equals(parent.Status, "completed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(parent.Status, "archived", StringComparison.OrdinalIgnoreCase))
                throw new SyncException($"父任务已完成或已归档，无法创建子任务：{parent.Name}");
        }

        var project = await ResolveProjectAsync(request.ProjectName, ct);

        string note;
        if (block is not null)
        {
            var graphName = await _logseq.GetCurrentGraphNameAsync(ct);
            var journalDate = block.JournalDate ?? "Logseq";
            var source = $"来源 Logseq：[{journalDate}](logseq://graph/{Uri.EscapeDataString(graphName)}?block-id={blockUuid})";
            note = string.IsNullOrWhiteSpace(request.Note) ? source : source + "\n\n" + request.Note.Trim();
        }
        else
        {
            note = request.Note?.Trim() ?? "";
        }

        var created = await _tududi.CreateTaskAsync(
            new NewTask(title, note, project?.Id ?? parent?.ProjectId, due, priority, parent?.Id), ct);
        if (hasBlock)
        {
            try
            {
                await _logseq.UpsertBlockPropertyAsync(blockUuid!, MarkerProperties.Task, created.Uid, ct);
            }
            catch (Exception ex)
            {
                throw new SyncException($"任务已创建（uid={created.Uid}, id={created.Id}, 名称={created.Name}），但在 Logseq 写入标记失败：{ex.Message}", ex);
            }
        }
        return created;
    }

    public async Task<CreatedComment> CommentAsync(
        string? blockUuid, string taskIdentifier, string? bodyOverride = null, CancellationToken ct = default)
    {
        using var lockHandle = await _syncLock.AcquireAsync(ct);

        var hasBlock = !string.IsNullOrWhiteSpace(blockUuid);
        var block = hasBlock ? await EnsureUnprocessedAsync(blockUuid!, ct) : null;

        var body = (bodyOverride ?? block?.Text ?? "").Trim();
        if (body.Length == 0)
            throw new SyncException("评论内容不能为空");

        var task = await _tududi.GetTaskAsync(taskIdentifier, ct)
            ?? throw new SyncException($"找不到目标任务：{taskIdentifier}");

        var created = await _tududi.CreateCommentAsync(task.Uid, body, ct);
        if (hasBlock)
        {
            try
            {
                await _logseq.UpsertBlockPropertyAsync(blockUuid!, MarkerProperties.Comment, task.Uid, ct);
            }
            catch (Exception ex)
            {
                throw new SyncException($"评论已创建（uid={created.Uid}，目标任务={task.Uid}），但在 Logseq 写入标记失败：{ex.Message}", ex);
            }
        }
        return created;
    }

    public async Task<CreatedNote> CreateNoteAsync(
        string? blockUuid, string? titleOverride = null, string? contentOverride = null,
        string? projectName = null, CancellationToken ct = default)
    {
        using var lockHandle = await _syncLock.AcquireAsync(ct);

        var hasBlock = !string.IsNullOrWhiteSpace(blockUuid);
        var block = hasBlock ? await EnsureUnprocessedAsync(blockUuid!, ct) : null;

        var title = NormalizeTitle(titleOverride ?? block?.Text);
        if (title.Length == 0)
            throw new SyncException("标题不能为空");

        var content = (contentOverride ?? block?.Text ?? "").Trim();
        if (content.Length == 0)
            throw new SyncException("笔记内容不能为空");

        var project = await ResolveProjectAsync(projectName, ct);

        var created = await _tududi.CreateNoteAsync(new NewNote(title, content, project?.Uid), ct);
        if (hasBlock)
        {
            try
            {
                await _logseq.UpsertBlockPropertyAsync(blockUuid!, MarkerProperties.Note, created.Uid, ct);
            }
            catch (Exception ex)
            {
                throw new SyncException($"笔记已创建（uid={created.Uid}，标题={created.Title}），但在 Logseq 写入标记失败：{ex.Message}", ex);
            }
        }
        return created;
    }

    public async Task<ParkedIdea> ParkAsync(
        string? blockUuid, string? textOverride, string source = "logseq", CancellationToken ct = default)
    {
        using var lockHandle = await _syncLock.AcquireAsync(ct);

        var hasBlock = !string.IsNullOrWhiteSpace(blockUuid);
        LogseqBlock? block = null;
        if (hasBlock)
        {
            block = await EnsureUnprocessedAsync(blockUuid!, ct);
            if (HasProperty(block, MarkerProperties.Parked))
                throw new SyncException("该想法已在待考虑中");
        }

        var text = (string.IsNullOrWhiteSpace(textOverride) ? block?.Text ?? "" : textOverride).Trim();
        if (text.Length == 0)
            throw new SyncException("想法内容不能为空");

        var normalizedSource = source?.Trim() ?? "";
        if (normalizedSource.Length == 0)
            normalizedSource = hasBlock ? "logseq" : "manual";

        string? journalDate = null;
        if (hasBlock)
        {
            journalDate = block!.JournalDate;
            await _logseq.UpsertBlockPropertyAsync(
                blockUuid!, MarkerProperties.Parked, _today().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ct);
        }

        var idea = new ParkedIdea(
            Guid.NewGuid().ToString("N"),
            text,
            normalizedSource,
            hasBlock ? blockUuid : null,
            journalDate,
            DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture));
        _parkedStore.Append(idea);
        return idea;
    }

    public Task<IReadOnlyList<ParkedIdea>> ListParkedAsync(CancellationToken ct = default) =>
        Task.FromResult(_parkedStore.ReadAll());

    public async Task UnparkAsync(string id, CancellationToken ct = default)
    {
        using var lockHandle = await _syncLock.AcquireAsync(ct);

        var record = _parkedStore.ReadAll().FirstOrDefault(i => i.Id == id)
            ?? throw new SyncException($"找不到待考虑条目：{id}");
        if (!string.IsNullOrWhiteSpace(record.BlockUuid))
            await _logseq.RemoveBlockPropertyAsync(record.BlockUuid, MarkerProperties.Parked, ct);
        _parkedStore.Remove(id);
    }

    public async Task<WriteBackResult> WriteBackAsync(
        string taskUid, string summary, CancellationToken ct = default)
    {
        using var lockHandle = await _syncLock.AcquireAsync(ct);

        summary = summary?.Trim() ?? "";
        if (summary.Length == 0)
            throw new SyncException("总结不能为空");

        var task = await _tududi.GetTaskAsync(taskUid, ct)
            ?? throw new SyncException($"找不到 tududi 任务：{taskUid}");
        if (!string.Equals(task.Status, "completed", StringComparison.OrdinalIgnoreCase))
            throw new SyncException($"任务尚未完成：{task.Name}");

        if (!SourceLink.TryGetBlockUuid(task.Note, out var blockUuid))
            throw new SyncException("任务备注里找不到 Logseq 来源链接");

        var block = await _logseq.GetBlockAsync(blockUuid, ct)
            ?? throw new SyncException($"找不到 Logseq 来源块：{blockUuid}");
        if (!TryGetPropertyValue(block, MarkerProperties.Task, out var marker) ||
            marker.Trim() != taskUid)
            throw new SyncException("Logseq 块的 tududi-task 标记缺失或不一致");

        if (HasProperty(block, MarkerProperties.Summary) ||
            block.Children.Any(c => c.Text.TrimStart().StartsWith("完成总结（", StringComparison.Ordinal)))
            throw new SyncException("该任务已有总结内容或已回写过，不重复写入");

        var date = _today().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        try
        {
            var headerUuid = await _logseq.InsertChildBlockAsync(blockUuid, $"完成总结（{date}）", ct);
            var paragraphs = Regex.Split(summary, @"\r?\n\s*\r?\n")
                .Select(p => p.Trim())
                .Where(p => p.Length > 0);
            foreach (var paragraph in paragraphs)
                await _logseq.InsertChildBlockAsync(headerUuid, paragraph, ct);
            await _logseq.UpsertBlockPropertyAsync(blockUuid, MarkerProperties.Summary, date, ct);
        }
        catch (Exception ex)
        {
            throw new SyncException($"写回 Logseq 失败：{ex.Message}", ex);
        }
        return new WriteBackResult(taskUid, blockUuid);
    }

    private async Task<LogseqBlock> EnsureUnprocessedAsync(string blockUuid, CancellationToken ct)
    {
        var block = await _logseq.GetBlockAsync(blockUuid, ct)
            ?? throw new SyncException($"找不到 Logseq 块：{blockUuid}");
        foreach (var marker in MarkerProperties.Destinations)
        {
            if (HasProperty(block, marker))
                throw new SyncException($"该想法已处理（{marker}）");
        }
        return block;
    }

    private static string NormalizeTitle(string? text) =>
        Regex.Replace((text ?? "").Trim(), @"\s+", " ");

    private async Task<TududiProject?> ResolveProjectAsync(string? name, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        var matches = (await _tududi.ListProjectsAsync(ct))
            .Where(p => string.Equals(p.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count == 0)
            throw new SyncException($"找不到项目：{name}");
        if (matches.Count > 1)
            throw new SyncException($"项目名不唯一：{name}");
        return matches[0];
    }

    internal static bool HasProperty(LogseqBlock block, string name) =>
        block.Properties.Keys.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));

    internal static bool TryGetPropertyValue(LogseqBlock block, string name, out string value)
    {
        foreach (var (key, val) in block.Properties)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = val;
                return true;
            }
        }
        value = "";
        return false;
    }
}
