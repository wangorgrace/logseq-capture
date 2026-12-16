# Logseq × tududi 同步设计

日期：2026-12-16

## 意图与为什么

- Logseq 是知识记录和想法入口：现有 Logseq Capture 插件/托盘程序把随手想法记进当天 journal。
- tududi 是项目管理和任务执行地：已部署在本机 `http://localhost:3002`，提供带个人 API token 的 REST API，AI 侧也有它的 MCP。
- 想形成的闭环：
  1. **捕捉**：用现有工具把想法写进 Logseq 当天 journal。
  2. **整理**：隔一段时间过一遍近期 ideas，挑出能行动的，流转到 tududi：可以新建任务、作为评论加到已有任务下，或沉淀为 tududi 笔记；原想法块留下去向标记。
  3. **执行**：任务只在 tududi 里推进（状态、笔记、评论都在 tududi）。由想法创建的任务在 Logseq 原块上保留关联标记。
  4. **回流**：任务完成后，由用户或 AI 写总结，写回 Logseq 原想法块下面，沉淀为知识。
- 同步不是两边全量镜像，而是围绕任务生命周期、由人和 AI 显式触发的流转。执行期间以 tududi 为主：Logseq 不反向改任务状态，tududi 也不改回想法原文。
- 两种操作方式都要：
  - 在 AI 会话里完成同步操作（AI 借助已有 Logseq/tududi MCP 阅读和判断，借助本文定义的命令行完成写入）。
  - 一个独立的 GUI 程序，手动完成同样的操作。

## 已选方案

在三个方案中选了**方案一：一个共享 C# 核心，两个入口**。

- **方案一（选中）**：在现有 .NET 仓库里新建同步核心库，负责所有确定性操作（读 Logseq 块、建 tududi 任务/评论/笔记、回写链接标记、查询已完成待回写任务、写总结、防重复）。上面套两个入口：CLI 给 AI 调用；WinForms 独立 GUI 程序给人用。
- 方案二（未选）：AI 直接走现成 MCP，GUI 另写轻量脚本。启动最快，但两套实现、两套约定容易分叉（比如 AI 写的标记 GUI 不认）。
- 方案三（未选）：本地 Web 服务做中枢，网页做 GUI、HTTP 给 AI。界面好写，但多一个常驻服务和端口，对单人本地工具偏重。
- 另外考虑过后台自动轮询双向同步：与“隔段时间手动整理、tududi 为主”的流程不匹配，冲突处理复杂，不做。

## 目标

1. **整理想法**：列出近期 Logseq journal 里尚未处理的想法块；用户（GUI）或 AI 在确认后把选中的想法流转到 tududi，目的地有三种：**创建新任务**、**作为评论加到已有任务下**、**创建为笔记**。Logseq 原块留下对应标记，避免重复流转。
2. **查看待回写任务并写回总结**：找出已关联、在 tududi 中状态为 `completed`、但尚未回写总结的任务；把用户或 AI 写的总结写到 Logseq 原想法块下面。
3. **AI 可用**：CLI 子命令覆盖上述操作，输出 JSON；仓库内提供给 AI 的工作流说明，规定 AI 必须通过 CLI 做所有写入，不能用 MCP 直接改任务/块，否则不会留下 Logseq 标记和来源链接。
4. **人可手动操作**：独立 GUI 提供两个列表页（整理 ideas、待回写总结）和连接设置。
5. **安全幂等**：同一想法块不能重复流转（不管目的地是任务、评论还是笔记）；同一任务的总结不能重复写入（含 GUI/CLI 并发操作和部分失败后的重试）；不删除任何 Logseq 块或 tududi 任务/评论/笔记；连接失败或步骤失败时明确报错，不静默继续。

## 非目标与反目标

- 不做双向镜像：不把 Logseq 对想法块的后续编辑同步回 tududi，不把 tududi 任务标题/状态同步回 Logseq（除本文定义的链接标记和总结）。
- 不把 tududi 里非 Logseq 来源的任务导入 Logseq。
- 不修改或删除想法块的原文；总结只作为它的子块追加。
- 不删除 tududi 任务，不删除 Logseq 块。
- GUI 不内置大模型调用、不自动生成总结；总结由用户填写/粘贴，或由 AI 在会话里写好再通过 GUI 粘贴或 CLI 写入。
- 不做后台常驻轮询/自动同步；所有操作由人/AI 显式触发。
- 不直接读写 tududi 数据库，不直接解析 Logseq 磁盘文件；全部通过两边 HTTP API。
- 只支持单用户、单本机配置、单个 Logseq graph；不支持多用户/远程共享/手机端。
- v1 不做标签、子任务、循环任务；任务创建只映射标题、备注、可选项目、可选截止日期、可选优先级。需要更多属性时到 tududi 里手动加。
- 评论只支持“新建一条顶层评论到已有任务”，不做回复线程、编辑或删除评论，也不把评论同步回 Logseq（除原想法块的来源标记外）。
- 笔记只支持新建：标题、内容（Markdown）、可选归属项目；不支持标签、颜色，也不支持把笔记挂到某个任务下（tududi 的笔记模型就是这样，想挂在任务上请用评论）。
- 不把想法建为子任务，不改写 tududi 已有任务/评论/笔记。

## 环境与约束

- 现有仓库是 C# .NET 10 Windows 项目（`LogseqCapture.csproj`，WinForms，`net10.0-windows`）；PowerToys 插件单独构建。新代码用同样的 C#/.NET 10 和 WinForms。
- tududi：本机 HTTP 服务，地址可配置（默认 `http://localhost:3002`），API 在 `/api` 下，使用个人 API token 的 `Authorization: Bearer <token>`。任务字段包括 `name`、`note`（Markdown）、`status`（`pending`/`completed`/`archived`）、`priority`（`low`/`medium`/`high`）、`due_date`、`project_id`、`tags`；创建任务 `POST /api/task`，列表 `GET /api/tasks`，单个 `GET /api/task/{id}`（接受 id 或 uid），项目列表 `GET /api/projects`。任务有稳定 `uid` 和整数 `id`。
- 评论挂在任务上：正文 `body` 必填，按任务 id/uid 关联（官方 MCP 有 `add_task_comment` / `list_task_comments`；回复线程用 `parent_comment_uid`，本设计只用顶层评论）。
- 笔记是独立的项目级对象：字段 `title`（必填）、`content`（Markdown）、可选 `project_uid`；不能挂到某个任务下。可以不属于任何项目，也可以隶属于一个项目（官方 MCP 有 `create_note` / `list_notes` / `get_note`）。
- Logseq：桌面 file graph，已启用 HTTP API server（`LOGSEQ_API_URL` 当前为 `http://127.0.0.1:12315`，带 token）。Logseq 必须正在运行；API 可读写块、属性、journal 页面。现有 Capture 插件直接写 journal 文件产生的顶层 bullet 就是这里要整理的“想法”。
- 单用户本机 Windows。token 只存在当前用户目录的配置文件里，不写进代码、不打印到输出/日志。

## 架构与组件

- `LogseqSync.Core`（类库）：配置读写、tududi REST 客户端、Logseq HTTP API 客户端、核心操作（列 ideas、建任务、加评论、建笔记、列待回写、写回总结）。GUI 和 CLI 都只调用它，业务规则只在这里实现。
- `logseq-sync`（控制台 exe）：AI 通过 Bash 调用。每个子命令成功时向 stdout 输出 JSON，失败时向 stderr 输出可读错误并以非零状态退出。不提供交互式提示。
- `LogseqSync.exe`（WinForms 独立 GUI）：直接调用 Core。不放进现有托盘程序，也不修改现有 Capture 程序。
- 构建者决定具体项目目录/解决方案布局和打包细节；三个项目需要能用 `dotnet build` 一次构建。

### 配置与状态

- 唯一的本地配置文件是 `%APPDATA%\LogseqSync\config.json`，字段：`tududiUrl`（默认 `http://localhost:3002`）、`tududiApiToken`、`logseqApiUrl`（默认 `http://127.0.0.1:12315`）、`logseqApiToken`。缺失或 token 为空时操作报明确错误。GUI 的设置区域编辑保存；CLI 读同一份文件。不需要本地映射/状态文件。
- **所有持久状态都在 Logseq 块属性里**：想法块上三种目的地属性（`tududi-task:: <taskUid>` 表示已建任务、`tududi-comment:: <taskUid>` 表示已作为评论加到该任务、`tududi-note:: <noteUid>` 表示已建笔记）既是“已处理”标记也是来源映射；`tududi-summary:: YYYY-MM-DD` 是“已回写过总结”的标记。tududi 任务备注第一行的来源链接（含 `block-id=<blockUuid>`）同时作为反向索引：待回写任务从 tududi 任务列表里带来源链接的任务出发，用其中 block-id 读取 Logseq 原块并校验块上的 `tududi-task` 属性。因此不需要内部状态文件，用户也能在 Logseq 里直接看到和补写块属性。
- **进程间串行化**：`promote`、`comment`、`note` 和 `write-back` 这类写操作通过一个机器范围的互斥（named mutex，或等价的跨进程锁）串行执行，拿到锁之后再读取/检查标记，避免 GUI 和 CLI 同时操作导致重复流转或重复写总结。锁被占用时可以短暂等待后报“另一个同步操作正在进行”；只读操作不拿锁。

### 数据规则与标记约定

- **想法候选块**：指定日期范围内 journal 页面上的**顶层块**，且没有 `tududi-task`、`tududi-comment`、`tududi-note` 中任何一个属性。用 Logseq API 取 journal 页面和其顶层子块，不解析 markdown 文件；空文本块忽略。只取顶层是为了排除后来写回的总结子块和用户手写的嵌套笔记。
- **一个想法只流转一次**：三种目的地（建任务、加评论、建笔记）选其一。创建成功后，在原想法块上写入对应属性；已有任一目的地属性的块不再出现在候选列表，所有创建命令对它都拒绝并返回已存在标记/目标信息。
- **任务（`tududi-task`）**：
  - 创建成功后设置属性 `tududi-task:: <taskUid>`。
  - `name` = 用户在 GUI 编辑后的标题，或 CLI `--title`；未提供时默认取想法块文本（Trim，换行折叠为空格）。
  - `note` 第一行是来源链接，便于在 tududi 里回到 Logseq，也让 AI 知道上下文，同时供同步用其中的 `block-id` 找回原块：包含 journal 日期和 `logseq://graph/<URL 编码的 graph 名>?block-id=<blockUuid>` 的 Markdown 链接（graph 名从 Logseq API 取）。有用户备注时，空一行后追加备注。
  - `project_id`、`due_date`、`priority` 仅在用户/AI 提供时传；项目按名称在 `/api/projects` 中解析，找不到则报错不创建。日期 `YYYY-MM-DD`。
  - 只有任务参与后面的“完成后回写总结”流程。
- **评论（`tududi-comment`）**：
  - 目标是一个已存在的 tududi 任务（id 或 uid）；任务不存在则报错不创建。
  - 在原任务下新建一条顶层评论，正文 `body` = 用户/AI 编辑后的文本，或默认取想法块文本。评论不注入来源行。
  - 成功后设置属性 `tududi-comment:: <目标 taskUid>`。此流程不复用“回写总结”。
- **笔记（`tududi-note`）**：
  - 新建一个独立 tududi 笔记：`title` 必填（GUI 预填想法块文本供编辑，CLI `--title`，未提供时默认想法块文本）；`content` 默认取想法块文本，可编辑/覆盖；可选归属项目（按名称解析，规则同任务）。笔记不注入来源行。
  - 成功后设置属性 `tududi-note:: <noteUid>`。笔记不能隶属于任务（tududi 模型限制，不需要尝试），此流程也不参与“回写总结”。
- **待回写任务判定**：先取 tududi 任务列表，从中找备注来源链接里带 `block-id=<blockUuid>` 的任务（普通手动创建、没有来源链接的任务直接忽略）；对其中状态为 `completed` 的任务，读取该 Logseq 块，校验块上 `tududi-task` 属性值等于该任务 uid，且该块没有 `tududi-summary` 属性和总结标题子块，才列入待回写。`archived` 不当作完成；`pending` 不列出。若来源链接里的块在 Logseq 中不存在、或块上 `tududi-task` 属性缺失/不一致：不崩溃，跳过该条并报告（GUI 显示提示，CLI 在结果里注明跳过原因）。任务备注被手动删掉来源链接时，该任务不会被当作 Logseq 来源任务处理。
- **总结写入**：作为原想法块的嵌套子块追加，不改原块文本；第一行是固定格式的标题子块 `完成总结（YYYY-MM-DD）`，多段正文按 Markdown 放在其下，保证长总结在 Logseq 里可读。空总结（Trim 后为空）拒绝写入。写入成功后设置原块属性 `tududi-summary:: <当天日期>`。这个固定格式的标题子块同时是二级幂等标记：写回前除了看 `tududi-summary` 属性，也要检查原块下是否已有这种总结标题子块；已有就不插入。
- **失败与重试**：
  - 建任务/评论/笔记时如果 tududi 已创建成功但写对应的 Logseq 属性失败：命令明确报告“已创建”的对象（uid/id、标题、目标任务等）和失败原因，不自动重试。恢复方式：用户/修复者在 Logseq 原想法块上手动添加对应属性（`tududi-task:: <taskUid>`、`tududi-comment:: <taskUid>` 或 `tududi-note:: <noteUid>`），或删除 tududi 里刚创建的那个对象；不需要改任何内部文件。
  - 写回时若总结子块写入成功但设置 `tududi-summary` 失败：命令明确报告，不自动重试。之后再次尝试 `write-back` 会因发现原块下已有总结标题子块而拒绝重复写入，并提示用户确认内容后手动补上 `tududi-summary:: <日期>` 属性（或若内容不完整，先手动删掉该总结子块）。
  - 判断“已回写”时，`tududi-summary` 属性存在或总结标题子块存在，任一成立即视为已写入。

### CLI 契约（供 AI 使用）

所有子命令从同一配置文件读连接信息；成功后 stdout 为单个 JSON 对象。

- `logseq-sync list-ideas [--since YYYY-MM-DD] [--until YYYY-MM-DD]`
  - 默认范围：最近 14 天（含今天），`--until` 默认今天。
  - 输出：`{"ideas":[{"blockUuid":"...","journalDate":"YYYY-MM-DD","text":"..."}]}`。
- `logseq-sync promote <blockUuid> [--title TEXT] [--project NAME] [--due YYYY-MM-DD] [--priority low|medium|high] [--note TEXT]`
  - 输出：`{"task":{"uid":"...","id":123,"name":"..."},"blockUuid":"..."}`。
- `logseq-sync comment <blockUuid> --task <taskUid|id> [--text-file <path>]`
  - 给已有任务加一条顶层评论；未给 `--text-file` 时正文默认取想法块文本，给了则用 UTF-8 文件内容（Trim 后为空报错）。任务不存在或该块已有任一目的地属性则报错。
  - 输出：`{"comment":{"uid":"...","taskUid":"..."},"blockUuid":"..."}`（评论对象按 tududi API 实际返回字段，至少含标识）。
- `logseq-sync note <blockUuid> [--title TEXT] [--content-file <path>] [--project NAME]`
  - 新建笔记；未给 `--title` 默认想法块文本；未给 `--content-file` 时正文默认取想法块文本，给了则用 UTF-8 文件内容。项目按名称解析，找不到报错不创建。
  - 输出：`{"note":{"uid":"...","title":"..."},"blockUuid":"..."}`。
- `logseq-sync list-completed`
  - 输出：`{"tasks":[{"taskUid":"...","taskId":123,"name":"...","journalDate":"YYYY-MM-DD","blockUuid":"...","note":"...","project":"..."}]}`，其中 `note` 是 tududi 任务的备注（含来源行），`project` 可为空。跳过信息放在单独的 `skipped` 数组。
- `logseq-sync write-back <taskUid> --summary-file <path>`
  - 从 UTF-8 文件读取总结文本（避免 shell 引号和多行转义问题）；未关联、非 `completed`、已回写过、空总结、文件不存在都报错退出。
  - 输出：`{"ok":true,"taskUid":"...","blockUuid":"..."}`。

CLI 只做确定性操作，不调用任何 LLM，不自己挑选或撰写内容。所有创建命令（`promote`、`comment`、`note`）在块已有任一目的地属性时拒绝，不重新创建。

### GUI 行为

独立 WinForms 窗口，标题如“Logseq × tududi 同步”，包含两个主要视图和连接设置（可放设置页/对话框）：

1. **整理想法**
   - 日期范围选择，默认最近 14 天；加载候选想法块（显示 journal 日期和块文本）。
   - 从列表选中一条后，在右侧选择目的地（新建任务 / 加到已有任务的评论 / 新建笔记），表单随目的地切换：
     - 新建任务：标题（预填块文本，必填）、项目（下拉自 tududi 项目列表，默认“无项目”）、截止日期（可选）、优先级（可选 low/medium/high，默认不设）、备注（可选多行）；按钮“创建任务”。
     - 加到已有任务的评论：任务选择器（从 tududi 任务列表搜索/选择，排除 archived；显示任务名和项目）、评论内容（预填块文本，可多行编辑，必填）；按钮“添加评论”。
     - 新建笔记：标题（预填块文本，必填）、内容（预填块文本，可多行编辑，Markdown）、归属项目（下拉，默认“无项目”）；按钮“创建笔记”。
   - 成功后从列表移除该想法并显示成功信息（对象类型和名称）；失败弹出错误原因，保留输入。
   - 提供刷新按钮或切换范围时重新加载。
2. **写回总结**
   - 加载 `list-completed` 得到的任务（显示任务名、来源 journal 日期），可刷新。
   - 选中一个任务后展示其 tududi 备注内容（只读，供回忆记录），下面一个多行总结输入框和“写回 Logseq”按钮。成功后从列表移除并提示；失败提示原因并保留总结文本。
   - 用户也可以把 AI 在对话里写好的总结粘贴到这里再写回。
3. **连接设置**
   - 四个配置字段（tududi 地址/token、Logseq API 地址/token）可编辑保存。操作时如配置缺失或连接失败给出明确错误。

使用同一核心逻辑意味着 GUI 与 CLI 在标记格式、默认行为、错误处理和幂等检查上完全一致。

### 给 AI 的工作流说明

在仓库里提供一份 AI 可发现的操作说明（例如项目 skill：`.claude/skills/logseq-tududi-sync/SKILL.md`，或在已有约定位置），内容包括：

- 整理想法：用 `logseq-sync list-ideas` 拿候选，或按用户指定的时间范围讨论；向用户呈现候选和每个想法建议的去向：新建任务（项目/截止日期/优先级）、加到某个已有任务的评论、或新建笔记（标题/内容/归属项目）。需要定位已有任务时可通过 tududi MCP 搜索/查看任务来和用户确认目标。用户确认后，按目的地逐条调用 `promote`、`comment` 或 `note`。不得通过 tududi MCP 直接建任务、加评论或建笔记，否则不会留下 Logseq 标记和来源链接。
- 写回总结：用 `logseq-sync list-completed` 找待回写任务；可通过 tududi MCP 读任务详情/评论/记录来起草总结；把草稿给用户确认后写入临时 UTF-8 文件，调用 `logseq-sync write-back <taskUid> --summary-file <path>`。不得通过 Logseq MCP 直接写回总结块，否则完成标记会缺失。
- 说明 CLI 可执行文件的路径、需要本机 tududi 和 Logseq 都在运行、失败时看 stderr 和退出码。

## 留给构建者的细节

- Logseq HTTP API 的具体调用方式（取当前 graph 名、按日期取 journal 顶层块、读写块属性、按 UUID 读取块、插入嵌套子块、处理多段 Markdown），以及和现有 `mcp-logseq` 使用方式的核对。
- tududi REST 请求/响应的具体解析（包括任务的评论创建与列表、笔记创建与列表的 REST 端点和返回字段，按本地 `/api-docs` 或仓库 swagger 核对）、项目名解析大小写规则、认证失败/网络超时的错误文案。
- 跨进程互斥的具体实现与等待时长。
- GUI 布局与控件细节、加载时是否异步避免卡界面。
- CLI 参数解析、stdout/stderr 格式的细节。
- 测试策略：核心操作和幂等规则用可替换的假 HTTP 层测试；真实 Logseq/tududi 的端到端验证方式。
