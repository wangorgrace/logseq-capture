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

        var completedPage = new TabPage("写回总结");
        completedPage.Controls.Add(new CompletedTab(CreateService) { Dock = DockStyle.Fill });
        tabs.TabPages.Add(completedPage);

        var settingsPage = new TabPage("设置");
        settingsPage.Controls.Add(new SettingsTab(configStore) { Dock = DockStyle.Fill });
        tabs.TabPages.Add(settingsPage);

        Controls.Add(tabs);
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
