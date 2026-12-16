using LogseqSync.Core;

namespace LogseqSync.Tests;

public class ListCompletedTests
{
    [Theory]
    [InlineData("来源 Logseq：[2026-12-16](logseq://graph/my%20graph?block-id=aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee)\n\nextra", "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee")]
    [InlineData("prefix logseq://graph/g?block-id=ABCDEF00-1111-2222-3333-444455556666 后缀", "ABCDEF00-1111-2222-3333-444455556666")]
    public void SourceLink_parses_block_uuid(string note, string expected)
    {
        Assert.True(SourceLink.TryGetBlockUuid(note, out var uuid));
        Assert.Equal(expected, uuid);
    }

    [Fact]
    public void SourceLink_returns_false_without_source_link()
    {
        Assert.False(SourceLink.TryGetBlockUuid("普通任务备注", out _));
        Assert.False(SourceLink.TryGetBlockUuid(null, out _));
    }

    private static LogseqBlock Block(
        string uuid, string text, string? journalDate = null,
        IReadOnlyList<LogseqBlock>? children = null,
        params (string Key, string Value)[] properties) =>
        new(uuid, text,
            properties.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase),
            children ?? [],
            journalDate);

    private static string NoteFor(string blockUuid, string graph = "test-graph") =>
        $"来源 Logseq：[2026-12-16](logseq://graph/{Uri.EscapeDataString(graph)}?block-id={blockUuid})";

    [Fact]
    public async Task ListCompleted_returns_only_tasks_ready_for_write_back()
    {
        const string blockA = "aaaaaaaa-0000-0000-0000-00000000000a";
        const string blockC = "cccccccc-0000-0000-0000-00000000000c";
        const string blockD = "dddddddd-0000-0000-0000-00000000000d";
        const string blockE = "eeeeeeee-0000-0000-0000-00000000000e";
        const string blockF = "ffffffff-0000-0000-0000-00000000000f";

        var tududi = new FakeTududiClient();
        tududi.Projects.Add(new TududiProject("p3", 3, "Work"));
        tududi.Tasks.AddRange([
            new TududiTask("tA", 1, "Task A", NoteFor(blockA), "completed", 3),
            new TududiTask("tB", 2, "Task B", NoteFor("bbbbbbbb-0000-0000-0000-00000000000b"), "pending", 3),
            new TududiTask("tC", 3, "Task C", NoteFor(blockC), "completed", 3),
            new TududiTask("tD", 4, "Task D", NoteFor(blockD), "completed", 3),
            new TududiTask("tE", 5, "Task E", NoteFor(blockE), "completed", 3),
            new TududiTask("tF", 6, "Task F", NoteFor(blockF), "completed", 3),
            new TududiTask("tG", 7, "Task G", "普通任务备注", "completed", 3),
            new TududiTask("tH", 8, "Task H", NoteFor("99999999-0000-0000-0000-000000000009"), "archived", 3),
        ]);

        var logseq = new FakeLogseqClient();
        logseq.Blocks[blockA] = Block(blockA, "idea A", "2026-12-16",
            properties: (MarkerProperties.Task, "tA"));
        logseq.Blocks[blockC] = Block(blockC, "idea C", "2026-12-16",
            properties: [(MarkerProperties.Task, "tC"), (MarkerProperties.Summary, "2026-12-01")]);
        logseq.Blocks[blockD] = Block(blockD, "idea D", "2026-12-16",
            children: [Block("child-d", "  完成总结（2026-12-02）")],
            properties: (MarkerProperties.Task, "tD"));
        logseq.Blocks[blockF] = Block(blockF, "idea F", "2026-12-16",
            properties: (MarkerProperties.Task, "other"));

        var service = new LogseqSyncService(tududi, logseq, new FakeSyncLock());

        var result = await service.ListCompletedAsync();

        var task = Assert.Single(result.Tasks);
        Assert.Equal("tA", task.TaskUid);
        Assert.Equal(1, task.TaskId);
        Assert.Equal("Task A", task.Name);
        Assert.Equal("2026-12-16", task.JournalDate);
        Assert.Equal(blockA, task.BlockUuid);
        Assert.Equal(NoteFor(blockA), task.Note);
        Assert.Equal("Work", task.Project);

        Assert.Equal(["tE", "tF"], result.Skipped.Select(s => s.Identifier));
        Assert.All(result.Skipped, s => Assert.False(string.IsNullOrWhiteSpace(s.Reason)));

        Assert.Equal([blockA, blockC, blockD, blockE, blockF], logseq.GetBlockCalls);
    }

    [Fact]
    public async Task ListCompleted_does_not_acquire_write_lock()
    {
        var syncLock = new FakeSyncLock();
        var service = new LogseqSyncService(
            new FakeTududiClient(), new FakeLogseqClient(), syncLock);

        await service.ListCompletedAsync();

        Assert.Equal(0, syncLock.AcquireCount);
    }
}
