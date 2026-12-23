# tududi 桌面视图 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 一个常驻 Windows 桌面层的托盘程序，在每块显示器上（主屏/副屏各自配置）以实时壁纸的方式显示 tududi 的今日任务和艾森豪威尔矩阵。

**Architecture:** 纯逻辑（任务字段解析、每屏设置存储、今日任务/矩阵计算、截断和状态文案）放在 `LogseqSync.Core`，用 xUnit 测试；新建 WPF 托盘项目 `LogseqSync.Desktop`，只负责 Win32 桌面层挂接、每屏窗口、托盘、设置窗口和 60 秒轮询，复用 Core 的配置和 tududi 客户端。

**Tech Stack:** C# / .NET 10（Core `net10.0`，Desktop `net10.0-windows` WPF + WinForms 托盘 NotifyIcon）、xUnit、Win32 P/Invoke（WorkerW 桌面层）、注册表 Run 键开机启动。

**Spec:** [docs/superpowers/specs/2026-12-23-tududi-desktop-design.md](../specs/2026-12-23-tududi-desktop-design.md)

## Global Constraints

- 目标框架：Core 保持 `net10.0`；新项目 `LogseqSync.Desktop` 用 `net10.0-windows`、`UseWPF` + `UseWindowsForms`（NotifyIcon）；测试项目保持 `net10.0`，只引用 Core/Cli，不引用 Desktop。
- 不新增 NuGet 包、第三方 UI 库或 WebView2；不引入新服务/数据库。
- 不改现有 CLI、GUI、Capture、PowerToys 插件行为；`dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release` 必须始终全绿。
- tududi 连接配置只读自 `%APPDATA%\LogseqSync\config.json`（`tududiUrl`、`tududiApiToken`）；桌面设置写 `%APPDATA%\LogseqSync\desktop.json`。
- token 不得出现在日志、界面文字或异常信息里。
- 每 60 秒刷新一次；状态文案固定：`请先在 LogseqSync 中配置 tududi`、`无法连接 tududi`、`tududi 未连接，数据截至 HH:mm`。
- 显示内容枚举与中文选项固定：`None`→`不显示`、`TodayTasks`→`今日任务`、`EisenhowerMatrix`→`艾森豪威尔矩阵`、`Both`→`两者`。未配置的屏默认：主屏 `Both`，其他 `None`。
- TDD：先写失败测试；每个任务一提交，提交信息末尾加 `Co-Authored-By: Claude Code <noreply@anthropic.com>`。
- 常用命令（在仓库根目录执行）：测试 `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release`；Desktop 构建 `dotnet build Sync/LogseqSync.Desktop/LogseqSync.Desktop.csproj -c Release`。

## Review Focus

1. **tududi 中途不可达/超时/坏 JSON/配置缺失**：保留上次成功的内容，状态行显示对应文案，下一周期自动恢复，程序不崩溃。→ Task 3 状态文案测试 + Task 6 手工离线清单。
2. **列表过长或任务名很长**：只显示能容纳的前若干条并显示 `+N 项未显示`，长标题不撑破卡片。→ Task 3 `Limit` 测试 + Task 5 布局截断与手工核对。
3. **DPI 缩放、分辨率、多屏布局变化**：窗口仍精确铺满各自显示器；每屏按设备名保留配置。→ Task 2 `EffectiveContent` 测试 + Task 5 铺满实现 + Task 6 DPI/分辨率手工核对。
4. **explorer 重启或 WorkerW 缺失/被重建**：窗口自动重新挂回桌面层而不是消失或浮在最前。→ Task 6 看门狗重挂 + 手工核对。
5. **边界任务数据**：取消/无日期/已完成/归档任务，标签 `Urgent` 大小写，`priority` 数字 0/1/2 或字符串，损坏的 `desktop.json`/`config.json`。→ Task 1 解析测试、Task 2 容错测试、Task 3 筛选测试。

---

### Task 1: Core 补全 tududi 任务的到期日、优先级、标签

**Files:**
- Modify: `Sync/LogseqSync.Core/Models.cs`
- Modify: `Sync/LogseqSync.Core/Clients/TududiClient.cs`
- Test: `Sync/LogseqSync.Tests/TududiClientTests.cs`

**Interfaces:**
- Consumes: 现有 `TududiClient.ListTasksAsync()` / `GetTaskAsync()` 和私有 `ParseTask(JsonElement)`。
- Produces:
  ```csharp
  public sealed record TududiTask(
      string Uid, int Id, string Name, string Note, string Status, int? ProjectId,
      DateOnly? DueDate = null,
      string Priority = "low",
      IReadOnlyList<string>? Tags = null);
  ```

- [ ] **Step 1: 写失败测试**

在 `TududiClientTests.cs` 末尾加：

```csharp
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
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release --filter "FullyQualifiedName~ListTasks_parses_due_date_priority_and_tags"`
Expected: 编译失败（`TududiTask` 没有 `DueDate`/`Priority`/`Tags`）。

- [ ] **Step 3: 实现**

- `Models.cs`：把 `TududiTask` 改成上面的签名（新增三个带默认值的可选位置参数，保持现有 6 参构造与相等性不变）。
- `TududiClient.ParseTask` 补解析：
  - `due_date`：字符串前 10 个字符能用 `DateOnly.TryParseExact(..., "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)` 解析则取 `d`，否则 `null`。
  - `priority`：JSON 数字 `0`→`"low"`、`1`→`"medium"`、`2`→`"high"`；JSON 字符串 trim + 小写后是 `low`/`medium`/`high` 则保留；缺失、null 或其他值 → `"low"`。
  - `tags`：数组，元素为带 `name` 字符串的对象或直接字符串；按顺序收集非空名字；缺失/非数组/空数组 → `null`。
  - 现有 `GetTaskAsync` 走同一个 `ParseTask`，不需额外改动。

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release --filter "FullyQualifiedName~TududiClientTests"`
Expected: 全部 PASS（含原有的 6 参 `TududiTask` 相等断言）。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Core/Models.cs Sync/LogseqSync.Core/Clients/TududiClient.cs Sync/LogseqSync.Tests/TududiClientTests.cs
git commit -m "Parse tududi task due date, priority and tags"
```

---

### Task 2: 只校验 tududi 配置 + 每屏内容设置存储

**Files:**
- Modify: `Sync/LogseqSync.Core/Config.cs`
- Modify: `Sync/LogseqSync.Core/Clients/TududiClient.cs`
- Create: `Sync/LogseqSync.Core/DesktopSettings.cs`
- Test: `Sync/LogseqSync.Tests/ConfigTests.cs`
- Test: `Sync/LogseqSync.Tests/DesktopSettingsTests.cs`

**Interfaces:**
- Consumes: 现有 `SyncConfig.Validate()`、`ConfigStore.DefaultConfigPath`。
- Produces:
  ```csharp
  public enum DesktopContent { None, TodayTasks, EisenhowerMatrix, Both }

  public sealed class DesktopSettings
  {
      public Dictionary<string, DesktopContent> Monitors { get; set; } = new();
  }

  public sealed class DesktopSettingsStore
  {
      public DesktopSettingsStore(string? settingsPath = null);
      public static string DefaultSettingsPath { get; } // %APPDATA%\LogseqSync\desktop.json
      public DesktopSettings Load();                   // 缺失/损坏/未知枚举值 → new DesktopSettings()
      public void Save(DesktopSettings settings);      // 创建目录，camelCase + 枚举 camelCase 字符串，缩进
      public static DesktopContent EffectiveContent(DesktopSettings settings, string monitorKey, bool isPrimary);
  }
  ```
  以及 `SyncConfig.ValidateTududi()`（只校验 `tududiUrl` 为绝对 http/https、`tududiApiToken` 非空）；`TududiClient` 构造改调它，`Validate()` 内部改为先调 `ValidateTududi()` 再校验 Logseq 两项，报错文案不变。

- [ ] **Step 1: 写失败测试**

`ConfigTests.cs` 追加：

```csharp
[Fact]
public void ValidateTududi_only_requires_tududi_fields()
{
    new SyncConfig { TududiUrl = "http://localhost:3002", TududiApiToken = "t" }.ValidateTududi();
    Assert.Throws<SyncException>(() => new SyncConfig { TududiUrl = "not a url", TududiApiToken = "t" }.ValidateTududi());
    Assert.Throws<SyncException>(() => new SyncConfig { TududiUrl = "http://localhost:3002", TududiApiToken = " " }.ValidateTududi());
}
```

新建 `DesktopSettingsTests.cs`：

```csharp
using System.Text.Json;
using LogseqSync.Core;

namespace LogseqSync.Tests;

public class DesktopSettingsTests
{
    [Fact]
    public void EffectiveContent_defaults_primary_to_both_and_others_to_none_and_honours_overrides()
    {
        var empty = new DesktopSettings();
        Assert.Equal(DesktopContent.Both, DesktopSettingsStore.EffectiveContent(empty, @"\\.\DISPLAY1", isPrimary: true));
        Assert.Equal(DesktopContent.None, DesktopSettingsStore.EffectiveContent(empty, @"\\.\DISPLAY2", isPrimary: false));

        empty.Monitors[@"\\.\DISPLAY1"] = DesktopContent.None;
        empty.Monitors[@"\\.\DISPLAY2"] = DesktopContent.EisenhowerMatrix;
        Assert.Equal(DesktopContent.None, DesktopSettingsStore.EffectiveContent(empty, @"\\.\DISPLAY1", isPrimary: true));
        Assert.Equal(DesktopContent.EisenhowerMatrix, DesktopSettingsStore.EffectiveContent(empty, @"\\.\DISPLAY2", isPrimary: false));
    }

    [Fact]
    public void Save_and_load_roundtrip_uses_camel_case_and_enum_names()
    {
        var path = Path.Combine(Path.GetTempPath(), "logseqsync-desktop-" + Guid.NewGuid().ToString("N"), "desktop.json");
        try
        {
            var store = new DesktopSettingsStore(path);
            var settings = new DesktopSettings();
            settings.Monitors[@"\\.\DISPLAY1"] = DesktopContent.Both;
            settings.Monitors[@"\\.\DISPLAY2"] = DesktopContent.EisenhowerMatrix;
            store.Save(settings);

            var json = File.ReadAllText(path);
            Assert.Contains("\"monitors\"", json);
            Assert.Contains("\"eisenhowerMatrix\"", json);
            var loaded = store.Load();
            Assert.Equal(DesktopContent.Both, loaded.Monitors[@"\\.\DISPLAY1"]);
            Assert.Equal(DesktopContent.EisenhowerMatrix, loaded.Monitors[@"\\.\DISPLAY2"]);
        }
        finally
        {
            var dir = Path.GetDirectoryName(path)!;
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_returns_empty_settings_when_missing_or_corrupt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "logseqsync-desktop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "desktop.json");
        try
        {
            var store = new DesktopSettingsStore(path);
            Assert.Empty(store.Load().Monitors);
            File.WriteAllText(path, "{not json");
            Assert.Empty(store.Load().Monitors);
            File.WriteAllText(path, """{"monitors":{"X":"bogus"}}""");
            Assert.Empty(store.Load().Monitors);
            File.WriteAllText(path, """{"monitors":null}""");
            Assert.Empty(store.Load().Monitors);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release --filter "FullyQualifiedName~ValidateTududi_only_requires_tududi_fields|FullyQualifiedName~DesktopSettingsTests"`
Expected: 编译失败（`ValidateTududi`、`DesktopSettingsStore` 不存在）。

- [ ] **Step 3: 实现**

- `Config.cs`：按 Interfaces 拆出 `ValidateTududi()`；`Validate()` 保留原两条 Logseq 错误文案与顺序（先 tududi 两项、再 logseq 两项）。
- `TududiClient` 构造函数改调 `config.ValidateTududi()`。
- `DesktopSettings.cs`（namespace `LogseqSync.Core`）：实现上列类型；`DefaultSettingsPath` = `Path.Combine(ApplicationData, "LogseqSync", "desktop.json")`；`JsonSerializerOptions`：`PropertyNamingPolicy = CamelCase`、`PropertyNameCaseInsensitive = true`、`WriteIndented = true`、`Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }`；`Load()` 捕获 `JsonException`/`IOException` 并返回空设置，`Monitors` 为 null 时补空字典；`EffectiveContent` 按 `settings.Monitors.TryGetValue(monitorKey, out var c)` 优先，否则主屏 `Both`、其他 `None`。

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release --filter "FullyQualifiedName~ConfigTests|FullyQualifiedName~DesktopSettingsTests|FullyQualifiedName~TududiClientTests"`
Expected: 全部 PASS。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Core/Config.cs Sync/LogseqSync.Core/Clients/TududiClient.cs Sync/LogseqSync.Core/DesktopSettings.cs Sync/LogseqSync.Tests/ConfigTests.cs Sync/LogseqSync.Tests/DesktopSettingsTests.cs
git commit -m "Add tududi-only config validation and desktop settings store"
```

---

### Task 3: 今日任务 / 艾森豪威尔矩阵计算、截断与状态文案

**Files:**
- Create: `Sync/LogseqSync.Core/DesktopSnapshot.cs`
- Test: `Sync/LogseqSync.Tests/DesktopSnapshotTests.cs`

**Interfaces:**
- Consumes: Task 1 的 `TududiTask`。
- Produces:
  ```csharp
  public sealed record DesktopTaskItem(string Name, DateOnly? DueDate);

  public sealed record DesktopSnapshot(
      IReadOnlyList<DesktopTaskItem> TodayTasks,
      IReadOnlyList<DesktopTaskItem> DoNow,      // 重要·紧急
      IReadOnlyList<DesktopTaskItem> Schedule,   // 重要·不紧急
      IReadOnlyList<DesktopTaskItem> Delegate,   // 不重要·紧急
      IReadOnlyList<DesktopTaskItem> Eliminate); // 不重要·不紧急

  public sealed record LimitedTasks(IReadOnlyList<DesktopTaskItem> Items, int HiddenCount);

  public static class DesktopSnapshotBuilder
  {
      public static DesktopSnapshot Build(IReadOnlyList<TududiTask> tasks, DateOnly today);
      public static LimitedTasks Limit(IReadOnlyList<DesktopTaskItem> items, int max);
  }

  public static class DesktopStatusText
  {
      public const string MissingConfig = "请先在 LogseqSync 中配置 tududi";
      public static string Offline(DateTime? lastSuccess); // null → "无法连接 tududi"；否则 "tududi 未连接，数据截至 HH:mm"
  }
  ```

- [ ] **Step 1: 写失败测试**

新建 `DesktopSnapshotTests.cs`：

```csharp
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
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release --filter "FullyQualifiedName~DesktopSnapshotTests"`
Expected: 编译失败（类型不存在）。

- [ ] **Step 3: 实现**

`DesktopSnapshot.cs`（namespace `LogseqSync.Core`）：

- 辅助：`IsClosed(t)` = `status`（不区分大小写）为 `completed` / `archived` / `cancelled`；`IsActive(t)` = `status` 不是 `completed` 且不是 `archived`。
- `Build` 的今日任务：取 `!IsClosed(t) && t.DueDate.HasValue && t.DueDate.Value <= today`，按 `(DueDate, Name)` 升序，`Name` 用 `StringComparer.OrdinalIgnoreCase` 排序，映射为 `DesktopTaskItem(t.Name, t.DueDate)`。
- 矩阵：`urgent` = `t.Tags` 任意元素 `Equals("urgent", OrdinalIgnoreCase)`；`important` = `t.Priority` 为 `"medium"` 或 `"high"`（不区分大小写）。只取 `IsActive(t)`；按 `!urgent && !important`→`Eliminate`、`!urgent && important`→`Schedule`、`urgent && !important`→`Delegate`、`urgent && important`→`DoNow` 分组；每组按 `DueDate ?? DateOnly.MaxValue` 升序再按 `Name`（`OrdinalIgnoreCase`），映射 `DesktopTaskItem(t.Name, t.DueDate)`。
- `Limit`：`max <= 0` 返回 `Items = []`、`HiddenCount = items.Count`；否则取前 `Math.Min(max, items.Count)` 项，`HiddenCount = items.Count - 取出的数量`。
- `DesktopStatusText.Offline`：`lastSuccess is null` → `"无法连接 tududi"`；否则用 `CultureInfo.InvariantCulture` 拼 `$"tududi 未连接，数据截至 {lastSuccess.Value:HH:mm}"`。

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release --filter "FullyQualifiedName~DesktopSnapshotTests"`
Expected: 全部 PASS。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Core/DesktopSnapshot.cs Sync/LogseqSync.Tests/DesktopSnapshotTests.cs
git commit -m "Add desktop snapshot calculation and status text"
```

---

### Task 4: 新建 Desktop 托盘项目：轮询、每屏设置、托盘、开机启动

**Files:**
- Create: `Sync/LogseqSync.Desktop/LogseqSync.Desktop.csproj`
- Create: `Sync/LogseqSync.Desktop/App.xaml`, `Sync/LogseqSync.Desktop/App.xaml.cs`
- Create: `Sync/LogseqSync.Desktop/Themes/Desktop.xaml`
- Create: `Sync/LogseqSync.Desktop/Monitors.cs`
- Create: `Sync/LogseqSync.Desktop/StartupRegistration.cs`
- Create: `Sync/LogseqSync.Desktop/SettingsWindow.xaml`, `Sync/LogseqSync.Desktop/SettingsWindow.xaml.cs`
- Create: `Sync/LogseqSync.Desktop/TrayApplication.cs`
- Create: `Sync/LogseqSync.Desktop/DesktopController.cs`
- Modify: `Sync/LogseqSync.sln`（用 `dotnet sln add`）

**Interfaces:**
- Consumes（Core）：`ConfigStore`、`SyncConfig.ValidateTududi()`、`TududiClient`、`DesktopSettingsStore`、`DesktopContent`、`DesktopSettings`、`DesktopSnapshot`、`DesktopSnapshotBuilder`、`DesktopStatusText`。
- Produces（Desktop 内部，Task 5/6 使用）：
  ```csharp
  public sealed record DesktopMonitor(string DeviceName, bool IsPrimary, System.Drawing.Rectangle Bounds);
  public static class Monitors { public static IReadOnlyList<DesktopMonitor> All(); }

  public sealed class DesktopController : IDisposable
  {
      public DesktopController(ConfigStore configStore, DesktopSettingsStore settingsStore);
      public DesktopSnapshot? Snapshot { get; }
      public string? StatusText { get; }
      public event Action? Changed;          // Snapshot/StatusText/每屏设置变化时触发
      public void Start();                   // 立即刷新一次 + DispatcherTimer 60 秒
      public Task RefreshNowAsync();         // 不重入、不抛异常；更新状态后触发 Changed
      public void ReloadSettings();          // 只读设置并触发 Changed（窗口侧重新读取 ContentFor）
      public DesktopContent ContentFor(DesktopMonitor monitor);
      public void Dispose();
  }

  internal static class StartupRegistration
  {
      public static bool IsEnabled();
      public static void SetEnabled(bool enabled); // HKCU\Software\Microsoft\Windows\CurrentVersion\Run，值名 "LogseqSync.Desktop"，值为带引号的 exe 路径
  }

  public sealed class TrayApplication : IDisposable
  {
      public TrayApplication(DesktopController controller, DesktopSettingsStore settingsStore);
  }

  public partial class SettingsWindow : Window
  {
      public SettingsWindow(DesktopSettingsStore store, DesktopController controller);
  }
  ```

- [ ] **Step 1: 建项目并加入解决方案**

创建 `LogseqSync.Desktop.csproj`：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <UseWPF>true</UseWPF>
    <UseWindowsForms>true</UseWindowsForms>
    <AssemblyName>LogseqSync.Desktop</AssemblyName>
    <RootNamespace>LogseqSync.Desktop</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\LogseqSync.Core\LogseqSync.Core.csproj" />
  </ItemGroup>
</Project>
```

Run: `dotnet sln Sync/LogseqSync.sln add Sync/LogseqSync.Desktop/LogseqSync.Desktop.csproj`
Expected: 解决方案加入项目。

- [ ] **Step 2: 实现内部逻辑（Monitors.cs / StartupRegistration.cs / DesktopController.cs）**

- `Monitors.cs`：用 `System.Windows.Forms.Screen.AllScreens` 映射 `DesktopMonitor`（`DeviceName`、`Primary`、`Bounds`）。
- `StartupRegistration.cs`：用 `Microsoft.Win32.Registry.CurrentUser` 读写 `Software\Microsoft\Windows\CurrentVersion\Run`；`SetEnabled(true)` 写 `"\"" + Environment.ProcessPath + "\""`，`SetEnabled(false)` 删除值；注册表异常向上抛给托盘调用方捕获并忽略（不让程序崩溃）。
- `DesktopController.cs`：实现上列接口：
  - 字段：`_configStore`、`_settingsStore`、`HttpClient`（单例，`Timeout = TimeSpan.FromSeconds(15)`）、`_timer`（`DispatcherTimer`，60 秒）、`_refreshing` 标志、`DateTime? _lastSuccess`。
  - `RefreshNowAsync`：`_refreshing` 为 true 直接返回；置 true 后 `try { 配置读取+ValidateTududi } catch (SyncException) { StatusText = DesktopStatusText.MissingConfig; Changed?.Invoke(); return; }`；然后 `try { var client = new TududiClient(_http, config); var tasks = await client.ListTasksAsync(); Snapshot = DesktopSnapshotBuilder.Build(tasks, DateOnly.FromDateTime(DateTime.Now)); StatusText = null; } catch (Exception ex) when (ex is SyncException or HttpRequestException or TaskCanceledException) { StatusText = DesktopStatusText.Offline(_lastSuccess); } finally { _refreshing = false; }`；成功后记录 `_lastSuccess = DateTime.Now`；末尾 `Changed?.Invoke()`。`ConfigStore.Load()` 抛 `SyncException`（文件坏）同样归入 MissingConfig 分支。`Start()` 调一次 `_ = RefreshNowAsync()` 并 `_timer.Start()`，`Tick` 里再调 `_ = RefreshNowAsync()`。`ReloadSettings()` 仅 `Changed?.Invoke()`。`ContentFor(monitor)` = `DesktopSettingsStore.EffectiveContent(_settingsStore.Load(), monitor.DeviceName, monitor.IsPrimary)`。状态文案里不拼接异常原文，不显示 token。

- [ ] **Step 3: 写 App、主题、托盘与设置窗口**

- `App.xaml`：`x:Class="LogseqSync.Desktop.App"`、`ShutdownMode="OnExplicitShutdown"`、合并 `Themes/Desktop.xaml`；无 `StartupUri`。
- `Themes/Desktop.xaml`：从 `Sync/LogseqSync.Gui/Themes/Linear.xaml` 复制本项目要用的画刷键（`CanvasBrush #010102`、`Surface1Brush #0F1011`、`Surface2Brush #141516`、`Surface3Brush #18191A`、`HairlineBrush #23252A`、`InkBrush #F7F8F8`、`InkMutedBrush #D0D6E0`、`InkSubtleBrush #8A8F98`、`PrimaryBrush #5E6AD2`、`WarningBrush #E8A55A`、`ErrorBrush #E5484D`、`WhiteBrush #FFFFFF`、`UiFont` `Inter, Segoe UI`）和设置窗口需要的简单按钮/下拉样式；颜色值与现有 GUI 一致。
- `App.xaml.cs`：`OnStartup` 里用 `new Mutex(true, "LogseqSync.Desktop.SingleInstance", out bool first)`；不是首个实例则 `Shutdown()`；否则创建 `DesktopController(new ConfigStore(), new DesktopSettingsStore())` 与 `TrayApplication`，调用 `controller.Start()`。`OnExit` 释放托盘/控制器。mutex 字段保存到退出。
- `SettingsWindow.xaml` / `.xaml.cs`：显示当前显示器列表（主屏前缀 `主屏 · `、设备名、分辨率 `宽×高`），每行一个 ComboBox 选项 `不显示`/`今日任务`/`艾森豪威尔矩阵`/`两者`，初值来自 `DesktopSettingsStore.Load()` + `EffectiveContent`，选择变化立即保存（只更新本屏的 key，保留未连接屏的旧 key）并调用 `_controller.ReloadSettings()`。不使用 `ShowDialog` 阻塞托盘；关闭窗口只隐藏。
- `TrayApplication.cs`：`System.Windows.Forms.NotifyIcon`（图标用 `System.Drawing.SystemIcons.Application`，`Text = "tududi 桌面视图"`，`Visible = true`）；`ContextMenuStrip` 顺序：`打开设置`、`立即刷新`、`开机启动`（`CheckOnClick = true`，初值 `StartupRegistration.IsEnabled()`，点击时 `SetEnabled(checked)` 并 try/catch）、分隔线、`退出`。窗口只保留一个 `SettingsWindow` 实例。`立即刷新` 调 `_ = _controller.RefreshNowAsync()`。`退出` 先注销托盘图标再 `Application.Current.Shutdown()`。

- [ ] **Step 4: 构建并手工核对**

Run: `dotnet build Sync/LogseqSync.Desktop/LogseqSync.Desktop.csproj -c Release`
Expected: 0 error。

手工：
1. 运行 `Sync/LogseqSync.Desktop/bin/Release/net10.0-windows/LogseqSync.Desktop.exe`，托盘出现图标，任务栏无窗口。
2. 右键 → 打开设置：列出当前所有显示器并标出主屏；改一项选项后退出设置再打开，选择保留；检查 `%APPDATA%\LogseqSync\desktop.json` 出现且是 camelCase 枚举值。
3. 托盘勾选/取消 `开机启动`，检查 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的 `LogseqSync.Desktop` 值出现/消失，再取消勾选恢复原状（避免测试遗留）。
4. 再启动一个 exe 实例，应直接退出不弹窗。
5. 托盘 → `退出`，图标消失进程结束。
6. `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release` 仍全绿。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Desktop Sync/LogseqSync.sln
git commit -m "Add tududi desktop tray app with settings and polling"
```

---

### Task 5: 桌面层窗口与每屏视图渲染

**Files:**
- Create: `Sync/LogseqSync.Desktop/DesktopLayer.cs`
- Create: `Sync/LogseqSync.Desktop/DesktopWindow.xaml`, `Sync/LogseqSync.Desktop/DesktopWindow.xaml.cs`
- Create: `Sync/LogseqSync.Desktop/DesktopWindowManager.cs`
- Modify: `Sync/LogseqSync.Desktop/App.xaml.cs`（创建并释放 `DesktopWindowManager`）
- Modify: `Sync/LogseqSync.Desktop/App.xaml`（合并必要的视图样式，若在 `Themes/Desktop.xaml` 补样式）

**Interfaces:**
- Consumes: Task 4 的 `DesktopController`、`DesktopMonitor`、`Monitors.All()`、`DesktopContent`、`DesktopSnapshot`、`DesktopSnapshotBuilder.Limit`、`DesktopTaskItem`。
- Produces:
  ```csharp
  internal static class DesktopLayer
  {
      public static System.IntPtr FindHost();                                   // WorkerW（找不到 SHELLDLL_DefView/WorkerW 时回退 Progman；失败返回 IntPtr.Zero）
      public static bool Attach(System.IntPtr windowHandle, DesktopMonitor monitor, System.IntPtr host);
      public static bool IsAttached(System.IntPtr windowHandle, System.IntPtr host); // 仍挂在 host 下且 host 仍有效
  }

  internal sealed class DesktopWindow : Window
  {
      public DesktopMonitor Monitor { get; }
      public DesktopWindow(DesktopMonitor monitor);
      public void ShowContent(DesktopContent content, DesktopSnapshot? snapshot, string? statusText);
  }

  internal sealed class DesktopWindowManager : IDisposable
  {
      public DesktopWindowManager(DesktopController controller);
      public void Start();   // 初次扫描显示器建窗口 + 订阅 controller.Changed
      public void Refresh(); // 按当前显示器与设置建/关/更新窗口
      public void Dispose(); // 取消订阅、关闭全部窗口
  }
  ```

- [ ] **Step 1: 实现桌面层挂接 `DesktopLayer.cs`**

P/Invoke（`user32.dll`）与步骤：
1. `FindHost()`：`progman = FindWindow("Progman", null)`；`SendMessageTimeout(progman, 0x052C, 0, 0, SMTO_NORMAL(0), 1000, out _)`；`EnumWindows` 找包含子窗口 `FindWindowEx(top, 0, "SHELLDLL_DefView", null) != 0` 的顶层窗口 `defViewParent`；`host = FindWindowEx(0, defViewParent, "WorkerW", null)`。若 `host == 0` 且 `FindWindowEx(progman, 0, "SHELLDLL_DefView", null) != 0` 则 `host = progman`。返回 host。
2. `Attach(hwnd, monitor, host)`：`SetParent(hwnd, host)`；用 `GetWindowLongPtr`/`SetWindowLongPtr` 加 `WS_CHILD (0x40000000)` 并保留 `WS_VISIBLE`（若使用的子窗口样式导致 WPF 渲染异常可只 `SetParent` 不置 `WS_CHILD`，以实际显示为准）；用 `MapWindowPoints(hwnd, host, ...)` 把显示器屏幕坐标换算为相对 `host` 客户区的坐标后 `SetWindowPos(hwnd, HWND_BOTTOM, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW)`，`w/h` 用 `monitor.Bounds.Width/Height`（物理像素）；返回 `SetParent`/`SetWindowPos` 均成功。窗口扩展样式加 `WS_EX_NOACTIVATE (0x08000000) | WS_EX_TOOLWINDOW (0x00000080)`。
3. `IsAttached(hwnd, host)`：`host != 0 && IsWindow(host) && GetParent(hwnd) == host && IsWindowVisible(hwnd)`。
4. DPI：按设计留给实现者决定（可加应用清单 `PerMonitorV2` 或按显示器缩放换算），要求手工核对 100% 和带缩放的显示器上窗口都铺满该屏、不偏移。测试不覆盖 Win32。

- [ ] **Step 2: 实现 `DesktopWindow` 与视图**

- `DesktopWindow`：无边框（`WindowStyle=None`）、`ResizeMode=NoResize`、`ShowInTaskbar=false`、`ShowActivated=false`、`Topmost=false`、`Focusable=false`、`Background={StaticResource CanvasBrush}`；先设 `Left/Top/Width/Height` 为 `monitor.Bounds`（DIP 近似，最终以 `Attach` 的物理像素坐标为准）再 `Show()`；`SourceInitialized`/`Loaded` 后调用 `DesktopLayer.Attach`；窗口根元素 `IsHitTestVisible=false`（不拦截桌面操作）。
- `ShowContent(content, snapshot, statusText)` 渲染四种状态：
  - `TodayTasks`：一张卡片；头部日期 `M月d日 ddd`（如 `12月23日 周三`，周一至周日用中文）+ `今日任务`；条目行：`☐` + 任务名；`DueDate < 今天` 的行显示到期日期（`M-d`）并用 `WarningBrush`；今日到期不标色。数据为空显示 `无`。
  - `EisenhowerMatrix`：2×2 卡片网格，标题依次 `重要·紧急`、`重要·不紧急`、`不重要·紧急`、`不重要·不紧急`，对应 `DoNow`/`Schedule`/`Delegate`/`Eliminate`；格内列任务名，空格 `无`。
  - `Both`：左/右并排——今日任务卡片较窄（约 1/3），2×2 矩阵占其余。
  - `None`：不创建窗口（Manager 负责）。
  - 字号：标题 20–24、任务文字 16–18；布局整体靠中间偏右，左侧留出一段空白（约 120–160 DIP）给桌面图标；卡片用 `Surface1Brush`/`Surface2Brush`、`HairlineBrush` 边框与圆角；任务名过长时 `TextTrimming=CharacterEllipsis`，不换行撑破卡片。
  - 列表/格子溢出：每块列表用固定上限（今日卡片取 `DesktopSnapshotBuilder.Limit(snap.TodayTasks, 8)`，矩阵每格取 `Limit(cell, 4)`），超出时末尾一行显示 `+N 项未显示`（次级文字色）。
  - `statusText != null` 时在屏幕角落（右下或左上远离图标）显示一行小字，颜色 `WarningBrush`/`InkSubtleBrush`。`snapshot == null`（从未成功）时内容区只显示 `无待显示内容` 而非崩溃。
  - 内容更新必须在 UI 线程（Manager 用 `Dispatcher.Invoke`）。

- [ ] **Step 3: 实现 `DesktopWindowManager` 并接入 App**

- `Manager` 字典 `Dictionary<string, DesktopWindow> _windows`；`Refresh()`：`controller.ContentFor(monitor)` 为 `None` → 关闭并移除该屏窗口；否则确保窗口存在（按设备名）且位于该 `monitor.Bounds`，再 `ShowContent(content, controller.Snapshot, controller.StatusText)`。显示器变化时按设备名保留窗口，bounds 变化则重建/重排。
- `Start()`：先 `Refresh()`，订阅 `_controller.Changed += OnChanged`，`OnChanged` 里 `Application.Current.Dispatcher.Invoke(Refresh)`。
- `App.xaml.cs`：`OnStartup` 在控制器后创建 `_windowManager = new DesktopWindowManager(controller)` 并 `Start()`；`OnExit` 先 `_windowManager.Dispose()` 再 `controller.Dispose()`。

- [ ] **Step 4: 构建与手工核对**

Run: `dotnet build Sync/LogseqSync.Desktop/LogseqSync.Desktop.csproj -c Release`
Expected: 0 error。

前提：tududi 运行且 `config.json` 配好。手工核对：
1. 启动 exe：主屏（默认 `两者`）桌面层出现今日任务卡片 + 2×2 矩阵，位于壁纸之上、桌面图标之下；图标可点、桌面空白处右键可用；`Alt+Tab` 和任务栏没有该窗口。
2. 设置里把主屏改为 `今日任务`、`艾森豪威尔矩阵`、`不显示` 各试一次，窗口即时相应变化；`不显示` 时壁纸露出。
3. 若有副屏：设置副屏为 `今日任务`，只覆盖副屏；主副屏显示内容互不影响。
4. tududi 停掉：保留上次内容并出现 `tududi 未连接，数据截至 HH:mm`；重新启动 tududi 后下一分钟（或托盘立即刷新）恢复且提示消失。
5. 构造超过上限的任务（或临时看代码确认）时出现 `+N 项未显示`；超长任务名单行省略不撑破卡片。
6. 退出后桌面恢复原样（窗口全关）。
7. `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release` 全绿。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Desktop
git commit -m "Render tududi desktop layer windows per monitor"
```

---

### Task 6: 动态生命周期与恢复（显示器变化、explorer 重启、看门狗）

**Files:**
- Modify: `Sync/LogseqSync.Desktop/DesktopLayer.cs`
- Modify: `Sync/LogseqSync.Desktop/DesktopWindowManager.cs`
- Modify: `Sync/LogseqSync.Desktop/DesktopWindow.xaml.cs`
- Modify: `Sync/LogseqSync.Desktop/DesktopController.cs`（若清理需要）
- Modify: `Sync/LogseqSync.Desktop/App.xaml.cs`（退出清理顺序）

**Interfaces:**
- Consumes: 前五个任务的全部接口。
- Produces: `DesktopWindowManager` 增加显示器变化和看门狗恢复；不改变对外方法签名。

- [ ] **Step 1: 显示器变化处理**

- `DesktopWindowManager` 订阅 `Microsoft.Win32.SystemEvents.DisplaySettingsChanged`（回调里 `Application.Current?.Dispatcher.Invoke(Refresh)`），`Dispose` 时退订；`Refresh()` 重新 `Monitors.All()`：新显示器按 `ContentFor` 创建/关闭窗口，窗口 bounds 与当前屏幕不同则关闭旧窗口按新 bounds 重建；`DesktopWindow` 需重新 `Attach` 到当前 `host`（`FindHost()` 每次重新获取，不缓存过期句柄）。

- [ ] **Step 2: 看门狗重挂**

- `DesktopWindowManager` 加一个 `DispatcherTimer`（5 秒）：每次 `Refresh` 前对每个已显示窗口检查 `DesktopLayer.IsAttached(hwnd, _host)`；若 `_host == 0` 或失效则重新 `FindHost()`；若窗口被销毁或不再挂载，则对现有窗口重新 `DesktopLayer.Attach`；仍失败则关闭重建该屏窗口。explorer 重启后 5 秒内应自动恢复。

- [ ] **Step 3: 退出清理与异常兜底**

- 退出顺序：`windowManager.Dispose()`（停看门狗、退订 `SystemEvents`、关闭所有窗口）→ `controller.Dispose()`（停 60 秒定时器、释放 HttpClient）→ 托盘 `Visible = false` + `Dispose` → `Application.Current.Shutdown()`；确保 `OnExit` 里任何一步抛异常不阻止后续释放（各自 try/catch）。
- `DesktopController.RefreshNowAsync` 捕获所有异常（不仅 `SyncException`），除配置错误/离线外的罕见异常也转为 `StatusText = DesktopStatusText.Offline(_lastSuccess)` 并继续运行；不记录 token。`TrayApplication` 的托盘事件处理同样 try/catch 防止 UI 线程异常崩溃。

- [ ] **Step 4: 构建与手工核对**

Run: `dotnet build Sync/LogseqSync.Desktop/LogseqSync.Desktop.csproj -c Release`；`dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release`
Expected: 构建 0 error，测试全绿。

手工核对清单（真实桌面）：
1. 任务管理器重启 `explorer.exe`：数秒内桌面层内容自动回来，不浮到窗口之上。
2. 改系统分辨率/缩放（100%↔125% 或 150%）后内容仍铺满、不偏移；改回原设置也正常。
3. 有副屏时通过显示设置切换主屏或改副屏分辨率/拔插：窗口按屏重建、设备名对应的显示配置保留；新接入且未配置的屏不显示。
4. 退出再启动、开机启动（勾选后重启系统或注销重登）内容自动出现。
5. 配置缺失/损坏：删掉或改坏 `config.json` 后启动，窗口仍出现并显示 `请先在 LogseqSync 中配置 tududi`，不崩溃不显示 token；恢复配置后自动进入正常显示。改坏 `desktop.json` 后按默认（主屏两者）显示。
6. tududi 停掉/恢复：保留上次内容 + `tududi 未连接，数据截至 HH:mm`，恢复后自动更新。
7. 现有同步 GUI/CLI 照常可用，`logseq-sync.exe list-completed` 等行为不变。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Desktop
git commit -m "Recover desktop layer windows across explorer, display and config changes"
```

---

## 完成标准

- 全部 Core 测试通过；Desktop Release 构建通过。
- 上面 Task 4/5/6 的手工清单逐条核对通过（在真实 Windows 桌面 + 运行中的 tududi 上）；无法在本机核对的条目（如副屏/开机重启）要明确记录未验证，不当作通过。
- 没有改动现有 CLI/GUI/Capture/PowerToys 的行为；没有提交 `bin/`、`obj/` 或任何 token。
