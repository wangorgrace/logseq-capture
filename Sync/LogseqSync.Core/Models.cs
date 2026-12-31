namespace LogseqSync.Core;

public sealed record IdeaBlock(string BlockUuid, string JournalDate, string Text);

public sealed record LogseqBlock(
    string Uuid,
    string Text,
    IReadOnlyDictionary<string, string> Properties,
    IReadOnlyList<LogseqBlock> Children,
    string? JournalDate = null);

public sealed record TududiProject(string Uid, int Id, string Name);

public sealed record TududiTask(
    string Uid, int Id, string Name, string Note, string Status, int? ProjectId,
    DateOnly? DueDate = null,
    string Priority = "low",
    IReadOnlyList<string>? Tags = null);

public sealed record NewTask(string Name, string Note, int? ProjectId, string? DueDate, string? Priority, int? ParentTaskId = null);

public sealed record NewNote(string Title, string Content, string? ProjectUid);

public sealed record CreatedTask(string Uid, int Id, string Name);

public sealed record CreatedComment(string Uid, string TaskUid);

public sealed record CreatedNote(string Uid, string Title);

public sealed record PromoteRequest(
    string? Title = null,
    string? ProjectName = null,
    string? DueDate = null,
    string? Priority = null,
    string? Note = null,
    string? ParentTaskIdentifier = null);

public sealed record CompletedTaskItem(
    string TaskUid,
    int TaskId,
    string Name,
    string JournalDate,
    string BlockUuid,
    string Note,
    string? Project);

public sealed record SkippedItem(string Identifier, string Reason);

public sealed record ListCompletedResult(IReadOnlyList<CompletedTaskItem> Tasks, IReadOnlyList<SkippedItem> Skipped);

public sealed record WriteBackResult(string TaskUid, string BlockUuid);

public sealed record ParkedIdea(
    string Id,
    string Text,
    string Source,
    string? BlockUuid,
    string? JournalDate,
    string ParkedAt);
