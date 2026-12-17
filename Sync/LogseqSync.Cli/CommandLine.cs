using System.Globalization;
using System.Text;
using System.Text.Json;
using LogseqSync.Core;

namespace LogseqSync.Cli;

public static class CommandLine
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private const string Usage =
        "用法：\n" +
        "  logseq-sync list-ideas [--since yyyy-MM-dd] [--until yyyy-MM-dd]\n" +
        "  logseq-sync promote [<blockUuid>] [--title TEXT] [--project NAME] [--due yyyy-MM-dd] [--priority low|medium|high] [--note TEXT | --note-file PATH] [--parent-task TASK]\n" +
        "  logseq-sync comment [<blockUuid>] --task <taskIdOrUid> [--text-file PATH]\n" +
        "  logseq-sync note [<blockUuid>] [--title TEXT] [--content-file PATH] [--project NAME]\n" +
        "  logseq-sync park [<blockUuid>] [--text-file PATH] [--source SRC]\n" +
        "  logseq-sync list-parked\n" +
        "  logseq-sync unpark <id>\n" +
        "  logseq-sync list-completed\n" +
        "  logseq-sync write-back <taskUid> --summary-file PATH";

    public static async Task<int> RunAsync(
        string[] args, TextWriter stdout, TextWriter stderr,
        Func<LogseqSyncService> serviceFactory, DateOnly today, CancellationToken ct = default)
    {
        try
        {
            var output = await ExecuteAsync(args, serviceFactory, today, ct);
            await stdout.WriteLineAsync(output);
            return 0;
        }
        catch (Exception ex)
        {
            await stderr.WriteLineAsync(ex.Message);
            return 1;
        }
    }

    private static async Task<string> ExecuteAsync(
        string[] args, Func<LogseqSyncService> serviceFactory, DateOnly today, CancellationToken ct)
    {
        if (args.Length == 0)
            throw new SyncException(Usage);

        var command = args[0];
        var (positionals, options) = ParseArguments(args[1..]);

        switch (command)
        {
            case "list-ideas":
            {
                RequirePositionals(positionals, 0);
                Allow(options, "--since", "--until");
                var since = options.TryGetValue("--since", out var sinceText)
                    ? ParseDate(sinceText, "--since")
                    : LogseqSyncService.DefaultIdeasSince(today);
                var until = options.TryGetValue("--until", out var untilText)
                    ? ParseDate(untilText, "--until")
                    : today;
                var ideas = await serviceFactory().ListIdeasAsync(since, until, ct);
                return Json(new { ideas });
            }
            case "promote":
            {
                var blockUuid = OptionalPositional(positionals);
                Allow(options, "--title", "--project", "--due", "--priority", "--note", "--note-file", "--parent-task");
                if (options.ContainsKey("--note") && options.ContainsKey("--note-file"))
                    throw new SyncException("不能同时指定 --note 和 --note-file");
                var noteText = options.TryGetValue("--note-file", out var noteFile)
                    ? ReadFile(noteFile)
                    : Opt(options, "--note");
                var request = new PromoteRequest(
                    Title: Opt(options, "--title"),
                    ProjectName: Opt(options, "--project"),
                    DueDate: Opt(options, "--due"),
                    Priority: Opt(options, "--priority"),
                    Note: noteText,
                    ParentTaskIdentifier: Opt(options, "--parent-task"));
                var task = await serviceFactory().PromoteAsync(blockUuid, request, ct);
                return Json(new { task, blockUuid });
            }
            case "comment":
            {
                var blockUuid = OptionalPositional(positionals);
                Allow(options, "--task", "--text-file");
                var taskIdentifier = Opt(options, "--task")
                    ?? throw new SyncException($"缺少选项：--task\n{Usage}");
                var bodyOverride = options.TryGetValue("--text-file", out var textFile)
                    ? ReadFile(textFile)
                    : null;
                var comment = await serviceFactory().CommentAsync(blockUuid, taskIdentifier, bodyOverride, ct);
                return Json(new { comment, blockUuid });
            }
            case "note":
            {
                var blockUuid = OptionalPositional(positionals);
                Allow(options, "--title", "--content-file", "--project");
                var contentOverride = options.TryGetValue("--content-file", out var contentFile)
                    ? ReadFile(contentFile)
                    : null;
                var note = await serviceFactory().CreateNoteAsync(
                    blockUuid, Opt(options, "--title"), contentOverride, Opt(options, "--project"), ct);
                return Json(new { note, blockUuid });
            }
            case "park":
            {
                var blockUuid = OptionalPositional(positionals);
                Allow(options, "--text-file", "--source");
                var textOverride = options.TryGetValue("--text-file", out var textFile)
                    ? ReadFile(textFile)
                    : null;
                var source = Opt(options, "--source") ?? (blockUuid is null ? "manual" : "logseq");
                var parked = await serviceFactory().ParkAsync(blockUuid, textOverride, source, ct);
                return Json(new { parked });
            }
            case "list-parked":
            {
                RequirePositionals(positionals, 0);
                Allow(options);
                var parked = await serviceFactory().ListParkedAsync(ct);
                return Json(new { parked });
            }
            case "unpark":
            {
                RequirePositionals(positionals, 1);
                Allow(options);
                var id = positionals[0];
                await serviceFactory().UnparkAsync(id, ct);
                return Json(new { ok = true, id });
            }
            case "list-completed":
            {
                RequirePositionals(positionals, 0);
                Allow(options);
                var result = await serviceFactory().ListCompletedAsync(ct);
                return Json(result);
            }
            case "write-back":
            {
                RequirePositionals(positionals, 1);
                Allow(options, "--summary-file");
                var taskUid = positionals[0];
                var summaryFile = Opt(options, "--summary-file")
                    ?? throw new SyncException($"缺少选项：--summary-file\n{Usage}");
                var summary = ReadFile(summaryFile);
                var result = await serviceFactory().WriteBackAsync(taskUid, summary, ct);
                return Json(new { ok = true, taskUid = result.TaskUid, blockUuid = result.BlockUuid });
            }
            default:
                throw new SyncException($"未知命令：{command}\n{Usage}");
        }
    }

    private static (List<string> Positionals, Dictionary<string, string> Options) ParseArguments(string[] args)
    {
        var positionals = new List<string>();
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                positionals.Add(arg);
                continue;
            }
            if (arg.Length == 2)
                throw new SyncException($"无效的选项：{arg}\n{Usage}");
            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                throw new SyncException($"选项缺少值：{arg}\n{Usage}");
            if (!options.TryAdd(arg, args[++i]))
                throw new SyncException($"重复的选项：{arg}\n{Usage}");
        }
        return (positionals, options);
    }

    private static void RequirePositionals(List<string> positionals, int expected)
    {
        if (positionals.Count < expected)
            throw new SyncException($"缺少位置参数\n{Usage}");
        if (positionals.Count > expected)
            throw new SyncException($"多余的参数：{positionals[expected]}\n{Usage}");
    }

    private static string? OptionalPositional(List<string> positionals)
    {
        if (positionals.Count > 1)
            throw new SyncException($"多余的参数：{positionals[1]}\n{Usage}");
        return positionals.FirstOrDefault();
    }

    private static void Allow(Dictionary<string, string> options, params string[] allowed)
    {
        foreach (var key in options.Keys)
        {
            if (!allowed.Contains(key, StringComparer.Ordinal))
                throw new SyncException($"未知选项：{key}\n{Usage}");
        }
    }

    private static string? Opt(Dictionary<string, string> options, string name) =>
        options.TryGetValue(name, out var value) ? value : null;

    private static DateOnly ParseDate(string value, string option)
    {
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new SyncException($"无效的日期（{option}）：{value}");
        return date;
    }

    private static string ReadFile(string path)
    {
        try
        {
            return File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new SyncException($"读不到文件：{path}");
        }
    }

    private static string Json(object value) => JsonSerializer.Serialize(value, JsonOptions);
}
