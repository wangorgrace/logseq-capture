using LogseqSync.Core;

namespace LogseqSync.Tests;

public class SubtaskTests
{
    private static LogseqBlock Block(string uuid, string text, string journalDate = "2026-12-16") =>
        new(uuid, text, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), [], journalDate);

    private static (LogseqSyncService Service, FakeTududiClient Tududi, FakeLogseqClient Logseq) CreateService()
    {
        var tududi = new FakeTududiClient();
        var logseq = new FakeLogseqClient { GraphName = "my graph" };
        return (new LogseqSyncService(tududi, logseq, new FakeSyncLock()), tududi, logseq);
    }

    [Fact]
    public async Task Promote_with_parent_creates_subtask_and_inherits_parent_project()
    {
        var (service, tududi, logseq) = CreateService();
        tududi.Tasks.Add(new TududiTask("parent-uid", 50, "Parent", "", "pending", 7));
        logseq.Blocks["b1"] = Block("b1", "子任务想法");

        var created = await service.PromoteAsync(
            "b1", new PromoteRequest(ParentTaskIdentifier: "parent-uid"));

        var newTask = Assert.Single(tududi.CreatedTasks);
        Assert.Equal(50, newTask.ParentTaskId);
        Assert.Equal(7, newTask.ProjectId);
        Assert.Equal("子任务想法", newTask.Name);
        Assert.Contains(("b1", MarkerProperties.Task, created.Uid), logseq.UpsertedProperties);
    }

    [Fact]
    public async Task Promote_with_parent_not_found_does_not_create_task()
    {
        var (service, tududi, logseq) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "子任务想法");

        await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync("b1", new PromoteRequest(ParentTaskIdentifier: "missing-parent")));

        Assert.Empty(tududi.CreatedTasks);
        Assert.Empty(logseq.UpsertedProperties);
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("archived")]
    public async Task Promote_with_completed_or_archived_parent_does_not_create_task(string status)
    {
        var (service, tududi, logseq) = CreateService();
        tududi.Tasks.Add(new TududiTask("parent-uid", 50, "Parent", "", status, 7));
        logseq.Blocks["b1"] = Block("b1", "子任务想法");

        var ex = await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync("b1", new PromoteRequest(ParentTaskIdentifier: "parent-uid")));

        Assert.Contains("父任务", ex.Message);
        Assert.Empty(tududi.CreatedTasks);
        Assert.Empty(logseq.UpsertedProperties);
    }

    [Fact]
    public async Task Promote_parent_keeps_explicit_project()
    {
        var (service, tududi, logseq) = CreateService();
        tududi.Tasks.Add(new TududiTask("parent-uid", 50, "Parent", "", "pending", 7));
        tududi.Projects.Add(new TududiProject("p2", 9, "Work"));
        logseq.Blocks["b1"] = Block("b1", "子任务想法");

        await service.PromoteAsync(
            "b1", new PromoteRequest(ProjectName: "Work", ParentTaskIdentifier: "parent-uid"));

        var newTask = Assert.Single(tududi.CreatedTasks);
        Assert.Equal(50, newTask.ParentTaskId);
        Assert.Equal(9, newTask.ProjectId);
    }
}
