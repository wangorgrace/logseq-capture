using LogseqSync.Core;

namespace LogseqSync.Tests;

public class ParkedTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 16);
    private readonly string _dir;
    private readonly string _storePath;

    public ParkedTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "logseq-sync-parked-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _storePath = Path.Combine(_dir, "parked-ideas.jsonl");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private static LogseqBlock Block(
        string uuid, string text, string? journalDate = "2026-12-16",
        params (string Key, string Value)[] properties) =>
        new(uuid, text,
            properties.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase),
            [],
            journalDate);

    private (LogseqSyncService Service, FakeLogseqClient Logseq, FakeSyncLock Lock, ParkedIdeaStore Store) CreateService()
    {
        var logseq = new FakeLogseqClient();
        var syncLock = new FakeSyncLock();
        var store = new ParkedIdeaStore(_storePath);
        return (new LogseqSyncService(new FakeTududiClient(), logseq, syncLock, () => Today, store), logseq, syncLock, store);
    }

    [Fact]
    public async Task ListIdeas_excludes_parked_blocks()
    {
        var (service, logseq, _, _) = CreateService();
        var date = new DateOnly(2026, 12, 16);
        logseq.Journals[date] =
        [
            Block("plain", "plain idea"),
            Block("parked", "parked idea", "2026-12-16", ("tududi-parked", "2026-12-17")),
        ];

        var ideas = await service.ListIdeasAsync(date, date);

        var idea = Assert.Single(ideas);
        Assert.Equal("plain", idea.BlockUuid);
    }

    [Fact]
    public async Task Park_marks_block_appends_record_and_rejects_duplicate()
    {
        var (service, logseq, syncLock, store) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "idea text", "2026-12-15");

        var parked = await service.ParkAsync("b1", null);

        Assert.False(string.IsNullOrWhiteSpace(parked.Id));
        Assert.Equal("idea text", parked.Text);
        Assert.Equal("logseq", parked.Source);
        Assert.Equal("b1", parked.BlockUuid);
        Assert.Equal("2026-12-15", parked.JournalDate);
        Assert.False(string.IsNullOrWhiteSpace(parked.ParkedAt));
        Assert.Equal(1, syncLock.AcquireCount);
        Assert.Contains(("b1", "tududi-parked", "2026-12-16"), logseq.UpsertedProperties);
        Assert.Single(logseq.UpsertedProperties);
        Assert.Equal([parked], store.ReadAll());

        var ex = await Assert.ThrowsAsync<SyncException>(() => service.ParkAsync("b1", null));

        Assert.Contains("已在待考虑中", ex.Message);
        Assert.Single(store.ReadAll());
        Assert.Single(logseq.UpsertedProperties);
    }

    [Fact]
    public async Task Park_without_block_requires_text_and_source()
    {
        var (service, logseq, _, store) = CreateService();

        await Assert.ThrowsAsync<SyncException>(() => service.ParkAsync(null, "  ", "txt"));
        Assert.Empty(store.ReadAll());
        Assert.Empty(logseq.GetBlockCalls);

        var parked = await service.ParkAsync(null, "idea", "txt");

        Assert.Equal("idea", parked.Text);
        Assert.Equal("txt", parked.Source);
        Assert.Null(parked.BlockUuid);
        Assert.Null(parked.JournalDate);
        Assert.Empty(logseq.GetBlockCalls);
        Assert.Empty(logseq.UpsertedProperties);
        Assert.Single(store.ReadAll());

        var manual = await service.ParkAsync(null, "idea2", "  ");
        Assert.Equal("manual", manual.Source);
    }

    [Fact]
    public async Task Unpark_removes_record_and_logseq_property()
    {
        var (service, logseq, _, store) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "idea text");
        var parked = await service.ParkAsync("b1", null);

        await service.UnparkAsync(parked.Id);

        Assert.Empty(store.ReadAll());
        Assert.Contains(("b1", "tududi-parked"), logseq.RemovedProperties);
        Assert.False(ServiceHelperHasProperty(logseq.Blocks["b1"], "tududi-parked"));
    }

    [Fact]
    public async Task Unpark_unknown_id_throws()
    {
        var (service, logseq, _, store) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "idea text");
        await service.ParkAsync("b1", null);

        var ex = await Assert.ThrowsAsync<SyncException>(() => service.UnparkAsync("missing"));

        Assert.Contains("找不到待考虑条目", ex.Message);
        Assert.Single(store.ReadAll());
        Assert.Empty(logseq.RemovedProperties);
        Assert.True(ServiceHelperHasProperty(logseq.Blocks["b1"], "tududi-parked"));
    }

    [Fact]
    public async Task Park_rejects_already_processed_block()
    {
        var (service, logseq, _, store) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "idea text", properties: [("tududi-task", "t1")]);

        await Assert.ThrowsAsync<SyncException>(() => service.ParkAsync("b1", null));

        Assert.Empty(logseq.UpsertedProperties);
        Assert.Empty(store.ReadAll());
    }

    private static bool ServiceHelperHasProperty(LogseqBlock block, string name) =>
        block.Properties.Keys.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
}
