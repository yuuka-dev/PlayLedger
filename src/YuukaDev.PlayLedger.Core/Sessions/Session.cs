namespace YuukaDev.PlayLedger.Core.Sessions;

/// <summary>記録がどこから来たか．値はデータベースに保存するので変えない．</summary>
public enum SessionOrigin
{
    /// <summary>記録係が自動で記録した．</summary>
    Recorded = 0,

    /// <summary>ユーザーが手で足した・直した．</summary>
    Manual = 1,
}

/// <summary>ゲームを起動してから終了するまでの 1 回分．</summary>
/// <param name="Id">データベースの ID．</param>
/// <param name="GameId">ゲームの ID．</param>
/// <param name="StartUtc">開始．</param>
/// <param name="EndUtc">終了．まだ動いている間は null．</param>
/// <param name="LastSeenUtc">動いているのを最後に確認した時刻．記録係が落ちたときの終了の代わりに使う．</param>
/// <param name="Origin">記録がどこから来たか．</param>
public sealed record Session(long Id, long GameId, DateTimeOffset StartUtc, DateTimeOffset? EndUtc, DateTimeOffset LastSeenUtc, SessionOrigin Origin);
