using System.Windows.Markup;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.Viewer.Localization;

/// <summary>
/// XAML から文言を引く．<c>{l:Text viewer.day.today}</c> と書く（<c>l</c> は <c>clr-namespace:YuukaDev.PlayLedger.Viewer.Localization</c>）．
/// 引くのは画面を読み込むときの 1 回で，そのときの <see cref="Texts.Current"/> の言語になる．
/// 言語を替えたときは，画面を作り直す（<see cref="ViewerComposer"/>）ので，作り直した画面が，新しい言語で引き直す．
/// </summary>
/// <param name="key">文言のキー．</param>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TextExtension(string key) : MarkupExtension
{
    /// <summary>引く元の文言．null なら <see cref="Texts.Current"/>．</summary>
    private readonly Localizer? _text;

    /// <summary>
    /// 引く元の文言を指定して作る．<see cref="Texts.Current"/>（プロセス全体のもの）を書き換えずに，ほかの言語で確かめるための入口．
    /// 並行して動く，ほかのテストの日本語の期待を壊さない．
    /// </summary>
    /// <param name="key">文言のキー．</param>
    /// <param name="text">引く元の文言．</param>
    internal TextExtension(string key, Localizer text)
        : this(key) => _text = text;

    /// <inheritdoc />
    public override object ProvideValue(IServiceProvider serviceProvider) => (_text ?? Texts.Current)[key];
}
