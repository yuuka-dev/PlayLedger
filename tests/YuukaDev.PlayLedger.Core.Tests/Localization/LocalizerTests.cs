using System.Text.Json;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LocalizerTests
{
    private static HashSet<string> Keys(string languageId)
    {
        using var stream = typeof(Localizer).Assembly.GetManifestResourceStream($"PlayLedger.Strings.{languageId}.json")
            ?? throw new InvalidOperationException($"言語ファイルがない: {languageId}");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!.Keys.ToHashSet();
    }

    [Fact]
    public void Load_Japanese_ReturnsText() => Assert.Equal("画面を開く", Localizer.Load("ja")["tray.open_viewer"]);

    [Fact]
    public void Load_English_ReturnsText() => Assert.Equal("Open PlayLedger", Localizer.Load("en")["tray.open_viewer"]);

    [Fact]
    public void Load_Kansai_ReturnsText() => Assert.Equal("画面開くで", Localizer.Load("ja-kansai")["tray.open_viewer"]);

    [Fact]
    public void Load_Inmu_ReturnsText() => Assert.Equal("見たけりゃ見せてやるよ", Localizer.Load("ja-inmu")["tray.open_viewer"]);

    [Fact]
    public void Load_RemembersLanguageId() => Assert.Equal("ja-kansai", Localizer.Load("ja-kansai").LanguageId);

    [Fact]
    public void UnknownLanguage_FallsBackToJapanese()
    {
        var l = Localizer.Load("xx");
        Assert.Equal("ja", l.LanguageId);
        Assert.Equal("画面を開く", l["tray.open_viewer"]);
    }

    [Fact]
    public void UnknownKey_ReturnsKeyItself() => Assert.Equal("no.such.key", Localizer.Load("en")["no.such.key"]);

    // 打ち間違いのキーを見つける
    [Fact]
    public void EveryLanguage_HasNoKeyThatJapaneseLacks()
    {
        var ja = Keys("ja");
        foreach (var id in Languages.All)
        {
            Assert.Empty(Keys(id).Except(ja));
        }
    }

    // 訳し漏れを見つける
    [Fact]
    public void EveryLanguage_TranslatesEveryJapaneseKey()
    {
        var ja = Keys("ja");
        foreach (var id in Languages.All)
        {
            Assert.Empty(ja.Except(Keys(id)));
        }
    }

    [Fact]
    public void Japanese_HasTheTrayKeys()
    {
        Assert.Superset(new HashSet<string> { "tray.tooltip", "tray.open_viewer", "tray.stop_and_exit", "tray.stop_confirm" }, Keys("ja"));
    }

    [Fact]
    public void Japanese_HasTheResultMessageKeys()
    {
        Assert.Superset(
            new HashSet<string>
            {
                "tray.stop_failed", "cli.failed", "cli.invalid_arguments",
                "cli.settings_applied", "cli.autostart_installed", "cli.autostart_uninstalled",
            },
            Keys("ja"));
    }

    [Fact]
    public void Languages_All_HasTheFourLanguages()
    {
        Assert.Equal(new[] { "ja", "ja-kansai", "en", "ja-inmu" }, Languages.All);
    }
}
