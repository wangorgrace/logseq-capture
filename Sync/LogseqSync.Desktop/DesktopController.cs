using System.Net.Http;
using System.Windows.Threading;
using LogseqSync.Core;
using LogseqSync.Core.Clients;

namespace LogseqSync.Desktop;

public sealed class DesktopController : IDisposable
{
    private readonly ConfigStore _configStore;
    private readonly DesktopSettingsStore _settingsStore;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _timer;
    private bool _refreshing;
    private bool _disposed;
    private DateTime? _lastSuccess;

    public DesktopController(ConfigStore configStore, DesktopSettingsStore settingsStore)
    {
        _configStore = configStore;
        _settingsStore = settingsStore;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _timer.Tick += (_, _) => _ = RefreshNowAsync();
    }

    public DesktopSnapshot? Snapshot { get; private set; }

    public string? StatusText { get; private set; }

    public event Action? Changed;

    public void Start()
    {
        _ = RefreshNowAsync();
        _timer.Start();
    }

    public async Task RefreshNowAsync()
    {
        if (_refreshing || _disposed)
            return;

        _refreshing = true;
        try
        {
            SyncConfig config;
            try
            {
                config = _configStore.Load();
                config.ValidateTududi();
            }
            catch (Exception)
            {
                StatusText = DesktopStatusText.MissingConfig;
                return;
            }

            try
            {
                var client = new TududiClient(_http, config);
                var tasks = await client.ListTasksAsync();
                Snapshot = DesktopSnapshotBuilder.Build(tasks, DateOnly.FromDateTime(DateTime.Now));
                StatusText = null;
                _lastSuccess = DateTime.Now;
            }
            catch (Exception)
            {
                StatusText = DesktopStatusText.Offline(_lastSuccess);
            }
        }
        finally
        {
            _refreshing = false;
            if (!_disposed)
                RaiseChanged();
        }
    }

    public void ReloadSettings() => RaiseChanged();

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke();
        }
        catch
        {
            // 订阅方（桌面窗口）出错不能影响轮询和状态更新
        }
    }

    public DesktopContent ContentFor(DesktopMonitor monitor) =>
        DesktopSettingsStore.EffectiveContent(_settingsStore.Load(), monitor.DeviceName, monitor.IsPrimary);

    public CardStyle CardStyle() => _settingsStore.Load().Cards;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _timer.Stop();
        _http.Dispose();
    }
}
