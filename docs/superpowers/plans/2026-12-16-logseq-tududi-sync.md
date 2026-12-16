# Logseq × tududi 同步 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 构建一个共享 C# 核心、`logseq-sync` CLI 和 WinForms GUI，把 Logseq journal 里的想法创建为 tududi 的任务/评论/笔记，并把已完成任务的总结写回 Logseq 原想法块下面。

**Architecture:** `Sync/` 下新建解决方案：`LogseqSync.Core` 放配置、模型、tududi/Logseq HTTP 客户端和所有业务规则；`LogseqSync.Cli`（`logseq-sync`）与 `LogseqSync.Gui`（独立 WinForms 程序）只调用 Core；xUnit 测试项目用假客户端测 Core 和命令行。现有 Capture 托盘程序和 PowerToys 插件不动。设计阶段批准的方案与规则见 Spec。

**Tech Stack:** C# / .NET 10（本机 SDK 10.0.102）、WinForms、xUnit、System.Text.Json、HttpClient。

**Spec:** [docs/superpowers/specs/2026-12-16-logseq-tududi-sync-design.md](../specs/2026-12-16-logseq-tududi-sync-design.md)

## Global Constraints

- 新代码全部在 `Sync/` 下，使用 C#/.NET 10；`Core`、`Cli`、`Tests` 目标 `net10.0`，`Gui` 目标 `net10.0-windows` + `UseWindowsForms=true`；CLI 程序集名 `logseq-sync`，GUI 程序集名 `LogseqSync`。
- 不修改 `LogseqCapture.csproj`、`Program.cs`、`PowerToysRunPlugin/`；不直接读写 tududi 数据库或 Logseq 磁盘文件，全部走 HTTP API。
- 配置只能来自 `%APPDATA%\LogseqSync\config.json`（`ConfigStore` 默认路径）：`tududiUrl`（默认 `http://localhost:3002`）、`tududiApiToken`、`logseqApiUrl`（默认 `http://127.0.0.1:12315`）、`logseqApiToken`。token 不得写进代码、日志或异常文案。
- Logseq 标记属性名固定：`tududi-task`（值 taskUid）、`tududi-comment`（值目标 taskUid）、`tududi-note`（值 noteUid）、`tududi-summary`（值 `yyyy-MM-dd`）。
- 已处理 = 三个目的地属性任一存在；所有创建命令对已处理块必须拒绝且不创建任何 tududi 对象。
- 想法候选 = journal 页面顶层块、文本非空、没有三个目的地属性任一。默认范围 = 今天往前 13 天到今天（含今天共 14 天）。
- `promote`/`comment`/`note`/`write-back` 必须先取得 `ISyncLock`（`FileSyncLock`），只读操作不取锁。
- 任务 `note` 第一行固定来源链接格式：`来源 Logseq：[{journalDate}](logseq://graph/{Uri.EscapeDataString(graphName)}?block-id={blockUuid})`；来源链接里的 `block-id=<blockUuid>` 是待回写任务的查找依据。
- 评论/笔记正文不注入来源行。总结写入原想法块下的子块：第一行固定标题 `完成总结（yyyy-MM-dd）`，后续按空行分段依次作为标题块的子块；然后设置原块 `tududi-summary:: <yyyy-MM-dd>`。
- 所有写操作幂等/防重复：已有总结属性或已有 `完成总结（` 开头的直接子块都视为已回写；部分失败明确报告已创建对象，不自动重试。
- CLI 成功时 stdout 只输出一个 JSON 对象，失败时 stderr 输出可读消息（无堆栈跟踪）并返回退出码 1。参数名/命令名/输出字段严格按下文 Interfaces。
- GUI 不调用大模型、不删除任何对象；所有用户可见错误用消息框/状态文字显示，保留用户已填输入。
- 每个任务结束运行相关测试并提交（`git add` 指定文件，commit message 末尾加 `Co-Authored-By: Claude Code <noreply@anthropic.com>`）。测试命令统一 `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj`。

## Review Focus

这些是 Spec 隐含、最容易坑用户的输入/失败场景；每条都已在对应任务里加了测试：

1. **想法块或任务备注来源链接在操作间消失**：块被删除/任务备注里没有来源链接或 block-id 时，必须明确报错/跳过，绝不建出重复对象或崩溃。→ Task 4/5/6/7/8。
2. **部分失败后的重试**：tududi 已创建但写 Logseq 属性失败时报告已创建对象且只创建一次；总结子块已插入但写 `tududi-summary` 失败后再次写回必须被拒绝，不重复插入。→ Task 4/5/6/8。
3. **重复处理与并发**：同一块已有任一目的地属性、或 GUI 与 CLI 同时写时，必须拒绝/串行化，不重复创建。→ Task 2/4/5/6/8。
4. **来源链接解析**：中文前缀、URL 编码的 graph 名、混合大小写 UUID、备注里后续还有用户文字，仍能解析出正确 block-id；没有链接的普通任务必须被忽略。→ Task 7/8。
5. **边界内容与异常输入**：多段/空白/中文/emoji 总结与想法文本、非法优先级/日期、损坏配置、不可达/返回 401 或 HTML 的 API，都要稳定处理并给出可读错误，不泄漏堆栈或 token。→ Task 2/3/4/6/8/9/10/11。

---

### Task 1: 搭建 Sync 解决方案和测试项目

**Files:**
- Create: `Sync/LogseqSync.sln`
- Create: `Sync/LogseqSync.Core/LogseqSync.Core.csproj`
- Create: `Sync/LogseqSync.Cli/LogseqSync.Cli.csproj`
- Create: `Sync/LogseqSync.Gui/LogseqSync.Gui.csproj`
- Create: `Sync/LogseqSync.Tests/LogseqSync.Tests.csproj`

**Interfaces:**
- Consumes: 无。
- Produces: 四个项目与引用关系：Tests → Core、Cli；Cli/Gui → Core；解决方案包含四个项目。

- [ ] **Step 1: 用 dotnet CLI 创建项目和解决方案**

```bash
dotnet new sln -n LogseqSync -o Sync
dotnet new classlib -n LogseqSync.Core -o Sync/LogseqSync.Core -f net10.0
dotnet new console -n LogseqSync.Cli -o Sync/LogseqSync.Cli -f net10.0
dotnet new winforms -n LogseqSync.Gui -o Sync/LogseqSync.Gui -f net10.0-windows
dotnet new xunit -n LogseqSync.Tests -o Sync/LogseqSync.Tests -f net10.0
```
删掉 Core 模板的 `Class1.cs`；确保 `Sync/LogseqSync.Cli/LogseqSync.Cli.csproj` 有 `<AssemblyName>logseq-sync</AssemblyName>` 和 `<RootNamespace>LogseqSync.Cli</RootNamespace>`，`Gui` 有 `<AssemblyName>LogseqSync</AssemblyName>`、`<RootNamespace>LogseqSync.Gui</RootNamespace>`，`Gui` 保持 `<UseWindowsForms>true</UseWindowsForms>`。

- [ ] **Step 2: 加项目引用并加入解决方案**

```bash
dotnet sln Sync/LogseqSync.sln add Sync/LogseqSync.Core/LogseqSync.Core.csproj Sync/LogseqSync.Cli/LogseqSync.Cli.csproj Sync/LogseqSync.Gui/LogseqSync.Gui.csproj Sync/LogseqSync.Tests/LogseqSync.Tests.csproj
dotnet add Sync/LogseqSync.Cli/LogseqSync.Cli.csproj reference Sync/LogseqSync.Core/LogseqSync.Core.csproj
dotnet add Sync/LogseqSync.Gui/LogseqSync.Gui.csproj reference Sync/LogseqSync.Core/LogseqSync.Core.csproj
dotnet add Sync/LogseqSync.Tests/LogseqSync.Tests.csproj reference Sync/LogseqSync.Core/LogseqSync.Core.csproj
dotnet add Sync/LogseqSync.Tests/LogseqSync.Tests.csproj reference Sync/LogseqSync.Cli/LogseqSync.Cli.csproj
```

- [ ] **Step 3: 验证模板测试通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj`
Expected: PASS（模板自带 1 个测试）。

- [ ] **Step 4: 提交**

```bash
git add Sync/LogseqSync.sln Sync/LogseqSync.Core Sync/LogseqSync.Cli Sync/LogseqSync.Gui Sync/LogseqSync.Tests
git commit -m "Scaffold LogseqSync solution with core, cli, gui, tests"
```
确保 `Sync/**/bin`、`Sync/**/obj` 没被加入；若 `.gitignore` 没覆盖，把它们加进 `.gitignore` 一并提交。

---

### Task 2: Core 模型、接口、配置、异常和跨进程锁

**Files:**
- Create: `Sync/LogseqSync.Core/Models.cs`
- Create: `Sync/LogseqSync.Core/MarkerProperties.cs`
- Create: `Sync/LogseqSync.Core/SyncException.cs`
- Create: `Sync/LogseqSync.Core/Config.cs`
- Create: `Sync/LogseqSync.Core/SyncLock.cs`
- Create: `Sync/LogseqSync.Core/Clients/ITududiClient.cs`
- Create: `Sync/LogseqSync.Core/Clients/ILogseqClient.cs`
- Test: `Sync/LogseqSync.Tests/ConfigTests.cs`
- Test: `Sync/LogseqSync.Tests/FileSyncLockTests.cs`

**Interfaces:**
- Consumes: 无。
- Produces（后续任务按这些精确签名使用）：

```csharp
namespace LogseqSync.Core;

public sealed record IdeaBlock(string BlockUuid, string JournalDate, string Text);
public sealed record LogseqBlock(
    string Uuid,
    string Text,
    IReadOnlyDictionary<string, string> Properties,
    IReadOnlyList<LogseqBlock> Children,
    string? JournalDate = null);
public sealed record TududiProject(string Uid, int Id, string Name);
public sealed record TududiTask(string Uid, int Id, string Name, string Note, string Status, int? ProjectId);
public sealed record NewTask(string Name, string Note, int? ProjectId, string? DueDate, string? Priority);
public sealed record NewNote(string Title, string Content, string? ProjectUid);
public sealed record CreatedTask(string Uid, int Id, string Name);
public sealed record CreatedComment(string Uid, string TaskUid);
public sealed record CreatedNote(string Uid, string Title);
public sealed record PromoteRequest(
    string? Title = null, string? ProjectName = null, string? DueDate = null,
    string? Priority = null, string? Note = null);
public sealed record CompletedTaskItem(
    string TaskUid, int TaskId, string Name, string JournalDate,
    string BlockUuid, string Note, string? Project);
public sealed record SkippedItem(string Identifier, string Reason);
public sealed record ListCompletedResult(IReadOnlyList<CompletedTaskItem> Tasks, IReadOnlyList<SkippedItem> Skipped);
public sealed record WriteBackResult(string TaskUid, string BlockUuid);

public static class MarkerProperties
{
    public const string Task = "tududi-task";
    public const string Comment = "tududi-comment";
    public const string Note = "tududi-note";
    public const string Summary = "tududi-summary";
    public static readonly string[] Destinations = [Task, Comment, Note];
}

public sealed class SyncException : Exception
{
    public SyncException(string message) : base(message) { }
    public SyncException(string message, Exception inner) : base(message, inner) { }
}

namespace LogseqSync.Core.Clients;

public interface ITududiClient
{
    Task<IReadOnlyList<TududiProject>> ListProjectsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<TududiTask>> ListTasksAsync(CancellationToken ct = default);
    Task<TududiTask?> GetTaskAsync(string idOrUid, CancellationToken ct = default);
    Task<CreatedTask> CreateTaskAsync(NewTask task, CancellationToken ct = default);
    Task<CreatedComment> CreateCommentAsync(string taskUid, string body, CancellationToken ct = default);
    Task<CreatedNote> CreateNoteAsync(NewNote note, CancellationToken ct = default);
}

public interface ILogseqClient
{
    Task<string> GetCurrentGraphNameAsync(CancellationToken ct = default);
    Task<LogseqBlock?> GetBlockAsync(string blockUuid, CancellationToken ct = default);
    Task<IReadOnlyList<LogseqBlock>> GetJournalTopLevelBlocksAsync(DateOnly date, CancellationToken ct = default);
    Task UpsertBlockPropertyAsync(string blockUuid, string propertyName, string value, CancellationToken ct = default);
    Task<string> InsertChildBlockAsync(string parentBlockUuid, string content, CancellationToken ct = default);
}
```

```csharp
namespace LogseqSync.Core;

public sealed class SyncConfig
{
    public string TududiUrl { get; set; } = "http://localhost:3002";
    public string TududiApiToken { get; set; } = "";
    public string LogseqApiUrl { get; set; } = "http://127.0.0.1:12315";
    public string LogseqApiToken { get; set; } = "";
    public void Validate(); // 任一 URL 不是绝对 http/https 或任一 token 为空白 → SyncException
}

public sealed class ConfigStore
{
    public ConfigStore(string? configPath = null);
    public static string DefaultConfigPath { get; } // %APPDATA%\LogseqSync\config.json
    public SyncConfig Load();   // 文件不存在 → 默认值；文件 JSON 损坏 → SyncException
    public void Save(SyncConfig config); // 创建目录，缩进 JSON 写入
}

public interface ISyncLock
{
    Task<IDisposable> AcquireAsync(CancellationToken ct = default);
}

public sealed class FileSyncLock : ISyncLock
{
    public FileSyncLock(string? lockFilePath = null, TimeSpan? waitTimeout = null); // 默认 %APPDATA%\LogseqSync\sync.lock，10 秒
    public Task<IDisposable> AcquireAsync(CancellationToken ct = default); // 独占打开锁文件重试；超时→SyncException("另一个同步操作正在进行")
}
```

- [ ] **Step 1: 写失败的 Config 和锁测试**

`ConfigTests.cs`：
```csharp
[Fact] public void Load_returns_defaults_when_file_missing()
// temp 路径不存在时：TududiUrl=="http://localhost:3002"，LogseqApiUrl=="http://127.0.0.1:12315"，两个 token 为空
[Fact] public void Save_then_Load_round_trips_all_fields()
// 保存四个字段后 Load 值相同，且文件 JSON 字段名为 camelCase
[Fact] public void Load_throws_SyncException_on_malformed_json()
// 写 "{bad" 到临时文件 → Assert.Throws<SyncException>
[Fact] public void Validate_throws_when_tokens_missing_or_blank()
// 空 token / 空白 token / "not a url" → Assert.Throws<SyncException>
```
`FileSyncLockTests.cs`（用临时锁文件路径 + 短超时，如 `TimeSpan.FromMilliseconds(250)`）：
```csharp
[Fact] public async Task Second_acquire_times_out_while_first_is_held()
// 第一次 AcquireAsync 成功后，第二次 await Assert.ThrowsAsync<SyncException>(...AcquireAsync())；
[Fact] public async Task Acquire_succeeds_again_after_dispose()
// dispose 第一次的 handle 后再次 AcquireAsync 成功，再 dispose
```

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~ConfigTests|FullyQualifiedName~FileSyncLockTests"`
Expected: FAIL（类型不存在/编译失败）。

- [ ] **Step 3: 实现 Models.cs、MarkerProperties.cs、SyncException.cs、Config.cs、Clients 接口、SyncLock.cs**

`ConfigStore` 用 `System.Text.Json`（`JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true }`）；`ConfigStore.Load` 读文件反序列化到默认实例（保证缺字段取默认 URL）。`FileSyncLock.AcquireAsync` 循环 `File.Open(lockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)`（先创建锁文件所在目录），捕获 `IOException` 后 `await Task.Delay(100, ct)`；超时抛 `SyncException`；返回的 `IDisposable` 关闭并释放 FileStream。不要用线程亲和的 `Mutex`（异步 await 后可能跨线程释放）。

- [ ] **Step 4: 跑测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~ConfigTests|FullyQualifiedName~FileSyncLockTests"`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Core Sync/LogseqSync.Tests/ConfigTests.cs Sync/LogseqSync.Tests/FileSyncLockTests.cs
git commit -m "Add core models, client interfaces, config store and file sync lock"
```

---

### Task 3: 核心只读操作——列想法、项目、可选任务

**Files:**
- Create: `Sync/LogseqSync.Core/LogseqSyncService.cs`
- Test: `Sync/LogseqSync.Tests/FakeClients.cs`
- Test: `Sync/LogseqSync.Tests/ListIdeasTests.cs`
- Test: `Sync/LogseqSync.Tests/FakeSyncLock.cs`（可并在 FakeClients.cs）

**Interfaces:**
- Consumes: Task 2 的所有模型/接口；`ISyncLock`。
- Produces：

```csharp
namespace LogseqSync.Core;

public sealed class LogseqSyncService
{
    public LogseqSyncService(ITududiClient tududi, ILogseqClient logseq, ISyncLock syncLock, Func<DateOnly>? today = null);
    public static DateOnly DefaultIdeasSince(DateOnly today); // today.AddDays(-13)
    public Task<IReadOnlyList<IdeaBlock>> ListIdeasAsync(DateOnly since, DateOnly until, CancellationToken ct = default);
    public Task<IReadOnlyList<TududiProject>> ListProjectsAsync(CancellationToken ct = default);
    public Task<IReadOnlyList<TududiTask>> ListAssignableTasksAsync(CancellationToken ct = default); // 排除 status=="archived"（忽略大小写）
    // 后续任务会往这个类追加 PromoteAsync / CommentAsync / CreateNoteAsync / ListCompletedAsync / WriteBackAsync
}
```

- [ ] **Step 1: 写 FakeClients 和失败的 ListIdeas 测试**

`FakeClients.cs`：`FakeTududiClient`、`FakeLogseqClient` 实现 Task 2 两个接口，用内存列表/字典保存状态，并为每个方法提供可选回调（如 `Func<NewTask, CreatedTask>? OnCreateTask`）供后续测试注入失败；`FakeSyncLock : ISyncLock` 返回空 `IDisposable` 并记录 `AcquireCount`。`FakeLogseqClient` 内部用 `Dictionary<string, LogseqBlock>` / `Dictionary<DateOnly, List<LogseqBlock>>` 保存块和按日期 journal 块，并记录每次调用参数。

`ListIdeasTests.cs`：
```csharp
[Fact] public async Task ListIdeas_returns_only_unprocessed_top_level_blocks_in_range()
// 2026-12-15 返回：普通块 "idea A"、带 tududi-task 的块、带 tududi-comment 的块、带 tududi-note 的块、空白文本块；
// 2026-12-16 返回普通块 "idea B"。
// ListIdeasAsync(2026-12-15, 2026-12-16) → 仅 A、B 两项，JournalDate 分别为 "2026-12-15"/"2026-12-16"，
// 顺序按日期升序；FakeLogseq 恰好只被请求这两个日期。
[Fact] public async Task ListIdeas_throws_when_since_after_until()
// 2026-12-17..2026-12-16 → Assert.ThrowsAsync<SyncException>；FakeLogseq 未被调用。
[Fact] public void DefaultIdeasSince_is_13_days_before_today()
// new DateOnly(2026,12,16) → 2026-12-03
[Fact] public async Task ListAssignableTasks_excludes_archived_and_ListProjects_passthrough()
// tasks: archived/completed/pending → 只返回 completed、pending；Projects 返回原列表。
```

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~ListIdeasTests"`
Expected: FAIL。

- [ ] **Step 3: 实现 `LogseqSyncService` 构造、只读方法和属性判断 helper**

属性判断大小写不敏感：`HasProperty(LogseqBlock block, string name)` 与 `TryGetPropertyValue(block, name, out string value)` 处理 `Properties.Keys` 用 `StringComparison.OrdinalIgnoreCase` 匹配（后续任务复用，做成 `internal static` 或 `private static` 放同文件）。`ListIdeasAsync` 对 `since..until` 每天调用 `_logseq.GetJournalTopLevelBlocksAsync(date, ct)`，筛 `!string.IsNullOrWhiteSpace(block.Text)` 且三种目的地属性都不存在，映射 `new IdeaBlock(block.Uuid, date.ToString("yyyy-MM-dd"), block.Text)`。`ListIdeasAsync` 遇到 `since > until` 抛 `SyncException("起始日期不能晚于结束日期")`。`ListAssignableTasksAsync` 调 `_tududi.ListTasksAsync(ct)` 后过滤 `!string.Equals(t.Status, "archived", StringComparison.OrdinalIgnoreCase)`。`today` 默认 `() => DateOnly.FromDateTime(DateTime.Today)`。

- [ ] **Step 4: 跑测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~ListIdeasTests"`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Core/LogseqSyncService.cs Sync/LogseqSync.Tests/FakeClients.cs Sync/LogseqSync.Tests/ListIdeasTests.cs
git commit -m "Add read-side sync service: list ideas, projects and tasks"
```

---

### Task 4: 核心写操作——创建任务 `PromoteAsync`

**Files:**
- Modify: `Sync/LogseqSync.Core/LogseqSyncService.cs`
- Test: `Sync/LogseqSync.Tests/PromoteTests.cs`

**Interfaces:**
- Consumes: Task 2 模型/接口、Task 3 服务与 FakeClients。
- Produces：

```csharp
public Task<CreatedTask> PromoteAsync(string blockUuid, PromoteRequest request, CancellationToken ct = default);
```

- [ ] **Step 1: 写失败的 PromoteTests**

```csharp
[Fact] public async Task Promote_creates_task_with_source_note_and_marks_block()
// block: uuid="b1", JournalDate="2026-12-16", Text="Buy milk\nsoon", no properties;
// graphName="my graph"; projects: [Work uid="p1" id=7]; FakeTududi.CreateTask 返回 CreatedTask("t1", 101, "Buy milk soon")。
// PromoteAsync("b1", new PromoteRequest(ProjectName:"Work", DueDate:"2026-12-31", Priority:"high", Note:"detail"))
// → NewTask.Name=="Buy milk soon";
//   NewTask.Note 第一行 == "来源 Logseq：[2026-12-16](logseq://graph/my%20graph?block-id=b1)" 且以 "\n\ndetail" 结尾；
//   ProjectId==7, DueDate=="2026-12-31", Priority=="high"；
//   FakeLogseq.UpsertBlockProperty 记录 ("b1","tududi-task","t1")；返回值 Name=="Buy milk soon"。
[Theory] [InlineData("tududi-task")] [InlineData("tududi-comment")] [InlineData("tududi-note")]
public async Task Promote_rejects_already_marked_block(string marker)
// block 带该属性 → Assert.ThrowsAsync<SyncException>；FakeTududi 没有 CreateTask 调用；属性原值不变。
[Fact] public async Task Promote_reports_created_task_if_marker_write_fails()
// FakeTududi 正常返回 CreatedTask("t1",101,"X")；FakeLogseq.OnUpsert 抛 IOException("boom")；
// Assert.ThrowsAsync<SyncException>，Message 同时包含 "t1"、"101"、"X"、"boom"；FakeTududi.CreateTask 只被调用 1 次。
[Fact] public async Task Promote_rejects_missing_block_and_invalid_inputs_without_creating_task()
// 块不存在 → SyncException；Empty 文本且无 Title → SyncException；
// Priority="urgent" / DueDate="2026/12/31" / ProjectName="Nope" → 各 SyncException；所有情况下 CreateTask 调用次数为 0。
[Fact] public async Task Promote_uses_explicit_title_and_omits_optional_fields()
// request Title="自定义标题", 其余 null；ProjectName 未给；Note 恰好等于来源行（无尾部空行）；
// FakeTududi 收到 NewTask(Name:"自定义标题", ProjectId:null, DueDate:null, Priority:null)。
[Fact] public async Task Promote_acquires_sync_lock()
// 成功路径结束后 FakeSyncLock.AcquireCount == 1。
```

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~PromoteTests"`
Expected: FAIL。

- [ ] **Step 3: 实现 `PromoteAsync` 及共享 helper**

规则：`await using`/`using` 方式在方法开头 `using var _ = await _syncLock.AcquireAsync(ct);`（返回 `IDisposable`，用 `using var`）。取 `_logseq.GetBlockAsync(blockUuid, ct)`；null → `SyncException($"找不到 Logseq 块：{blockUuid}")`。若 `MarkerProperties.Destinations` 任一存在 → `SyncException($"该想法已处理（{marker}）")`。标题 = 提供的 Title（Trim）或想法文本，经 `NormalizeTitle`：`Regex.Replace(text.Trim(), @"\s+", " ")`；空 → `SyncException("标题不能为空")`。优先级若给出必须为 `low`/`medium`/`high`（Trim + 转小写后校验），否则 `SyncException($"无效的优先级：{request.Priority}")`。截止日期若给出必须 `DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)`，否则 `SyncException($"无效的截止日期：{request.DueDate}")`。项目名解析 helper：`ResolveProjectAsync(name, ct)` 调 `_tududi.ListProjectsAsync`，按 `Name.Trim()` `OrdinalIgnoreCase` 精确匹配；无 → `SyncException($"找不到项目：{name}")`；多个 → `SyncException($"项目名不唯一：{name}")`；空白名视为未提供。来源行用 `_logseq.GetCurrentGraphNameAsync(ct)` 与 `block.JournalDate ?? "Logseq"` 构造（graph 名 `Uri.EscapeDataString`），有 Note 时 `source + "\n\n" + request.Note.Trim()`。调用 `_tududi.CreateTaskAsync(new NewTask(title, note, project?.Id, due, priority), ct)`；成功后 `try { await _logseq.UpsertBlockPropertyAsync(blockUuid, MarkerProperties.Task, created.Uid, ct); } catch (Exception ex) { throw new SyncException($"任务已创建（uid={created.Uid}, id={created.Id}, 名称={created.Name}），但在 Logseq 写入标记失败：{ex.Message}", ex); }`。返回 created。

- [ ] **Step 4: 跑测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~PromoteTests"`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Core/LogseqSyncService.cs Sync/LogseqSync.Tests/PromoteTests.cs
git commit -m "Add promote idea to tududi task with source link and marker"
```

---

### Task 5: 核心写操作——加评论 `CommentAsync`

**Files:**
- Modify: `Sync/LogseqSync.Core/LogseqSyncService.cs`
- Test: `Sync/LogseqSync.Tests/CommentTests.cs`

**Interfaces:**
- Consumes: 共享 helper（`EnsureUnprocessed`、`NormalizeTitle` 等按需要提炼为 Service 私有方法）、FakeClients。
- Produces：

```csharp
public Task<CreatedComment> CommentAsync(
    string blockUuid, string taskIdentifier, string? bodyOverride = null, CancellationToken ct = default);
```

- [ ] **Step 1: 写失败的 CommentTests**

```csharp
[Fact] public async Task Comment_adds_idea_as_comment_and_marks_block()
// block "b1" text "idea text"; FakeTududi.Tasks 含 uid "t1", id 10; GetTaskAsync("t1") 返回它；
// CommentAsync("b1","t1") → FakeTududi 收到 CreateCommentAsync("t1","idea text")；
// FakeLogseq.UpsertBlockProperty ("b1","tududi-comment","t1")；返回 TaskUid=="t1"。
[Fact] public async Task Comment_uses_trimmed_body_override()
// bodyOverride="  rephrased\nidea  " → CreateCommentAsync 收到 body "rephrased\nidea"。
[Fact] public async Task Comment_rejects_marked_missing_block_and_missing_target()
// 带任一目的地属性 → SyncException；块不存在 → SyncException；GetTaskAsync 返回 null → SyncException；
// 三种情况 CreateCommentAsync 均未被调用。
[Fact] public async Task Comment_rejects_blank_body()
// bodyOverride=" \n " → SyncException，不创建评论、不写属性。
[Fact] public async Task Comment_reports_created_comment_if_marker_write_fails()
// OnUpsert 抛异常；异常 Message 含 createdComment.Uid、目标任务 uid "t1" 与原始失败消息；CreateCommentAsync 只调用 1 次。
```

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~CommentTests"`
Expected: FAIL。

- [ ] **Step 3: 实现 `CommentAsync`**

取锁 → 取块（缺失报错）→ 检查没有任何目的地属性 → `body = (bodyOverride ?? block.Text).Trim()`，空 → `SyncException("评论内容不能为空")` → `var task = await _tududi.GetTaskAsync(taskIdentifier, ct)`，null → `SyncException($"找不到目标任务：{taskIdentifier}")` → `var created = await _tududi.CreateCommentAsync(task.Uid, body, ct)` → 写属性 `MarkerProperties.Comment` = `task.Uid`，失败时抛 `SyncException($"评论已创建（uid={created.Uid}，目标任务={task.Uid}），但在 Logseq 写入标记失败：{ex.Message}", ex)`（把 `created.Uid` 换成实际返回字段）。注意不使用 `taskIdentifier` 写属性，统一写解析后的 `task.Uid`。

- [ ] **Step 4: 跑测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~CommentTests"`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Core/LogseqSyncService.cs Sync/LogseqSync.Tests/CommentTests.cs
git commit -m "Add idea to task comment sync operation"
```

---

### Task 6: 核心写操作——建笔记 `CreateNoteAsync`

**Files:**
- Modify: `Sync/LogseqSync.Core/LogseqSyncService.cs`
- Test: `Sync/LogseqSync.Tests/NoteTests.cs`

**Interfaces:**
- Consumes: `ResolveProjectAsync` 等已有 helper。
- Produces：

```csharp
public Task<CreatedNote> CreateNoteAsync(
    string blockUuid, string? titleOverride = null, string? contentOverride = null,
    string? projectName = null, CancellationToken ct = default);
```

- [ ] **Step 1: 写失败的 NoteTests**

```csharp
[Fact] public async Task CreateNote_creates_note_with_defaults_project_and_marks_block()
// block "b1" text "Note body\nline2"; graph?（笔记不需要 graph）；projects 含 (Uid "p1", Id 3, Name "Work")；
// CreateNoteAsync("b1", projectName:"Work") → NewNote Title=="Note body line2", Content=="Note body\nline2", ProjectUid=="p1"；
// UpsertBlockProperty ("b1","tududi-note", created.Uid)。
[Fact] public async Task CreateNote_uses_title_and_content_overrides()
// titleOverride="  My title ", contentOverride="\n# Heading\n\n- item\n" →
// NewNote Title=="My title", Content=="# Heading\n\n- item"；ProjectUid==null。
[Fact] public async Task CreateNote_rejects_marked_missing_block_bad_inputs()
// 带任一目的地属性/块不存在/Title 空/Content 空/未知项目名 → SyncException；CreateNoteAsync 未被调用。
[Fact] public async Task CreateNote_reports_created_note_if_marker_write_fails()
// OnUpsert 抛异常；Message 含 createdNote.Uid、Title 和失败原因；CreateNoteAsync 只调用 1 次。
[Fact] public async Task CreateNote_acquires_sync_lock()
// 成功路径 AcquireCount == 1。
```

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~NoteTests"`
Expected: FAIL。

- [ ] **Step 3: 实现 `CreateNoteAsync`**

取锁 → 取块 → 检查无任一目的地属性 → `title = NormalizeTitle(titleOverride ?? block.Text)`，空 → `SyncException("标题不能为空")` → `content = (contentOverride ?? block.Text).Trim()`，空 → `SyncException("笔记内容不能为空")` → `project = await ResolveProjectAsync(projectName, ct)` → `created = await _tududi.CreateNoteAsync(new NewNote(title, content, project?.Uid), ct)` → 写属性 `MarkerProperties.Note` = `created.Uid`，失败时抛 `SyncException($"笔记已创建（uid={created.Uid}，标题={created.Title}），但在 Logseq 写入标记失败：{ex.Message}", ex)`（异常字段按实际可用值）。

- [ ] **Step 4: 跑测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~NoteTests"`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Core/LogseqSyncService.cs Sync/LogseqSync.Tests/NoteTests.cs
git commit -m "Add idea to tududi note sync operation"
```

---

### Task 7: 核心只读操作——待回写任务列表 `ListCompletedAsync`

**Files:**
- Create: `Sync/LogseqSync.Core/SourceLink.cs`（解析任务备注来源链接）
- Modify: `Sync/LogseqSync.Core/LogseqSyncService.cs`
- Test: `Sync/LogseqSync.Tests/ListCompletedTests.cs`

**Interfaces:**
- Consumes: `ITududiClient.ListTasksAsync/ListProjectsAsync`、`ILogseqClient.GetBlockAsync`、模型。
- Produces：

```csharp
namespace LogseqSync.Core;

public static class SourceLink
{
    // 从任务备注文本中解析来源链接里的 block-id（允许 URL 编码、大小写 UUID、前后有中文或其他文字）
    public static bool TryGetBlockUuid(string? note, out string blockUuid);
}

public Task<ListCompletedResult> ListCompletedAsync(CancellationToken ct = default);
```

- [ ] **Step 1: 写失败的 ListCompletedTests 和 SourceLink 测试**

```csharp
[Theory]
[InlineData("来源 Logseq：[2026-12-16](logseq://graph/my%20graph?block-id=aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee)\n\nextra", "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee")]
[InlineData("prefix logseq://graph/g?block-id=ABCDEF00-1111-2222-3333-444455556666 后缀", "ABCDEF00-1111-2222-3333-444455556666")]
public void SourceLink_parses_block_uuid(string note, string expected)
// SourceLink.TryGetBlockUuid(note, out var uuid) 为 true 且 uuid==expected
[Fact] public void SourceLink_returns_false_without_source_link()
// "普通任务备注" 与 null → false
```
`ListCompletedTests.cs`：FakeTududi 任务：
- A：`uid "tA", id 1, Name "Task A", Note` 带来源链接指向 blockA，Status `completed`，ProjectId 3；日志 blockA `tududi-task="tA"` 无总结；projects 含 id 3 名 "Work" → 应返回且 Project=="Work"。
- B：`tB` pending + 来源链接 → 不列出。
- C：`tC` completed + 来源链接，blockC 有 `tududi-summary="2026-12-01"` → 不列出。
- D：`tD` completed + 来源链接，blockD 子块文本 `"  完成总结（2026-12-02）"` → 不列出。
- E：`tE` completed + 来源链接指向不存在块 → 列入 Skipped，identifier=="tE"。
- F：`tF` completed + 来源链接，blockF 无 `tududi-task` 属性（或值 `"other"`）→ Skipped，identifier=="tF"。
- G：`tG` completed，Note 无来源链接（普通手动任务）→ 忽略，不调用 Logseq.GetBlock。
- H：`tH` archived + 来源链接 → 不列出。
```csharp
[Fact] public async Task ListCompleted_returns_only_tasks_ready_for_write_back()
// 断言 Tasks 仅含 tA，字段 Name/JournalDate/BlockUuid/Note/Project 正确；
// Skipped 含 tE、tF（Reason 非空）；FakeLogseq.GetBlock 调用只发生在带来源链接的 completed 任务（tA/tC/tD/tE/tF）。
[Fact] public async Task ListCompleted_does_not_acquire_write_lock()
// FakeSyncLock.AcquireCount == 0
```

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~ListCompletedTests|FullyQualifiedName~SourceLink"`
Expected: FAIL。

- [ ] **Step 3: 实现 `SourceLink` 和 `ListCompletedAsync`**

`SourceLink.TryGetBlockUuid`：用正则匹配 `logseq://graph/[^\s)]*?block-id=([0-9a-fA-F-]{36})`（也允许参数值被 URL 编码，匹配后 `Uri.UnescapeDataString`），正则失败再做一个宽松查找 `block-id=` 后截到非 UUID 字符；只接受 `Guid.TryParse` 成功且非 Guid.Empty 的字符串，输出保持输入大小写或标准小写（测试断言输入原样，因此输出解析出的原样字符串，不要改大小写）。`ListCompletedAsync`：不取锁；`tasks = await _tududi.ListTasksAsync(ct)`；`projects = await _tududi.ListProjectsAsync(ct)`；遍历 tasks：仅处理 `status == "completed"`（忽略大小写）且 `SourceLink.TryGetBlockUuid(task.Note, out var blockUuid)` 为真；对每个这样的任务 `block = await _logseq.GetBlockAsync(blockUuid, ct)`；null → `SkippedItem(task.Uid, "Logseq 中找不到来源块")`；`TryGetPropertyValue(block, MarkerProperties.Task, out var v)` 失败或 `v.Trim() != task.Uid` → `SkippedItem(task.Uid, "Logseq 块的 tududi-task 标记缺失或不一致")`；若块有 `MarkerProperties.Summary` 属性或任一直接子块 `Text.TrimStart().StartsWith("完成总结（", StringComparison.Ordinal)` → 不列出；否则加入 `CompletedTaskItem(task.Uid, task.Id, task.Name, block.JournalDate ?? "", block.Uuid, task.Note, projects.FirstOrDefault(p=>p.Id==task.ProjectId)?.Name)`。跳过项只针对上述带来源链接的 completed 任务；普通任务、pending/archived 安静忽略。

- [ ] **Step 4: 跑测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~ListCompletedTests|FullyQualifiedName~SourceLink"`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Core/SourceLink.cs Sync/LogseqSync.Core/LogseqSyncService.cs Sync/LogseqSync.Tests/ListCompletedTests.cs
git commit -m "Add completed-task lookup by source link and marker validation"
```

---

### Task 8: 核心写操作——总结写回 `WriteBackAsync`

**Files:**
- Modify: `Sync/LogseqSync.Core/LogseqSyncService.cs`
- Test: `Sync/LogseqSync.Tests/WriteBackTests.cs`

**Interfaces:**
- Consumes: `SourceLink`、`ITududiClient.GetTaskAsync`、`ILogseqClient.GetBlockAsync/InsertChildBlockAsync/UpsertBlockPropertyAsync`。
- Produces：

```csharp
public Task<WriteBackResult> WriteBackAsync(string taskUid, string summary, CancellationToken ct = default);
```

- [ ] **Step 1: 写失败的 WriteBackTests**

```csharp
[Fact] public async Task WriteBack_inserts_header_paragraphs_and_marks_block()
// today = () => new DateOnly(2026,12,16)；task "t1" completed，Note 带来源链接指向 block "b1"；
// block b1 有 tududi-task="t1"；summary="First para.\n\n第二段 😀\n\n"；
// WriteBackAsync("t1", summary) →
// FakeLogseq.InsertChildBlock 调用依次为：
//   ("b1","完成总结（2026-12-16）") -> 返回 headerUuid "h1"
//   ("h1","First para.") ; ("h1","第二段 😀")
// FakeLogseq.UpsertBlockProperty 最后记录 ("b1","tududi-summary","2026-12-16")；
// 返回 BlockUuid=="b1"。
[Fact] public async Task WriteBack_rejects_blank_summary_and_bad_task_states()
// summary=" \n " → SyncException；任务不存在（GetTaskAsync null）→ SyncException；
// status pending/archived → SyncException；任务备注无来源链接 → SyncException；块不存在 → SyncException；
// 块 tududi-task 缺失/不等于 taskUid → SyncException；上述情况 InsertChildBlock 调用次数为 0。
[Fact] public async Task WriteBack_refuses_when_summary_already_present()
// block 有 tududi-summary 属性 → SyncException，不插入不写属性；
// 另一个块只有直接子块 " 完成总结（2026-12-01）" 无属性 → 同样 SyncException，不插入不写属性。
[Fact] public async Task WriteBack_property_failure_blocks_duplicate_on_retry()
// FakeLogseq.OnUpsert 第一次抛 IOException("disk full")；FakeLogseq.InsertChildBlock 会把新块附加到
// block.Children（模拟真实已写入）。第一次 WriteBackAsync → SyncException 且 Message 含 "disk full"；
// 恢复 OnUpsert 后第二次 WriteBackAsync("t1", "short") → SyncException（已有总结标题子块）；
// InsertChildBlock 总调用次数保持第一次的值（3 次），Upsert 仅第一次尝试。
[Fact] public async Task WriteBack_acquires_sync_lock()
// 成功或失败路径 AcquireCount == 1。
```

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~WriteBackTests"`
Expected: FAIL。

- [ ] **Step 3: 实现 `WriteBackAsync`**

取锁 → `summary = summary?.Trim()`，空 → `SyncException("总结不能为空")` → `task = await _tududi.GetTaskAsync(taskUid, ct)`，null → `SyncException($"找不到 tududi 任务：{taskUid}")` → 非 `completed`（忽略大小写）→ `SyncException($"任务尚未完成：{task.Name}")` → `SourceLink.TryGetBlockUuid(task.Note, out blockUuid)` 失败 → `SyncException("任务备注里找不到 Logseq 来源链接")` → `block = await _logseq.GetBlockAsync(blockUuid, ct)` null → `SyncException($"找不到 Logseq 来源块：{blockUuid}")` → `TryGetPropertyValue(block, MarkerProperties.Task, out var v)` 失败或 `v.Trim()!=taskUid` → `SyncException("Logseq 块的 tududi-task 标记缺失或不一致")` → 若块有 Summary 属性或任一直接子块 TrimStart 以 `"完成总结（"` 开头 → `SyncException("该任务已有总结内容或已回写过，不重复写入")` → `date = _today().ToString("yyyy-MM-dd")`；try：`headerUuid = await _logseq.InsertChildBlockAsync(blockUuid, $"完成总结（{date}）", ct)`；`paragraphs = Regex.Split(summary, @"\r?\n\s*\r?\n").Select(p=>p.Trim()).Where(p=>p.Length>0)`；对每段 `await _logseq.InsertChildBlockAsync(headerUuid, paragraph, ct)`；`await _logseq.UpsertBlockPropertyAsync(blockUuid, MarkerProperties.Summary, date, ct)`；catch Exception ex → `throw new SyncException($"写回 Logseq 失败：{ex.Message}", ex)`；返回 `new WriteBackResult(taskUid, blockUuid)`。不自动重试。

- [ ] **Step 4: 跑测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~WriteBackTests"`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Core/LogseqSyncService.cs Sync/LogseqSync.Tests/WriteBackTests.cs
git commit -m "Add completed task summary write-back with duplicate protection"
```

---

### Task 9: tududi REST 客户端 `TududiClient`

**Files:**
- Create: `Sync/LogseqSync.Core/Clients/TududiClient.cs`
- Test: `Sync/LogseqSync.Tests/TududiClientTests.cs`

**Interfaces:**
- Consumes: Task 2 模型、`ITududiClient`、`SyncConfig`、`SyncException`。
- Produces：

```csharp
namespace LogseqSync.Core.Clients;

public sealed class TududiClient : ITududiClient
{
    public TududiClient(HttpClient http, SyncConfig config);
    // 六个接口方法的实现
}
```

- [ ] **Step 1: 写失败的 TududiClientTests（自定义 HttpMessageHandler 捕获请求）**

```csharp
[Fact] public async Task ListProjects_sends_bearer_token_and_parses_wrapped_and_array_shapes()
// 首次 stub 返回 200 {"projects":[{"uid":"p1","id":3,"name":"Work"}]}，再次返回数组 [...] →
// 都解析出 TududiProject("p1",3,"Work")；每次请求 Header.Authorization == "Bearer test-token"，
// URL == "http://localhost:3002/api/projects"，Method GET。
[Fact] public async Task ListTasks_parses_tasks_and_project_ids()
// stub 返回 {"tasks":[{"uid":"t1","id":10,"name":"A","note":"n","status":"completed","project_id":3},
// {"uid":"t2","id":11,"name":"B","status":"pending","project":{"id":4}}]} →
// 得到两项；t1.ProjectId==3, t2.ProjectId==4, t1.Note=="n"。
[Fact] public async Task GetTask_returns_null_on_404_and_parses_on_200()
// 404 → null（不抛）；200 返回 {"task":{...}} → 正确解析；500 {"message":"boom"} → SyncException Message 含 "500"。
[Fact] public async Task CreateTask_posts_expected_fields_and_parses_response()
// stub 返回 201 {"uid":"t1","id":101,"name":"Buy milk"}；
// CreateTaskAsync(new NewTask("Buy milk","src",3,"2026-12-31","high")) →
// 捕获请求 POST http://localhost:3002/api/task，JSON 字段 name/note/project_id/due_date=="2026-12-31"/priority；
// 返回 CreatedTask("t1",101,"Buy milk")。另一个用例 NewTask 可选字段全 null 时 JSON 不含 note/priority/due_date/project_id。
[Fact] public async Task CreateComment_posts_body_to_task_comments_and_parses_uid()
// POST http://localhost:3002/api/task/t1/comments，JSON {"body":"hello"}，stub 返回 201 {"comment":{"uid":"c1"}} 或 {"uid":"c1"}（两者都测）；
// 返回 CreatedComment("c1","t1")。
[Fact] public async Task CreateNote_posts_title_content_project_and_parses_result()
// POST http://localhost:3002/api/note，JSON 含 title/content/project_uid（null 时不发），
// stub 返回 201 {"note":{"uid":"n1","title":"T"}} 或 {"uid":"n1","title":"T"} → CreatedNote("n1","T")。
[Fact] public async Task Errors_with_non_success_status_or_html_body_become_SyncException()
// 401 {"error":"Unauthorized"} → SyncException Message 含 "401" 且不含 token；
// 200 "<html>...</html>"（非 JSON）→ SyncException 可读消息（含 "无法解析" 或类似，不含堆栈）。
```

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~TududiClientTests"`
Expected: FAIL。

- [ ] **Step 3: 实现 `TududiClient`**

构造：`config.Validate()`（若调用方未验证），baseUrl 用 `config.TududiUrl.TrimEnd('/')`，每个请求加 `Authorization: Bearer {config.TududiApiToken}`；`HttpClient` 由外部注入，不设置 `BaseAddress`，用绝对 URL。路径按本机已确认的接口（Swagger 在 `/api-docs`，仓库 `backend/modules/tasks/routes.js`、`backend/modules/comments/routes.js`、`backend/modules/notes/routes.js` 可参考）：`GET /api/projects`、`GET /api/tasks?type=all`、`GET /api/task/{Uri.EscapeDataString(idOrUid)}`、`POST /api/task`、`POST /api/task/{uid}/comments`、`POST /api/note`。列表解析兼容直接数组和 `{ "projects": [] }` / `{ "tasks": [] }`；单个/创建解析兼容直接对象和包在 `project`/`task`/`comment`/`note` 里的对象。任务字段映射：`uid`、`id`、`name`、`note`（缺省空串）、`status`、`project_id` 或 `project.id`（容错）。创建任务 JSON 只放非 null 字段：`name`、`note`、`priority`、`due_date`（字符串 `yyyy-MM-dd`）、`project_id`。评论 JSON `{"body": body}`。笔记 JSON `title`、`content`，`project_uid` 非 null 才放。非 2xx → `SyncException($"tududi 请求失败（{status}）：{Snippet(body)}")`（body 截断约 300 字符）；200 但非 JSON/缺字段 → `SyncException("tududi 返回了无法解析的响应")` 不含 token。`GetTaskAsync` 仅 404 返回 null。所有请求用 `ct`。不在日志/异常输出 Authorization。

- [ ] **Step 4: 跑测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~TududiClientTests"`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Core/Clients/TududiClient.cs Sync/LogseqSync.Tests/TududiClientTests.cs
git commit -m "Add tududi REST client with typed parsing and error handling"
```

---

### Task 10: Logseq HTTP API 客户端 `LogseqClient`

**Files:**
- Create: `Sync/LogseqSync.Core/Clients/LogseqClient.cs`
- Test: `Sync/LogseqSync.Tests/LogseqClientTests.cs`

**Interfaces:**
- Consumes: Task 2 模型、`ILogseqClient`、`SyncConfig`、`SyncException`。
- Produces：

```csharp
namespace LogseqSync.Core.Clients;

public sealed class LogseqClient : ILogseqClient
{
    public LogseqClient(HttpClient http, SyncConfig config);
    public static bool TryParseJournalDate(string? pageName, out DateOnly date); // 解析 "2026_12_16"/"2026-12-16"/"Dec 16th, 2026"
    // 五个接口方法的实现
}
```

- [ ] **Step 1: 写失败的 LogseqClientTests（stub HTTP handler）**

```csharp
[Fact] public async Task CurrentGraphName_posts_method_and_reads_name()
// POST http://127.0.0.1:12315/api，Bearer logseq-token，JSON {"method":"logseq.App.getCurrentGraph","args":[]}；
// 返回 {"name":"My Graph"} → "My Graph"；缺失 name → SyncException。
[Fact] public async Task GetBlock_returns_null_or_parses_tree_properties_and_journal_date()
// stub 返回 null → null；
// 返回 {"uuid":"b1","content":"idea","properties":{"tududi-task":"t1"},"children":[{"uuid":"c1","content":"child","properties":{},"children":[]}],
// "page":{"name":"2026_12_16","journal?":true}} → LogseqBlock Uuid b1, Text idea, Properties["tududi-task"]=="t1",
// Children[0].Uuid=="c1", JournalDate=="2026-12-16"；请求 args 为 ["b1",{"includeChildren":true}]。
[Fact] public async Task GetJournalTopLevelBlocks_finds_journal_page_for_date_and_sets_date()
// getAllPages 返回 [{"name":"2026_12_16","originalName":"2026_12_16","journal?":true},
// {"name":"Dec 17th, 2026","originalName":"Dec 17th, 2026","journal?":true},{"name":"Other","journal?":false}]；
// 查 date 2026-12-17 → getPageBlocksTree 收到 "Dec 17th, 2026"；返回块 JournalDate=="2026-12-17"。
// 查 date 2026-12-18（无页面）→ 空列表且不调用 getPageBlocksTree。
[Fact] public async Task UpsertProperty_and_InsertChildBlock_post_expected_calls()
// UpsertBlockPropertyAsync("b1","tududi-task","t1") → POST logseq.Editor.upsertBlockProperty args ["b1","tududi-task","t1"]；
// InsertChildBlockAsync("b1","text") → POST logseq.Editor.insertBlock args ["b1","text",{"sibling":false}]，
// stub 返回 {"uuid":"new1"} → 返回 "new1"；stub 返回 null → SyncException。
[Fact] public async Task Api_error_response_or_http_failure_becomes_SyncException()
// HTTP 401 body "bad token" → SyncException Message 含 "401" 不含 token；
// HTTP 200 JSON {"error":"boom"} → SyncException Message 含 "boom"。
[Theory] [InlineData("2026_12_16", 2026, 12, 16)] [InlineData("2026-12-16", 2026, 12, 16)]
[InlineData("Dec 16th, 2026", 2026, 12, 16)]
public void TryParseJournalDate_parses_common_formats(string name, int y, int m, int d)
// true 且日期匹配；"not a date" → false
```

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~LogseqClientTests"`
Expected: FAIL。

- [ ] **Step 3: 实现 `LogseqClient`**

参考本机已有 `mcp-logseq` 的协议（`C:\Users\Administrator\miniconda3\Lib\site-packages\mcp_logseq\logseq.py`）：每个调用 `POST {config.LogseqApiUrl.TrimEnd('/')}/api`，Header `Authorization: Bearer {token}`，请求体 `{"method": "...", "args": [...]}`，响应体直接是 JSON 结果（不是 `{result:...}` 包装）。核心 `PostAsync(string method, object[] args, CancellationToken ct)`：非 2xx → `SyncException($"Logseq API 请求失败（{status}）：{Snippet(body)}")`；响应 JSON 若为对象且含非空字符串属性 `"error"` → `SyncException(error)`；其它解析失败 → `SyncException("Logseq 返回了无法解析的响应")`；不输出 token。方法映射：
- `GetCurrentGraphNameAsync` → `logseq.App.getCurrentGraph`，从结果对象取 `name`，缺失/空 → `SyncException("无法获取当前 Logseq graph 名称")`。
- `GetBlockAsync` → `logseq.Editor.getBlock`，args `[blockUuid, new { includeChildren = true }]`；null 结果返回 null；递归 `ParseBlock(JsonElement, string? inheritedJournalDate)`：`uuid`、`content`、`properties`（每值转字符串，string 原样，其它 `ToString()`）、`children`；`page` 对象存在时取 `originalName`/`name`，若 `journal?` 为 true 或 `TryParseJournalDate` 成功则填 `JournalDate`（格式 `yyyy-MM-dd`），否则 null。 
- `GetJournalTopLevelBlocksAsync(date)` → `logseq.Editor.getAllPages`（args `[]`），遍历结果找 `journal? == true` 且 `originalName` 或 `name` 经 `TryParseJournalDate` 等于 `date` 的页面；取页面名 `originalName ?? name`；找不到返回空列表；找到后调 `logseq.Editor.getPageBlocksTree` args `[pageName]`，把返回数组的每个顶层块 `ParseBlock(el, date.ToString("yyyy-MM-dd"))` 返回。
- `UpsertBlockPropertyAsync` → `logseq.Editor.upsertBlockProperty` args `[blockUuid, propertyName, value]`。
- `InsertChildBlockAsync` → `logseq.Editor.insertBlock` args `[parentBlockUuid, content, new { sibling = false }]`，结果对象取 `uuid`，缺失/空 → `SyncException("Logseq 未返回新块 uuid")`。
- `TryParseJournalDate`：先尝试精确格式 `yyyy_MM_dd`、`yyyy-MM-dd`；再对英文序数日期用正则去掉 `(\d{1,2})(st|nd|rd|th)` 的后缀后 `DateOnly.TryParse(..., CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date)`；同时去掉首尾空白。

- [ ] **Step 4: 跑测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~LogseqClientTests"`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Core/Clients/LogseqClient.cs Sync/LogseqSync.Tests/LogseqClientTests.cs
git commit -m "Add Logseq HTTP API client with block tree, properties and journal lookup"
```

---

### Task 11: `logseq-sync` CLI

**Files:**
- Create: `Sync/LogseqSync.Cli/CommandLine.cs`
- Modify: `Sync/LogseqSync.Cli/Program.cs`
- Test: `Sync/LogseqSync.Tests/CommandLineTests.cs`

**Interfaces:**
- Consumes: `LogseqSyncService` 全部方法、`ConfigStore`、`SyncConfig`、`TududiClient`、`LogseqClient`、`FileSyncLock`。
- Produces：

```csharp
namespace LogseqSync.Cli;

public static class CommandLine
{
    public static Task<int> RunAsync(
        string[] args, TextWriter stdout, TextWriter stderr,
        Func<LogseqSyncService> serviceFactory, DateOnly today, CancellationToken ct = default);
}
```
CLI 命令与 JSON 输出字段（camelCase）：
- `list-ideas [--since yyyy-MM-dd] [--until yyyy-MM-dd]` → `{"ideas":[{"blockUuid","journalDate","text"}]}`；默认 `since = LogseqSyncService.DefaultIdeasSince(today)`、`until = today`。
- `promote <blockUuid> [--title TEXT] [--project NAME] [--due yyyy-MM-dd] [--priority low|medium|high] [--note TEXT]` → `{"task":{"uid","id","name"},"blockUuid"}`。
- `comment <blockUuid> --task <taskIdOrUid> [--text-file PATH]` → `{"comment":{"uid","taskUid"},"blockUuid"}`；`--text-file` 用 UTF-8 整文件内容作为 bodyOverride。
- `note <blockUuid> [--title TEXT] [--content-file PATH] [--project NAME]` → `{"note":{"uid","title"},"blockUuid"}`；`--content-file` UTF-8。
- `list-completed` → `{"tasks":[...],"skipped":[...]}`（字段为 `CompletedTaskItem`/`SkippedItem` 的 camelCase）。
- `write-back <taskUid> --summary-file PATH` → `{"ok":true,"taskUid","blockUuid"}`；summary 从 UTF-8 文件读取。

- [ ] **Step 1: 写失败的 CommandLineTests**

用 FakeClients 构造真实 `LogseqSyncService` 传入 `serviceFactory`；捕获两个 StringWriter；文件类选项用临时 UTF-8 文件。
```csharp
[Fact] public async Task ListIdeas_uses_default_range_and_prints_contract_json()
// today=2026-12-16；FakeLogseq 在 2026-12-03 有一个 idea（默认范围从 12-03 开始）→ exit 0，
// stdout 解析 JSON 后 ideas[0].blockUuid/text/journalDate 正确；stderr 为空。
[Fact] public async Task Promote_parses_all_options_and_prints_task_json()
// args: promote b1 --title "T" --project Work --due 2026-12-31 --priority high --note "N"
// → FakeTududi 收到的 NewTask 字段匹配；stdout JSON task.uid/id/name 正确，blockUuid=="b1"。
[Fact] public async Task Comment_and_Note_read_text_files_and_print_json()
// comment b1 --task t1 --text-file <utf8 file with " 评论\n内容 "> → CreateComment 收到 body "评论\n内容"；stdout 有 comment.uid/taskUid/blockUuid；
// note b1 --content-file <file> --title "笔记" --project Work → stdout note.uid/title/blockUuid；CreateNote 内容匹配。
[Fact] public async Task ListCompleted_and_WriteBack_print_contract_json()
// list-completed 输出 tasks/skipped 数组；write-back t1 --summary-file <file> 输出 {"ok":true,"taskUid":"t1","blockUuid":"b1"}。
[Fact] public async Task Missing_required_args_unknown_command_and_service_errors_exit_one_without_stdout()
// promote（缺 blockUuid）、comment b1（缺 --task）、write-back t1（缺 --summary-file）、unknown-command、
// serviceFactory 抛 SyncException("配置缺少 token") → 全部 exit code 1；stdout 为空；stderr 含可读消息且不含 "   at "（无堆栈）。
```

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~CommandLineTests"`
Expected: FAIL。

- [ ] **Step 3: 实现 `CommandLine` 和 `Program.cs`**

`CommandLine.RunAsync`：整个方法包在 try/catch；catch `Exception ex` 时 `await stderr.WriteLineAsync(ex.Message)` 并返回 1（不写 stdout、不重新抛出）。`args.Length == 0` 或未知命令/未知选项/缺选项值/缺位置参数/重复选项 → 抛 `SyncException` 带用法说明。选项解析：命令之后的参数按 `--name value` 成对解析（所有下文选项均需值）；支持任意顺序；位置参数只取该命令要求的那一个；不支持的 `--flag` 或多余位置参数报错。读取文件 `File.ReadAllText(path, Encoding.UTF8)`，文件不存在捕获异常转为 `SyncException($"读不到文件：{path}")`。JSON 输出使用 `JsonSerializer.Serialize(value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })` 到 stdout（末尾换行可选）；日期参数用 `DateOnly.TryParseExact(..., "yyyy-MM-dd", InvariantCulture, ...)` 失败抛 `SyncException`。`Program.cs`：

```csharp
using LogseqSync.Core;
using LogseqSync.Core.Clients;
using LogseqSync.Cli;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
LogseqSyncService CreateService()
{
    var config = new ConfigStore().Load();
    config.Validate();
    return new LogseqSyncService(new TududiClient(http, config), new LogseqClient(http, config), new FileSyncLock());
}
return await CommandLine.RunAsync(args, Console.Out, Console.Error, CreateService, DateOnly.FromDateTime(DateTime.Today));
```

- [ ] **Step 4: 跑测试确认通过**

Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj --filter "FullyQualifiedName~CommandLineTests"`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add Sync/LogseqSync.Cli Sync/LogseqSync.Tests/CommandLineTests.cs
git commit -m "Add logseq-sync CLI with JSON contract and AI-friendly errors"
```

---

### Task 12: GUI 外壳和连接设置

**Files:**
- Modify: `Sync/LogseqSync.Gui/Program.cs`
- Create: `Sync/LogseqSync.Gui/MainForm.cs`
- Create: `Sync/LogseqSync.Gui/SettingsTab.cs`
- Delete/Replace: 模板生成的 `Form1.cs`、`Form1.Designer.cs`（全部用代码创建控件，不用 Designer 文件）

**Interfaces:**
- Consumes: `ConfigStore`、`SyncConfig`、`TududiClient`、`LogseqClient`、`FileSyncLock`、`LogseqSyncService`。
- Produces：

```csharp
namespace LogseqSync.Gui;

public sealed class MainForm : Form
{
    public MainForm(ConfigStore configStore);
    internal LogseqSyncService CreateService(); // Load→Validate→新 clients→FileSyncLock→service
}
public sealed class SettingsTab : UserControl
{
    public SettingsTab(ConfigStore configStore);
    public void Reload(); // 从 configStore.Load() 重填文本框
}
```
MainForm 给后续任务的构造方式：`new IdeasTab(CreateService)`、`new CompletedTab(CreateService)` 作为 TabControl 三个页签（“整理想法”“写回总结”“设置”）。后续任务会创建 `IdeasTab(Func<LogseqSyncService>)` 和 `CompletedTab(Func<LogseqSyncService>)`；Task 12 先用占位 `UserControl` 或暂时简单面板确保能构建。

- [ ] **Step 1: 写 MainForm、SettingsTab 和 Program（WinForms 无自动化 UI 测试；核心行为已被前序任务测试）**

- `Program.cs`：`[STAThread] static void Main() { ApplicationConfiguration.Initialize(); Application.Run(new MainForm(new ConfigStore())); }`。
- `MainForm`：标题“Logseq × tududi 同步”，大小约 900×600，启动时居中；持有 `ConfigStore _configStore` 与一个 `HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) }`；`CreateService()` 每次调用 `Load()` + `Validate()` 并新建 `TududiClient(_http, config)`、`LogseqClient(_http, config)`、`FileSyncLock()`、`LogseqSyncService`；`Dispose(bool)` 释放 `_http`。TabControl 加三页：IdeasTab、CompletedTab、SettingsTab。设置页保存后无需自动刷新其他页（用户可手动点刷新）。
- `SettingsTab`：四个文本框 + 标签（tududi 地址、tududi API Token、Logseq API 地址、Logseq API Token）；token 框 `UseSystemPasswordChar = true`；默认填充 `configStore.Load()`（Load 抛 `SyncException` 时显示错误消息用默认值）；“保存”按钮调用 `configStore.Save(new SyncConfig { ... })` 后 `MessageBox.Show("已保存")`，保存/I/O 失败显示错误消息框；布局用 `TableLayoutPanel` 或绝对位置均可，窗口可变大小。

- [ ] **Step 2: 构建验证**

Run: `dotnet build Sync/LogseqSync.sln`
Expected: Build succeeded，0 errors。

- [ ] **Step 3: 手工核对（可选，能运行桌面时）**

Run: `dotnet run --project Sync/LogseqSync.Gui/LogseqSync.Gui.csproj`（或运行生成 exe）
Expected: 窗口出现三个页签；设置页显示配置字段，修改 token 点保存后 `%APPDATA%\LogseqSync\config.json` 写入新值；重开窗口值仍在。

- [ ] **Step 4: 提交**

```bash
git add Sync/LogseqSync.Gui
git commit -m "Add GUI shell with settings tab and sync service factory"
```

---

### Task 13: GUI“整理想法”页签（三种去向）

**Files:**
- Create: `Sync/LogseqSync.Gui/IdeasTab.cs`
- Modify: `Sync/LogseqSync.Gui/MainForm.cs`（把占位换成 `new IdeasTab(CreateService)`）
- Delete 占位代码若在 MainForm 中

**Interfaces:**
- Consumes: `LogseqSyncService` 的 `ListIdeasAsync/DefaultIdeasSince/ListProjectsAsync/ListAssignableTasksAsync/PromoteAsync/CommentAsync/CreateNoteAsync`。
- Produces：

```csharp
public sealed class IdeasTab : UserControl
{
    public IdeasTab(Func<LogseqSyncService> serviceFactory);
}
```

- [ ] **Step 1: 实现 IdeasTab 全部代码创建控件和事件**

布局与行为：
- 顶部：起始日期 `DateTimePicker`（默认 `DateTime.Today.AddDays(-13)`）、结束日期 `DateTimePicker`（默认今天）、“加载想法”按钮、状态标签。
- 左侧：`ListBox` 显示候选（每条显示 `journalDate + " · " + text` 单行预览，内部保存 `IdeaBlock` 列表索引）；加载时取 `DateOnly.FromDateTime(since.Value)`/`until.Value`，调 `svc.ListIdeasAsync(since, until)`；错误 `MessageBox.Show` 显示 `ex.Message`，保留旧列表。
- 右侧：目的地选择三个 `RadioButton`（“新建任务”“加到已有任务的评论”“新建笔记”），下面三个 `Panel` 按选择切换 `Visible`：
  - 新建任务：标题 `TextBox`（选中 idea 时预填块文本）、项目 `ComboBox`（首项“无项目”，其余绑定 `TududiProject`，`DisplayMember = "Name"`；加载时调用 `ListProjectsAsync`）、截止日期 `DateTimePicker`（`ShowCheckBox = true`, `Checked = false`）、“优先级” `ComboBox`（“不设置”/`low`/`medium`/`high`）、备注多行 `TextBox`、“创建任务”按钮。
  - 加到评论：任务 `ComboBox`（首项为空提示；绑定 `ListAssignableTasksAsync` 返回任务，显示 `Name`）、评论内容多行 `TextBox`（预填块文本）、“添加评论”按钮。
  - 新建笔记：标题 `TextBox`（预填块文本）、内容多行 `TextBox`（预填块文本）、项目 `ComboBox`（同任务项目）、“创建笔记”按钮。
- 选中列表项变化时：更新当前可见面板的预填内容为选中 idea 的 `Text`（任务标题、评论内容、笔记标题/内容；用户已编辑的当前选中之外字段可重置为预填——保持简单：每次切换选中都重新预填三个面板的文本字段）。
- 事件处理 `async void`：先禁用对应按钮，try 中调用服务方法（任务：`PromoteAsync(idea.BlockUuid, new PromoteRequest(title, project?.Name, dueChecked ? due.ToString("yyyy-MM-dd") : null, priorityOrNull, noteOrNull))`；评论：选中的 `TududiTask` 不能为空，`CommentAsync(idea.BlockUuid, task.Uid, body)`；笔记：`CreateNoteAsync(idea.BlockUuid, title, content, project?.Name)`）；成功后从 `ListBox` 与内部想法列表移除该项、清空文本、状态标签显示成功（如 `已创建任务：{name}` / `已添加评论` / `已创建笔记：{title}`）；失败 `MessageBox.Show(ex.Message)` 并保留输入；finally 恢复按钮。项目/任务下拉加载失败也显示消息框，下拉只保留“无项目”/空。
- 服务实例每次操作通过 `serviceFactory()` 获取（确保设置页改完配置后生效）；切换页签可见性时若需要也可重载（最小：提供“加载想法”按钮，首次显示时自动加载一次——可在 `OnVisibleChanged` 首次可见时触发，异常捕获处理）。

- [ ] **Step 2: 构建验证**

Run: `dotnet build Sync/LogseqSync.sln`
Expected: Build succeeded。

- [ ] **Step 3: 手工核对（能运行桌面时，需要 Logseq 和 tududi 运行且配置好 token）**

Expected: 打开“整理想法”能看到近期 ideas；选中一条切换三种去向分别显示对应表单；点“创建任务/添加评论/创建笔记”后成功后该项从列表消失；在 Logseq 原块上能看到 `tududi-task`/`tududi-comment`/`tududi-note` 属性；在 tududi 里能看到对应任务/评论/笔记；失败时弹消息框且输入不丢。

- [ ] **Step 4: 提交**

```bash
git add Sync/LogseqSync.Gui/IdeasTab.cs Sync/LogseqSync.Gui/MainForm.cs
git commit -m "Add GUI ideas tab with task, comment and note destinations"
```

---

### Task 14: GUI“写回总结”页签

**Files:**
- Create: `Sync/LogseqSync.Gui/CompletedTab.cs`
- Modify: `Sync/LogseqSync.Gui/MainForm.cs`（换成 `new CompletedTab(CreateService)`）

**Interfaces:**
- Consumes: `LogseqSyncService.ListCompletedAsync/WriteBackAsync`。
- Produces：

```csharp
public sealed class CompletedTab : UserControl
{
    public CompletedTab(Func<LogseqSyncService> serviceFactory);
}
```

- [ ] **Step 1: 实现 CompletedTab 全部代码创建控件和事件**

布局与行为：
- 顶部：“刷新”按钮、状态标签。
- 左侧：`ListBox` 显示待回写任务（显示 `Name + " · " + JournalDate`），保存 `List<CompletedTaskItem>`。
- 右侧上方：备注只读多行 `TextBox`（`ReadOnly = true`，`ScrollBars = Vertical`），选中任务时显示该项 `Note`；下面“总结”多行 `TextBox`（可编辑，`AcceptsReturn = true`、滚动条）；“写回 Logseq”按钮。
- 刷新：调 `svc.ListCompletedAsync()`；成功后更新列表和状态（如 `待回写 N 项`）；如果 `Skipped.Count > 0`，用 `MessageBox.Show` 列出每项 `Identifier + "：" + Reason`（简要把前若干条拼行或全部）；错误显示消息框保留旧列表。
- 选中变化：显示对应 Note；不自动清空总结（避免误丢输入；仅切换任务时可保留）。写回按钮：无选中或总结空白 → 消息框提示“请选择任务并填写总结”；否则禁用按钮，try `await svc.WriteBackAsync(item.TaskUid, summaryBox.Text)`；成功后从列表和内部项移除、清空备注和总结、状态标签显示 `已写回：{Name}`；失败 `MessageBox.Show(ex.Message)` 保留总结文本；finally 恢复按钮。
- 服务实例每次操作通过 `serviceFactory()` 获取；首次可见或点击刷新加载。

- [ ] **Step 2: 构建验证**

Run: `dotnet build Sync/LogseqSync.sln`
Expected: Build succeeded。

- [ ] **Step 3: 手工核对（能运行桌面时）**

Expected: 在 tududi 把一个由 idea 创建的任务标为完成并刷新后，它出现在待回写列表；选中显示任务备注；输入多段总结点“写回 Logseq”后该项消失；Logseq 原想法块下出现 `完成总结（当天日期）` 及段落子块，原块出现 `tududi-summary` 属性；再次刷新该任务不再出现；写回失败时弹出原因且总结文本还在。

- [ ] **Step 4: 提交**

```bash
git add Sync/LogseqSync.Gui/CompletedTab.cs Sync/LogseqSync.Gui/MainForm.cs
git commit -m "Add GUI completed-tasks tab with summary write-back"
```

---

### Task 15: AI 工作流说明（项目 skill）和 README

**Files:**
- Create: `.claude/skills/logseq-tududi-sync/SKILL.md`
- Modify: `README.md`（在末尾追加“Logseq × tududi 同步”一节）

**Interfaces:**
- Consumes: 已实现的 CLI 命令、GUI exe、配置文件路径。
- Produces: Claude Code 项目 skill 文档与 README 构建/运行说明。

- [ ] **Step 1: 写 `.claude/skills/logseq-tududi-sync/SKILL.md`**

包含 YAML frontmatter：`name: logseq-tududi-sync`、`description: ...`（说明何时使用：整理 Logseq ideas 到 tududi 任务/评论/笔记，或把已完成 tududi 任务总结写回 Logseq）。正文必须写清：
- 前置条件：本机 tududi（配置里的地址）和 Logseq（HTTP API）都在运行；配置在 `%APPDATA%\LogseqSync\config.json`；CLI 位于 `Sync/LogseqSync.Cli/bin/Release/net10.0/logseq-sync.exe`（不存在先 `dotnet build -c Release Sync/LogseqSync.sln`）。命令都输出 JSON；失败看 stderr 和非零退出码。
- **整理想法**流程：先用 `list-ideas`（可带 `--since/--until`，默认 14 天）或用户指定范围拿候选；向用户列出候选以及每个想法的建议去向：新建任务（标题/项目/截止日期/优先级/备注）、加到某个已有任务的评论（通过 tududi MCP 搜索/查看任务来确认目标）、或新建笔记（标题/内容/归属项目），以及“跳过”；等用户确认后再逐条执行。`promote <blockUuid> ...`；`comment <blockUuid> --task <taskUid> [--text-file <path>]`；`note <blockUuid> [--title ...] [--content-file <path>] [--project ...]`。多行/编辑后正文写入 UTF-8 临时文件用 `--text-file`/`--content-file` 传入。
- **写回总结**流程：用 `list-completed` 找待回写任务；通过 tududi MCP 读任务详情/评论/记录来起草总结；先把草稿给用户确认；写入 UTF-8 临时文件后调用 `write-back <taskUid> --summary-file <path>`。
- **硬规则**：所有创建任务/评论/笔记、写回总结的写入必须走 `logseq-sync` CLI；不得用 tududi MCP 直接创建这些对象，不得用 Logseq MCP 直接写总结块/属性，否则 Logseq 标记和来源链接会缺失；只读搜索/读取可以用 MCP；批量操作前逐项确认；命令失败如实报告 stderr，不假装成功；不删除任何 Logseq 块或 tududi 对象。说明每个想法只能流转一次，已处理块 CLI 会拒绝。

- [ ] **Step 2: 更新 README.md**

在现有内容后追加简短一节：
- 构建：`dotnet build -c Release Sync/LogseqSync.sln`；测试：`dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj`。
- GUI：运行 `Sync/LogseqSync.Gui/bin/Release/net10.0-windows/LogseqSync.exe`，在“设置”填 tududi 地址/token 和 Logseq HTTP API 地址/token（与 CLAUDE/Claude 里已有的 Logseq token 相同即可）。
- CLI：`logseq-sync.exe list-ideas`、`promote`、`comment`、`note`、`list-completed`、`write-back` 简要示例；说明 Claude Code 的项目 skill 位于 `.claude/skills/logseq-tududi-sync/SKILL.md`。
- 提醒：需要本机 Logseq（开启 HTTP API server）和 tududi 都在运行；同步状态保存在 Logseq 块属性（`tududi-task`/`tududi-comment`/`tududi-note`/`tududi-summary`）和 tududi 任务备注的来源链接里。

- [ ] **Step 3: 全量验证**

Run: `dotnet build -c Release Sync/LogseqSync.sln`
Expected: Build succeeded，0 errors。
Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release`
Expected: 所有测试 PASS。
Run: `git status --short`
Expected: 只剩要提交的这些文档/代码改动，无 bin/obj。

- [ ] **Step 4: 提交**

```bash
git add .claude/skills/logseq-tududi-sync/SKILL.md README.md
git commit -m "Document logseq-tududi sync AI workflow and build usage"
```

---

## 手工验收清单（实现完成后，在真实 Logseq + tududi 环境执行）

- 启动 Logseq（开启 HTTP API server）和本机 tududi；运行 GUI，在设置页填好两个 token 并保存。
- 在 Logseq 当天 journal 用现有 Capture 插件记一条想法；GUI 打开“整理想法”能看到它。
- 分别验证三种去向：新建任务（选项目/截止日期/优先级）、给已有任务加评论、新建笔记；每次成功后 Logseq 原块出现对应属性且该想法从候选列表消失，tududi 侧出现对应对象。
- 把由想法创建的任务在 tududi 标为 `completed`；GUI“写回总结”刷新后出现该任务，填入多段总结写回；Logseq 原块下出现 `完成总结（YYYY-MM-DD）` 子块和 `tududi-summary` 属性；再次刷新不再出现；再次尝试 CLI `write-back` 被拒绝。
- 在 Claude Code 里用项目 skill 走一遍 AI 流程（整理 iedas 建任务、完成一个任务后写回总结）。
- 关闭 tududi 或填错 token 时，GUI/CLI 都给出明确可读错误，不出现崩溃或堆栈。
