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
