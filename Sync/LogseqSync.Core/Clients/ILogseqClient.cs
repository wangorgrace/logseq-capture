namespace LogseqSync.Core.Clients;

public interface ILogseqClient
{
    Task<string> GetCurrentGraphNameAsync(CancellationToken ct = default);
    Task<LogseqBlock?> GetBlockAsync(string blockUuid, CancellationToken ct = default);
    Task<IReadOnlyList<LogseqBlock>> GetJournalTopLevelBlocksAsync(DateOnly date, CancellationToken ct = default);
    Task UpsertBlockPropertyAsync(string blockUuid, string propertyName, string value, CancellationToken ct = default);
    Task RemoveBlockPropertyAsync(string blockUuid, string propertyName, CancellationToken ct = default);
    Task<string> InsertChildBlockAsync(string parentBlockUuid, string content, CancellationToken ct = default);
}
