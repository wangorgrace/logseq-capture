using System.Text.Json;

namespace LogseqSync.Core;

public sealed class SyncConfig
{
    public string TududiUrl { get; set; } = "http://localhost:3002";
    public string TududiApiToken { get; set; } = "";
    public string LogseqApiUrl { get; set; } = "http://127.0.0.1:12315";
    public string LogseqApiToken { get; set; } = "";

    public void Validate()
    {
        ValidateTududi();
        if (!IsHttpUrl(LogseqApiUrl))
            throw new SyncException("logseqApiUrl 必须是绝对的 http/https 地址");
        if (string.IsNullOrWhiteSpace(LogseqApiToken))
            throw new SyncException("logseqApiToken 不能为空");
    }

    public void ValidateTududi()
    {
        if (!IsHttpUrl(TududiUrl))
            throw new SyncException("tududiUrl 必须是绝对的 http/https 地址");
        if (string.IsNullOrWhiteSpace(TududiApiToken))
            throw new SyncException("tududiApiToken 不能为空");
    }

    private static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}

public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string _configPath;

    public ConfigStore(string? configPath = null)
    {
        _configPath = configPath ?? DefaultConfigPath;
    }

    public static string DefaultConfigPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LogseqSync", "config.json");

    public SyncConfig Load()
    {
        if (!File.Exists(_configPath))
            return new SyncConfig();

        try
        {
            return JsonSerializer.Deserialize<SyncConfig>(File.ReadAllText(_configPath), JsonOptions) ?? new SyncConfig();
        }
        catch (JsonException ex)
        {
            throw new SyncException("配置文件不是有效的 JSON", ex);
        }
    }

    public void Save(SyncConfig config)
    {
        var dir = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(_configPath, JsonSerializer.Serialize(config, JsonOptions));
    }
}
