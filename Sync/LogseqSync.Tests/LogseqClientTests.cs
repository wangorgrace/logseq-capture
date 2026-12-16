using System.Net;
using System.Text;
using System.Text.Json;
using LogseqSync.Core;
using LogseqSync.Core.Clients;

namespace LogseqSync.Tests;

public class LogseqClientTests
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

    private static (LogseqClient Client, StubHandler Handler) Create()
    {
        var handler = new StubHandler();
        var http = new HttpClient(handler);
        return (new LogseqClient(http, Config()), handler);
    }

    private static JsonElement CallBody(StubHandler handler, int index = 0)
    {
        using var doc = JsonDocument.Parse(handler.RequestBodies[index]);
        return doc.RootElement.Clone();
    }

    private static void AssertCall(JsonElement body, string method, int argCount)
    {
        Assert.Equal(method, body.GetProperty("method").GetString());
        Assert.Equal(argCount, body.GetProperty("args").GetArrayLength());
    }

    [Fact]
    public async Task CurrentGraphName_posts_method_and_reads_name()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.OK, """{"name":"My Graph"}""");

        var name = await client.GetCurrentGraphNameAsync();

        Assert.Equal("My Graph", name);
        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("http://127.0.0.1:12315/api", req.RequestUri?.ToString());
        Assert.Equal("Bearer logseq-token", req.Headers.Authorization?.ToString());
        var body = CallBody(handler);
        AssertCall(body, "logseq.App.getCurrentGraph", 0);

        handler.Respond(HttpStatusCode.OK, """{}""");
        await Assert.ThrowsAsync<SyncException>(() => client.GetCurrentGraphNameAsync());

        handler.Respond(HttpStatusCode.OK, """{"name":""}""");
        await Assert.ThrowsAsync<SyncException>(() => client.GetCurrentGraphNameAsync());
    }

    [Fact]
    public async Task GetBlock_returns_null_or_parses_tree_properties_and_journal_date()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.OK, "null");
        handler.Respond(HttpStatusCode.OK, """
            {"uuid":"b1","content":"idea","properties":{"tududi-task":"t1"},"children":[{"uuid":"c1","content":"child","properties":{},"children":[]}],
             "page":{"name":"2026_12_16","journal?":true}}
            """);

        Assert.Null(await client.GetBlockAsync("b1"));

        var block = await client.GetBlockAsync("b1");

        Assert.NotNull(block);
        Assert.Equal("b1", block.Uuid);
        Assert.Equal("idea", block.Text);
        Assert.Equal("t1", block.Properties["tududi-task"]);
        Assert.Equal("c1", Assert.Single(block.Children).Uuid);
        Assert.Equal("2026-12-16", block.JournalDate);

        var body = CallBody(handler, 1);
        AssertCall(body, "logseq.Editor.getBlock", 2);
        Assert.Equal("b1", body.GetProperty("args")[0].GetString());
        Assert.True(body.GetProperty("args")[1].GetProperty("includeChildren").GetBoolean());
    }

    [Fact]
    public async Task GetJournalTopLevelBlocks_finds_journal_page_for_date_and_sets_date()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.OK, """
            [{"name":"2026_12_16","originalName":"2026_12_16","journal?":true},
             {"name":"Dec 17th, 2026","originalName":"Dec 17th, 2026","journal?":true},
             {"name":"Other","journal?":false}]
            """);
        handler.Respond(HttpStatusCode.OK, """
            [{"uuid":"b1","content":"idea","properties":{},"children":[]}]
            """);

        var blocks = await client.GetJournalTopLevelBlocksAsync(new DateOnly(2026, 12, 17));

        var block = Assert.Single(blocks);
        Assert.Equal("b1", block.Uuid);
        Assert.Equal("2026-12-17", block.JournalDate);
        var treeBody = CallBody(handler, 1);
        AssertCall(treeBody, "logseq.Editor.getPageBlocksTree", 1);
        Assert.Equal("Dec 17th, 2026", treeBody.GetProperty("args")[0].GetString());

        var (emptyClient, emptyHandler) = Create();
        emptyHandler.Respond(HttpStatusCode.OK, """
            [{"name":"2026_12_16","originalName":"2026_12_16","journal?":true}]
            """);

        Assert.Empty(await emptyClient.GetJournalTopLevelBlocksAsync(new DateOnly(2026, 12, 18)));
        Assert.Single(emptyHandler.Requests);
    }

    [Fact]
    public async Task UpsertProperty_and_InsertChildBlock_post_expected_calls()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.OK, "null");
        handler.Respond(HttpStatusCode.OK, """{"uuid":"new1"}""");
        handler.Respond(HttpStatusCode.OK, "null");

        await client.UpsertBlockPropertyAsync("b1", "tududi-task", "t1");
        var newUuid = await client.InsertChildBlockAsync("b1", "text");

        Assert.Equal("new1", newUuid);
        var upsertBody = CallBody(handler, 0);
        AssertCall(upsertBody, "logseq.Editor.upsertBlockProperty", 3);
        Assert.Equal("b1", upsertBody.GetProperty("args")[0].GetString());
        Assert.Equal("tududi-task", upsertBody.GetProperty("args")[1].GetString());
        Assert.Equal("t1", upsertBody.GetProperty("args")[2].GetString());

        var insertBody = CallBody(handler, 1);
        AssertCall(insertBody, "logseq.Editor.insertBlock", 3);
        Assert.Equal("b1", insertBody.GetProperty("args")[0].GetString());
        Assert.Equal("text", insertBody.GetProperty("args")[1].GetString());
        Assert.False(insertBody.GetProperty("args")[2].GetProperty("sibling").GetBoolean());

        await Assert.ThrowsAsync<SyncException>(() => client.InsertChildBlockAsync("b1", "text"));
    }

    [Fact]
    public async Task Api_error_response_or_http_failure_becomes_SyncException()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.Unauthorized, "bad token");
        var httpError = await Assert.ThrowsAsync<SyncException>(() => client.GetCurrentGraphNameAsync());
        Assert.Contains("401", httpError.Message);
        Assert.DoesNotContain("logseq-token", httpError.Message);

        handler.Respond(HttpStatusCode.OK, """{"error":"boom"}""");
        var apiError = await Assert.ThrowsAsync<SyncException>(() => client.GetCurrentGraphNameAsync());
        Assert.Contains("boom", apiError.Message);

        handler.Respond(HttpStatusCode.OK, "not json");
        var parseError = await Assert.ThrowsAsync<SyncException>(() => client.GetCurrentGraphNameAsync());
        Assert.Contains("无法解析", parseError.Message);
    }

    [Fact]
    public async Task Api_and_http_errors_scrub_configured_token()
    {
        var (client, handler) = Create();
        handler.Respond(HttpStatusCode.Unauthorized, """{"error":"bad logseq-token"}""");
        handler.Respond(HttpStatusCode.OK, """{"error":"rejected logseq-token"}""");

        var httpError = await Assert.ThrowsAsync<SyncException>(() => client.GetCurrentGraphNameAsync());
        Assert.DoesNotContain("logseq-token", httpError.Message);
        Assert.Contains("***", httpError.Message);

        var apiError = await Assert.ThrowsAsync<SyncException>(() => client.GetCurrentGraphNameAsync());
        Assert.DoesNotContain("logseq-token", apiError.Message);
        Assert.Contains("***", apiError.Message);
    }

    [Theory]
    [InlineData("2026_12_16", 2026, 12, 16)]
    [InlineData("2026-12-16", 2026, 12, 16)]
    [InlineData("Dec 16th, 2026", 2026, 12, 16)]
    public void TryParseJournalDate_parses_common_formats(string name, int y, int m, int d)
    {
        Assert.True(LogseqClient.TryParseJournalDate(name, out var date));
        Assert.Equal(new DateOnly(y, m, d), date);
    }

    [Theory]
    [InlineData("not a date")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParseJournalDate_rejects_invalid_names(string? name)
    {
        Assert.False(LogseqClient.TryParseJournalDate(name, out _));
    }
}
