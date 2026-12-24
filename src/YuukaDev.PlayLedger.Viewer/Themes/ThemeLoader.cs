using System.Windows;

namespace YuukaDev.PlayLedger.Viewer.Themes;

/// <summary>選べるテーマ 1 つ．</summary>
/// <param name="Id">設定に保存する名前．</param>
/// <param name="ResourceName">色の一覧のファイルの名前（<c>Themes/{ResourceName}.xaml</c>）．</param>
/// <param name="NameKey">画面に出す名前の，文言のキー．</param>
public sealed record ThemeInfo(string Id, string ResourceName, string NameKey);

/// <summary>
/// 色の一覧（テーマ）を読み込む．色の名前と値は <c>Themes/{名前}.xaml</c> に 1 つにまとめてあり，画面は名前で参照する．
/// 選べるテーマの一覧（<see cref="All"/>）と，設定に保存した名前から探す入口（<see cref="Find"/>）も持つ．
/// </summary>
public static class ThemeLoader
{
    /// <summary>ダークのテーマの，色の一覧のファイルの名前（<see cref="ThemeInfo.ResourceName"/>）．</summary>
    public const string Dark = "Dark";

    /// <summary>既定のテーマの ID．</summary>
    public const string DefaultId = "dark";

    /// <summary>
    /// <see cref="Load"/> を，同時には 1 つだけ動かすための鍵．
    /// WPF は，同じ XAML を複数のスレッドから同時に読むと，内部の一覧（<c>System.IO.Packaging.PackagePart</c> の読み出しの記録）が壊れて，
    /// <see cref="ArgumentOutOfRangeException"/> で落ちることがある．画面は UI スレッドからしか呼ばないが，
    /// テストは，いくつものテストのクラスが，別々のスレッドから，同じテーマを同時に読む．
    /// </summary>
    private static readonly Lock LoadGate = new();

    /// <summary>選べるテーマ．設定の画面に出す順．</summary>
    public static IReadOnlyList<ThemeInfo> All { get; } =
    [
        new ThemeInfo("dark", Dark, "viewer.theme.dark"),
        new ThemeInfo("white", "White", "viewer.theme.white"),
        new ThemeInfo("menhera-pink", "MenheraPink", "viewer.theme.menhera_pink"),
        new ThemeInfo("jirai", "Jirai", "viewer.theme.jirai"),
    ];

    /// <summary>ID からテーマを探す．知らない ID と null は，既定（ダーク）．大文字小文字は区別しない．</summary>
    /// <param name="id">設定に保存した名前（<see cref="ThemeInfo.Id"/>）．</param>
    public static ThemeInfo Find(string? id) =>
        All.FirstOrDefault(theme => string.Equals(theme.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? All.First(theme => theme.Id == DefaultId);

    /// <summary>
    /// 色の一覧（名前と値）を読み込む．呼ぶたびに新しい一覧を作る．
    /// <c>Application</c> のインスタンスがなくても読める（テストで使う）．
    /// どのスレッドから呼んでもよい（同時に呼ばれたときは，1 つずつ読む）．
    /// </summary>
    /// <param name="name">色の一覧のファイルの名前（<see cref="ThemeInfo.ResourceName"/>．<see cref="Dark"/> など）．</param>
    public static ResourceDictionary Load(string name)
    {
        lock (LoadGate)
        {
            return (ResourceDictionary)Application.LoadComponent(
                new Uri($"/YuukaDev.PlayLedger.Viewer;component/Themes/{name}.xaml", UriKind.Relative));
        }
    }
}
