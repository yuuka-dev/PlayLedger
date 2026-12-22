namespace YuukaDev.PlayLedger.Core.Recording;

/// <summary>記録係の既定値（設計書の値）．</summary>
public static class RecorderDefaults
{
    /// <summary>見張りの間隔．</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    /// <summary>Steam のライブラリを読み直す間隔．記録係を動かしたままゲームを入れた場合に備える．</summary>
    public static readonly TimeSpan SteamReloadInterval = TimeSpan.FromMinutes(10);

    /// <summary>
    /// 見張りがこの回数だけ続けて失敗したら，「記録できていない」と利用者に知らせる（見張りの間隔で約 1 分）．
    /// </summary>
    public const int FailuresBeforeWarning = 12;
}
