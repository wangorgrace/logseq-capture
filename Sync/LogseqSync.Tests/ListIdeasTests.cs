using LogseqSync.Core;

namespace LogseqSync.Tests;

public class ListIdeasTests
{
    private static LogseqBlock Block(string uuid, string text, params (string Key, string Value)[] properties) =>
        new(uuid, text,
            properties.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase),
            []);

    [Fact]
    public async Task ListIdeas_returns_only_unprocessed_top_level_blocks_in_range()
    {
        var logseq = new FakeLogseqClient();
        logseq.Journals[new DateOnly(2026, 12, 15)] =
        [
            Block("a", "idea A"),
            Block("task", "has task", (MarkerProperties.Task, "t-1")),
            Block("comment", "has comment", (MarkerProperties.Comment, "t-2")),
            Block("note", "has note", (MarkerProperties.Note, "n-1")),
            Block("blank", "   \n\t"),
        ];
        logseq.Journals[new DateOnly(2026, 12, 16)] =
        [
            Block("b", "idea B"),
        ];

        var service = new LogseqSyncService(
            new FakeTududiClient(), logseq, new FakeSyncLock());

        var ideas = await service.ListIdeasAsync(new DateOnly(2026, 12, 15), new DateOnly(2026, 12, 16));

        Assert.Equal(2, ideas.Count);
        Assert.Equal(new IdeaBlock("a", "2026-12-15", "idea A"), ideas[0]);
        Assert.Equal(new IdeaBlock("b", "2026-12-16", "idea B"), ideas[1]);
        Assert.Equal(
            [new DateOnly(2026, 12, 15), new DateOnly(2026, 12, 16)],
            logseq.JournalRequests);
    }

    [Fact]
    public async Task ListIdeas_throws_when_since_after_until()
    {
        var logseq = new FakeLogseqClient();
        var service = new LogseqSyncService(
            new FakeTududiClient(), logseq, new FakeSyncLock());

        var ex = await Assert.ThrowsAsync<SyncException>(() =>
            service.ListIdeasAsync(new DateOnly(2026, 12, 17), new DateOnly(2026, 12, 16)));

        Assert.Equal("起始日期不能晚于结束日期", ex.Message);
        Assert.Empty(logseq.JournalRequests);
        Assert.Empty(logseq.GetBlockCalls);
    }

    [Fact]
    public void DefaultIdeasSince_is_13_days_before_today()
    {
        Assert.Equal(new DateOnly(2026, 12, 3), LogseqSyncService.DefaultIdeasSince(new DateOnly(2026, 12, 16)));
    }

    [Fact]
    public async Task ListAssignableTasks_excludes_archived_and_ListProjects_passthrough()
    {
        var tududi = new FakeTududiClient();
        var tasks = new List<TududiTask>
        {
            new("t-archived", 1, "archived task", "", "Archived", null),
            new("t-done", 2, "done task", "", "completed", 10),
            new("t-pending", 3, "pending task", "", "pending", 10),
        };
        tududi.Tasks.AddRange(tasks);
        var projects = new List<TududiProject>
        {
            new("p-1", 10, "Work"),
            new("p-2", 11, "Home"),
        };
        tududi.Projects.AddRange(projects);

        var service = new LogseqSyncService(
            tududi, new FakeLogseqClient(), new FakeSyncLock());

        var assignable = await service.ListAssignableTasksAsync();
        var listedProjects = await service.ListProjectsAsync();

        Assert.Equal(["t-done", "t-pending"], assignable.Select(t => t.Uid));
        Assert.Equal(projects, listedProjects);
    }
}
