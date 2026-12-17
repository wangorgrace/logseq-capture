using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using LogseqSync.Core;
using LogseqSync.Core.Clients;

namespace LogseqSync.Gui;

public partial class MainWindow : Window
{
    private readonly ConfigStore _configStore;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public MainWindow(ConfigStore configStore)
    {
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));
        InitializeComponent();

        IdeasView.Initialize(CreateService, MarkTududiDirty);
        CompletedView.Initialize(CreateService, MarkTududiDirty);
        TududiView.Initialize(_configStore);
        SettingsView.Initialize(_configStore);

        // First run (or unreadable config): land on Settings instead of showing an auto-load error.
        var startOnSettings = true;
        try
        {
            var config = _configStore.Load();
            startOnSettings = string.IsNullOrWhiteSpace(config.TududiApiToken)
                || string.IsNullOrWhiteSpace(config.LogseqApiToken);
        }
        catch
        {
            startOnSettings = true;
        }

        if (startOnSettings)
        {
            SettingsNav.IsChecked = true;
            ShowView("settings");
        }
        else
        {
            IdeasNav.IsChecked = true;
            ShowView("ideas");
        }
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

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string key })
            ShowView(key);
    }

    internal void MarkTududiDirty() => TududiView.MarkDirty();

    private void ShowView(string key)
    {
        if (IdeasView is null || CompletedView is null || TududiView is null || SettingsView is null)
            return;

        IdeasView.Visibility = key == "ideas" ? Visibility.Visible : Visibility.Collapsed;
        CompletedView.Visibility = key == "completed" ? Visibility.Visible : Visibility.Collapsed;
        TududiView.Visibility = key == "tududi" ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = key == "settings" ? Visibility.Visible : Visibility.Collapsed;

        if (key == "tududi")
            _ = TududiView.OnActivatedAsync();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (MaximizeButton is not null)
            MaximizeButton.Content = WindowState == WindowState.Maximized ? "" : "";

        if (RootBorder is not null)
            RootBorder.BorderThickness = WindowState == WindowState.Maximized ? new Thickness(0) : new Thickness(1);
    }

    protected override void OnClosed(EventArgs e)
    {
        _http.Dispose();
        base.OnClosed(e);
    }
}
