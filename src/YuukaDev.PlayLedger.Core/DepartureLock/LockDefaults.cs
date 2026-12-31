namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>出発ロックの，決まった値．</summary>
public static class LockDefaults
{
    /// <summary>ロックの長さの既定値（分）．</summary>
    public const int LockMinutes = 60;

    /// <summary>ロックの長さの下限（分）．</summary>
    public const int MinLockMinutes = 15;

    /// <summary>ロックの長さの上限（分）．</summary>
    public const int MaxLockMinutes = 180;

    /// <summary>締め切り（始まりの何分前に，その回を確定するか）の既定値（分）．</summary>
    public const int CutoffMinutes = 180;

    /// <summary>締め切りの下限（分）．</summary>
    public const int MinCutoffMinutes = 60;

    /// <summary>締め切りの上限（分）．</summary>
    public const int MaxCutoffMinutes = 1440;

    /// <summary>1 つの回で使える「1 分」の回数．</summary>
    public const int MinuteCount = 3;

    /// <summary>「1 分」の長さ．</summary>
    public static readonly TimeSpan MinuteLength = TimeSpan.FromSeconds(60);

    /// <summary>始まりのどれだけ前に，最初の知らせを出すか．</summary>
    public static readonly TimeSpan FirstNoticeLead = TimeSpan.FromMinutes(30);

    /// <summary>始まりのどれだけ前に，最後の知らせを出すか．</summary>
    public static readonly TimeSpan FinalNoticeLead = TimeSpan.FromMinutes(10);

    /// <summary>ロックの間の起動として終了させるのは，作られてから，この時間以内のプロセスだけ．</summary>
    public static readonly TimeSpan FreshLimit = TimeSpan.FromSeconds(30);

    /// <summary>排他の全画面が外れるのを待つ時間．</summary>
    public static readonly TimeSpan ExclusiveWait = TimeSpan.FromSeconds(5);

    /// <summary>排他の全画面で止められないでいる間に，音を鳴らす間隔．</summary>
    public static readonly TimeSpan BeepInterval = TimeSpan.FromSeconds(30);

    /// <summary>ほかのアプリも止めているかを，戻してからどれだけ後に確かめるか．</summary>
    public static readonly TimeSpan OtherHolderDelay = TimeSpan.FromSeconds(1);

    /// <summary>「1 分」を始めてから，この時間より前までは，ほかのアプリも止めていないかを確かめる．</summary>
    public static readonly TimeSpan MinuteOtherHolderLimit = TimeSpan.FromSeconds(3);

    /// <summary>全スレッドが止まっているかを調べる間隔．</summary>
    public static readonly TimeSpan ThreadCheckInterval = TimeSpan.FromSeconds(2);

    /// <summary>主ループが，この時間進まなければ，自分で異常終了する．</summary>
    public static readonly TimeSpan WatchdogLimit = TimeSpan.FromSeconds(30);

    /// <summary>非常口で，確定した回が終わっていないときに，待つ時間．</summary>
    public static readonly TimeSpan ReleaseWait = TimeSpan.FromSeconds(30);

    /// <summary>依頼を置いて，この時間応えがなければ，非常口が自分で戻す．</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    /// <summary>宣言の出発の時刻は，受け取った時刻から，この時間まで先にできる（ちょうどは可）．</summary>
    public static readonly TimeSpan DeclareMaxAhead = TimeSpan.FromHours(24);

    /// <summary>作られてから，この時間を超えた依頼は，取り込まずに消す．</summary>
    public static readonly TimeSpan RequestMaxAge = TimeSpan.FromSeconds(60);

    /// <summary>台帳の回数がこの値に達したプロセスは，それ以上，止め直さない．</summary>
    public const int MaxSuspendCount = 16;

    /// <summary>PC の終了の合図のあと，この時間は，止めない．</summary>
    public static readonly TimeSpan SessionEndingHold = TimeSpan.FromSeconds(60);

    /// <summary>回の始まりの，どれだけ前から，<see cref="RoundInterval"/> で見張るか．</summary>
    public static readonly TimeSpan RoundWatchLead = TimeSpan.FromMinutes(1);

    /// <summary>回の始まりの，どれだけ前から，<see cref="NearInterval"/> で見張るか．</summary>
    public static readonly TimeSpan NearWatchLead = TimeSpan.FromMinutes(31);

    /// <summary>回の始まりの <see cref="RoundWatchLead"/> 前から，終わりまでの，見張りの間隔．</summary>
    public static readonly TimeSpan RoundInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>始まりの <see cref="NearWatchLead"/> 前から <see cref="RoundWatchLead"/> 前までの，見張りの間隔．</summary>
    public static readonly TimeSpan NearInterval = TimeSpan.FromSeconds(2);

    /// <summary>宣言の回が続いている間の，見張りの間隔（曜日の回の短い間隔が当たるときは，そちら）．</summary>
    public static readonly TimeSpan DeclaredInterval = TimeSpan.FromSeconds(1);

    /// <summary>それ以外の，見張りの間隔．</summary>
    public static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(5);

    /// <summary>ほかに変化がないときに，心拍だけを書く間隔．</summary>
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(30);

    /// <summary>画面が，心拍がこの時間を超えて古ければ，止める役が生きていないと見る（<see cref="HeartbeatInterval"/> の 3 倍）．</summary>
    public static readonly TimeSpan HeartbeatStale = HeartbeatInterval * 3;

    /// <summary>データベースを開いて，設定の版の番号を読む間隔．</summary>
    public static readonly TimeSpan SettingsRefreshInterval = TimeSpan.FromSeconds(5);

    /// <summary>設定の版が変わらなくても，games 表を読み直す間隔．</summary>
    public static readonly TimeSpan GamesReloadInterval = TimeSpan.FromSeconds(60);

    /// <summary>1 周期の中で，操作と，結果の反映を繰り返す回数の上限．</summary>
    public const int MaxOperationRounds = 4;

    /// <summary>非常口で台帳を読めなかったときに，印の調べが済むのを待つ上限．</summary>
    public static readonly TimeSpan ReleaseMarkWait = TimeSpan.FromSeconds(5);

    /// <summary>非常口で印の調べが済むのを待つ間に，調べ直す間隔．</summary>
    public static readonly TimeSpan ReleaseMarkPollInterval = TimeSpan.FromMilliseconds(200);

    /// <summary>アンチチートの印の調べ直しの間隔．</summary>
    public static readonly TimeSpan MarkRescanInterval = TimeSpan.FromMinutes(10);

    /// <summary>アンチチートの印の 1 回の調べが，この時間を超えたら，やめる．</summary>
    public static readonly TimeSpan MarkScanTimeout = TimeSpan.FromSeconds(30);

    /// <summary>主ループが進んでいるかを，見張りが確かめる間隔．</summary>
    public static readonly TimeSpan WatchdogCheckInterval = TimeSpan.FromSeconds(5);

    /// <summary>非常口が，止める役が依頼を取り込んだかを見る間隔．</summary>
    public static readonly TimeSpan RequestPollInterval = TimeSpan.FromMilliseconds(200);

    /// <summary>非常口が，依頼が取り込まれたあと，戻し終わったか（台帳が空か）を見る間隔．</summary>
    public static readonly TimeSpan ResumeConfirmInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>非常口が，戻し終わるのを待つ上限．止める役の長いほうの周期（5 秒）で，1 回戻し直すのも含められる長さ．</summary>
    public static readonly TimeSpan ResumeConfirmWait = TimeSpan.FromSeconds(7);

    /// <summary>非常口が自分で戻すとき，台帳に残った分を戻し直す回数の上限．</summary>
    public const int TakeOverRetries = 5;

    /// <summary>非常口が自分で戻すとき，戻し直すまでの待ち．</summary>
    public static readonly TimeSpan TakeOverRetryInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>非常口が，固まった止める役を終わらせてから，多重起動の印を待つ上限．</summary>
    public static readonly TimeSpan TakeOverMutexWait = TimeSpan.FromSeconds(5);
}
