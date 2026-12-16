using LogseqSync.Core;

namespace LogseqSync.Tests;

public class WriteBackTests
{
    private const string BlockUuid = "bbbbbbbb-0000-0000-0000-0000000000b1";

    private static LogseqBlock Block(
        string uuid, string text, string? journalDate = "2026-12-16",
        IReadOnlyList<LogseqBlock>? children = null,
        params (string Key, string Value)[] properties) =>
        new(uuid, text,
            properties.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase),
            children ?? [],
            journalDate);

    private static string NoteFor(string blockUuid, string graph = "test-graph") =>
        $"来源 Logseq：[2026-12-16](logseq://graph/{Uri.EscapeDataString(graph)}?block-id={blockUuid})";

    private static (LogseqSyncService Service, FakeTududiClient Tududi, FakeLogseqClient Logseq, FakeSyncLock Lock) CreateService()
    {
        var tududi = new FakeTududiClient();
        var logseq = new FakeLogseqClient();
        var syncLock = new FakeSyncLock();
        var service = new LogseqSyncService(
            tududi, logseq, syncLock, () => new DateOnly(2026, 12, 16));
        return (service, tududi, logseq, syncLock);
    }

    [Fact]
    public async Task WriteBack_inserts_header_paragraphs_and_marks_block()
    {
        var (service, tududi, logseq, _) = CreateService();
        tududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", NoteFor(BlockUuid), "completed", null));
        logseq.Blocks[BlockUuid] = Block(BlockUuid, "idea", properties: (MarkerProperties.Task, "t1"));
        logseq.OnInsertChild = (parent, content) =>
            parent == BlockUuid && content.StartsWith("完成总结（") ? "h1" : Guid.NewGuid().ToString();

        var result = await service.WriteBackAsync("t1", "First para.\n\n第二段 😀\n\n");

        Assert.Equal(new WriteBackResult("t1", BlockUuid), result);
        Assert.Equal(3, logseq.InsertedChildren.Count);
        Assert.Equal((BlockUuid, "完成总结（2026-12-16）", "h1"), logseq.InsertedChildren[0]);
        Assert.Equal(("h1", "First para."), (logseq.InsertedChildren[1].ParentBlockUuid, logseq.InsertedChildren[1].Content));
        Assert.Equal(("h1", "第二段 😀"), (logseq.InsertedChildren[2].ParentBlockUuid, logseq.InsertedChildren[2].Content));
        Assert.Equal((BlockUuid, MarkerProperties.Summary, "2026-12-16"), Assert.Single(logseq.UpsertedProperties));
    }

    [Fact]
    public async Task WriteBack_rejects_blank_summary_and_bad_task_states()
    {
        static async Task AssertRejected(
            Action<FakeTududiClient, FakeLogseqClient> arrange, string taskUid, string summary)
        {
            var (service, tududi, logseq, _) = CreateService();
            arrange(tududi, logseq);
            await Assert.ThrowsAsync<SyncException>(() => service.WriteBackAsync(taskUid, summary));
            Assert.Empty(logseq.InsertedChildren);
        }

        void WithCompletedTaskAndBlock(FakeTududiClient tududi, FakeLogseqClient logseq)
        {
            tududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", NoteFor(BlockUuid), "completed", null));
            logseq.Blocks[BlockUuid] = Block(BlockUuid, "idea", properties: (MarkerProperties.Task, "t1"));
        }

        await AssertRejected(WithCompletedTaskAndBlock, "t1", " \n ");
        await AssertRejected((_, _) => { }, "t1", "summary");

        foreach (var status in new[] { "pending", "archived" })
        {
            await AssertRejected((tududi, logseq) =>
            {
                tududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", NoteFor(BlockUuid), status, null));
                logseq.Blocks[BlockUuid] = Block(BlockUuid, "idea", properties: (MarkerProperties.Task, "t1"));
            }, "t1", "summary");
        }

        await AssertRejected((tududi, logseq) =>
        {
            tududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", "普通任务备注", "completed", null));
            logseq.Blocks[BlockUuid] = Block(BlockUuid, "idea", properties: (MarkerProperties.Task, "t1"));
        }, "t1", "summary");

        await AssertRejected((tududi, _) =>
        {
            tududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", NoteFor(BlockUuid), "completed", null));
        }, "t1", "summary");

        await AssertRejected((tududi, logseq) =>
        {
            tududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", NoteFor(BlockUuid), "completed", null));
            logseq.Blocks[BlockUuid] = Block(BlockUuid, "idea");
        }, "t1", "summary");

        await AssertRejected((tududi, logseq) =>
        {
            tududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", NoteFor(BlockUuid), "completed", null));
            logseq.Blocks[BlockUuid] = Block(BlockUuid, "idea", properties: (MarkerProperties.Task, "other"));
        }, "t1", "summary");
    }

    [Fact]
    public async Task WriteBack_refuses_when_summary_already_present()
    {
        static async Task AssertRefused(
            Action<FakeTududiClient, FakeLogseqClient> arrange)
        {
            var (service, tududi, logseq, _) = CreateService();
            tududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", NoteFor(BlockUuid), "completed", null));
            arrange(tududi, logseq);
            await Assert.ThrowsAsync<SyncException>(() => service.WriteBackAsync("t1", "summary"));
            Assert.Empty(logseq.InsertedChildren);
            Assert.Empty(logseq.UpsertedProperties);
        }

        await AssertRefused((_, logseq) =>
            logseq.Blocks[BlockUuid] = Block(BlockUuid, "idea",
                properties: [(MarkerProperties.Task, "t1"), (MarkerProperties.Summary, "2026-12-01")]));

        await AssertRefused((_, logseq) =>
            logseq.Blocks[BlockUuid] = Block(BlockUuid, "idea",
                children: [Block("child-1", " 完成总结（2026-12-01）")],
                properties: (MarkerProperties.Task, "t1")));
    }

    [Fact]
    public async Task WriteBack_property_failure_blocks_duplicate_on_retry()
    {
        var (service, tududi, logseq, _) = CreateService();
        tududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", NoteFor(BlockUuid), "completed", null));
        logseq.Blocks[BlockUuid] = Block(BlockUuid, "idea", properties: (MarkerProperties.Task, "t1"));
        logseq.OnUpsertProperty = (_, _, _) => throw new IOException("disk full");

        var ex = await Assert.ThrowsAsync<SyncException>(() =>
            service.WriteBackAsync("t1", "para one\n\npara two"));

        Assert.Contains("disk full", ex.Message);
        var callsAfterFirst = logseq.InsertedChildren.Count;
        Assert.Equal(3, callsAfterFirst);
        Assert.Single(logseq.UpsertedProperties);

        logseq.OnUpsertProperty = null;
        await Assert.ThrowsAsync<SyncException>(() => service.WriteBackAsync("t1", "short"));

        Assert.Equal(callsAfterFirst, logseq.InsertedChildren.Count);
        Assert.Single(logseq.UpsertedProperties);
    }

    [Fact]
    public async Task WriteBack_acquires_sync_lock()
    {
        var (service, tududi, logseq, syncLock) = CreateService();
        tududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", NoteFor(BlockUuid), "completed", null));
        logseq.Blocks[BlockUuid] = Block(BlockUuid, "idea", properties: (MarkerProperties.Task, "t1"));

        await service.WriteBackAsync("t1", "summary");

        Assert.Equal(1, syncLock.AcquireCount);

        var (failingService, _, _, failingLock) = CreateService();
        await Assert.ThrowsAsync<SyncException>(() => failingService.WriteBackAsync("t1", " "));

        Assert.Equal(1, failingLock.AcquireCount);
    }
}
