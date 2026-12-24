using System.Text.Json;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LocalizerTests
{
    private static HashSet<string> Keys(string languageId) => Strings(languageId).Keys.ToHashSet();

    // 言語ファイルの「キー: 文言」を，そのまま読む．Localizer を通すと，ない文言が日本語で埋まって，ずれが見えなくなる
    private static Dictionary<string, string> Strings(string languageId)
    {
        using var stream = typeof(Localizer).Assembly.GetManifestResourceStream($"PlayLedger.Strings.{languageId}.json")
            ?? throw new InvalidOperationException($"言語ファイルがない: {languageId}");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    // 文言に出てくる差し込みの番号の集まり．{1:yyyy-MM-dd} のような書式つきも，番号だけを見る．{{ は文字の { なので，数えない
    private static HashSet<int> Placeholders(string text) =>
        Regex.Matches(text, @"\{\{|\{(\d+)")
            .Where(match => match.Groups[1].Success)
            .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
            .ToHashSet();

    private static string ShowNumbers(HashSet<int> numbers) => $"[{string.Join(", ", numbers.Order())}]";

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

    // 差し込みの番号（{0}，{1} …）が言語でずれていると，その言語のときだけ，表示のときに例外になる
    [Fact]
    public void EveryLanguage_UsesTheSamePlaceholdersAsJapanese()
    {
        var ja = Strings("ja");
        var mismatches = new List<string>();
        foreach (var id in Languages.All)
        {
            foreach (var (key, translated) in Strings(id))
            {
                // 日本語にないキーは，EveryLanguage_HasNoKeyThatJapaneseLacks が見つける
                if (!ja.TryGetValue(key, out var japanese))
                {
                    continue;
                }

                var expected = Placeholders(japanese);
                var actual = Placeholders(translated);
                if (!actual.SetEquals(expected))
                {
                    mismatches.Add($"{id} の {key}: 日本語は {ShowNumbers(expected)}，この言語は {ShowNumbers(actual)}");
                }
            }
        }

        // 1 件で止めず，ずれている文言を全部知らせる（Assert.Empty だと，長い行が 50 文字で切れる）
        if (mismatches.Count > 0)
        {
            Assert.Fail("差し込みの番号が，日本語とずれている文言:" + Environment.NewLine + string.Join(Environment.NewLine, mismatches));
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

    // 言語は 5 つで，設定の画面に出す順に並ぶ（日本語，関西弁，英語，淫夢語録，メンヘラ）
    [Fact]
    public void Languages_All_HasTheFiveLanguages()
    {
        Assert.Equal(new[] { "ja", "ja-kansai", "en", "ja-inmu", "ja-menhera" }, Languages.All);
    }

    // メンヘラの言語ファイルを読める（記録係のトレイのツールチップの文言で見る）
    [Fact]
    public void Load_Menhera_ReturnsText() =>
        Assert.Equal("PlayLedger（ずっと記録してるよ…♡）", Localizer.Load("ja-menhera")["tray.tooltip"]);

    // 設定の画面の言語の選択肢は，その言語自身の書き方で出す（どの言語で表示していても同じ）
    [Theory]
    [InlineData("ja", "日本語（標準語）")]
    [InlineData("ja-kansai", "関西弁")]
    [InlineData("en", "English")]
    [InlineData("ja-inmu", "淫夢語録")]
    [InlineData("ja-menhera", "メンヘラ")]
    public void LanguageName_IsWrittenInThatLanguage(string id, string name) =>
        Assert.Equal(name, Localizer.Load(id)["language.name"]);

    // 設定の画面の節（記録するもの，エミュレータ，起動）の文言が，日本語に，設計書のとおりに入っている
    [Theory]
    [InlineData("viewer.settings.section.recording", "記録するもの")]
    [InlineData("viewer.settings.recording.no_watch_folders", "監視フォルダがありません．フォルダに置いたゲームは記録されません（Steam のゲームは記録されます）．")]
    [InlineData("viewer.settings.emulators.none", "エミュレータの登録がありません．登録すると，エミュレータで動かしたゲームを，ゲームごとに記録します．")]
    [InlineData("viewer.settings.startup.recorder_missing", "記録係が，画面と同じフォルダにありません．")]
    [InlineData("viewer.settings.startup.install_failed", "自動起動を登録できませんでした．ログを確かめてください．")]
    public void Load_Japanese_HasTheSettingsSectionTexts(string key, string expected) =>
        Assert.Equal(expected, Localizer.Load(Languages.Japanese)[key]);

    // 広すぎる場所の確認の文は，どの言語でも，場所を差し込める
    [Fact]
    public void Load_EveryLanguage_BroadFolderConfirmTakesThePlace() =>
        Assert.All(Languages.All, id => Assert.Contains("{0}", Localizer.Load(id)["viewer.settings.recording.broad_folder_confirm"]));
}
