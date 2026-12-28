using System.IO;
using Microsoft.Data.Sqlite;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary>
/// データベースを読むときに起きる例外のうち，「読めなかった」として扱うもの（画面を落とさず，結果として返し，ログに残す）の見分け方．
/// 読む場所が複数あっても（起動のときに言語とテーマを読む <see cref="ViewerStartup"/>，日，週・月，年間ハイライトの画面の読み元
/// （どれも <see cref="DatabaseReportLoader"/> を通る），記録の設定と出発ロックの設定の読み込み），
/// どの例外を「読めなかった」とするかは，ここ 1 か所で決める．
/// 書く側（画面からデータベースへ書く道の <see cref="Settings.SettingsWriter"/>．表示の設定も記録の設定も通る）も，保存できなかった理由をログに残すときは，
/// ここの <see cref="Describe"/> で行を作る（どの例外を受けるかは，書く側が自分で決める）．
/// </summary>
internal static class ReadFailure
{
    /// <summary>
    /// 「読めなかった」として扱う例外か．
    /// ファイルやデータベースの問題（<see cref="SqliteException"/>，<see cref="IOException"/>，<see cref="UnauthorizedAccessException"/>，
    /// <see cref="InvalidOperationException"/>，版の違い）に加えて，データの中の値が範囲外・形が違うときに出る例外
    /// （日時に直せない大きさの値などの <see cref="ArgumentException"/>（<see cref="ArgumentOutOfRangeException"/> を含む），
    /// <see cref="FormatException"/>，<see cref="InvalidCastException"/>，<see cref="OverflowException"/>）も含める．
    /// 手で直した記録や，<c>--database</c> で指した確認用のデータには，記録係が書かない値が入りうるため．
    /// <see cref="Exception"/> 全部は含めない（プログラムの誤りまで，読めなかったことにして隠さない）．
    /// </summary>
    /// <param name="exception">起きた例外．</param>
    public static bool Is(Exception exception) =>
        exception is SqliteException
            or IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or DatabaseVersionMismatchException
            or ArgumentException
            or FormatException
            or InvalidCastException
            or OverflowException;

    /// <summary>ログに書く 1 行の，例外の部分（「型: 内容」）．型を残すので，内容だけでは分からない原因（範囲外の値など）も辿れる．</summary>
    /// <param name="exception">起きた例外．</param>
    public static string Describe(Exception exception) => $"{exception.GetType().Name}: {exception.Message}";
}
