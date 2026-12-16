---
name: logseq-tududi-sync
description: 整理 Logseq journal 里的想法到 tududi（新建任务、给已有任务加评论或新建笔记），或把已完成的 tududi 任务总结写回 Logseq 原想法块。当用户要求同步/整理 Logseq ideas 与 tududi 任务，或回写完成总结时使用。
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
   - **新建任务**：标题、项目、截止日期、优先级（`low|medium|high`）、备注；
   - **加到已有任务的评论**：先用 tududi MCP 搜索/查看任务来确认目标 `taskUid`；
   - **新建笔记**：标题、内容、归属项目；
   - **跳过**。
3. 等用户确认后再逐条执行：

   ```
   logseq-sync.exe promote <blockUuid> [--title TEXT] [--project NAME] [--due yyyy-MM-dd] [--priority low|medium|high] [--note TEXT]
   logseq-sync.exe comment <blockUuid> --task <taskUid> [--text-file <path>]
   logseq-sync.exe note <blockUuid> [--title ...] [--content-file <path>] [--project ...]
   ```

   多行正文或用户编辑后的正文先写入 UTF-8 临时文件，再用 `--text-file` / `--content-file` 传入。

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

- 所有创建任务/评论/笔记、写回总结的写入必须走 `logseq-sync` CLI。
- 不得用 tududi MCP 直接创建任务/评论/笔记，不得用 Logseq MCP 直接写总结块或属性；否则 Logseq 标记属性和来源链接会缺失。只读搜索/读取可以用 MCP。
- 批量操作前逐项确认。
- 命令失败时如实向用户报告 stderr 和退出码，不要假装成功。
- 不删除任何 Logseq 块或 tududi 对象。
- 每个想法只能流转一次；已处理块已有 `tududi-task`/`tududi-comment`/`tududi-note` 属性，CLI 会拒绝且不会创建任何 tududi 对象。回写同理，已回写的任务/块会被拒绝。
