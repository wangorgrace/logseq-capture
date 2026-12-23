using System.Net;
using System.Text;
using System.Text.Json;
using LogseqSync.Core;
using LogseqSync.Core.Clients;

namespace LogseqSync.Tests;

public class TududiClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _responses = new();
        public List<HttpRequestMessage> Requests { get; } = new();
        public List<string> RequestBodies { get; } = new();

        public StubHandler Respond(HttpStatusCode status, string body)
        {
            _responses.Enqueue((status, body));
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            RequestBodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            var (status, body) = _responses.Dequeue();
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }
    }

    private static SyncConfig Config() => new()
    {
        TududiUrl = "http://localhost:3002",
        TududiApiToken = "test-token",
        LogseqApiUrl = "http://127.0.0.1:12315",
        LogseqApiToken = "logseq-token",
    };

    private static (TududiClient Client, StubHandler Handler) Create()
    {
        var handler = new StubHandler();
        var http = new HttpClient(handler);
        return (new TududiClient(http, Config()), handler);
    }

    [Fact]
    public async Task ListProjects_sends_bearer_token_and_parses_wrapped_and_array_shapes()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.OK, """{"projects":[{"uid":"p1","id":3,"name":"Work"}]}""");
        handler.Respond(HttpStatusCode.OK, """[{"uid":"p1","id":3,"name":"Work"}]""");

        var wrapped = await client.ListProjectsAsync();
        var direct = await client.ListProjectsAsync();

        Assert.Equal([new TududiProject("p1", 3, "Work")], wrapped);
        Assert.Equal([new TududiProject("p1", 3, "Work")], direct);
        Assert.Equal(2, handler.Requests.Count);
        foreach (var req in handler.Requests)
        {
            Assert.Equal("Bearer test-token", req.Headers.Authorization?.ToString());
            Assert.Equal("http://localhost:3002/api/projects", req.RequestUri?.ToString());
            Assert.Equal(HttpMethod.Get, req.Method);
        }
    }

    [Fact]
    public async Task ListTasks_parses_tasks_and_project_ids()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.OK, """
            {"tasks":[
              {"uid":"t1","id":10,"name":"A","note":"n","status":"completed","project_id":3},
              {"uid":"t2","id":11,"name":"B","status":"pending","project":{"id":4}}
            ]}
            """);

        var tasks = await client.ListTasksAsync();

        Assert.Equal(2, tasks.Count);
        var t1 = tasks[0];
        var t2 = tasks[1];
        Assert.Equal("t1", t1.Uid);
        Assert.Equal(10, t1.Id);
        Assert.Equal("A", t1.Name);
        Assert.Equal("n", t1.Note);
        Assert.Equal("completed", t1.Status);
        Assert.Equal(3, t1.ProjectId);
        Assert.Equal("t2", t2.Uid);
        Assert.Equal(11, t2.Id);
        Assert.Equal("B", t2.Name);
        Assert.Equal("", t2.Note);
        Assert.Equal("pending", t2.Status);
        Assert.Equal(4, t2.ProjectId);
        Assert.Equal("http://localhost:3002/api/tasks?type=all", handler.Requests[0].RequestUri?.ToString());
    }

    [Fact]
    public async Task ListTasks_accepts_real_tududi_numeric_statuses()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.OK, """
            {"tasks":[
              {"uid":"t0","id":1,"name":"A","status":0,"project_id":null,"note":null},
              {"uid":"t2","id":2,"name":"B","status":2,"project":null},
              {"uid":"t3","id":3,"name":"C","status":3}
            ]}
            """);

        var tasks = await client.ListTasksAsync();

        Assert.Equal(["pending", "completed", "archived"], tasks.Select(t => t.Status));
    }

    [Fact]
    public async Task GetTask_returns_null_on_404_and_parses_on_200()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.NotFound, """{"message":"not found"}""");
        handler.Respond(HttpStatusCode.OK, """{"task":{"uid":"t1","id":10,"name":"A","note":"n","status":"completed","project_id":3}}""");

        var missing = await client.GetTaskAsync("missing");
        var found = await client.GetTaskAsync("t1");

        Assert.Null(missing);
        Assert.NotNull(found);
        Assert.Equal(new TududiTask("t1", 10, "A", "n", "completed", 3), found);
        Assert.Equal("http://localhost:3002/api/task/missing", handler.Requests[0].RequestUri?.ToString());
        Assert.Equal("http://localhost:3002/api/task/t1", handler.Requests[1].RequestUri?.ToString());

        handler.Respond(HttpStatusCode.InternalServerError, """{"message":"boom"}""");
        var ex = await Assert.ThrowsAsync<SyncException>(() => client.GetTaskAsync("t1"));
        Assert.Contains("500", ex.Message);
    }

    [Fact]
    public async Task CreateTask_posts_expected_fields_and_parses_response()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.Created, """{"uid":"t1","id":101,"name":"Buy milk"}""");

        var created = await client.CreateTaskAsync(new NewTask("Buy milk", "src", 3, "2026-12-31", "high"));

        Assert.Equal(new CreatedTask("t1", 101, "Buy milk"), created);
        var req = handler.Requests[0];
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("http://localhost:3002/api/task", req.RequestUri?.ToString());
        using var doc = JsonDocument.Parse(handler.RequestBodies[0]);
        var root = doc.RootElement;
        Assert.Equal("Buy milk", root.GetProperty("name").GetString());
        Assert.Equal("src", root.GetProperty("note").GetString());
        Assert.Equal(3, root.GetProperty("project_id").GetInt32());
        Assert.Equal("2026-12-31", root.GetProperty("due_date").GetString());
        Assert.Equal("high", root.GetProperty("priority").GetString());

        handler.Respond(HttpStatusCode.Created, """{"uid":"t2","id":102,"name":"Minimal"}""");
        await client.CreateTaskAsync(new NewTask("Minimal", "", null, null, null));
        using var minimalDoc = JsonDocument.Parse(handler.RequestBodies[1]);
        var minimal = minimalDoc.RootElement;
        Assert.Equal("Minimal", minimal.GetProperty("name").GetString());
        Assert.False(minimal.TryGetProperty("note", out _));
        Assert.False(minimal.TryGetProperty("priority", out _));
        Assert.False(minimal.TryGetProperty("due_date", out _));
        Assert.False(minimal.TryGetProperty("project_id", out _));
    }

    [Fact]
    public async Task CreateTask_sends_parent_task_id_when_set()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.Created, """{"uid":"t2","id":102,"name":"Child"}""");

        await client.CreateTaskAsync(new NewTask("Child", "", 7, null, null, 50));

        using var doc = JsonDocument.Parse(handler.RequestBodies[0]);
        Assert.Equal(50, doc.RootElement.GetProperty("parent_task_id").GetInt32());
    }

    [Fact]
    public async Task ListTasks_flattens_nested_subtasks()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.OK, """
            {"tasks":[
              {"uid":"t1","id":10,"name":"Parent","status":"pending","project_id":3,
               "subtasks":[
                 {"uid":"s1","id":11,"name":"Child","status":"pending","project_id":3,
                  "subtasks":[{"uid":"g1","id":12,"name":"Grandchild","status":"pending","project_id":3}]}
               ]}
            ]}
            """);

        var tasks = await client.ListTasksAsync();

        Assert.Equal(["t1", "s1", "g1"], tasks.Select(t => t.Uid));
        Assert.Equal([10, 11, 12], tasks.Select(t => t.Id));
    }

    [Fact]
    public async Task CreateComment_posts_body_to_task_comments_and_parses_uid()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.Created, """{"comment":{"uid":"c1"}}""");
        handler.Respond(HttpStatusCode.Created, """{"uid":"c1"}""");

        var wrapped = await client.CreateCommentAsync("t1", "hello");
        var direct = await client.CreateCommentAsync("t1", "hello");

        Assert.Equal(new CreatedComment("c1", "t1"), wrapped);
        Assert.Equal(new CreatedComment("c1", "t1"), direct);
        var req = handler.Requests[0];
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("http://localhost:3002/api/task/t1/comments", req.RequestUri?.ToString());
        using var doc = JsonDocument.Parse(handler.RequestBodies[0]);
        Assert.Equal("hello", doc.RootElement.GetProperty("body").GetString());
    }

    [Fact]
    public async Task CreateNote_posts_title_content_project_and_parses_result()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.Created, """{"note":{"uid":"n1","title":"T"}}""");
        handler.Respond(HttpStatusCode.Created, """{"uid":"n1","title":"T"}""");

        var wrapped = await client.CreateNoteAsync(new NewNote("T", "C", "p1"));
        var direct = await client.CreateNoteAsync(new NewNote("T", "C", null));

        Assert.Equal(new CreatedNote("n1", "T"), wrapped);
        Assert.Equal(new CreatedNote("n1", "T"), direct);
        var req = handler.Requests[0];
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("http://localhost:3002/api/note", req.RequestUri?.ToString());
        using var withProject = JsonDocument.Parse(handler.RequestBodies[0]);
        Assert.Equal("T", withProject.RootElement.GetProperty("title").GetString());
        Assert.Equal("C", withProject.RootElement.GetProperty("content").GetString());
        Assert.Equal("p1", withProject.RootElement.GetProperty("project_uid").GetString());
        using var withoutProject = JsonDocument.Parse(handler.RequestBodies[1]);
        Assert.False(withoutProject.RootElement.TryGetProperty("project_uid", out _));
    }

    [Fact]
    public async Task Errors_with_non_success_status_or_html_body_become_SyncException()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.Unauthorized, """{"error":"Unauthorized"}""");
        handler.Respond(HttpStatusCode.OK, "<html><body>oops</body></html>");

        var authEx = await Assert.ThrowsAsync<SyncException>(() => client.ListProjectsAsync());
        Assert.Contains("401", authEx.Message);
        Assert.DoesNotContain("test-token", authEx.Message);

        var htmlEx = await Assert.ThrowsAsync<SyncException>(() => client.ListProjectsAsync());
        Assert.Contains("无法解析", htmlEx.Message);
        Assert.DoesNotContain("test-token", htmlEx.Message);
        Assert.DoesNotContain("   at ", htmlEx.Message);
    }

    [Fact]
    public async Task ListTasks_parses_due_date_priority_and_tags()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.OK, """
            {"tasks":[
              {"uid":"t1","id":1,"name":"Submit report","note":"","status":0,
               "priority":2,"due_date":"2026-12-23","tags":[{"name":"urgent"},{"name":"work"}]},
              {"uid":"t2","id":2,"name":"Plan","status":6,"priority":"medium","tags":[]},
              {"uid":"t3","id":3,"name":"Old","status":1,"priority":0}
            ]}
            """);

        var tasks = await client.ListTasksAsync();

        Assert.Equal(new DateOnly(2026, 12, 23), tasks[0].DueDate);
        Assert.Equal("high", tasks[0].Priority);
        Assert.Equal(["urgent", "work"], tasks[0].Tags);
        Assert.Equal("pending", tasks[0].Status);
        Assert.Null(tasks[1].DueDate);
        Assert.Equal("medium", tasks[1].Priority);
        Assert.Null(tasks[1].Tags);
        Assert.Equal("planned", tasks[1].Status);
        Assert.Equal("low", tasks[2].Priority);
        Assert.Null(tasks[2].DueDate);
        Assert.Null(tasks[2].Tags);
    }

    [Fact]
    public async Task ListTasks_handles_malformed_due_date_priority_and_string_tags()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.OK, """
            {"tasks":[
              {"uid":"t1","id":1,"name":"A","status":0,"due_date":"not-a-date","priority":" HIGH ","tags":["Urgent","","work"]},
              {"uid":"t2","id":2,"name":"B","status":0,"due_date":"2026-12-23T10:00:00Z","priority":null,"tags":"oops"}
            ]}
            """);

        var tasks = await client.ListTasksAsync();

        Assert.Null(tasks[0].DueDate);
        Assert.Equal("high", tasks[0].Priority);
        Assert.Equal(["Urgent", "work"], tasks[0].Tags);
        Assert.Equal(new DateOnly(2026, 12, 23), tasks[1].DueDate);
        Assert.Equal("low", tasks[1].Priority);
        Assert.Null(tasks[1].Tags);
    }
}
