using System.IO;
using System.Windows;
using System.Windows.Controls;
using LogseqSync.Core;

namespace LogseqSync.Gui.Views;

public partial class SettingsView : UserControl
{
    private ConfigStore? _configStore;

    public SettingsView()
    {
        InitializeComponent();
        SaveButton.Click += (_, _) => Save();
    }

    public void Initialize(ConfigStore configStore)
    {
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));
        Reload();
    }

    public void Reload()
    {
        if (_configStore is null)
            return;

        var config = new SyncConfig();
        try
        {
            config = _configStore.Load();
        }
        catch (Exception ex) when (ex is SyncException or IOException or UnauthorizedAccessException)
        {
            NoticeDialog.Show(Window.GetWindow(this), "读取配置失败", ex.Message, NoticeTone.Error);
        }

        TududiUrlBox.Text = config.TududiUrl;
        TududiTokenBox.Password = config.TududiApiToken;
        LogseqUrlBox.Text = config.LogseqApiUrl;
        LogseqTokenBox.Password = config.LogseqApiToken;
        StatusText.Text = "未保存修改";
    }

    private void Save()
    {
        if (_configStore is null)
            return;

        try
        {
            _configStore.Save(new SyncConfig
            {
                TududiUrl = TududiUrlBox.Text,
                TududiApiToken = TududiTokenBox.Password,
                LogseqApiUrl = LogseqUrlBox.Text,
                LogseqApiToken = LogseqTokenBox.Password,
            });
            StatusText.Text = "已保存";
            NoticeDialog.Show(Window.GetWindow(this), "设置", "已保存", NoticeTone.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NoticeDialog.Show(Window.GetWindow(this), "保存配置失败", ex.Message, NoticeTone.Error);
        }
    }
}
