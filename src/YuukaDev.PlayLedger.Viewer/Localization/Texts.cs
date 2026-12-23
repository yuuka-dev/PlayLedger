using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.Viewer.Localization;

/// <summary>画面が使う文言．起動時に 1 回入れる．既定は日本語．</summary>
public static class Texts
{
    /// <summary>
    /// 画面が使う文言．起動時に，選んだ言語のものを入れる．
    /// XAML の <see cref="TextExtension"/> は，画面を読み込むときにここから引くので，画面を作る前に入れる．
    /// </summary>
    public static Localizer Current { get; set; } = Localizer.Load(Languages.Japanese);
}
