using System.Text.Json;
using LogseqSync.Core;

namespace LogseqSync.Tests;

public class ConfigTests
{
    [Fact]
    public void Load_returns_defaults_when_file_missing()
    {
        var path = Path.Combine(Path.GetTempPath(), "LogseqSyncTests", Guid.NewGuid().ToString("N"), "config.json");
        var config = new ConfigStore(path).Load();

        Assert.Equal("http://localhost:3002", config.TududiUrl);
        Assert.Equal("http://127.0.0.1:12315", config.LogseqApiUrl);
        Assert.Equal("", config.TududiApiToken);
        Assert.Equal("", config.LogseqApiToken);
    }

    [Fact]
    public void Save_then_Load_round_trips_all_fields()
    {
        var dir = Path.Combine(Path.GetTempPath(), "LogseqSyncTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "nested", "config.json");
        try
        {
            var store = new ConfigStore(path);
            var saved = new SyncConfig
            {
                TududiUrl = "http://tududi.example:4000",
                TududiApiToken = "tududi-token",
                LogseqApiUrl = "http://logseq.example:9999",
                LogseqApiToken = "logseq-token",
            };

            store.Save(saved);
            var loaded = store.Load();

            Assert.Equal(saved.TududiUrl, loaded.TududiUrl);
            Assert.Equal(saved.TududiApiToken, loaded.TududiApiToken);
            Assert.Equal(saved.LogseqApiUrl, loaded.LogseqApiUrl);
            Assert.Equal(saved.LogseqApiToken, loaded.LogseqApiToken);

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal("http://tududi.example:4000", doc.RootElement.GetProperty("tududiUrl").GetString());
            Assert.Equal("tududi-token", doc.RootElement.GetProperty("tududiApiToken").GetString());
            Assert.Equal("http://logseq.example:9999", doc.RootElement.GetProperty("logseqApiUrl").GetString());
            Assert.Equal("logseq-token", doc.RootElement.GetProperty("logseqApiToken").GetString());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_throws_SyncException_on_malformed_json()
    {
        var dir = Path.Combine(Path.GetTempPath(), "LogseqSyncTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "config.json");
        try
        {
            File.WriteAllText(path, "{bad");
            var store = new ConfigStore(path);

            Assert.Throws<SyncException>(() => store.Load());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Validate_throws_when_tokens_missing_or_blank()
    {
        var valid = new SyncConfig
        {
            TududiUrl = "http://localhost:3002",
            TududiApiToken = "a",
            LogseqApiUrl = "https://127.0.0.1:12315",
            LogseqApiToken = "b",
        };
        valid.Validate();

        Assert.Throws<SyncException>(() => new SyncConfig { TududiApiToken = "", LogseqApiToken = "b" }.Validate());
        Assert.Throws<SyncException>(() => new SyncConfig { TududiApiToken = "a", LogseqApiToken = "   " }.Validate());
        Assert.Throws<SyncException>(() => new SyncConfig { TududiUrl = "not a url", TududiApiToken = "a", LogseqApiToken = "b" }.Validate());
        Assert.Throws<SyncException>(() => new SyncConfig { LogseqApiUrl = "ftp://example.com", TududiApiToken = "a", LogseqApiToken = "b" }.Validate());
    }

    [Fact]
    public void ValidateTududi_only_requires_tududi_fields()
    {
        new SyncConfig { TududiUrl = "http://localhost:3002", TududiApiToken = "t" }.ValidateTududi();
        Assert.Throws<SyncException>(() => new SyncConfig { TududiUrl = "not a url", TududiApiToken = "t" }.ValidateTududi());
        Assert.Throws<SyncException>(() => new SyncConfig { TududiUrl = "http://localhost:3002", TududiApiToken = " " }.ValidateTududi());
    }
}
