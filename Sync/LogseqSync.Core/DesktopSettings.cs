using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LogseqSync.Core;

public enum DesktopContent { None, TodayTasks, EisenhowerMatrix, Both }

public sealed class DesktopSettings
{
    public Dictionary<string, DesktopContent> Monitors { get; set; } = new();
    public CardStyle Cards { get; set; } = new();
}

public sealed class CardStyle
{
    public const int MinOpacityPercent = 10;
    public const int MaxOpacityPercent = 100;
    public const int DefaultOpacityPercent = 80;
    public const string DefaultTodayColor = "#2E5A88";
    public const string DefaultDoNowColor = "#A3383C";
    public const string DefaultScheduleColor = "#5B4B9A";
    public const string DefaultDelegateColor = "#99652A";
    public const string DefaultEliminateColor = "#4A5568";

    public int OpacityPercent { get; set; } = DefaultOpacityPercent;
    public string TodayColor { get; set; } = DefaultTodayColor;
    public string DoNowColor { get; set; } = DefaultDoNowColor;
    public string ScheduleColor { get; set; } = DefaultScheduleColor;
    public string DelegateColor { get; set; } = DefaultDelegateColor;
    public string EliminateColor { get; set; } = DefaultEliminateColor;

    public static int NormalizeOpacity(int value) => Math.Clamp(value, MinOpacityPercent, MaxOpacityPercent);

    public static string NormalizeColor(string? value, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            var hex = value.Trim();
            if (hex.StartsWith('#'))
                hex = hex[1..];
            if (hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
                return "#" + hex.ToUpperInvariant();
        }
        return fallback;
    }

    public void Normalize()
    {
        OpacityPercent = NormalizeOpacity(OpacityPercent);
        TodayColor = NormalizeColor(TodayColor, DefaultTodayColor);
        DoNowColor = NormalizeColor(DoNowColor, DefaultDoNowColor);
        ScheduleColor = NormalizeColor(ScheduleColor, DefaultScheduleColor);
        DelegateColor = NormalizeColor(DelegateColor, DefaultDelegateColor);
        EliminateColor = NormalizeColor(EliminateColor, DefaultEliminateColor);
    }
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
            if (settings.Cards is null)
                settings.Cards = new CardStyle();
            settings.Cards.Normalize();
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
        if (settings.Cards is null)
                settings.Cards = new CardStyle();
        settings.Cards.Normalize();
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
