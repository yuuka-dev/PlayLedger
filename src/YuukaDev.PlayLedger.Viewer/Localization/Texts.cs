using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.Viewer.Localization;

/// <summary>画面が使う文言．起動時に入れ，言語を替えたときに入れ替える（入れるのは <see cref="ViewerComposer"/>）．既定は日本語．</summary>
public static class Texts
{
    /// <summary>
    /// 画面が使う文言．起動時に，選んだ言語のものを入れ，言語を替えたときは，新しい言語のものに入れ替える．
    /// XAML の <see cref="TextExtension"/> は，画面を読み込むときにここから引くので，画面を作る（作り直す）前に入れる．
    /// 入れ替えても，いまある画面の文言は替わらない．言語を替えたときは，画面を作り直して，新しい言語で引き直す．
    /// </summary>
    public static Localizer Current { get; set; } = Localizer.Load(Languages.Japanese);
}
