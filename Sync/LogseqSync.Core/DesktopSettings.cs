using System.Text.Json;
using System.Text.Json.Serialization;

namespace LogseqSync.Core;

public enum DesktopContent { None, TodayTasks, EisenhowerMatrix, Both }

public sealed class DesktopSettings
{
    public Dictionary<string, DesktopContent> Monitors { get; set; } = new();
}

public sealed class DesktopSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _settingsPath;

    public DesktopSettingsStore(string? settingsPath = null)
    {
        _settingsPath = settingsPath ?? DefaultSettingsPath;
    }

    public static string DefaultSettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LogseqSync", "desktop.json");

    public DesktopSettings Load()
    {
        if (!File.Exists(_settingsPath))
            return new DesktopSettings();

        try
        {
            var settings = JsonSerializer.Deserialize<DesktopSettings>(File.ReadAllText(_settingsPath), JsonOptions);
            if (settings is null)
                return new DesktopSettings();
            settings.Monitors ??= new Dictionary<string, DesktopContent>();
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new DesktopSettings();
        }
    }

    public void Save(DesktopSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var dir = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings, JsonOptions));
    }

    public static DesktopContent EffectiveContent(DesktopSettings settings, string monitorKey, bool isPrimary) =>
        settings.Monitors.TryGetValue(monitorKey, out var content)
            ? content
            : isPrimary ? DesktopContent.Both : DesktopContent.None;
}
