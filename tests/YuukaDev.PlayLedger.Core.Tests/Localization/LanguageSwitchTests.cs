namespace YuukaDev.PlayLedger.Core.Tests;

public class LanguageSwitchTests
{
    // 設定の言語が，いまの文言と違えば，その言語の文言を返す．知らない値は日本語として扱う
    [Theory]
    [InlineData("ja", "en", "en")]
    [InlineData("en", "ja", "ja")]
    [InlineData("ja", "JA-KANSAI", "ja-kansai")]
    [InlineData("en", "xx", "ja")]
    public void Next_DifferentLanguage_ReturnsThatLanguage(string current, string setting, string expected) =>
        Assert.Equal(expected, LanguageSwitch.Next(Localizer.Load(current), setting)?.LanguageId);

    // 同じ言語，知らない値で結局同じ言語，まだ読めていない，のときは，入れ替えない
    [Theory]
    [InlineData("ja", "ja")]
    [InlineData("en", "EN")]
    [InlineData("ja", "xx")]
    [InlineData("ja", null)]
    [InlineData("en", null)]
    public void Next_SameUnknownOrUnread_ReturnsNull(string current, string? setting) =>
        Assert.Null(LanguageSwitch.Next(Localizer.Load(current), setting));
}
