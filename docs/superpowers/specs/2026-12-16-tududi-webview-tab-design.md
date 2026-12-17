# 在同步 GUI 中内嵌 tududi 页签

## 意图

同步操作（新建任务、加评论、建笔记、写回总结）完成后，用户想立刻在同一窗口里看到 tududi 里的结果，不用切到浏览器或别的应用。

tududi 是自托管 Web 应用，地址来自配置 `tududiUrl`（默认 `http://localhost:3002`），可以直接用 WebView2 内嵌。
Logseq 不内嵌：桌面 file graph 没有本地 Web UI，`logseqApiUrl` 只提供 JSON-RPC API；官方网页版是 DB 版本，看不到本地图谱，而且无法修改本地图谱，内嵌意义不大。

## 方案

在 WPF 主窗口顶栏新增顶层页签“tududi”，与“整理想法 / 写回总结 / 设置”并列，页签内容是一个 WebView2，加载配置中的 `tududiUrl`。

考虑过但未采用：

- 右侧分栏常驻：窗口只有 1120×760，两边都挤；WebView2 在 WPF 里是独立原生窗口，与 WPF 控件混排容易出层级/弹层问题；改动大。
- 只加“在 tududi 中打开”外链按钮：做不到“改完就在工具里看到结果”。

## 行为

- **懒创建**：首次切到 tududi 页签时才创建 WebView2，避免没用过的用户承担初始化成本。其他页签激活时把 WebView2 所在容器设为 `Collapsed`，避免空域遮挡。
- **地址来源**：每次切到 tududi 页签时读取 `ConfigStore.Load().TududiUrl`；与当前加载地址不同则导航到新地址，否则按下面的刷新规则处理。
- **登录态持久化**：WebView2 的 user data folder 放在 `%LOCALAPPDATA%\LogseqSync\WebView2`，重启后登录状态和页面缓存保留。页面登录由 WebView2 自己管理；API token 不注入页面。
- **刷新规则**：任何同步写操作成功后，通知主窗口标记 tududi 页面为“脏”。
  - 如果 tududi 页签当前正显示，立即刷新当前页面。
  - 否则只标记为脏，等下次切到 tududi 页签时再刷新。
  - 只刷新当前页面（reload），不跳到新建对象的具体页面，保留用户上次在 tududi 里的浏览位置。
  - 页签内提供手动刷新按钮，点击后刷新当前页面并清除脏标记。
- **错误处理**：WebView2 初始化失败（如运行时缺失）或页面加载失败时，在页签内显示可读错误文字，应用其他页签仍可用，不崩溃。
- **设置同步**：在设置页修改 `tududiUrl` 后，下次进入 tududi 页签时生效。

## 改动范围

- `Sync/LogseqSync.Gui/LogseqSync.Gui.csproj`：添加 `Microsoft.Web.WebView2` 包引用。
- 新建 `Sync/LogseqSync.Gui/Views/TududiView.xaml` 和 `.xaml.cs`：WebView2 宿主、刷新按钮、错误/加载状态文字。
- `Sync/LogseqSync.Gui/MainWindow.xaml` 和 `.xaml.cs`：新增“tududi”导航页签与视图，接入懒创建、切页刷新、脏标记回调。
- `Sync/LogseqSync.Gui/Views/IdeasView.xaml.cs`、`CompletedView.xaml.cs`：在写操作成功后调用主窗口提供的成功回调（promote / comment / note / write-back）。
- 不改 `LogseqSync.Core`、`LogseqSync.Cli`、测试项目；不动 Logseq 相关逻辑。

## 非目标

- 不内嵌 Logseq，也不加 `logseq://` 深链按钮。
- 不在写操作后自动导航到新建的 tududi 任务/笔记页面。
- 不把 API token 或任何凭据注入网页。
- 不做自动化 UI 测试。

## 约束与验证

- 保持 WPF、`net10.0-windows` 和现有 Linear 主题样式；新页签与按钮沿用现有导航/按钮样式。
- Windows 11 自带 WebView2 运行时，仅加 `Microsoft.Web.WebView2` 这一个依赖。
- 验证：`dotnet build Sync/LogseqSync.Gui/LogseqSync.Gui.csproj` 通过；`dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj` 保持全绿。桌面可用时手工核对：切页签加载 tududi、登录态重启保留、写操作后自动/切页刷新、手动刷新、地址错误时显示错误且不崩溃。
