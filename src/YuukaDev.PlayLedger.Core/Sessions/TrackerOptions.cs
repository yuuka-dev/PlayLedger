namespace YuukaDev.PlayLedger.Core.Sessions;

/// <summary>セッションの追跡で使う時間の決まり．</summary>
public sealed record TrackerOptions
{
    /// <summary>決まりを作る．</summary>
    /// <param name="mergeGap">同じゲームがこの時間以内に戻ってきたら，同じセッションとしてつなぐ．</param>
    /// <param name="sleepGap">
    /// 前回の見張りから時刻がこの時間を超えて飛んだら（進んでも戻っても），前回とつながっていないとみなす．
    /// 進んだのはスリープから戻ったとき，戻ったのは時計が直されたとき．
    /// </param>
    /// <param name="heartbeatInterval">「最後に確認した時刻」を書き込む間隔．</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="sleepGap"/> が <paramref name="mergeGap"/> 以下．
    /// この場合，スリープで切ったセッションがすぐつなぎ直されてしまう．
    /// </exception>
    public TrackerOptions(TimeSpan mergeGap, TimeSpan sleepGap, TimeSpan heartbeatInterval)
    {
        if (sleepGap <= mergeGap)
        {
            throw new ArgumentException("スリープとみなす間隔は，つなぐ間隔より長くしてください．", nameof(sleepGap));
        }

        MergeGap = mergeGap;
        SleepGap = sleepGap;
        HeartbeatInterval = heartbeatInterval;
    }

    /// <summary>設計書の値: つなぐ間隔 60 秒，スリープとみなす間隔 90 秒，書き込み間隔 30 秒．</summary>
    public static TrackerOptions Default { get; } = new(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(30));

    /// <summary>同じゲームがこの時間以内に戻ってきたら，同じセッションとしてつなぐ．</summary>
    public TimeSpan MergeGap { get; }

    /// <summary>前回の見張りから時刻がこの時間を超えて飛んだら（進んでも戻っても），前回とつながっていないとみなす．</summary>
    public TimeSpan SleepGap { get; }

    /// <summary>「最後に確認した時刻」を書き込む間隔．</summary>
    public TimeSpan HeartbeatInterval { get; }
}
