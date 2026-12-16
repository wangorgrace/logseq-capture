using LogseqSync.Core;

namespace LogseqSync.Tests;

public class NoteTests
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
    public async Task CreateNote_creates_note_with_defaults_project_and_marks_block()
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "Note body\nline2");
        tududi.Projects.Add(new TududiProject("p1", 3, "Work"));
        tududi.OnCreateNote = note => new CreatedNote("n1", note.Title);

        var created = await service.CreateNoteAsync("b1", projectName: "Work");

        Assert.Equal("n1", created.Uid);
        Assert.Single(tududi.CreatedNotes);
        var note = tududi.CreatedNotes[0].Note;
        Assert.Equal("Note body line2", note.Title);
        Assert.Equal("Note body\nline2", note.Content);
        Assert.Equal("p1", note.ProjectUid);
        Assert.Contains(("b1", MarkerProperties.Note, created.Uid), logseq.UpsertedProperties);
    }

    [Fact]
    public async Task CreateNote_uses_title_and_content_overrides()
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "Note body\nline2");
        tududi.Projects.Add(new TududiProject("p1", 3, "Work"));

        await service.CreateNoteAsync("b1", titleOverride: "  My title ", contentOverride: "\n# Heading\n\n- item\n");

        var note = tududi.CreatedNotes[0].Note;
        Assert.Equal("My title", note.Title);
        Assert.Equal("# Heading\n\n- item", note.Content);
        Assert.Null(note.ProjectUid);
    }

    [Fact]
    public async Task CreateNote_rejects_marked_missing_block_bad_inputs()
    {
        var (service, tududi, logseq, _) = CreateService();
        foreach (var marker in MarkerProperties.Destinations)
            logseq.Blocks[$"marked-{marker}"] = Block($"marked-{marker}", "idea", properties: [(marker, "x")]);
        logseq.Blocks["b1"] = Block("b1", "idea");
        tududi.Projects.Add(new TududiProject("p1", 3, "Work"));

        foreach (var marker in MarkerProperties.Destinations)
            await Assert.ThrowsAsync<SyncException>(() => service.CreateNoteAsync($"marked-{marker}"));
        await Assert.ThrowsAsync<SyncException>(() => service.CreateNoteAsync("missing"));
        await Assert.ThrowsAsync<SyncException>(() => service.CreateNoteAsync("b1", titleOverride: " \n "));
        await Assert.ThrowsAsync<SyncException>(() => service.CreateNoteAsync("b1", contentOverride: " \n "));
        await Assert.ThrowsAsync<SyncException>(() => service.CreateNoteAsync("b1", projectName: "Nope"));

        Assert.Empty(tududi.CreatedNotes);
        Assert.Empty(logseq.UpsertedProperties);
    }

    [Fact]
    public async Task CreateNote_reports_created_note_if_marker_write_fails()
    {
        var (service, tududi, logseq, _) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "idea text");
        tududi.OnCreateNote = note => new CreatedNote("n1", note.Title);
        logseq.OnUpsertProperty = (_, _, _) => throw new IOException("boom");

        var ex = await Assert.ThrowsAsync<SyncException>(() => service.CreateNoteAsync("b1"));

        Assert.Contains("n1", ex.Message);
        Assert.Contains("idea text", ex.Message);
        Assert.Contains("boom", ex.Message);
        Assert.Single(tududi.CreatedNotes);
    }

    [Fact]
    public async Task CreateNote_acquires_sync_lock()
    {
        var (service, _, logseq, syncLock) = CreateService();
        logseq.Blocks["b1"] = Block("b1", "idea text");

        await service.CreateNoteAsync("b1");

        Assert.Equal(1, syncLock.AcquireCount);
    }
}
