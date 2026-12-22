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

    // トレイのツールチップは 127 文字までしか出せない（超えると，表示を変えるときに例外になる）
    [Fact]
    public void TrayTooltips_FitTheLimit_InEveryLanguage()
    {
        foreach (var id in Languages.All)
        {
            var text = Localizer.Load(id);
            Assert.InRange(text["tray.tooltip"].Length, 1, 127);
            Assert.InRange(text["tray.tooltip_failing"].Length, 1, 127);
        }
    }

    // 記録できていないときの知らせは，メニューの項目名（ログのフォルダを開く）を案内する．
    // 項目名を変えたのに案内が古いまま，を見つける
    [Fact]
    public void FailingNotice_NamesTheLogMenuItem_InEveryLanguage()
    {
        foreach (var id in Languages.All)
        {
            var text = Localizer.Load(id);
            Assert.Contains(text["tray.open_logs"], text["tray.failing_notice"]);
        }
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
