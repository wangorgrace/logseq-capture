namespace LogseqSync.Core.Clients;

public interface ITududiClient
{
    Task<IReadOnlyList<TududiProject>> ListProjectsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<TududiTask>> ListTasksAsync(CancellationToken ct = default);
    Task<TududiTask?> GetTaskAsync(string idOrUid, CancellationToken ct = default);
    Task<CreatedTask> CreateTaskAsync(NewTask task, CancellationToken ct = default);
    Task<CreatedComment> CreateCommentAsync(string taskUid, string body, CancellationToken ct = default);
    Task<CreatedNote> CreateNoteAsync(NewNote note, CancellationToken ct = default);
}
