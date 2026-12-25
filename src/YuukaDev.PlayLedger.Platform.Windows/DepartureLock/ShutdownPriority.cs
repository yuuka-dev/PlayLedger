using System.Runtime.InteropServices;

namespace YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

/// <summary>PC の終了・サインアウトの合図が，このプロセスに届く順番．</summary>
public static class ShutdownPriority
{
    /// <summary>
    /// アプリが「先に終わる」ための範囲（0x300〜0x3FF）の，いちばん先．Windows は，値の大きいプロセスから順に終了を知らせる．
    /// 何もしないプロセス（多くのゲームを含む）は 0x280．
    /// </summary>
    private const uint BeforeOtherApplications = 0x3FF;

    /// <summary>
    /// このプロセスに，ほかのアプリより先に終了の合図が届くようにする
    /// （止めたゲームを，そのゲームに合図が届く前に戻し，応えられるようにするため）．
    /// </summary>
    /// <param name="error">できなかったときの，Windows のエラーの番号．できたら 0．</param>
    /// <returns>できたら true．できなくても，例外は投げない．</returns>
    public static bool TryNotifyBeforeGames(out int error)
    {
        var set = NativeMethods.SetProcessShutdownParameters(BeforeOtherApplications, 0);
        error = set ? 0 : Marshal.GetLastPInvokeError();
        return set;
    }
}
