using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LogseqSync.Core.Clients;

public sealed class LogseqClient : ILogseqClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Regex OrdinalSuffix = new(@"(\d{1,2})(st|nd|rd|th)", RegexOptions.IgnoreCase);

    private readonly HttpClient _http;
    private readonly string _apiUrl;
    private readonly string _token;

    public LogseqClient(HttpClient http, SyncConfig config)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();
        _http = http;
        _apiUrl = config.LogseqApiUrl.TrimEnd('/') + "/api";
        _token = config.LogseqApiToken;
    }

    public static bool TryParseJournalDate(string? pageName, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(pageName))
            return false;

        var trimmed = pageName.Trim();
        if (DateOnly.TryParseExact(trimmed, "yyyy_MM_dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            return true;
        if (DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            return true;

        var normalized = OrdinalSuffix.Replace(trimmed, "$1");
        return DateOnly.TryParse(normalized, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date);
    }

    public async Task<string> GetCurrentGraphNameAsync(CancellationToken ct = default)
    {
        using var doc = await PostAsync("logseq.App.getCurrentGraph", [], ct);
        var name = GetString(doc.RootElement, "name");
        if (string.IsNullOrWhiteSpace(name))
            throw new SyncException("无法获取当前 Logseq graph 名称");
        return name;
    }

    public async Task<LogseqBlock?> GetBlockAsync(string blockUuid, CancellationToken ct = default)
    {
        using var doc = await PostAsync("logseq.Editor.getBlock", [blockUuid, new { includeChildren = true }], ct);
        if (doc.RootElement.ValueKind == JsonValueKind.Null)
            return null;
        return ParseBlock(doc.RootElement, null);
    }

    public async Task<IReadOnlyList<LogseqBlock>> GetJournalTopLevelBlocksAsync(DateOnly date, CancellationToken ct = default)
    {
        using var pagesDoc = await PostAsync("logseq.Editor.getAllPages", [], ct);
        if (pagesDoc.RootElement.ValueKind != JsonValueKind.Array)
            throw Invalid();

        string? pageName = null;
        foreach (var page in pagesDoc.RootElement.EnumerateArray())
        {
            if (page.ValueKind != JsonValueKind.Object)
                continue;
            if (!page.TryGetProperty("journal?", out var isJournal) || isJournal.ValueKind != JsonValueKind.True)
                continue;
            foreach (var candidate in new[] { GetString(page, "originalName"), GetString(page, "name") })
            {
                if (TryParseJournalDate(candidate, out var pageDate) && pageDate == date)
                {
                    pageName = candidate;
                    break;
                }
            }
            if (pageName is not null)
                break;
        }

        if (pageName is null)
            return [];

        using var blocksDoc = await PostAsync("logseq.Editor.getPageBlocksTree", [pageName], ct);
        if (blocksDoc.RootElement.ValueKind != JsonValueKind.Array)
            throw Invalid();

        var journalDate = date.ToString("yyyy-MM-dd");
        return blocksDoc.RootElement.EnumerateArray().Select(e => ParseBlock(e, journalDate)).ToList();
    }

    public async Task UpsertBlockPropertyAsync(string blockUuid, string propertyName, string value, CancellationToken ct = default)
    {
        using var doc = await PostAsync("logseq.Editor.upsertBlockProperty", [blockUuid, propertyName, value], ct);
    }

    public async Task RemoveBlockPropertyAsync(string blockUuid, string propertyName, CancellationToken ct = default)
    {
        using var doc = await PostAsync("logseq.Editor.removeBlockProperty", [blockUuid, propertyName], ct);
    }

    public async Task<string> InsertChildBlockAsync(string parentBlockUuid, string content, CancellationToken ct = default)
    {
        using var doc = await PostAsync("logseq.Editor.insertBlock", [parentBlockUuid, content, new { sibling = false }], ct);
        var uuid = GetString(doc.RootElement, "uuid");
        if (string.IsNullOrWhiteSpace(uuid))
            throw new SyncException("Logseq 未返回新块 uuid");
        return uuid;
    }

    private async Task<JsonDocument> PostAsync(string method, object[] args, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _apiUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Content = new StringContent(
            JsonSerializer.Serialize(new { method, args }, JsonOptions), Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new SyncException($"无法连接 Logseq：{ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new SyncException("Logseq 请求超时", ex);
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            var status = (int)response.StatusCode;
            if (status < 200 || status >= 300)
                throw new SyncException($"Logseq API 请求失败（{status}）：{Snippet(text)}");

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(text);
            }
            catch (JsonException ex)
            {
                throw new SyncException("Logseq 返回了无法解析的响应", ex);
            }

            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("error", out var error) &&
                error.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(error.GetString()))
            {
                var message = error.GetString()!;
                doc.Dispose();
                throw new SyncException(Snippet(message));
            }

            return doc;
        }
    }

    private static LogseqBlock ParseBlock(JsonElement element, string? inheritedJournalDate)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw Invalid();

        var properties = new Dictionary<string, string>();
        if (element.TryGetProperty("properties", out var propsElement) && propsElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in propsElement.EnumerateObject())
            {
                properties[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString()!
                    : prop.Value.ToString();
            }
        }

        var journalDate = inheritedJournalDate;
        if (element.TryGetProperty("page", out var page) && page.ValueKind == JsonValueKind.Object)
        {
            var pageName = GetString(page, "originalName") ?? GetString(page, "name");
            if (TryParseJournalDate(pageName, out var pageDate))
                journalDate = pageDate.ToString("yyyy-MM-dd");
            else
                journalDate = page.TryGetProperty("journal?", out var isJournal) && isJournal.ValueKind == JsonValueKind.True
                    ? inheritedJournalDate
                    : null;
        }

        var children = new List<LogseqBlock>();
        if (element.TryGetProperty("children", out var childrenElement) && childrenElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in childrenElement.EnumerateArray())
                children.Add(ParseBlock(child, journalDate));
        }

        return new LogseqBlock(
            GetString(element, "uuid") ?? "",
            GetString(element, "content") ?? "",
            properties,
            children,
            journalDate);
    }

    private static string? GetString(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object &&
        obj.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private string Snippet(string text)
    {
        var trimmed = text.Trim();
        var safe = _token.Length > 0 ? trimmed.Replace(_token, "***") : trimmed;
        return safe.Length <= 300 ? safe : safe[..300] + "…";
    }

    private static SyncException Invalid() => new("Logseq 返回了无法解析的响应");
}
