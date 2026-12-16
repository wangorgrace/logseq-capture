using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace LogseqCapture;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--self-test")) return SelfTest.Run();

        using var mutex = new Mutex(true, "LogseqCapture.SingleInstance", out bool first);
        if (!first) return 0; // shortcut: second launch just exits, no focus hand-off; upgrade if users need it
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayContext());
        return 0;
    }
}

sealed class AppConfig
{
    public string? GraphDir { get; set; }

    static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LogseqCapture");
    static readonly string ConfigPath = Path.Combine(Dir, "config.json");

    public static AppConfig Load()
    {
        try { return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigPath)) ?? new AppConfig(); }
        catch { return new AppConfig(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

static class CaptureStore
{
    public static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".gif", ".webp" };

    public static bool LooksLikeGraph(string dir) =>
        Directory.Exists(Path.Combine(dir, "logseq")) ||
        Directory.Exists(Path.Combine(dir, "journals")) ||
        Directory.Exists(Path.Combine(dir, "pages"));

    public static string SaveImageFile(string graphDir, string sourcePath)
    {
        var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (!ImageExtensions.Contains(ext))
            throw new InvalidOperationException("Unsupported image type: " + ext);
        var dest = NewAssetPath(graphDir, ext);
        File.Copy(sourcePath, dest);
        return Path.GetFileName(dest);
    }

    public static string SaveImageBitmap(string graphDir, Image image)
    {
        var dest = NewAssetPath(graphDir, ".png");
        image.Save(dest, ImageFormat.Png);
        return Path.GetFileName(dest);
    }

    static string NewAssetPath(string graphDir, string ext)
    {
        var assets = Path.Combine(graphDir, "assets");
        Directory.CreateDirectory(assets);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var name = "capture-" + stamp + ext;
        for (int i = 1; File.Exists(Path.Combine(assets, name)); i++)
            name = $"capture-{stamp}-{i}{ext}";
        return Path.Combine(assets, name);
    }

    public static void AppendEntry(string graphDir, string text, string? assetFileName)
    {
        text = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0 && assetFileName is null)
            throw new ArgumentException("Nothing to save.");

        var journals = Path.Combine(graphDir, "journals");
        Directory.CreateDirectory(journals);
        var path = Path.Combine(journals, DateTime.Now.ToString("yyyy_MM_dd") + ".md");

        var sb = new StringBuilder();
        if (File.Exists(path))
        {
            var existing = File.ReadAllText(path);
            if (existing.Length > 0 && !existing.EndsWith('\n')) sb.Append('\n');
        }

        if (text.Length > 0)
        {
            sb.Append("- ").Append(text).Append('\n');
            if (assetFileName is not null)
                sb.Append("  - ![image](../assets/").Append(assetFileName).Append(")\n");
        }
        else
        {
            sb.Append("- ![image](../assets/").Append(assetFileName).Append(")\n");
        }

        File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
    }
}

static class GraphSetup
{
    public static bool TryPick(IWin32Window owner, AppConfig cfg)
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Choose your Logseq graph folder",
            UseDescriptionForTitle = true,
            InitialDirectory = cfg.GraphDir is { Length: > 0 } d && Directory.Exists(d) ? d : "",
        };
        if (dlg.ShowDialog(owner) != DialogResult.OK) return false;
        var dir = dlg.SelectedPath;
        if (!CaptureStore.LooksLikeGraph(dir) &&
            MessageBox.Show(owner,
                "This folder doesn't look like a Logseq graph (no logseq/, journals/ or pages/ folder inside). Use it anyway?",
                "Logseq Capture", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;
        cfg.GraphDir = dir;
        cfg.Save();
        return true;
    }
}

static class Native
{
    [DllImport("user32.dll")]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

sealed class CaptureForm : Form
{
    const int WM_HOTKEY = 0x0312;

    readonly TextBox _text;
    readonly Button _attachBtn;
    readonly Label _attachLabel;
    string? _pendingImageSource;
    Image? _pendingBitmap;
    bool _suppressHide;
    bool _saving;
    bool _allowClose;

    public CaptureForm()
    {
        Text = "Capture — Enter to save, Esc to cancel";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ControlBox = false;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(480, 96);
        Font = new Font("Segoe UI", 10f);

        _text = new TextBox
        {
            Location = new Point(10, 10),
            Width = 460,
            Font = new Font("Segoe UI", 13f),
        };
        _text.KeyDown += Text_KeyDown;

        _attachBtn = new Button
        {
            Text = "Attach image...",
            Location = new Point(10, 52),
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
        };
        _attachBtn.Click += (_, _) => PickImage();

        _attachLabel = new Label
        {
            Location = new Point(130, 57),
            AutoSize = true,
            Visible = false,
            ForeColor = Color.DimGray,
            Cursor = Cursors.Hand,
        };
        _attachLabel.Click += (_, _) => ClearImage();

        Controls.AddRange(new Control[] { _text, _attachBtn, _attachLabel });
    }

    public void ShowCapture()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + area.Height * 18 / 100);
        Show();
        Activate();
        BringToFront();
        _text.Focus();
        _text.SelectAll();
    }

    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            ShowCapture();
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!_suppressHide && !_saving) Hide();
    }

    void Text_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            SaveAndHide();
        }
        else if (e.KeyCode == Keys.Escape)
        {
            e.SuppressKeyPress = true;
            Hide();
        }
        else if (e.Control && e.KeyCode == Keys.V)
        {
            try
            {
                if (Clipboard.ContainsImage())
                {
                    var img = Clipboard.GetImage();
                    if (img is not null)
                    {
                        e.SuppressKeyPress = true;
                        e.Handled = true;
                        SetBitmap(img);
                    }
                }
            }
            catch
            {
                // clipboard busy: leave the paste to the textbox
            }
        }
    }

    void PickImage()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Attach image",
            Filter = "Images|*.png;*.jpg;*.jpeg;*.gif;*.webp",
        };
        _suppressHide = true;
        try
        {
            if (dlg.ShowDialog(this) == DialogResult.OK) SetFile(dlg.FileName);
        }
        finally
        {
            _suppressHide = false;
        }
        Activate();
        _text.Focus();
    }

    void SetBitmap(Image img)
    {
        ClearImage();
        _pendingBitmap = img;
        UpdateAttachLabel("pasted image");
    }

    void SetFile(string path)
    {
        ClearImage();
        _pendingImageSource = path;
        UpdateAttachLabel(Path.GetFileName(path));
    }

    void UpdateAttachLabel(string name)
    {
        _attachLabel.Text = name + "  (click to remove)";
        _attachLabel.Visible = true;
    }

    void ClearImage()
    {
        _pendingBitmap?.Dispose();
        _pendingBitmap = null;
        _pendingImageSource = null;
        _attachLabel.Visible = false;
        _attachLabel.Text = "";
    }

    void SaveAndHide()
    {
        var text = _text.Text.Trim();
        if (text.Length == 0 && _pendingBitmap is null && _pendingImageSource is null)
        {
            Hide();
            return;
        }

        var cfg = AppConfig.Load();
        if (string.IsNullOrWhiteSpace(cfg.GraphDir) || !Directory.Exists(cfg.GraphDir))
        {
            _suppressHide = true;
            bool picked;
            try { picked = GraphSetup.TryPick(this, cfg); }
            finally { _suppressHide = false; }
            if (!picked) return;
        }

        try
        {
            _saving = true;
            string? asset = _pendingBitmap is not null
                ? CaptureStore.SaveImageBitmap(cfg.GraphDir!, _pendingBitmap)
                : _pendingImageSource is not null
                    ? CaptureStore.SaveImageFile(cfg.GraphDir!, _pendingImageSource)
                    : null;
            CaptureStore.AppendEntry(cfg.GraphDir!, text, asset);
            ClearImage();
            _text.Clear();
            Hide();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Couldn't save: " + ex.Message, "Logseq Capture",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _saving = false;
        }
    }
}

sealed class TrayContext : ApplicationContext
{
    const int HotkeyId = 0xC0DE;
    const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000;

    readonly NotifyIcon _tray;
    readonly CaptureForm _form;

    public TrayContext()
    {
        _form = new CaptureForm(); // handle is created lazily; force it for RegisterHotKey
        _ = _form.Handle;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Capture (Ctrl+Alt+Space)", null, (_, _) => _form.ShowCapture());
        menu.Items.Add("Choose graph folder...", null, (_, _) => ChooseGraph());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());

        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Logseq Capture — Ctrl+Alt+Space",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => _form.ShowCapture();

        if (!Native.RegisterHotKey(_form.Handle, HotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.Space))
            MessageBox.Show(
                "Couldn't register Ctrl+Alt+Space (another app may be using it). You can still capture from the tray icon.",
                "Logseq Capture", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    void ChooseGraph()
    {
        var visible = _form.Visible;
        if (visible) _form.Hide();
        var cfg = AppConfig.Load();
        GraphSetup.TryPick(_form, cfg);
    }

    void ExitApp()
    {
        Native.UnregisterHotKey(_form.Handle, HotkeyId);
        _tray.Visible = false;
        _tray.Dispose();
        _form.ForceClose();
        ExitThread();
    }
}

static class SelfTest
{
    static int _failures;
    static readonly StringBuilder Log = new();

    static void Check(bool cond, string name)
    {
        Log.AppendLine((cond ? "ok   " : "FAIL ") + name);
        if (!cond) _failures++;
    }

    public static int Run()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "logseqcapture-selftest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var graph = Path.Combine(tmp, "graph");
            Directory.CreateDirectory(graph);
            var journal = Path.Combine(graph, "journals", DateTime.Now.ToString("yyyy_MM_dd") + ".md");

            CaptureStoreTests.Check(graph, journal, tmp, Check);
        }
        catch (Exception ex)
        {
            _failures++;
            Log.AppendLine("EX " + ex);
        }
        finally
        {
            var logPath = Path.Combine(Path.GetTempPath(), "logseqcapture-selftest.log");
            File.WriteAllText(logPath, Log.ToString());
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
        }
        return _failures == 0 ? 0 : 1;
    }
}

static class CaptureStoreTests
{
    public static void Check(string graph, string journal, string tmp, Action<bool, string> check)
    {
        CaptureStore.AppendEntry(graph, "first thought", null);
        check(File.ReadAllText(journal) == "- first thought\n", "text only");

        var src = Path.Combine(tmp, "pic.png");
        File.WriteAllBytes(src, new byte[] { 1, 2, 3 });
        var a1 = CaptureStore.SaveImageFile(graph, src);
        var a2 = CaptureStore.SaveImageFile(graph, src);
        check(a1 != a2, "unique asset names");
        check(File.Exists(Path.Combine(graph, "assets", a1)), "asset copied");

        CaptureStore.AppendEntry(graph, "with   image", a1);
        var content = File.ReadAllText(journal);
        check(content.EndsWith("- with image\n  - ![image](../assets/" + a1 + ")\n"), "text+image appended");
        check(content.StartsWith("- first thought\n"), "previous entries kept");

        CaptureStore.AppendEntry(graph, "", a2);
        check(File.ReadAllText(journal).EndsWith("- ![image](../assets/" + a2 + ")\n"), "image only");

        File.WriteAllText(journal, "- manual");
        CaptureStore.AppendEntry(graph, "next", null);
        check(File.ReadAllText(journal) == "- manual\n- next\n", "newline added before append");
    }
}
