using YuukaDev.PlayLedger.Core;
using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Platform.Windows;

namespace YuukaDev.PlayLedger.Recorder;

/// <summary>
/// 「記録を止めて終了」の印の扱い．止めたときのログオン時刻を書き，起動時に同じログオンかを確かめる．
/// <para>
/// 書く側（トレイのメニュー）と確かめる側（タスクスケジューラからの起動）が，
/// 同じ印の場所と同じログオン時刻の取り方を使うよう，1 つにまとめてある．
/// 片方だけが別の値（いまの時刻など）を使うと，止めたのに 1 分以内に記録係が戻ってくる．
/// </para>
/// </summary>
/// <param name="markerPath">印のファイルの場所．</param>
/// <param name="logonTimeUtc">いまのログオン時刻を返す関数．わからなければ null を返す．</param>
internal sealed class StopSwitch(string markerPath, Func<DateTimeOffset?> logonTimeUtc)
{
    /// <summary>実物．利用者のフォルダの印と，Windows のログオン時刻を使う．</summary>
    public static StopSwitch ForThisLogon() => new(AppPaths.StopMarkerPath, LogonSession.TryGetLogonTimeUtc);

    /// <summary>
    /// 「このログオンの間は記録を止める」ことを残す．
    /// 残せなかったら，その理由（ログに書く文）を返す．残せたら null．
    /// </summary>
    public string? TryStop()
    {
        if (logonTimeUtc() is not { } logon)
        {
            // 書いても，次の起動で同じログオンかどうかを確かめられない．
            return "could not read the logon time";
        }

        return StopMarker.TryWrite(markerPath, logon) ? null : "could not write the stop marker";
    }

    /// <summary>
    /// 同じログオンの間に止められていて，止めたままにするべきか．
    /// いまのログオン時刻がわからないときは false（記録が黙って止まったままになるのを避ける）．
    /// </summary>
    public bool IsStopped() => StopMarker.ShouldStayStopped(StopMarker.Read(markerPath), logonTimeUtc());

    /// <summary>印を消す（手動の起動のとき）．消せなかったら false．</summary>
    public bool TryClear() => StopMarker.TryClear(markerPath);

    /// <summary>
    /// 起動時に，記録を始めてよいかを決める．
    /// <list type="bullet">
    /// <item><description>タスクスケジューラからの起動: 同じログオンの間に止められていたら，始めない．</description></item>
    /// <item><description>手動の起動: 印を消して始める（消せなくても始める）．</description></item>
    /// <item><description>どちらの起動でも，ほかの記録係が動いていたら，始めない．</description></item>
    /// </list>
    /// 印の確認と多重起動の確認の順番（印 → 多重起動 → もう一度，印）も，ここで決める．
    /// </summary>
    /// <param name="scheduled">タスクスケジューラからの起動か．</param>
    /// <param name="becomeOnlyInstance">
    /// 多重起動の確認．ほかの記録係が動いていなければ，この記録係を「動いている 1 つ」にして true を返す．
    /// </param>
    /// <param name="log">ログに 1 行書く関数．</param>
    public bool MayStart(bool scheduled, Func<bool> becomeOnlyInstance, Action<string> log)
    {
        if (scheduled)
        {
            // ユーザーが「記録を止めて終了」を選んだあとは，次のログオンまで起動し直さない．
            // ここで終われば，多重起動の確認には触れない
            // （触れると，同時に来た手動の起動を「すでに動いている」として追い返してしまう）．
            if (IsStopped())
            {
                return false;
            }
        }
        else if (!TryClear())
        {
            // 手動の起動は印を見ないので，このまま始める．
            log("error could not clear the stop marker");
        }

        if (!becomeOnlyInstance())
        {
            // すでに動いている．
            return false;
        }

        // タスクスケジューラからの起動では，印をもう一度確かめる．
        // 最初に確かめてからここまでの間に，動いていた記録係が「記録を止めて終了」で終わっていることがある
        // （そのまま始めると，止めたのに，同じログオンの間に戻ってくる）．
        // ここでは，ほかの記録係は動いていないので，このあとで印が書かれることはない．
        return !(scheduled && IsStopped());
    }
}
