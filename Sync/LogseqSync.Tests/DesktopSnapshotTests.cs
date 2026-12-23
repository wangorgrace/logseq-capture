using LogseqSync.Core;

namespace LogseqSync.Tests;

public class DesktopSnapshotTests
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    private static TududiTask T(string name, string status = "pending", DateOnly? due = null,
        string priority = "low", IReadOnlyList<string>? tags = null) =>
        new("u-" + name, 1, name, "", status, null, due, priority, tags);

    [Fact]
    public void Build_today_includes_overdue_and_today_sorted_excluding_closed_and_undated()
    {
        var tasks = new[]
        {
            T("Future", due: Today.AddDays(1)),
            T("Done", "completed", Today),
            T("Archived", "archived", Today),
            T("Cancelled", "cancelled", Today),
            T("Undated"),
            T("Today B", due: Today),
            T("Today A", due: Today),
            T("Yesterday", due: Today.AddDays(-1)),
        };

        var snap = DesktopSnapshotBuilder.Build(tasks, Today);

        Assert.Equal(["Yesterday", "Today A", "Today B"], snap.TodayTasks.Select(t => t.Name));
        Assert.Equal(Today.AddDays(-1), snap.TodayTasks[0].DueDate);
    }

    [Fact]
    public void Build_matrix_uses_urgent_tag_and_priority_and_keeps_cancelled_excludes_completed_archived()
    {
        var tasks = new[]
        {
            T("DoNow", priority: "medium", tags: ["Urgent"]),
            T("Schedule", priority: "high"),
            T("Delegate", priority: "low", tags: ["urgent"]),
            T("Eliminate", priority: "low"),
            T("CancelledDoNow", "cancelled", priority: "high", tags: ["urgent"]),
            T("CompletedDoNow", "completed", priority: "high", tags: ["urgent"]),
            T("ArchivedDoNow", "archived", priority: "high", tags: ["urgent"]),
            T("MissingPriority", tags: ["urgent"]),
        };

        var snap = DesktopSnapshotBuilder.Build(tasks, Today);

        Assert.Equal(["CancelledDoNow", "DoNow"], snap.DoNow.Select(t => t.Name));
        Assert.Equal(["Schedule"], snap.Schedule.Select(t => t.Name));
        Assert.Equal(["Delegate", "MissingPriority"], snap.Delegate.Select(t => t.Name));
        Assert.Equal(["Eliminate"], snap.Eliminate.Select(t => t.Name));
    }

    [Fact]
    public void Build_matrix_sorts_by_due_date_with_undated_last_then_name()
    {
        var tasks = new[]
        {
            T("S-Undated B", priority: "high"),
            T("S-Tomorrow", priority: "high", due: Today.AddDays(1)),
            T("S-Undated A", priority: "high"),
            T("S-Yesterday", priority: "high", due: Today.AddDays(-1)),
        };

        var snap = DesktopSnapshotBuilder.Build(tasks, Today);

        Assert.Equal(["S-Yesterday", "S-Tomorrow", "S-Undated A", "S-Undated B"], snap.Schedule.Select(t => t.Name));
    }

    [Fact]
    public void Limit_truncates_and_counts_hidden()
    {
        var items = new[] { new DesktopTaskItem("A", null), new DesktopTaskItem("B", null), new DesktopTaskItem("C", null) };

        var all = DesktopSnapshotBuilder.Limit(items, 3);
        Assert.Equal(["A", "B", "C"], all.Items.Select(i => i.Name));
        Assert.Equal(0, all.HiddenCount);

        var two = DesktopSnapshotBuilder.Limit(items, 2);
        Assert.Equal(["A", "B"], two.Items.Select(i => i.Name));
        Assert.Equal(1, two.HiddenCount);

        var zero = DesktopSnapshotBuilder.Limit(items, 0);
        Assert.Empty(zero.Items);
        Assert.Equal(3, zero.HiddenCount);
    }

    [Fact]
    public void Offline_status_text_formats_last_success_or_never_connected()
    {
        Assert.Equal("无法连接 tududi", DesktopStatusText.Offline(null));
        Assert.Equal("tududi 未连接，数据截至 14:32", DesktopStatusText.Offline(new DateTime(2026, 12, 23, 14, 32, 0)));
        Assert.Equal("请先在 LogseqSync 中配置 tududi", DesktopStatusText.MissingConfig);
    }
}
