using System.Globalization;
using LogseqSync.Core.Clients;

namespace LogseqSync.Core;

public sealed class LogseqSyncService
{
    private readonly ITududiClient _tududi;
    private readonly ILogseqClient _logseq;
    private readonly ISyncLock _syncLock;
    private readonly Func<DateOnly> _today;

    public LogseqSyncService(
        ITududiClient tududi,
        ILogseqClient logseq,
        ISyncLock syncLock,
        Func<DateOnly>? today = null)
    {
        _tududi = tududi;
        _logseq = logseq;
        _syncLock = syncLock;
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Today));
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
                if (MarkerProperties.Destinations.Any(name => HasProperty(block, name)))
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
