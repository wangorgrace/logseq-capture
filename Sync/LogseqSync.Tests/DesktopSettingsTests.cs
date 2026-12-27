using System.Text.Json;
using LogseqSync.Core;

namespace LogseqSync.Tests;

public class DesktopSettingsTests
{
    [Fact]
    public void EffectiveContent_defaults_primary_to_both_and_others_to_none_and_honours_overrides()
    {
        var empty = new DesktopSettings();
        Assert.Equal(DesktopContent.Both, DesktopSettingsStore.EffectiveContent(empty, @"\\.\DISPLAY1", isPrimary: true));
        Assert.Equal(DesktopContent.None, DesktopSettingsStore.EffectiveContent(empty, @"\\.\DISPLAY2", isPrimary: false));

        empty.Monitors[@"\\.\DISPLAY1"] = DesktopContent.None;
        empty.Monitors[@"\\.\DISPLAY2"] = DesktopContent.EisenhowerMatrix;
        Assert.Equal(DesktopContent.None, DesktopSettingsStore.EffectiveContent(empty, @"\\.\DISPLAY1", isPrimary: true));
        Assert.Equal(DesktopContent.EisenhowerMatrix, DesktopSettingsStore.EffectiveContent(empty, @"\\.\DISPLAY2", isPrimary: false));
    }

    [Fact]
    public void Save_and_load_roundtrip_uses_camel_case_and_enum_names()
    {
        var path = Path.Combine(Path.GetTempPath(), "logseqsync-desktop-" + Guid.NewGuid().ToString("N"), "desktop.json");
        try
        {
            var store = new DesktopSettingsStore(path);
            var settings = new DesktopSettings();
            settings.Monitors[@"\\.\DISPLAY1"] = DesktopContent.Both;
            settings.Monitors[@"\\.\DISPLAY2"] = DesktopContent.EisenhowerMatrix;
            store.Save(settings);

            var json = File.ReadAllText(path);
            Assert.Contains("\"monitors\"", json);
            Assert.Contains("\"eisenhowerMatrix\"", json);
            var loaded = store.Load();
            Assert.Equal(DesktopContent.Both, loaded.Monitors[@"\\.\DISPLAY1"]);
            Assert.Equal(DesktopContent.EisenhowerMatrix, loaded.Monitors[@"\\.\DISPLAY2"]);
        }
        finally
        {
            var dir = Path.GetDirectoryName(path)!;
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_returns_empty_settings_when_missing_or_corrupt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "logseqsync-desktop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "desktop.json");
        try
        {
            var store = new DesktopSettingsStore(path);
            Assert.Empty(store.Load().Monitors);
            File.WriteAllText(path, "{not json");
            Assert.Empty(store.Load().Monitors);
            File.WriteAllText(path, """{"monitors":{"X":"bogus"}}""");
            Assert.Empty(store.Load().Monitors);
            File.WriteAllText(path, """{"monitors":null}""");
            Assert.Empty(store.Load().Monitors);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Card_style_defaults_exist_and_roundtrip_through_json()
    {
        var dir = Path.Combine(Path.GetTempPath(), "logseqsync-desktop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "desktop.json");
        try
        {
            var store = new DesktopSettingsStore(path);
            var defaults = new DesktopSettings();
            Assert.Equal(80, defaults.Cards.OpacityPercent);
            Assert.Equal("#2E5A88", defaults.Cards.TodayColor);
            Assert.Equal("#A3383C", defaults.Cards.DoNowColor);
            Assert.Equal("#5B4B9A", defaults.Cards.ScheduleColor);
            Assert.Equal("#99652A", defaults.Cards.DelegateColor);
            Assert.Equal("#4A5568", defaults.Cards.EliminateColor);

            var settings = new DesktopSettings();
            settings.Cards.OpacityPercent = 55;
            settings.Cards.TodayColor = "#ff8800";
            store.Save(settings);

            var json = File.ReadAllText(path);
            Assert.Contains("\"cards\"", json);
            Assert.Contains("\"opacityPercent\"", json);
            var loaded = store.Load();
            Assert.Equal(55, loaded.Cards.OpacityPercent);
            Assert.Equal("#FF8800", loaded.Cards.TodayColor);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Card_style_load_clamps_opacity_and_falls_back_for_bad_colors()
    {
        var dir = Path.Combine(Path.GetTempPath(), "logseqsync-desktop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "desktop.json");
        try
        {
            var store = new DesktopSettingsStore(path);
            File.WriteAllText(path, """{"cards":{"opacityPercent":999,"todayColor":"red","doNowColor":"#12345","scheduleColor":"#abcdef","delegateColor":null,"eliminateColor":"#ABCDEF"}}""");

            var cards = store.Load().Cards;

            Assert.Equal(100, cards.OpacityPercent);
            Assert.Equal(CardStyle.DefaultTodayColor, cards.TodayColor);
            Assert.Equal(CardStyle.DefaultDoNowColor, cards.DoNowColor);
            Assert.Equal("#ABCDEF", cards.ScheduleColor);
            Assert.Equal(CardStyle.DefaultDelegateColor, cards.DelegateColor);
            Assert.Equal("#ABCDEF", cards.EliminateColor);

            File.WriteAllText(path, """{"cards":null}""");
            Assert.Equal(80, store.Load().Cards.OpacityPercent);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
