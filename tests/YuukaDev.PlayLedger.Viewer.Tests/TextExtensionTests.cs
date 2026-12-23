using YuukaDev.PlayLedger.Viewer.Localization;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class TextExtensionTests
{
    // いまの言語（既定は日本語）の文言を返す
    [Fact]
    public void ProvideValue_ReturnsTheTextOfTheCurrentLanguage() =>
        Assert.Equal("今日", new TextExtension("viewer.day.today").ProvideValue(null!));
}
