using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 記録の設定の節（裏側と画面）のテストが共有する，作りもの（日本語の文言，広すぎる場所の判定に渡す場所，設定，注意）．
/// （同じ作りものを，テストのクラスごとに写すと，片方だけ直したときに食い違うので，1 か所に置く．）
/// 場所は，実際の PC の場所ではなく，作りものにする．
/// </summary>
public static class SettingsTestData
{
    /// <summary>日本語の文言．画面の文言（<c>{l:Text キー}</c>）も，既定の日本語から引かれる．</summary>
    public static readonly Localizer Ja = Localizer.Load("ja");

    /// <summary>広すぎる場所の判定に渡す，PC ごとの場所（作りもの）．</summary>
    public static readonly BroadFolderRoots Roots = new(@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\Users\someone");

    /// <summary>
    /// 監視フォルダと除外フォルダを指定した設定．除外する exe は初期値のまま．
    /// （名前を <c>Settings</c> にしないのは，<c>using static</c> で取り込むと，名前空間 <c>YuukaDev.PlayLedger.Viewer.Settings</c> に見つかってしまい，関数として呼べないため．）
    /// </summary>
    /// <param name="watch">監視フォルダ．</param>
    /// <param name="excluded">除外フォルダ．</param>
    public static RecorderSettings SettingsOf(string[]? watch = null, string[]? excluded = null) =>
        RecorderSettings.Default with { WatchFolders = watch ?? [], ExcludedFolders = excluded ?? [] };

    /// <summary>監視フォルダが見つからない，という注意．</summary>
    /// <param name="folder">見つからないフォルダ．</param>
    public static SettingsWarning NotFound(string folder) => new(SettingsWarningKind.WatchFolderNotFound, folder);
}
