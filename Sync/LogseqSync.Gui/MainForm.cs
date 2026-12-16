using LogseqSync.Core;
using LogseqSync.Core.Clients;

namespace LogseqSync.Gui;

public sealed class MainForm : Form
{
    private readonly ConfigStore _configStore;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public MainForm(ConfigStore configStore)
    {
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));

        Text = "Logseq × tududi 同步";
        Size = new Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;

        var tabs = new TabControl { Dock = DockStyle.Fill };

        var ideasPage = new TabPage("整理想法");
        ideasPage.Controls.Add(new IdeasTab(CreateService) { Dock = DockStyle.Fill });
        tabs.TabPages.Add(ideasPage);

        tabs.TabPages.Add(CreatePlaceholderPage("写回总结", "正在加载…"));

        var settingsPage = new TabPage("设置");
        settingsPage.Controls.Add(new SettingsTab(configStore) { Dock = DockStyle.Fill });
        tabs.TabPages.Add(settingsPage);

        Controls.Add(tabs);
    }

    private static TabPage CreatePlaceholderPage(string title, string text)
    {
        var page = new TabPage(title);
        var label = new Label
        {
            Text = text,
            AutoSize = true,
            Location = new Point(12, 12),
        };
        page.Controls.Add(label);
        return page;
    }

    internal LogseqSyncService CreateService()
    {
        var config = _configStore.Load();
        config.Validate();
        return new LogseqSyncService(
            new TududiClient(_http, config),
            new LogseqClient(_http, config),
            new FileSyncLock());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _http.Dispose();
        base.Dispose(disposing);
    }
}
