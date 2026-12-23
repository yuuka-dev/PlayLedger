using System.Windows.Markup;

namespace YuukaDev.PlayLedger.Viewer.Localization;

/// <summary>
/// XAML から文言を引く．<c>{l:Text viewer.day.today}</c> と書く（<c>l</c> は <c>clr-namespace:YuukaDev.PlayLedger.Viewer.Localization</c>）．
/// 引くのは画面を読み込むときの 1 回で，<see cref="Texts.Current"/> の言語になる．
/// </summary>
/// <param name="key">文言のキー．</param>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TextExtension(string key) : MarkupExtension
{
    /// <inheritdoc />
    public override object ProvideValue(IServiceProvider serviceProvider) => Texts.Current[key];
}
