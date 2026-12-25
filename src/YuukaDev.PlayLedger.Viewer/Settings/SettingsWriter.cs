using System.IO;
using Microsoft.Data.Sqlite;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 画面からデータベースへ書く，ただ 1 つの道．開いて（なければ作る），書いて，閉じる．
/// 表示の設定（<see cref="DatabaseDisplaySettingsStore"/>）も，記録の設定（<see cref="DatabaseRecorderSettingsStore"/>）も，ここを通る
/// （どの例外を「保存できなかった」として受けるかが，入口ごとに食い違わないように，1 か所で決める）．
/// </summary>
internal static class SettingsWriter
{
    /// <summary>
    /// 開いて，書いて，閉じる．開けない・書けないときは，落とさずに，理由をログに 1 行残して false を返す．
    /// 書く処理の中で起きた，ここで受ける型の例外も，保存できなかったものとして扱う（書き込みの途中なら，まとまりごと捨てられる）．
    /// </summary>
    /// <param name="databasePath">データベースの場所．</param>
    /// <param name="log">ログに 1 行書く関数．</param>
    /// <param name="logHead">ログの 1 行の頭（「error 入口の名前:」）．あとに，例外の型と内容が続く．</param>
    /// <param name="write">開いた設定に書く処理．</param>
    /// <returns>書けたら true．</returns>
    public static bool TryWrite(string databasePath, Action<string> log, string logHead, Action<SettingsRepository> write)
    {
        try
        {
            // 握り続けない．記録係の入れ替えや，ファイルの差し替えを邪魔しないため，書くたびに開いて閉じる．
            using var db = PlayLedgerDatabase.Open(databasePath);
            write(new SettingsRepository(db));
            return true;
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // 開けない・書けない場合の例外だけを受ける（プログラムの誤りまで，保存できなかったことにして隠さない）．
            // 新しい版のプログラムが作ったデータベースは，Open が InvalidOperationException を投げるので，ここに入る（書かない）．
            log($"{logHead} {ReadFailure.Describe(e)}");
            return false;
        }
    }
}
