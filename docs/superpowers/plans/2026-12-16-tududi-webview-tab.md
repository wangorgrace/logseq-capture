# 同步 GUI 内嵌 tududi 页签 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 在 WPF 同步 GUI 顶栏新增“tududi”页签，用 WebView2 加载配置里的 `tududiUrl`，并在同步写操作成功后自动刷新页面，让用户改完立刻看到结果。

**Architecture:** 只改 `LogseqSync.Gui`：新增 `TududiView`（UserControl）封装懒创建 WebView2、地址读取、错误显示和刷新/脏标记；`MainWindow` 接入新导航页签并暴露 `MarkTududiDirty()`；`IdeasView`、`CompletedView` 在写操作成功回调里通知主窗口。不改 Core/CLI。Logseq 不内嵌。

**Tech Stack:** C# / .NET 10、WPF（`net10.0-windows`）、`Microsoft.Web.WebView2`、现有 Linear 主题样式。

**Spec:** [docs/superpowers/specs/2026-12-16-tududi-webview-tab-design.md](../specs/2026-12-16-tududi-webview-tab-design.md)

## Global Constraints

- 只改 `Sync/LogseqSync.Gui`；不动 `LogseqSync.Core`、`LogseqSync.Cli`、`LogseqSync.Tests`。
- GUI 保持 WPF、`net10.0-windows`、`UseWPF=true`；新页签/按钮沿用 `Themes/Linear.xaml` 里的 `NavTabStyle`、`SecondaryButtonStyle`、`CaptionStyle` 等现有样式。
- 唯一新增依赖是 `Microsoft.Web.WebView2` 包（用 `dotnet add package` 拉当前稳定版）。
- WebView2 的 user data folder 固定为 `%LOCALAPPDATA%\LogseqSync\WebView2`（`Environment.SpecialFolder.LocalApplicationData` + `LogseqSync\WebView2`），登录态和缓存重启保留。
- API token 绝不注入网页；页面登录由 WebView2 自己管理。
- 页面地址每次进入 tududi 页签时从 `ConfigStore.Load().TududiUrl` 读取；地址变了导航到新地址，否则仅在脏标记时刷新当前页面。
- 刷新只 reload / 重新导航当前地址，不跳到新建任务或笔记的具体页面。
- 不内嵌 Logseq，不加 `logseq://` 深链按钮，不做自动化 UI 测试。
- 不修改无关的既有文件或未提交改动；提交时 `git add` 明确列出文件，commit message 末尾加 `Co-Authored-By: Claude Code <noreply@anthropic.com>`。
- 验证命令：`dotnet build Sync/LogseqSync.Gui/LogseqSync.Gui.csproj`；回归 `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj`。

## Review Focus

GUI 没有自动化测试，以下场景必须在各任务的构建/回归之外用交付前的代码检查（可行时手工核对）盯住：

1. **WebView2 运行时缺失或初始化抛异常**：页签内显示可读错误文字，其他页签仍可用，应用不崩溃。
2. **配置读不出来或 `tududiUrl` 非法（空、非 http/https、损坏 JSON）**：页签内显示可读错误，不崩溃；其他页签正常。
3. **tududi 不可达或页面加载失败**：页签内给出可读状态/错误文字，点“刷新”可重试，切走再切回不崩溃。
4. **快速切页签、首次进入**：WebView2 只创建一次；非 tududi 页签激活时 WebView2 宿主不可见，不遮挡其他页签内容。
5. **写操作失败或部分失败（抛 `SyncException`）**：不标记脏、不触发刷新；只有成功才通知主窗口。成功后若用户已切到 tududi 页就立即刷新，否则下次进入该页时刷新；刷新保留当前浏览路径（只 reload / 同地址导航）。
6. **设置里改了 `tududiUrl`**：下次进入 tududi 页签导航到新地址（并清除脏标记）；未改地址时不重复导航，只在脏时刷新。

---

### Task 1: 添加 WebView2 依赖和 tududi 页签

**Files:**
- Modify: `Sync/LogseqSync.Gui/LogseqSync.Gui.csproj`
- Create: `Sync/LogseqSync.Gui/Views/TududiView.xaml`
- Create: `Sync/LogseqSync.Gui/Views/TududiView.xaml.cs`
- Modify: `Sync/LogseqSync.Gui/MainWindow.xaml`
- Modify: `Sync/LogseqSync.Gui/MainWindow.xaml.cs`

**Interfaces:**
- Consumes: `ConfigStore.Load()` 返回 `SyncConfig`（已有，`Sync/LogseqSync.Core/Config.cs`）。
- Produces:
  - `public partial class LogseqSync.Gui.Views.TududiView : System.Windows.Controls.UserControl`
    - `public void Initialize(ConfigStore configStore)` — 注入配置存储；`configStore` 为 null 抛 `ArgumentNullException`。
    - `public Task OnActivatedAsync()` — 每次 tududi 页签变为选中时调用；懒创建 WebView2 并加载配置里的 `TududiUrl`；地址变化则导航，否则脏时刷新；所有异常都在内部转成页签内错误文字，不向外抛。
    - `public void MarkDirty()` — 标记页面数据已过期；若当前页签可见且 WebView2 已就绪则立即刷新并清脏标记。
  - `MainWindow.internal void MarkTududiDirty()` — 转发到 `TududiView.MarkDirty()`，供 Task 2 回调使用。

- [ ] **Step 1: 添加 WebView2 包引用**

Run: `dotnet add Sync/LogseqSync.Gui/LogseqSync.Gui.csproj package Microsoft.Web.WebView2`
Expected: 命令成功，`LogseqSync.Gui.csproj` 出现 `<PackageReference Include="Microsoft.Web.WebView2" Version="..." />`。

- [ ] **Step 2: 创建 `TududiView.xaml`**

布局：根 `UserControl` 用两行 Grid。第一行是工具栏，左侧 `RefreshButton`（内容“刷新”，`Style="{StaticResource SecondaryButtonStyle}"`，`Click="RefreshButton_Click"`），旁边 `StatusText`（`Style="{StaticResource CaptionStyle}"`，初始文本“未加载”）。第二行内容区是 Grid，包含空容器 `WebViewHost`（代码里往里加 WebView2）和居中的 `ErrorText`（初始 `Visibility="Collapsed"`，`TextWrapping="Wrap"`，前景用 `ErrorBrush`，可读错误文字；不要把 WPF 文字叠在 WebView2 上显示，报错时折叠 WebView2 显示 `ErrorText`）。背景沿用页面画布色，保持和现有 `IdeasView`/`SettingsView` 一致的内边距。

- [ ] **Step 3: 实现 `TududiView.xaml.cs`**

实现以下行为：

- 字段：`ConfigStore? _configStore`、`WebView2? _webView`、`CoreWebView2Environment? _environment`、`string? _loadedUrl`、`bool _dirty`、`bool _activating`。
- `Initialize(ConfigStore configStore)`：保存配置存储（null 抛 `ArgumentNullException`）。
- `OnActivatedAsync()`：
  - `_activating` 防重入；`try/finally` 复位；所有异常（含配置读取、URL 校验、WebView2 初始化失败）都捕获后在页签内显示 `ErrorText`（`ErrorText.Text = ex.Message` 或可读说明，`ErrorText.Visibility = Visible`，必要时折叠 `_webView`），绝不向外抛。
  - 用 `_configStore.Load()` 读 `TududiUrl`；用 `Uri.TryCreate(url, UriKind.Absolute, out var uri)` 且 scheme 为 http/https 校验；非法时显示可读错误并返回。
  - 首次调用时：若 `_environment` 为 null，用 `CoreWebView2Environment.CreateAsync(null, userDataFolder)` 创建环境，`userDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LogseqSync", "WebView2")`。创建 `new WebView2()` 加入 `WebViewHost.Children`，`await _webView.EnsureCoreWebView2Async(_environment)`。挂 `_webView.CoreWebView2.NavigationCompleted` 事件。
  - 地址处理：比较 `uri.AbsoluteUri` 与 `_loadedUrl`：
    - 不同（含首次加载）：`ErrorText.Visibility = Collapsed`、`_webView.Visibility = Visible`、`StatusText.Text = "加载中…"`，调用 `_webView.CoreWebView2.Navigate(uri.AbsoluteUri)`，记录 `_loadedUrl = uri.AbsoluteUri`，清 `_dirty = false`。
    - 相同且 `_dirty`：折叠 `ErrorText`、显示 `_webView`，`_webView.CoreWebView2.Reload()`，`StatusText.Text = "加载中…"`，清 `_dirty = false`。
    - 相同且不脏：什么都不做。
- `NavigationCompleted` 处理：
  - `e.IsSuccess` 为 true：`ErrorText.Visibility = Collapsed`、`_webView.Visibility = Visible`、`StatusText.Text = "已加载"`。
  - 否则：`_webView.Visibility = Collapsed`、`ErrorText.Text = $"页面加载失败：{e.WebErrorStatus}"`、`ErrorText.Visibility = Visible`、`StatusText.Text = "加载失败"`。
- `RefreshButton_Click`：如果 `_webView?.CoreWebView2` 已就绪且 `_loadedUrl` 非空，则折叠 `ErrorText`、显示 `_webView`、`CoreWebView2.Navigate(_loadedUrl)`、`StatusText.Text = "加载中…"`、清 `_dirty = false`；否则 `_ = OnActivatedAsync()`。
- `MarkDirty()`：`_dirty = true`；若 `IsVisible && _webView?.CoreWebView2 is not null && _loadedUrl is not null`，立即折叠 `ErrorText`、显示 `_webView`、`CoreWebView2.Reload()`、`StatusText.Text = "加载中…"`、清 `_dirty = false`。
- 所有 `CoreWebView2` 访问前确认已初始化；不向页面注入任何 token 或脚本。

- [ ] **Step 4: 接入 `MainWindow`**

- `MainWindow.xaml`：
  - 顶栏导航在 `CompletedNav` 和 `SettingsNav` 之间加 `<RadioButton x:Name="TududiNav" Content="tududi" GroupName="MainNav" Tag="tududi" Style="{StaticResource NavTabStyle}" Checked="Nav_Checked"/>`。
  - 内容 Grid 里加 `<views:TududiView x:Name="TududiView" Visibility="Collapsed"/>`。
- `MainWindow.xaml.cs`：
  - 构造函数中在 `IdeasView.Initialize(...)`、`CompletedView.Initialize(...)` 后加 `TududiView.Initialize(_configStore);`。
  - `ShowView(string key)`：补上 `TududiView.Visibility = key == "tududi" ? Visibility.Visible : Visibility.Collapsed;`；当 `key == "tududi"` 时调用 `_ = TududiView.OnActivatedAsync();`。其他页签显示时确保 `TududiView` 被折叠。
  - 加 `internal void MarkTududiDirty() => TududiView.MarkDirty();`。
  - 既有启动逻辑（token 为空落设置页，否则落想法页）不变。

- [ ] **Step 5: 构建验证**

Run: `dotnet build Sync/LogseqSync.Gui/LogseqSync.Gui.csproj`
Expected: 构建成功，无错误（`Build succeeded` / `0 个错误`）。
Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj`
Expected: 全部测试通过。

- [ ] **Step 6: 手工核对（桌面可运行且 tududi 可访问时）**

启动 `Sync/LogseqSync.Gui/bin/.../LogseqSync.exe`，逐条核对 Review Focus 1–4、6：首次点 tududi 页签加载配置地址；重启后登录态保留；配置地址非法/服务器不可达时页签有可读错误且其他页签可用、点刷新能重试；快速来回切页签不崩、WebView2 不遮挡其他页签；设置里改地址后下次进入导航到新地址。跳过时在提交说明或交付消息中注明。

- [ ] **Step 7: 提交**

```bash
git add Sync/LogseqSync.Gui/LogseqSync.Gui.csproj Sync/LogseqSync.Gui/Views/TududiView.xaml Sync/LogseqSync.Gui/Views/TududiView.xaml.cs Sync/LogseqSync.Gui/MainWindow.xaml Sync/LogseqSync.Gui/MainWindow.xaml.cs
git commit -m "Add embedded tududi tab with WebView2 to sync GUI

Co-Authored-By: Claude Code <noreply@anthropic.com>"
```

---

### Task 2: 写操作成功后自动刷新 tududi 页签

**Files:**
- Modify: `Sync/LogseqSync.Gui/Views/IdeasView.xaml.cs`
- Modify: `Sync/LogseqSync.Gui/Views/CompletedView.xaml.cs`
- Modify: `Sync/LogseqSync.Gui/MainWindow.xaml.cs`

**Interfaces:**
- Consumes: `TududiView.MarkDirty()`、`MainWindow.MarkTududiDirty()`（Task 1）。
- Produces:
  - `IdeasView.Initialize(Func<LogseqSyncService> serviceFactory, Action onWroteToTududi)` — `onWroteToTududi` 为 null 抛 `ArgumentNullException`。
  - `CompletedView.Initialize(Func<LogseqSyncService> serviceFactory, Action onWroteToTududi)` — 同上。
  - `MainWindow` 构造时把 `MarkTududiDirty` 传给这两个 `Initialize`。

- [ ] **Step 1: `IdeasView` 增加成功回调**

`Initialize` 签名改为 `public void Initialize(Func<LogseqSyncService> serviceFactory, Action onWroteToTududi)`，字段 `private Action? _onWroteToTududi;`，赋值前判 null。只在三处写操作成功路径调用 `_onWroteToTududi?.Invoke()`：

- `CreateTaskButton_Click`：`PromoteAsync` 返回且 `RemoveIdea(row)`、`StatusText.Text = ...` 之后。
- `AddCommentButton_Click`：`CommentAsync` 返回且 `RemoveIdea(row)`、`StatusText.Text = ...` 之后。
- `CreateNoteButton_Click`：`CreateNoteAsync` 返回且 `RemoveIdea(row)`、`StatusText.Text = ...` 之后。

`catch` 分支（包括 Core 抛出的部分失败 `SyncException`）不得调用。

- [ ] **Step 2: `CompletedView` 增加成功回调**

`Initialize` 签名改为 `public void Initialize(Func<LogseqSyncService> serviceFactory, Action onWroteToTududi)`，同样保存并判 null。在 `WriteBackButton_Click` 中 `await svc.WriteBackAsync(item.TaskUid, summary)` 成功返回、列表更新和 `StatusText.Text = ...` 之后调用 `_onWroteToTududi?.Invoke()`；`catch` 分支不调用。

- [ ] **Step 3: `MainWindow` 传入回调**

构造函数里改为 `IdeasView.Initialize(CreateService, MarkTududiDirty);` 和 `CompletedView.Initialize(CreateService, MarkTududiDirty);`。确认仓库内没有其他 `IdeasView.Initialize` / `CompletedView.Initialize` 调用点（只有 `MainWindow`）。

- [ ] **Step 4: 构建与回归验证**

Run: `dotnet build Sync/LogseqSync.Gui/LogseqSync.Gui.csproj`
Expected: 构建成功，无错误。
Run: `dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj`
Expected: 全部测试通过。

- [ ] **Step 5: 手工核对（桌面可运行且 Logseq、tududi 都在运行时）**

逐条核对 Review Focus 5：在“整理想法”里 promote / comment / note 成功后切到 tududi 页签，页面显示最新数据；在“写回总结”里写回成功后同样生效；制造一次失败操作（如不选想法或输入非法内容）确认不触发刷新；在 tududi 页签保留某个浏览位置，再切到别的页签做一次成功写操作并切回，确认仍在原位置且内容已刷新；请求进行中切到 tududi 页签，操作完成后页面立即刷新。跳过时注明。

- [ ] **Step 6: 提交**

```bash
git add Sync/LogseqSync.Gui/Views/IdeasView.xaml.cs Sync/LogseqSync.Gui/Views/CompletedView.xaml.cs Sync/LogseqSync.Gui/MainWindow.xaml.cs
git commit -m "Refresh embedded tududi tab after successful sync writes

Co-Authored-By: Claude Code <noreply@anthropic.com>"
```
