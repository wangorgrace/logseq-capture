using System.IO;
using System.Windows;
using System.Windows.Controls;
using LogseqSync.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace LogseqSync.Gui.Views;

public partial class TududiView : UserControl
{
    private const string LoadingText = "加载中…";

    private ConfigStore? _configStore;
    private WebView2? _webView;
    private CoreWebView2Environment? _environment;
    private string? _loadedUrl;
    private bool _dirty;
    private bool _activating;

    public TududiView() => InitializeComponent();

    public void Initialize(ConfigStore configStore) =>
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));

    public async Task OnActivatedAsync()
    {
        if (_activating)
            return;

        _activating = true;
        try
        {
            if (_configStore is null)
            {
                ShowError("配置尚未初始化");
                return;
            }

            Uri uri;
            try
            {
                var url = _configStore.Load().TududiUrl?.Trim() ?? "";
                if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) ||
                    (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
                {
                    ShowError($"tududi 地址无效：{url}");
                    return;
                }
                uri = parsed;
            }
            catch (Exception ex)
            {
                ShowError(ex.Message);
                return;
            }

            try
            {
                await EnsureWebViewAsync();
            }
            catch (Exception ex)
            {
                ShowError($"无法初始化 tududi 页面：{ex.Message}");
                return;
            }

            if (_webView?.CoreWebView2 is not { } core)
                return;

            var target = uri.AbsoluteUri;
            if (!string.Equals(_loadedUrl, target, StringComparison.Ordinal))
            {
                _loadedUrl = target;
                _dirty = false;
                Navigate(core, target);
            }
            else if (_dirty)
            {
                _dirty = false;
                Reload(core);
            }
        }
        finally
        {
            _activating = false;
        }
    }

    public void MarkDirty()
    {
        _dirty = true;
        if (IsVisible && _loadedUrl is not null && _webView?.CoreWebView2 is { } core)
        {
            _dirty = false;
            Reload(core);
        }
    }

    private async Task EnsureWebViewAsync()
    {
        if (_webView?.CoreWebView2 is not null)
            return;

        _environment ??= await CoreWebView2Environment.CreateAsync(null, UserDataFolder);

        if (_webView is null)
        {
            _webView = new WebView2();
            WebViewHost.Children.Add(_webView);
        }

        if (_webView.CoreWebView2 is null)
        {
            await _webView.EnsureCoreWebView2Async(_environment);
            var core = _webView.CoreWebView2 ?? throw new InvalidOperationException("tududi 页面初始化失败");
            core.NavigationCompleted += OnNavigationCompleted;
        }
    }

    private static string UserDataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LogseqSync", "WebView2");

    private void Navigate(CoreWebView2 core, string url)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (_webView is not null)
            _webView.Visibility = Visibility.Visible;
        StatusText.Text = LoadingText;
        core.Navigate(url);
    }

    private void Reload(CoreWebView2 core)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (_webView is not null)
            _webView.Visibility = Visibility.Visible;
        StatusText.Text = LoadingText;
        core.Reload();
    }

    private void ShowError(string message)
    {
        if (_webView is not null)
            _webView.Visibility = Visibility.Collapsed;
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        StatusText.Text = "加载失败";
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (e.IsSuccess)
        {
            ErrorText.Visibility = Visibility.Collapsed;
            if (_webView is not null)
                _webView.Visibility = Visibility.Visible;
            StatusText.Text = "已加载";
        }
        else
        {
            if (_webView is not null)
                _webView.Visibility = Visibility.Collapsed;
            ErrorText.Text = $"页面加载失败：{e.WebErrorStatus}";
            ErrorText.Visibility = Visibility.Visible;
            StatusText.Text = "加载失败";
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (_loadedUrl is not null && _webView?.CoreWebView2 is { } core)
        {
            _dirty = false;
            Navigate(core, _loadedUrl);
            return;
        }
        await OnActivatedAsync();
    }
}
