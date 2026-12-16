using LogseqSync.Core;

namespace LogseqSync.Tests;

public class CommentTests
{
    private static LogseqBlock Block(
        string uuid,
        string text,
        string? journalDate = "2026-12-16",
        params (string Key, string Value)[] properties) =>
        new(uuid, text,
            properties.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase),
            [],
            journalDate);

    private static (LogseqSyncService Service, FakeTududiClient Tududi, FakeLogseqClient Logseq, FakeSyncLock Lock) CreateService()
    {
        var tududi = new FakeTududiClient();
        var logseq = new FakeLogseqClient { GraphName = "my graph" };
        var syncLock = new FakeSyncLock();
        return (new LogseqSyncService(tududi, logseq, syncLock), tududi, logseq, syncLock);
    }

    [Fact]
    public async Task Comment_adds_idea_as_comment_and_marks_block()
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "idea text");
        tududi.Tasks.Add(new TududiTask("t1", 10, "Task", "", "pending", null));
        tududi.OnCreateComment = (taskUid, body) => new CreatedComment("c1", taskUid);

        var created = await service.CommentAsync("b1", "t1");

        Assert.Equal("t1", created.TaskUid);
        Assert.Single(tududi.CreatedComments);
        Assert.Equal(("t1", "idea text", "c1"), (
            tududi.CreatedComments[0].TaskUid,
            tududi.CreatedComments[0].Body,
            tududi.CreatedComments[0].Result.Uid));
        Assert.Contains(("b1", MarkerProperties.Comment, "t1"), logseq.UpsertedProperties);
    }

    [Fact]
    public async Task Comment_uses_trimmed_body_override()
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "idea text");
        tududi.Tasks.Add(new TududiTask("t1", 10, "Task", "", "pending", null));

        await service.CommentAsync("b1", "t1", "  rephrased\nidea  ");

        Assert.Single(tududi.CreatedComments);
        Assert.Equal("rephrased\nidea", tududi.CreatedComments[0].Body);
    }

    [Fact]
    public async Task Comment_rejects_marked_missing_block_and_missing_target()
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["marked"] = Block("marked", "idea", properties: [(MarkerProperties.Comment, "other")]);
        logseq.Blocks["b1"] = Block("b1", "idea");
        tududi.Tasks.Add(new TududiTask("t1", 10, "Task", "", "pending", null));

        await Assert.ThrowsAsync<SyncException>(() => service.CommentAsync("marked", "t1"));
        await Assert.ThrowsAsync<SyncException>(() => service.CommentAsync("missing", "t1"));
        await Assert.ThrowsAsync<SyncException>(() => service.CommentAsync("b1", "nope"));

        Assert.Empty(tududi.CreatedComments);
        Assert.Empty(logseq.UpsertedProperties);
    }

    [Fact]
    public async Task Comment_rejects_blank_body()
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "idea text");
        tududi.Tasks.Add(new TududiTask("t1", 10, "Task", "", "pending", null));

        await Assert.ThrowsAsync<SyncException>(() => service.CommentAsync("b1", "t1", " \n "));

        Assert.Empty(tududi.CreatedComments);
        Assert.Empty(logseq.UpsertedProperties);
    }

    [Fact]
    public async Task Comment_reports_created_comment_if_marker_write_fails()
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "idea text");
        tududi.Tasks.Add(new TududiTask("t1", 10, "Task", "", "pending", null));
        tududi.OnCreateComment = (taskUid, _) => new CreatedComment("c1", taskUid);
        logseq.OnUpsertProperty = (_, _, _) => throw new IOException("boom");

        var ex = await Assert.ThrowsAsync<SyncException>(() => service.CommentAsync("b1", "t1"));

        Assert.Contains("c1", ex.Message);
        Assert.Contains("t1", ex.Message);
        Assert.Contains("boom", ex.Message);
        Assert.Single(tududi.CreatedComments);
    }
}
