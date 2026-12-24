using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Localization;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class TextExtensionTests
{
    // いまの言語（既定は日本語）の文言を返す．
    // Texts.Current は，プロセス全体で 1 つの値で，言語を替えるテスト（ViewerComposerTests）が，Sta.Run の中で書き換える．
    // 動いている間に違う言語を読まないよう，読むのも Sta.Run の中（鍵を持っている間）で行う
    [Fact]
    public void ProvideValue_ReturnsTheTextOfTheCurrentLanguage() => Sta.Run(() =>
        Assert.Equal("今日", new TextExtension("viewer.day.today").ProvideValue(null!)));

    // 引く元の文言を指定すれば，その言語の文言を返す（Texts.Current は，プロセス全体のものなので書き換えず，指定して確かめる）
    [Fact]
    public void ProvideValue_WithEnglishText_ReturnsTheEnglishText() =>
        Assert.Equal("Today", new TextExtension("viewer.day.today", Localizer.Load(Languages.English)).ProvideValue(null!));
}
