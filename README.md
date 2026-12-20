# Logseq Capture

Two ways to capture a thought into Logseq, sharing one config (`%APPDATA%\LogseqCapture\config.json`, `GraphDir`).
Both append `- thought` blocks to `<graph>\journals\YYYY_MM_DD.md` and copy screenshots into `<graph>\assets\`.

## 1. Standalone tray app (text + image, global hotkey)

1. Run `bin\Release\net10.0-windows\LogseqCapture.exe` (needs the .NET 10 runtime).
   To start it with Windows, put a shortcut to that exe in `shell:startup`.
2. Press **Ctrl+Alt+Space** (or double-click the tray icon).
3. Type your thought. Optionally **Ctrl+V** to attach a screenshot, or click **Attach image...**.
4. **Enter** saves to today's journal; **Esc** cancels.

The first save asks for your Logseq graph folder if no config exists (change it later from the tray menu).

Build / test:

```
dotnet build -c Release
bin\Release\net10.0-windows\LogseqCapture.exe --self-test
```

## 2. PowerToys Run plugin (keyword `cap`)

Installed at `%LOCALAPPDATA%\Microsoft\PowerToys\PowerToys Run\Plugins\LogseqCapture`.

- Press **Alt+Space**, type `cap buy milk`, press **Enter** → saved to today's journal.
- If the clipboard has a screenshot, the result reads "Today's journal + clipboard screenshot" — Enter saves both the thought and the image.
- Type just `cap` with a screenshot on the clipboard to save the screenshot alone.
- Requires the standalone app's `config.json` (or create it by hand: `{"GraphDir":"D:\\path\\to\\your\\graph"}`).

Rebuild after editing `PowerToysRunPlugin\Main.cs`:

```
PowerToysRunPlugin\build.cmd
```

Then copy `PowerToysRunPlugin\out\*` into
`%LOCALAPPDATA%\Microsoft\PowerToys\PowerToys Run\Plugins\LogseqCapture\`,
stop `PowerToys.PowerLauncher.exe` and start it again (or restart PowerToys).

Notes: built against the .NET 9 assemblies and `Wox.Plugin.dll` of PowerToys 0.97 (`D:\Program Files\PowerToys` by default; pass a folder to `build.cmd` otherwise). `plugin.json`'s `ID` must match `Main.PluginID`.

## Logseq × tududi 同步

需要本机 Logseq（开启 HTTP API server）和 tududi 都在运行。

构建 / 测试：

```
dotnet build -c Release Sync/LogseqSync.sln
dotnet test Sync/LogseqSync.Tests/LogseqSync.Tests.csproj -c Release
```

GUI：运行 `Sync/LogseqSync.Gui/bin/Release/net10.0-windows/LogseqSync.exe`，在“设置”填 tududi 地址/token 和 Logseq HTTP API 地址/token（与 CLAUDE/Claude 里已有的 Logseq token 相同即可）。配置保存在 `%APPDATA%\LogseqSync\config.json`。

CLI：`Sync/LogseqSync.Cli/bin/Release/net10.0/logseq-sync.exe`

```
logseq-sync.exe list-ideas [--since yyyy-MM-dd] [--until yyyy-MM-dd]
logseq-sync.exe promote [<blockUuid>] [--title TEXT] [--project NAME] [--due yyyy-MM-dd] [--priority low|medium|high] [--note TEXT | --note-file PATH] [--parent-task TASK]
logseq-sync.exe comment [<blockUuid>] --task <taskUid> [--text-file PATH]
logseq-sync.exe note [<blockUuid>] [--title TEXT] [--content-file PATH] [--project NAME]
logseq-sync.exe park [<blockUuid>] [--text-file PATH] [--source SRC]
logseq-sync.exe list-parked
logseq-sync.exe unpark <id>
logseq-sync.exe list-completed
logseq-sync.exe write-back <taskUid> --summary-file PATH
```

`promote`/`comment`/`note`/`park` 的 `blockUuid` 可省略，用于无 Logseq 来源的通用创建/停放（此时 `promote` 需提供 `--title`，`comment` 需提供 `--text-file`，`note` 需提供标题与正文，`park` 需提供 `--text-file`）。`--parent-task TASK` 把新任务创建为指定父任务的子任务（父任务不存在、已完成或已归档时报错且不创建任务）。`--note-file PATH` 从 UTF-8 文件读取多行备注。

待考虑：`park` 把想法写入待考虑存储（Logseq 来源同时写 `tududi-parked` 属性，并从 `list-ideas` 隐藏）；`list-parked` 列出全部待考虑条目；`unpark <id>` 移除指定条目（Logseq 来源同时移除 `tududi-parked` 属性）。待考虑存储位于 `%APPDATA%\LogseqSync\parked-ideas.jsonl`。待考虑块可再次流转（`promote`/`comment`/`note`），但已有 `tududi-task`/`tududi-comment`/`tududi-note` 的已处理块仍会被拒绝。

Claude Code 的项目 skill 位于 `.claude/skills/logseq-tududi-sync/SKILL.md`。

同步状态保存在 Logseq 块属性（`tududi-task`/`tududi-comment`/`tududi-note`/`tududi-summary`/`tududi-parked`）和 tududi 任务备注的来源链接里。
