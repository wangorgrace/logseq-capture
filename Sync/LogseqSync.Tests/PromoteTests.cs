using LogseqSync.Core;

namespace LogseqSync.Tests;

public class PromoteTests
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
    public async Task Promote_creates_task_with_source_note_and_marks_block()
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "Buy milk\nsoon", "2026-12-16");
        tududi.Projects.Add(new TududiProject("p1", 7, "Work"));
        tududi.OnCreateTask = _ => new CreatedTask("t1", 101, "Buy milk soon");

        var created = await service.PromoteAsync(
            "b1",
            new PromoteRequest(ProjectName: "Work", DueDate: "2026-12-31", Priority: "high", Note: "detail"));

        Assert.Equal("Buy milk soon", created.Name);
        Assert.Single(tududi.CreatedTasks);
        var newTask = tududi.CreatedTasks[0];
        Assert.Equal("Buy milk soon", newTask.Name);
        var lines = newTask.Note.Split('\n');
        Assert.Equal("来源 Logseq：[2026-12-16](logseq://graph/my%20graph?block-id=b1)", lines[0]);
        Assert.EndsWith("\n\ndetail", newTask.Note);
        Assert.Equal(7, newTask.ProjectId);
        Assert.Equal("2026-12-31", newTask.DueDate);
        Assert.Equal("high", newTask.Priority);
        Assert.Contains(("b1", MarkerProperties.Task, "t1"), logseq.UpsertedProperties);
    }

    [Theory]
    [InlineData("tududi-task")]
    [InlineData("tududi-comment")]
    [InlineData("tududi-note")]
    public async Task Promote_rejects_already_marked_block(string marker)
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "Buy milk", properties: [(marker, "existing")]);

        await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync("b1", new PromoteRequest()));

        Assert.Empty(tududi.CreatedTasks);
        Assert.Empty(logseq.UpsertedProperties);
        Assert.Equal("existing", logseq.Blocks["b1"].Properties[marker]);
    }

    [Fact]
    public async Task Promote_reports_created_task_if_marker_write_fails()
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "X");
        tududi.OnCreateTask = _ => new CreatedTask("t1", 101, "X");
        logseq.OnUpsertProperty = (_, _, _) => throw new IOException("boom");

        var ex = await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync("b1", new PromoteRequest()));

        Assert.Contains("t1", ex.Message);
        Assert.Contains("101", ex.Message);
        Assert.Contains("X", ex.Message);
        Assert.Contains("boom", ex.Message);
        Assert.Single(tududi.CreatedTasks);
    }

    [Fact]
    public async Task Promote_rejects_missing_block_and_invalid_inputs_without_creating_task()
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["empty"] = Block("empty", "");
        logseq.Blocks["b1"] = Block("b1", "X");
        tududi.Projects.Add(new TududiProject("p1", 7, "Work"));

        await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync("missing", new PromoteRequest()));
        await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync("empty", new PromoteRequest()));
        await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync("b1", new PromoteRequest(Priority: "urgent")));
        await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync("b1", new PromoteRequest(DueDate: "2026/12/31")));
        await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync("b1", new PromoteRequest(ProjectName: "Nope")));

        Assert.Empty(tududi.CreatedTasks);
    }

    [Fact]
    public async Task Promote_uses_explicit_title_and_omits_optional_fields()
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "Buy milk", "2026-12-16");
        tududi.OnCreateTask = _ => new CreatedTask("t1", 101, "自定义标题");

        await service.PromoteAsync("b1", new PromoteRequest(Title: "自定义标题"));

        Assert.Single(tududi.CreatedTasks);
        var newTask = tududi.CreatedTasks[0];
        Assert.Equal("自定义标题", newTask.Name);
        Assert.Null(newTask.ProjectId);
        Assert.Null(newTask.DueDate);
        Assert.Null(newTask.Priority);
        Assert.Equal(
            "来源 Logseq：[2026-12-16](logseq://graph/my%20graph?block-id=b1)",
            newTask.Note);
    }

    [Fact]
    public async Task Promote_acquires_sync_lock()
    {
        var (service, tududi, logseq, syncLock) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "X");
        tududi.OnCreateTask = _ => new CreatedTask("t1", 101, "X");

        await service.PromoteAsync("b1", new PromoteRequest());

        Assert.Equal(1, syncLock.AcquireCount);
    }
}
