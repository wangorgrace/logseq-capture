using System.Text;
using System.Text.Json;
using LogseqSync.Cli;
using LogseqSync.Core;

namespace LogseqSync.Tests;

public class CommandLineTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);

    private static LogseqBlock Block(
        string uuid, string text, string? journalDate = "2026-12-16",
        params (string Key, string Value)[] properties) =>
        new(uuid, text,
            properties.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase),
            [],
            journalDate);

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(
        string[] args,
        FakeTududiClient? tududi = null,
        FakeLogseqClient? logseq = null,
        Func<LogseqSyncService>? serviceFactory = null)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        serviceFactory ??= () => new LogseqSyncService(
            tududi ?? new FakeTududiClient(),
            logseq ?? new FakeLogseqClient(),
            new FakeSyncLock(),
            () => Today);
        var exitCode = await CommandLine.RunAsync(args, stdout, stderr, serviceFactory, Today);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "logseq-sync-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public async Task ListIdeas_uses_default_range_and_prints_contract_json()
    {
        var logseq = new FakeLogseqClient();
        logseq.Journals[new DateOnly(2026, 12, 3)] = [Block("b1", "idea text", "2026-12-03")];

        var (exitCode, stdout, stderr) = await RunAsync(["list-ideas"], logseq: logseq);

        Assert.Equal(0, exitCode);
        Assert.Equal("", stderr);
        Assert.Equal(new DateOnly(2026, 12, 3), logseq.JournalRequests[0]);
        Assert.Equal(Today, logseq.JournalRequests[^1]);
        Assert.Equal(14, logseq.JournalRequests.Count);

        using var json = JsonDocument.Parse(stdout);
        var ideas = json.RootElement.GetProperty("ideas");
        Assert.Equal(1, ideas.GetArrayLength());
        Assert.Equal("b1", ideas[0].GetProperty("blockUuid").GetString());
        Assert.Equal("idea text", ideas[0].GetProperty("text").GetString());
        Assert.Equal("2026-12-03", ideas[0].GetProperty("journalDate").GetString());
    }

    [Fact]
    public async Task Promote_parses_all_options_and_prints_task_json()
    {
        var tududi = new FakeTududiClient();
        var logseq = new FakeLogseqClient { GraphName = "my graph" };
        logseq.Blocks["b1"] = Block("b1", "idea");
        tududi.Projects.Add(new TududiProject("p1", 7, "Work"));
        tududi.OnCreateTask = _ => new CreatedTask("t1", 101, "T");

        var (exitCode, stdout, stderr) = await RunAsync(
            ["promote", "b1", "--title", "T", "--project", "Work", "--due", "2026-12-31",
             "--priority", "high", "--note", "N"],
            tududi, logseq);

        Assert.Equal(0, exitCode);
        Assert.Equal("", stderr);
        var newTask = Assert.Single(tududi.CreatedTasks);
        Assert.Equal("T", newTask.Name);
        Assert.Equal(7, newTask.ProjectId);
        Assert.Equal("2026-12-31", newTask.DueDate);
        Assert.Equal("high", newTask.Priority);
        Assert.Equal(
            "来源 Logseq：[2026-12-16](logseq://graph/my%20graph?block-id=b1)\n\nN",
            newTask.Note);

        using var json = JsonDocument.Parse(stdout);
        var task = json.RootElement.GetProperty("task");
        Assert.Equal("t1", task.GetProperty("uid").GetString());
        Assert.Equal(101, task.GetProperty("id").GetInt32());
        Assert.Equal("T", task.GetProperty("name").GetString());
        Assert.Equal("b1", json.RootElement.GetProperty("blockUuid").GetString());
    }

    [Fact]
    public async Task Promote_parses_parent_task_option()
    {
        var tududi = new FakeTududiClient();
        var logseq = new FakeLogseqClient();
        logseq.Blocks["b1"] = Block("b1", "idea");
        tududi.Tasks.Add(new TududiTask("parent-uid", 50, "Parent", "", "pending", 7));

        var (exitCode, stdout, stderr) = await RunAsync(
            ["promote", "b1", "--parent-task", "parent-uid"], tududi, logseq);

        Assert.Equal(0, exitCode);
        Assert.Equal("", stderr);
        var newTask = Assert.Single(tududi.CreatedTasks);
        Assert.Equal(50, newTask.ParentTaskId);
        Assert.Equal(7, newTask.ProjectId);
    }

    [Fact]
    public async Task Comment_and_Note_read_text_files_and_print_json()
    {
        var dir = TempDir();
        try
        {
            var commentFile = Path.Combine(dir, "comment.txt");
            var contentFile = Path.Combine(dir, "note.txt");
            await File.WriteAllTextAsync(commentFile, " 评论\n内容 ", Encoding.UTF8);
            await File.WriteAllTextAsync(contentFile, " 笔记\n内容 ", Encoding.UTF8);

            var tududi = new FakeTududiClient();
            var logseq = new FakeLogseqClient();
            tududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", "", "pending", null));
            logseq.Blocks["b1"] = Block("b1", "idea");

            var commentRun = await RunAsync(
                ["comment", "b1", "--task", "t1", "--text-file", commentFile], tududi, logseq);

            Assert.Equal(0, commentRun.ExitCode);
            Assert.Equal("", commentRun.Stderr);
            var comment = Assert.Single(tududi.CreatedComments);
            Assert.Equal("t1", comment.TaskUid);
            Assert.Equal("评论\n内容", comment.Body);
            using (var json = JsonDocument.Parse(commentRun.Stdout))
            {
                var c = json.RootElement.GetProperty("comment");
                Assert.Equal(comment.Result.Uid, c.GetProperty("uid").GetString());
                Assert.Equal("t1", c.GetProperty("taskUid").GetString());
                Assert.Equal("b1", json.RootElement.GetProperty("blockUuid").GetString());
            }

            var noteTududi = new FakeTududiClient();
            var noteLogseq = new FakeLogseqClient();
            noteTududi.Projects.Add(new TududiProject("p1", 3, "Work"));
            noteTududi.OnCreateNote = n => new CreatedNote("n1", n.Title);
            noteLogseq.Blocks["b2"] = Block("b2", "idea");

            var noteRun = await RunAsync(
                ["note", "b2", "--content-file", contentFile, "--title", "笔记", "--project", "Work"],
                noteTududi, noteLogseq);

            Assert.Equal(0, noteRun.ExitCode);
            Assert.Equal("", noteRun.Stderr);
            var note = Assert.Single(noteTududi.CreatedNotes).Note;
            Assert.Equal("笔记", note.Title);
            Assert.Equal("笔记\n内容", note.Content);
            Assert.Equal("p1", note.ProjectUid);
            using (var json = JsonDocument.Parse(noteRun.Stdout))
            {
                var n = json.RootElement.GetProperty("note");
                Assert.Equal("n1", n.GetProperty("uid").GetString());
                Assert.Equal("笔记", n.GetProperty("title").GetString());
                Assert.Equal("b2", json.RootElement.GetProperty("blockUuid").GetString());
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Promote_without_block_accepts_note_file()
    {
        var dir = TempDir();
        try
        {
            var noteFile = Path.Combine(dir, "note.txt");
            await File.WriteAllTextAsync(noteFile, " 第一行\n第二行 ", Encoding.UTF8);
            var tududi = new FakeTududiClient();
            var logseq = new FakeLogseqClient();

            var (exitCode, stdout, stderr) = await RunAsync(
                ["promote", "--title", "T", "--note-file", noteFile], tududi, logseq);

            Assert.Equal(0, exitCode);
            Assert.Equal("", stderr);
            var newTask = Assert.Single(tududi.CreatedTasks);
            Assert.Equal("T", newTask.Name);
            Assert.Equal("第一行\n第二行", newTask.Note);
            Assert.Empty(logseq.GetBlockCalls);
            Assert.Empty(logseq.UpsertedProperties);
            using var json = JsonDocument.Parse(stdout);
            Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("blockUuid").ValueKind);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Promote_rejects_note_and_note_file_together()
    {
        var (exitCode, stdout, stderr) = await RunAsync(
            ["promote", "--title", "T", "--note", "N", "--note-file", "unused.txt"]);

        Assert.Equal(1, exitCode);
        Assert.Equal("", stdout);
        Assert.Contains("不能同时指定 --note 和 --note-file", stderr);
    }

    [Fact]
    public async Task Comment_and_note_work_without_block_positional()
    {
        var dir = TempDir();
        try
        {
            var commentFile = Path.Combine(dir, "comment.txt");
            var contentFile = Path.Combine(dir, "note.txt");
            await File.WriteAllTextAsync(commentFile, "评论", Encoding.UTF8);
            await File.WriteAllTextAsync(contentFile, "笔记内容", Encoding.UTF8);

            var commentTududi = new FakeTududiClient();
            var commentLogseq = new FakeLogseqClient();
            commentTududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", "", "pending", null));

            var commentRun = await RunAsync(
                ["comment", "--task", "t1", "--text-file", commentFile], commentTududi, commentLogseq);

            Assert.Equal(0, commentRun.ExitCode);
            Assert.Equal("", commentRun.Stderr);
            var comment = Assert.Single(commentTududi.CreatedComments);
            Assert.Equal("t1", comment.TaskUid);
            Assert.Equal("评论", comment.Body);
            Assert.Empty(commentLogseq.GetBlockCalls);
            Assert.Empty(commentLogseq.UpsertedProperties);
            using (var json = JsonDocument.Parse(commentRun.Stdout))
                Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("blockUuid").ValueKind);

            var noteTududi = new FakeTududiClient();
            var noteLogseq = new FakeLogseqClient();
            noteTududi.OnCreateNote = n => new CreatedNote("n1", n.Title);

            var noteRun = await RunAsync(
                ["note", "--title", "T", "--content-file", contentFile], noteTududi, noteLogseq);

            Assert.Equal(0, noteRun.ExitCode);
            Assert.Equal("", noteRun.Stderr);
            var note = Assert.Single(noteTududi.CreatedNotes).Note;
            Assert.Equal("T", note.Title);
            Assert.Equal("笔记内容", note.Content);
            Assert.Empty(noteLogseq.GetBlockCalls);
            Assert.Empty(noteLogseq.UpsertedProperties);
            using (var json = JsonDocument.Parse(noteRun.Stdout))
                Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("blockUuid").ValueKind);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task ListCompleted_and_WriteBack_print_contract_json()
    {
        const string blockUuid = "bbbbbbbb-0000-0000-0000-0000000000b1";
        const string missingUuid = "cccccccc-0000-0000-0000-0000000000c2";
        var sourceNote =
            $"来源 Logseq：[2026-12-16](logseq://graph/test-graph?block-id={blockUuid})";

        var tududi = new FakeTududiClient();
        var logseq = new FakeLogseqClient();
        tududi.Tasks.Add(new TududiTask("t1", 1, "Done task", sourceNote, "completed", null));
        tududi.Tasks.Add(new TududiTask("t2", 2, "Ghost",
            $"来源 Logseq：[2026-12-16](logseq://graph/test-graph?block-id={missingUuid})", "completed", null));
        logseq.Blocks[blockUuid] = Block(blockUuid, "idea", properties: (MarkerProperties.Task, "t1"));

        var listRun = await RunAsync(["list-completed"], tududi, logseq);

        Assert.Equal(0, listRun.ExitCode);
        Assert.Equal("", listRun.Stderr);
        using (var json = JsonDocument.Parse(listRun.Stdout))
        {
            var tasks = json.RootElement.GetProperty("tasks");
            Assert.Equal(1, tasks.GetArrayLength());
            Assert.Equal("t1", tasks[0].GetProperty("taskUid").GetString());
            Assert.Equal(1, tasks[0].GetProperty("taskId").GetInt32());
            Assert.Equal("Done task", tasks[0].GetProperty("name").GetString());
            Assert.Equal("2026-12-16", tasks[0].GetProperty("journalDate").GetString());
            Assert.Equal(blockUuid, tasks[0].GetProperty("blockUuid").GetString());

            var skipped = json.RootElement.GetProperty("skipped");
            Assert.Equal(1, skipped.GetArrayLength());
            Assert.Equal("t2", skipped[0].GetProperty("identifier").GetString());
            Assert.False(string.IsNullOrWhiteSpace(skipped[0].GetProperty("reason").GetString()));
        }

        var writeTududi = new FakeTududiClient();
        var writeLogseq = new FakeLogseqClient();
        writeTududi.Tasks.Add(new TududiTask("t1", 1, "Task 1", sourceNote, "completed", null));
        writeLogseq.Blocks[blockUuid] = Block(blockUuid, "idea", properties: (MarkerProperties.Task, "t1"));

        var dir = TempDir();
        try
        {
            var summaryFile = Path.Combine(dir, "summary.txt");
            await File.WriteAllTextAsync(summaryFile, "第一段\n\n第二段", Encoding.UTF8);

            var writeRun = await RunAsync(
                ["write-back", "t1", "--summary-file", summaryFile], writeTududi, writeLogseq);

            Assert.Equal(0, writeRun.ExitCode);
            Assert.Equal("", writeRun.Stderr);
            using var json = JsonDocument.Parse(writeRun.Stdout);
            Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("t1", json.RootElement.GetProperty("taskUid").GetString());
            Assert.Equal(blockUuid, json.RootElement.GetProperty("blockUuid").GetString());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Park_and_list_parked_and_unpark_contract_json()
    {
        var dir = TempDir();
        try
        {
            var storePath = Path.Combine(dir, "parked.jsonl");
            var textFile = Path.Combine(dir, "idea.txt");
            await File.WriteAllTextAsync(textFile, " 来自 txt\n想法 ", Encoding.UTF8);
            var logseq = new FakeLogseqClient();
            logseq.Blocks["b1"] = Block("b1", "idea text");
            Func<LogseqSyncService> factory = () => new LogseqSyncService(
                new FakeTududiClient(), logseq, new FakeSyncLock(), () => Today, new ParkedIdeaStore(storePath));

            var parkRun = await RunAsync(["park", "b1"], serviceFactory: factory);
            Assert.Equal(0, parkRun.ExitCode);
            Assert.Equal("", parkRun.Stderr);
            string id;
            using (var json = JsonDocument.Parse(parkRun.Stdout))
            {
                var parked = json.RootElement.GetProperty("parked");
                id = parked.GetProperty("id").GetString()!;
                Assert.False(string.IsNullOrWhiteSpace(id));
                Assert.Equal("idea text", parked.GetProperty("text").GetString());
                Assert.Equal("logseq", parked.GetProperty("source").GetString());
                Assert.Equal("b1", parked.GetProperty("blockUuid").GetString());
                Assert.Equal("2026-12-16", parked.GetProperty("journalDate").GetString());
                Assert.False(string.IsNullOrWhiteSpace(parked.GetProperty("parkedAt").GetString()));
            }
            Assert.Contains(("b1", "tududi-parked", "2026-12-16"), logseq.UpsertedProperties);

            var listRun = await RunAsync(["list-parked"], serviceFactory: factory);
            Assert.Equal(0, listRun.ExitCode);
            Assert.Equal("", listRun.Stderr);
            using (var json = JsonDocument.Parse(listRun.Stdout))
            {
                var parked = json.RootElement.GetProperty("parked");
                Assert.Equal(1, parked.GetArrayLength());
                Assert.Equal(id, parked[0].GetProperty("id").GetString());
            }

            var unparkRun = await RunAsync(["unpark", id], serviceFactory: factory);
            Assert.Equal(0, unparkRun.ExitCode);
            Assert.Equal("", unparkRun.Stderr);
            using (var json = JsonDocument.Parse(unparkRun.Stdout))
            {
                Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(id, json.RootElement.GetProperty("id").GetString());
            }
            Assert.Contains(("b1", "tududi-parked"), logseq.RemovedProperties);

            var textParkRun = await RunAsync(
                ["park", "--text-file", textFile, "--source", "txt"], serviceFactory: factory);
            Assert.Equal(0, textParkRun.ExitCode);
            Assert.Equal("", textParkRun.Stderr);
            using (var json = JsonDocument.Parse(textParkRun.Stdout))
            {
                var parked = json.RootElement.GetProperty("parked");
                Assert.Equal("来自 txt\n想法", parked.GetProperty("text").GetString());
                Assert.Equal("txt", parked.GetProperty("source").GetString());
                Assert.Equal(JsonValueKind.Null, parked.GetProperty("blockUuid").ValueKind);
                Assert.Equal(JsonValueKind.Null, parked.GetProperty("journalDate").ValueKind);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Missing_required_args_unknown_command_and_service_errors_exit_one_without_stdout()
    {
        var cases = new (string[] Args, Func<LogseqSyncService>? Factory, string? ExpectedMessage)[]
        {
            (["promote"], null, null),
            (["comment", "b1"], null, null),
            (["write-back", "t1"], null, null),
            (["unknown-command"], null, null),
            (["list-ideas"], () => throw new SyncException("配置缺少 token"), "配置缺少 token"),
        };

        foreach (var (args, factory, expectedMessage) in cases)
        {
            var (exitCode, stdout, stderr) = await RunAsync(args, serviceFactory: factory);

            Assert.Equal(1, exitCode);
            Assert.Equal("", stdout);
            Assert.False(string.IsNullOrWhiteSpace(stderr));
            Assert.DoesNotContain("   at ", stderr);
            if (expectedMessage is not null)
                Assert.Contains(expectedMessage, stderr);
        }
    }
}
