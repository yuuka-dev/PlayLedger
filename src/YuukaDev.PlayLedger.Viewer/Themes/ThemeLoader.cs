using System.Windows;

namespace YuukaDev.PlayLedger.Viewer.Themes;

/// <summary>
/// 色の一覧（テーマ）を読み込む．色の名前と値は <c>Themes/{名前}.xaml</c> に 1 つにまとめてあり，画面は名前で参照する．
/// </summary>
public static class ThemeLoader
{
    /// <summary>ダークのテーマの名前．</summary>
    public const string Dark = "Dark";

    /// <summary>
    /// 色の一覧（名前と値）を読み込む．呼ぶたびに新しい一覧を作る．
    /// <c>Application</c> のインスタンスがなくても読める（テストで使う）．
    /// </summary>
    /// <param name="name">テーマの名前（<see cref="Dark"/> など）．</param>
    public static ResourceDictionary Load(string name) =>
        (ResourceDictionary)Application.LoadComponent(
            new Uri($"/YuukaDev.PlayLedger.Viewer;component/Themes/{name}.xaml", UriKind.Relative));
}
