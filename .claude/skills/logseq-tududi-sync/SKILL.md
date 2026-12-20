---
name: logseq-tududi-sync
description: 整理 Logseq journal 里的想法到 tududi（新建任务/子任务、给已有任务加评论或新建笔记、放入/取出待考虑），或把已完成的 tududi 任务总结写回 Logseq 原想法块。当用户要求同步/整理 Logseq ideas 与 tududi 任务、创建子任务、处理待考虑，或回写完成总结时使用。
---

# Logseq × tududi 同步

## 前置条件

- 本机 tududi（配置里的地址，默认 `http://localhost:3002`）和 Logseq（开启 HTTP API server，默认 `http://127.0.0.1:12315`）都在运行。
- 配置位于 `%APPDATA%\LogseqSync\config.json`，字段：`tududiUrl`、`tududiApiToken`、`logseqApiUrl`、`logseqApiToken`。token 不要写进命令输出或回复。
- CLI 位于 `Sync/LogseqSync.Cli/bin/Release/net10.0/logseq-sync.exe`；不存在时先运行 `dotnet build -c Release Sync/LogseqSync.sln`。
- 所有命令成功时 stdout 只输出一个 JSON 对象；失败时 stderr 输出可读错误并返回非零退出码。失败要检查退出码和 stderr，不要只解析 stdout。

## 整理想法

1. 用 `list-ideas`（默认今天往前共 14 天）或用户指定范围拿候选：

   ```
   logseq-sync.exe list-ideas
   logseq-sync.exe list-ideas --since 2026-12-01 --until 2026-12-16
   ```

2. 向用户列出候选（`blockUuid`、journal 日期、原文），并为每个想法给出建议去向：
   - **新建任务**：标题、项目、截止日期、优先级（`low|medium|high`）、备注、父任务（可选）；
   - **新建子任务**：先用 tududi MCP 搜索/查看任务来确认未完成的父任务 `taskUid`；
   - **加到已有任务的评论**：先用 tududi MCP 搜索/查看任务来确认目标 `taskUid`；
   - **新建笔记**：标题、内容、归属项目；
   - **放入待考虑**：稍后再考虑的想法（`park`）；
   - **跳过**。
3. 等用户确认后再逐条执行：

   ```
   logseq-sync.exe promote [<blockUuid>] [--title TEXT] [--project NAME] [--due yyyy-MM-dd] [--priority low|medium|high] [--note TEXT | --note-file <path>] [--parent-task TASK]
   logseq-sync.exe comment [<blockUuid>] --task <taskUid> [--text-file <path>]
   logseq-sync.exe note [<blockUuid>] [--title ...] [--content-file <path>] [--project ...]
   logseq-sync.exe park [<blockUuid>] [--text-file <path>] [--source SRC]
   logseq-sync.exe list-parked
   logseq-sync.exe unpark <id>
   ```

   多行正文或用户编辑后的正文先写入 UTF-8 临时文件，再用 `--note-file` / `--text-file` / `--content-file` 传入。

   - `--parent-task TASK` 把新任务创建为指定父任务的子任务；父任务不存在、已完成或已归档时 CLI 会报错且不创建任何 tududi 任务。
   - 无 `blockUuid` 的通用创建：`promote` 不带 `blockUuid` 时必须给 `--title`（可配 `--note`/`--note-file` 等）；`comment` 不带 `blockUuid` 时必须给 `--task` 和 `--text-file`；`note` 不带 `blockUuid` 时必须给 `--title` 和 `--content-file`。这些操作不读写 Logseq 标记属性。

## 待考虑

`park` 把想法放入待考虑存储（`%APPDATA%\LogseqSync\parked-ideas.jsonl`）：带 `blockUuid` 时同时写 `tududi-parked` 属性，该块会从 `list-ideas` 隐藏（避免重复整理），但记录本身保存原文，之后可再次流转；重复 `park` 同一个已带 `tududi-parked` 的块会被拒绝。`--source` 可标注来源（如 `manual`/`txt`）；不带 `blockUuid` 时必须提供 `--text-file`。

待考虑条目可在用户要求时重新取出处理：

```
logseq-sync.exe list-parked
logseq-sync.exe unpark <id>
```

`unpark` 移除待考虑条目（Logseq 来源同时移除 `tududi-parked` 属性），之后该块重新出现在 `list-ideas` 中，或可直接用原 `blockUuid` 执行 `promote`/`comment`/`note`。`unpark` 未知 id 会报错。

## 写回总结

1. 用 `list-completed` 找已完成且待回写的 tududi 任务：

   ```
   logseq-sync.exe list-completed
   ```

2. 通过 tududi MCP 读取任务详情、评论和记录来起草总结。
3. 先把总结草稿给用户确认。
4. 将确认后的总结写入 UTF-8 临时文件，再执行：

   ```
   logseq-sync.exe write-back <taskUid> --summary-file <path>
   ```

## 硬规则

- 所有创建任务/评论/笔记、停放/取出待考虑、写回总结的写入必须走 `logseq-sync` CLI。
- 不得用 tududi MCP 直接创建任务/评论/笔记，不得用 Logseq MCP 直接写总结块或属性；否则 Logseq 标记属性和来源链接会缺失。只读搜索/读取可以用 MCP。
- 批量操作前逐项确认。
- 命令失败时如实向用户报告 stderr 和退出码，不要假装成功。
- 不删除任何 Logseq 块或 tududi 对象。
- 已处理块已有 `tududi-task`/`tududi-comment`/`tududi-note` 属性，CLI 会拒绝且不会创建任何 tududi 对象；回写同理，已回写的任务/块会被拒绝。待考虑块（仅带 `tududi-parked`）可再次流转，但一旦被 `promote`/`comment`/`note` 处理，仍按已处理块拒绝。
- `park` 写入 `tududi-parked` 属性并从 `list-ideas` 隐藏；不要用其他方式绕过该属性或待考虑存储。
