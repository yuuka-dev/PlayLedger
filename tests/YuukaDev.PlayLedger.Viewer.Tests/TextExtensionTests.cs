using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Localization;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class TextExtensionTests
{
    // いまの言語（既定は日本語）の文言を返す
    [Fact]
    public void ProvideValue_ReturnsTheTextOfTheCurrentLanguage() =>
        Assert.Equal("今日", new TextExtension("viewer.day.today").ProvideValue(null!));

    // 引く元の文言を指定すれば，その言語の文言を返す（Texts.Current は，プロセス全体のものなので書き換えず，指定して確かめる）
    [Fact]
    public void ProvideValue_WithEnglishText_ReturnsTheEnglishText() =>
        Assert.Equal("Today", new TextExtension("viewer.day.today", Localizer.Load(Languages.English)).ProvideValue(null!));
}
