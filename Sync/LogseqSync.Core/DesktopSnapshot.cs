using System.Globalization;

namespace LogseqSync.Core;

public sealed record DesktopTaskItem(string Name, DateOnly? DueDate);

public sealed record DesktopSnapshot(
    IReadOnlyList<DesktopTaskItem> TodayTasks,
    IReadOnlyList<DesktopTaskItem> DoNow,
    IReadOnlyList<DesktopTaskItem> Schedule,
    IReadOnlyList<DesktopTaskItem> Delegate,
    IReadOnlyList<DesktopTaskItem> Eliminate);

public sealed record LimitedTasks(IReadOnlyList<DesktopTaskItem> Items, int HiddenCount);

public static class DesktopSnapshotBuilder
{
    private static bool IsClosed(TududiTask t) => IsStatus(t, "completed", "archived", "cancelled");
    private static bool IsActive(TududiTask t) => !IsStatus(t, "completed", "archived");

    private static bool IsStatus(TududiTask t, params string[] statuses) =>
        statuses.Any(s => string.Equals(t.Status, s, StringComparison.OrdinalIgnoreCase));

    private static bool IsUrgent(TududiTask t) =>
        t.Tags?.Any(tag => string.Equals(tag, "urgent", StringComparison.OrdinalIgnoreCase)) == true;

    private static bool IsImportant(TududiTask t) =>
        string.Equals(t.Priority, "medium", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(t.Priority, "high", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<DesktopTaskItem> SortAndMap(IEnumerable<TududiTask> tasks) =>
        tasks.OrderBy(t => t.DueDate ?? DateOnly.MaxValue)
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Select(t => new DesktopTaskItem(t.Name, t.DueDate))
            .ToArray();

    public static DesktopSnapshot Build(IReadOnlyList<TududiTask> tasks, DateOnly today)
    {
        var todayTasks = SortAndMap(tasks.Where(t =>
            !IsClosed(t) && t.DueDate.HasValue && t.DueDate.Value <= today));

        var active = tasks.Where(IsActive).ToArray();
        return new DesktopSnapshot(
            todayTasks,
            SortAndMap(active.Where(t => IsUrgent(t) && IsImportant(t))),
            SortAndMap(active.Where(t => !IsUrgent(t) && IsImportant(t))),
            SortAndMap(active.Where(t => IsUrgent(t) && !IsImportant(t))),
            SortAndMap(active.Where(t => !IsUrgent(t) && !IsImportant(t))));
    }

    public static LimitedTasks Limit(IReadOnlyList<DesktopTaskItem> items, int max)
    {
        if (max <= 0)
            return new LimitedTasks([], items.Count);
        var take = Math.Min(max, items.Count);
        return new LimitedTasks(items.Take(take).ToArray(), items.Count - take);
    }
}

public static class DesktopStatusText
{
    public const string MissingConfig = "请先在 LogseqSync 中配置 tududi";

    public static string Offline(DateTime? lastSuccess) => lastSuccess is null
        ? "无法连接 tududi"
        : string.Create(CultureInfo.InvariantCulture, $"tududi 未连接，数据截至 {lastSuccess.Value:HH:mm}");
}
