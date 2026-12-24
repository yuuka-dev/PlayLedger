using System.IO;
using Microsoft.Data.Sqlite;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 表示の設定をデータベースに保存する．保存のたびに開いて，閉じる（接続を持ち続けない）．データベースがなければ，作る．
/// 画面がデータベースへ書く，ただ 1 つの入口（それ以外の読み元は，読み取り専用で開く）．
/// ほかの接続が書き込み中のときは，待ちの上限（5 秒）まで待ってから，保存できなかったものとして返す．
/// </summary>
/// <param name="databasePath">データベースの場所．</param>
/// <param name="time">保存する時刻を取る時計．</param>
/// <param name="log">ログに 1 行書く関数．</param>
public sealed class DatabaseDisplaySettingsStore(string databasePath, TimeProvider time, Action<string> log) : IDisplaySettingsStore
{
    /// <inheritdoc />
    public bool TrySaveLanguage(string languageId) =>
        TrySave(settings => settings.SetLanguage(languageId, time.GetUtcNow()));

    /// <inheritdoc />
    public bool TrySaveTheme(string themeId) =>
        TrySave(settings => settings.SetTheme(themeId, time.GetUtcNow()));

    /// <summary>開いて，書いて，閉じる．開けない・書けないときは，落とさずに，理由をログに残して false を返す．</summary>
    /// <param name="save">開いた設定に書く処理．</param>
    private bool TrySave(Action<SettingsRepository> save)
    {
        try
        {
            // 握り続けない．記録係の入れ替えや，ファイルの差し替えを邪魔しないため，保存のたびに開いて閉じる．
            using var db = PlayLedgerDatabase.Open(databasePath);
            save(new SettingsRepository(db));
            return true;
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // 開けない・書けない場合の例外だけを受ける（プログラムの誤りまで，保存できなかったことにして隠さない）．
            // 新しい版のプログラムが作ったデータベースは，Open が InvalidOperationException を投げるので，ここに入る（書かない）．
            log($"error display settings: {ReadFailure.Describe(e)}");
            return false;
        }
    }
}
