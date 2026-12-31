using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace LogseqSync.Core.Clients;

public sealed class TududiClient : ITududiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _token;

    public TududiClient(HttpClient http, SyncConfig config)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(config);
        config.ValidateTududi();
        _http = http;
        _baseUrl = config.TududiUrl.TrimEnd('/');
        _token = config.TududiApiToken;
    }

    public async Task<IReadOnlyList<TududiProject>> ListProjectsAsync(CancellationToken ct = default)
    {
        using var doc = await SendAsync(HttpMethod.Get, "/api/projects", null, ct);
        return ListItems(doc.RootElement, "projects").Select(ParseProject).ToList();
    }

    public async Task<IReadOnlyList<TududiTask>> ListTasksAsync(CancellationToken ct = default)
    {
        using var doc = await SendAsync(HttpMethod.Get, "/api/tasks?type=all", null, ct);
        var tasks = new List<TududiTask>();
        foreach (var item in ListItems(doc.RootElement, "tasks"))
            AddTaskTree(item, tasks);
        return tasks;
    }

    private static void AddTaskTree(JsonElement e, List<TududiTask> tasks)
    {
        tasks.Add(ParseTask(e));
        if (e.ValueKind == JsonValueKind.Object &&
            e.TryGetProperty("subtasks", out var subtasks) &&
            subtasks.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in subtasks.EnumerateArray())
                AddTaskTree(child, tasks);
        }
    }

    public async Task<TududiTask?> GetTaskAsync(string idOrUid, CancellationToken ct = default)
    {
        var (status, text) = await RequestAsync(HttpMethod.Get, $"/api/task/{Uri.EscapeDataString(idOrUid)}", null, ct);
        if (status == 404)
            return null;
        using var doc = ParseSuccess(status, text);
        return ParseTask(Unwrap(doc.RootElement, "task"));
    }

    public async Task<CreatedTask> CreateTaskAsync(NewTask task, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        var payload = new Dictionary<string, object?> { ["name"] = task.Name };
        if (!string.IsNullOrEmpty(task.Note))
            payload["note"] = task.Note;
        if (task.ProjectId.HasValue)
            payload["project_id"] = task.ProjectId.Value;
        if (!string.IsNullOrEmpty(task.DueDate))
            payload["due_date"] = task.DueDate;
        if (!string.IsNullOrEmpty(task.Priority))
            payload["priority"] = task.Priority;
        if (task.ParentTaskId.HasValue)
            payload["parent_task_id"] = task.ParentTaskId.Value;

        using var doc = await SendAsync(HttpMethod.Post, "/api/task", payload, ct);
        var item = Unwrap(doc.RootElement, "task");
        return new CreatedTask(RequireString(item, "uid"), RequireInt(item, "id"), RequireString(item, "name"));
    }

    public async Task<CreatedComment> CreateCommentAsync(string taskUid, string body, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?> { ["body"] = body };
        using var doc = await SendAsync(HttpMethod.Post, $"/api/task/{Uri.EscapeDataString(taskUid)}/comments", payload, ct);
        var item = Unwrap(doc.RootElement, "comment");
        return new CreatedComment(RequireString(item, "uid"), taskUid);
    }

    public async Task<CreatedNote> CreateNoteAsync(NewNote note, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(note);
        var payload = new Dictionary<string, object?>
        {
            ["title"] = note.Title,
            ["content"] = note.Content,
        };
        if (note.ProjectUid is not null)
            payload["project_uid"] = note.ProjectUid;

        using var doc = await SendAsync(HttpMethod.Post, "/api/note", payload, ct);
        var item = Unwrap(doc.RootElement, "note");
        return new CreatedNote(RequireString(item, "uid"), RequireString(item, "title"));
    }

    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var (status, text) = await RequestAsync(method, path, body, ct);
        return ParseSuccess(status, text);
    }

    private async Task<(int Status, string Body)> RequestAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, _baseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new SyncException($"无法连接 tududi：{ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new SyncException("tududi 请求超时", ex);
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            return ((int)response.StatusCode, text);
        }
    }

    private JsonDocument ParseSuccess(int status, string text)
    {
        if (status < 200 || status >= 300)
            throw new SyncException($"tududi 请求失败（{status}）：{Snippet(text)}");
        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new SyncException("tududi 返回了无法解析的响应", ex);
        }
    }

    private static IEnumerable<JsonElement> ListItems(JsonElement root, string wrapper)
    {
        if (root.ValueKind == JsonValueKind.Array)
            return root.EnumerateArray().ToList();
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty(wrapper, out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
            return arr.EnumerateArray().ToList();
        throw Invalid();
    }

    private static JsonElement Unwrap(JsonElement root, string wrapper)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw Invalid();
        return root.TryGetProperty(wrapper, out var inner) && inner.ValueKind == JsonValueKind.Object
            ? inner
            : root;
    }

    private static TududiProject ParseProject(JsonElement e) =>
        new(RequireString(e, "uid"), RequireInt(e, "id"), RequireString(e, "name"));

    private static TududiTask ParseTask(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw Invalid();
        var uid = RequireString(e, "uid");
        var id = RequireInt(e, "id");
        var name = RequireString(e, "name");
        var note = e.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "";
        var status = ParseStatus(e);

        int? projectId = null;
        if (e.TryGetProperty("project_id", out var pid) && pid.ValueKind == JsonValueKind.Number && pid.TryGetInt32(out var p))
            projectId = p;
        else if (e.TryGetProperty("project", out var project) && project.ValueKind == JsonValueKind.Object &&
                 project.TryGetProperty("id", out var prid) && prid.ValueKind == JsonValueKind.Number && prid.TryGetInt32(out var pr))
            projectId = pr;

        return new TududiTask(uid, id, name, note, status, projectId,
            ParseDueDate(e), ParsePriority(e), ParseTags(e));
    }

    private static DateOnly? ParseDueDate(JsonElement e) =>
        e.TryGetProperty("due_date", out var d) && d.ValueKind == JsonValueKind.String &&
        d.GetString() is { Length: >= 10 } text &&
        DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    private static string ParsePriority(JsonElement e)
    {
        if (!e.TryGetProperty("priority", out var p))
            return "low";
        if (p.ValueKind == JsonValueKind.Number)
            return p.TryGetInt32(out var n) ? n switch { 1 => "medium", 2 => "high", _ => "low" } : "low";
        if (p.ValueKind == JsonValueKind.String)
        {
            var value = p.GetString()!.Trim().ToLowerInvariant();
            return value is "low" or "medium" or "high" ? value : "low";
        }
        return "low";
    }

    private static IReadOnlyList<string>? ParseTags(JsonElement e)
    {
        if (!e.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Array)
            return null;
        var names = new List<string>();
        foreach (var tag in tags.EnumerateArray())
        {
            string? name = tag.ValueKind == JsonValueKind.String ? tag.GetString()
                : tag.ValueKind == JsonValueKind.Object && tag.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                    ? n.GetString()
                    : null;
            if (!string.IsNullOrWhiteSpace(name))
                names.Add(name.Trim());
        }
        return names.Count > 0 ? names : null;
    }

    // Real tududi returns numeric statuses (0 not_started … 6 planned); tests/fixtures may use strings.
    private static string ParseStatus(JsonElement e)
    {
        if (!e.TryGetProperty("status", out var s))
            throw Invalid();
        if (s.ValueKind == JsonValueKind.String)
        {
            var value = s.GetString()!.Trim();
            return string.Equals(value, "done", StringComparison.OrdinalIgnoreCase) ? "completed" : value;
        }
        if (s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var n))
            return n switch
            {
                0 => "pending",
                1 => "in_progress",
                2 => "completed",
                3 => "archived",
                4 => "waiting",
                5 => "cancelled",
                6 => "planned",
                _ => n.ToString(),
            };
        throw Invalid();
    }

    private static string RequireString(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object &&
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw Invalid();

    private static int RequireInt(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object &&
        obj.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var result)
            ? result
            : throw Invalid();

    private string Snippet(string text)
    {
        var trimmed = text.Trim();
        var safe = _token.Length > 0 ? trimmed.Replace(_token, "***") : trimmed;
        return safe.Length <= 300 ? safe : safe[..300] + "…";
    }

    private static SyncException Invalid() => new("tududi 返回了无法解析的响应");
}
