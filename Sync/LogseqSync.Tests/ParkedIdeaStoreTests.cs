using System.Text;
using System.Text.Json;
using LogseqSync.Core;

namespace LogseqSync.Tests;

public class ParkedIdeaStoreTests : IDisposable
{
    private readonly string _dir;
    private readonly string _filePath;

    public ParkedIdeaStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "logseq-sync-parked-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _filePath = Path.Combine(_dir, "parked-ideas.jsonl");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private static ParkedIdea Idea(string id, string text = "text") =>
        new(id, text, "logseq", "b1", "2026-12-16", "2026-12-16T10:00:00.0000000+08:00");

    [Fact]
    public void Append_and_read_roundtrip_uses_camelCase_json_lines()
    {
        var store = new ParkedIdeaStore(_filePath);
        var first = Idea("id1", "第一条");
        var second = new ParkedIdea("id2", "second", "manual", null, null, "2026-12-16T11:00:00.0000000+08:00");

        store.Append(first);
        store.Append(second);

        var lines = File.ReadAllLines(_filePath);
        Assert.Equal(2, lines.Length);
        foreach (var line in lines)
        {
            using var json = JsonDocument.Parse(line);
            foreach (var name in new[] { "id", "text", "source", "blockUuid", "journalDate", "parkedAt" })
                Assert.True(json.RootElement.TryGetProperty(name, out _), $"missing property {name}");
        }
        using (var json = JsonDocument.Parse(lines[0]))
        {
            Assert.Equal("id1", json.RootElement.GetProperty("id").GetString());
            Assert.Equal("第一条", json.RootElement.GetProperty("text").GetString());
            Assert.Equal("logseq", json.RootElement.GetProperty("source").GetString());
            Assert.Equal("b1", json.RootElement.GetProperty("blockUuid").GetString());
            Assert.Equal("2026-12-16", json.RootElement.GetProperty("journalDate").GetString());
            Assert.Equal(first.ParkedAt, json.RootElement.GetProperty("parkedAt").GetString());
        }

        Assert.Equal([first, second], store.ReadAll());
    }

    [Fact]
    public void Missing_file_reads_empty_and_removed_records_disappear()
    {
        var store = new ParkedIdeaStore(_filePath);
        Assert.Empty(store.ReadAll());

        var first = Idea("id1");
        var second = Idea("id2");
        var third = Idea("id3");
        store.Append(first);
        store.Append(second);
        store.Append(third);

        Assert.True(store.Remove("id2"));
        Assert.Equal([first, third], store.ReadAll());
        Assert.Equal(2, File.ReadAllLines(_filePath).Length);
    }

    [Fact]
    public void Remove_unknown_id_returns_false()
    {
        var store = new ParkedIdeaStore(_filePath);
        store.Append(Idea("id1"));

        Assert.False(store.Remove("missing"));
        Assert.Equal([Idea("id1")], store.ReadAll());
    }

    [Fact]
    public void Corrupt_line_throws_readable_sync_exception()
    {
        File.WriteAllText(_filePath, "not json\n", Encoding.UTF8);
        var store = new ParkedIdeaStore(_filePath);

        var ex = Assert.Throws<SyncException>(() => store.ReadAll());

        Assert.Contains("待考虑", ex.Message);
    }
}
