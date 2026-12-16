using LogseqSync.Core;

namespace LogseqSync.Gui;

public sealed class SettingsTab : UserControl
{
    private readonly ConfigStore _configStore;
    private readonly TextBox _tududiUrl = new();
    private readonly TextBox _tududiApiToken = new() { UseSystemPasswordChar = true };
    private readonly TextBox _logseqApiUrl = new();
    private readonly TextBox _logseqApiToken = new() { UseSystemPasswordChar = true };

    public SettingsTab(ConfigStore configStore)
    {
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            AutoScroll = true,
            Padding = new Padding(12),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        AddRow(layout, "tududi 地址", _tududiUrl);
        AddRow(layout, "tududi API Token", _tududiApiToken);
        AddRow(layout, "Logseq API 地址", _logseqApiUrl);
        AddRow(layout, "Logseq API Token", _logseqApiToken);

        var saveButton = new Button { Text = "保存", AutoSize = true };
        saveButton.Click += (_, _) => Save();
        layout.Controls.Add(saveButton, 1, 4);

        Controls.Add(layout);
        Reload();
    }

    private static void AddRow(TableLayoutPanel layout, string label, TextBox box)
    {
        var row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        box.Dock = DockStyle.Fill;
        layout.Controls.Add(box, 1, row);
    }

    public void Reload()
    {
        var config = new SyncConfig();
        try
        {
            config = _configStore.Load();
        }
        catch (Exception ex) when (ex is SyncException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "读取配置失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        _tududiUrl.Text = config.TududiUrl;
        _tududiApiToken.Text = config.TududiApiToken;
        _logseqApiUrl.Text = config.LogseqApiUrl;
        _logseqApiToken.Text = config.LogseqApiToken;
    }

    private void Save()
    {
        try
        {
            _configStore.Save(new SyncConfig
            {
                TududiUrl = _tududiUrl.Text,
                TududiApiToken = _tududiApiToken.Text,
                LogseqApiUrl = _logseqApiUrl.Text,
                LogseqApiToken = _logseqApiToken.Text,
            });
            MessageBox.Show(this, "已保存", "设置", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "保存配置失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
