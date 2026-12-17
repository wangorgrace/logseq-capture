using LogseqSync.Core;

namespace LogseqSync.Tests;

public class SourceAgnosticTests
{
    private static (LogseqSyncService Service, FakeTududiClient Tududi, FakeLogseqClient Logseq, FakeSyncLock Lock) CreateService()
    {
        var tududi = new FakeTududiClient();
        var logseq = new FakeLogseqClient { GraphName = "my graph" };
        var syncLock = new FakeSyncLock();
        return (new LogseqSyncService(tududi, logseq, syncLock), tududi, logseq, syncLock);
    }

    [Fact]
    public async Task Promote_without_block_requires_title_and_creates_task_without_logseq_side_effects()
    {
        var (service, tududi, logseq, _) = CreateService();
        tududi.OnCreateTask = _ => new CreatedTask("t1", 101, "T");

        var created = await service.PromoteAsync(null, new PromoteRequest(Title: "T", Note: "N"));

        Assert.Equal("t1", created.Uid);
        var newTask = Assert.Single(tududi.CreatedTasks);
        Assert.Equal("T", newTask.Name);
        Assert.Equal("N", newTask.Note);
        Assert.DoesNotContain("来源 Logseq", newTask.Note);
        Assert.Empty(logseq.GetBlockCalls);
        Assert.Empty(logseq.UpsertedProperties);
    }

    [Fact]
    public async Task Promote_without_block_rejects_missing_title()
    {
        var (service, tududi, logseq, _) = CreateService();

        await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync(null, new PromoteRequest(Note: "N")));
        await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync(null, new PromoteRequest(Title: " \n ", Note: "N")));

        Assert.Empty(tududi.CreatedTasks);
        Assert.Empty(logseq.GetBlockCalls);
        Assert.Empty(logseq.UpsertedProperties);
    }

    [Fact]
    public async Task Promote_without_block_still_validates_parent_and_inherits_project()
    {
        var (service, tududi, logseq, _) = CreateService();
        tududi.Tasks.Add(new TududiTask("parent-uid", 50, "Parent", "", "pending", 7));
        tududi.Tasks.Add(new TududiTask("done-uid", 51, "Done", "", "completed", 7));
        tududi.Tasks.Add(new TududiTask("archived-uid", 52, "Archived", "", "archived", 7));

        await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync(null, new PromoteRequest(Title: "T", ParentTaskIdentifier: "missing")));
        await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync(null, new PromoteRequest(Title: "T", ParentTaskIdentifier: "done-uid")));
        await Assert.ThrowsAsync<SyncException>(() =>
            service.PromoteAsync(null, new PromoteRequest(Title: "T", ParentTaskIdentifier: "archived-uid")));
        Assert.Empty(tududi.CreatedTasks);

        await service.PromoteAsync(null, new PromoteRequest(Title: "T", ParentTaskIdentifier: "parent-uid"));

        var newTask = Assert.Single(tududi.CreatedTasks);
        Assert.Equal(50, newTask.ParentTaskId);
        Assert.Equal(7, newTask.ProjectId);
        Assert.Empty(logseq.GetBlockCalls);
        Assert.Empty(logseq.UpsertedProperties);
    }

    [Fact]
    public async Task Comment_without_block_uses_body_and_skips_marker()
    {
        var (service, tududi, logseq, _) = CreateService();
        tududi.Tasks.Add(new TududiTask("task-uid", 10, "Task", "", "pending", null));
        tududi.OnCreateComment = (taskUid, _) => new CreatedComment("c1", taskUid);

        var created = await service.CommentAsync(null, "task-uid", "  body  ");

        Assert.Equal("c1", created.Uid);
        var comment = Assert.Single(tududi.CreatedComments);
        Assert.Equal("task-uid", comment.TaskUid);
        Assert.Equal("body", comment.Body);
        Assert.Empty(logseq.GetBlockCalls);
        Assert.Empty(logseq.UpsertedProperties);
    }

    [Fact]
    public async Task Comment_without_block_rejects_missing_body()
    {
        var (service, tududi, logseq, _) = CreateService();
        tududi.Tasks.Add(new TududiTask("task-uid", 10, "Task", "", "pending", null));

        await Assert.ThrowsAsync<SyncException>(() => service.CommentAsync(null, "task-uid", null));
        await Assert.ThrowsAsync<SyncException>(() => service.CommentAsync(null, "task-uid", " \n "));

        Assert.Empty(tududi.CreatedComments);
        Assert.Empty(tududi.GetTaskCalls);
        Assert.Empty(logseq.GetBlockCalls);
        Assert.Empty(logseq.UpsertedProperties);
    }

    [Fact]
    public async Task Note_without_block_requires_title_and_content()
    {
        var (service, tududi, logseq, _) = CreateService();
        tududi.OnCreateNote = note => new CreatedNote("n1", note.Title);

        var created = await service.CreateNoteAsync(null, "Title", "Body", null);

        Assert.Equal("n1", created.Uid);
        var note = Assert.Single(tududi.CreatedNotes).Note;
        Assert.Equal(new NewNote("Title", "Body", null), note);
        Assert.Empty(logseq.GetBlockCalls);
        Assert.Empty(logseq.UpsertedProperties);

        var (missingTitleService, missingTitleTududi, missingTitleLogseq, _) = CreateService();
        await Assert.ThrowsAsync<SyncException>(() =>
            missingTitleService.CreateNoteAsync(null, null, "Body", null));
        await Assert.ThrowsAsync<SyncException>(() =>
            missingTitleService.CreateNoteAsync(null, " \n ", "Body", null));
        Assert.Empty(missingTitleTududi.CreatedNotes);

        var (missingContentService, missingContentTududi, missingContentLogseq, _) = CreateService();
        await Assert.ThrowsAsync<SyncException>(() =>
            missingContentService.CreateNoteAsync(null, "Title", null, null));
        await Assert.ThrowsAsync<SyncException>(() =>
            missingContentService.CreateNoteAsync(null, "Title", " \n ", null));
        Assert.Empty(missingContentTududi.CreatedNotes);

        Assert.Empty(missingTitleLogseq.GetBlockCalls);
        Assert.Empty(missingTitleLogseq.UpsertedProperties);
        Assert.Empty(missingContentLogseq.GetBlockCalls);
        Assert.Empty(missingContentLogseq.UpsertedProperties);
    }
}
