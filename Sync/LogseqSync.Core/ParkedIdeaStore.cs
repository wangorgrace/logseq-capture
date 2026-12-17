using System.Text;
using System.Text.Json;

namespace LogseqSync.Core;

public sealed class ParkedIdeaStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private readonly string _filePath;

    public ParkedIdeaStore(string? filePath = null)
    {
        _filePath = filePath ?? DefaultPath;
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LogseqSync", "parked-ideas.jsonl");

    public IReadOnlyList<ParkedIdea> ReadAll()
    {
        if (!File.Exists(_filePath))
            return [];

        var ideas = new List<ParkedIdea>();
        foreach (var line in File.ReadLines(_filePath, Utf8NoBom))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            try
            {
                var idea = JsonSerializer.Deserialize<ParkedIdea>(line, JsonOptions);
                if (idea is not null)
                    ideas.Add(idea);
            }
            catch (JsonException ex)
            {
                throw new SyncException($"待考虑存储文件损坏：{_filePath}", ex);
            }
        }
        return ideas;
    }

    public void Append(ParkedIdea idea)
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.AppendAllText(_filePath, JsonSerializer.Serialize(idea, JsonOptions) + Environment.NewLine, Utf8NoBom);
    }

    public bool Remove(string id)
    {
        var ideas = ReadAll();
        if (!ideas.Any(i => i.Id == id))
            return false;

        var remaining = ideas.Where(i => i.Id != id)
            .Select(i => JsonSerializer.Serialize(i, JsonOptions) + Environment.NewLine);
        File.WriteAllText(_filePath, string.Concat(remaining), Utf8NoBom);
        return true;
    }
}
