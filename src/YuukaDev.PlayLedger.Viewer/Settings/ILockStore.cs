using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Settings;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>出発ロックの節が読むもの．</summary>
/// <param name="Settings">保存されている出発ロックの設定．まだ保存していない・読めないときは null．</param>
/// <param name="State">止める役の状態のファイルを読んだ結果．</param>
/// <param name="Games">games 表の全部のゲーム．</param>
/// <param name="DatabaseUnreadable">
/// データベースを読めなかったか（<paramref name="Settings"/> は null，<paramref name="Games"/> は空）．状態のファイルは別に読めるので，
/// 非常口などは出せる．
/// </param>
/// <param name="Emulators">記録の設定の，登録したエミュレータ．読めなかったときは null．</param>
/// <param name="EmulatorKinds">記録の設定の，足したエミュレータの種類（名前を引く）．読めなかったときは null．</param>
public sealed record LockStoreRead(
    LockSettings? Settings, LockStateRead State, IReadOnlyList<Game> Games, bool DatabaseUnreadable = false,
    IReadOnlyList<EmulatorRegistration>? Emulators = null, IReadOnlyList<EmulatorKind>? EmulatorKinds = null)
{
    /// <summary>
    /// 状態のファイルがあるのに読めなかったか．確定した回があるかが分からないので，切る・保存するは，しない．
    /// ファイルがない（まだ止める役を動かしたことがない）のは，含めない．
    /// </summary>
    public bool StateUnreadable => State is LockStateRead.Broken;
}

/// <summary>
/// 出発ロックの設定を読み書きし，状態とゲームの一覧を読む入口．
/// 同期の処理で，ほかの接続が書き込み中だと，しばらく戻らないことがあるので，UI のスレッドから呼ばない．
/// </summary>
public interface ILockStore
{
    /// <summary>
    /// 読む．データベースや状態のファイルを読めなくても，読めた分を返し，読めなかった印を立てる
    /// （<see cref="LockStoreRead.DatabaseUnreadable"/>，<see cref="LockStoreRead.StateUnreadable"/>．データベースの調子で，非常口を出せなくならないように）．
    /// 理由はログに残す．
    /// </summary>
    LockStoreRead Read();

    /// <summary>
    /// 1 回の書き込みで，いまの設定を読み，変更を当てて，保存する．画面が前に読んだ内容へではなく，保存するときに読んだ内容へ当てる．
    /// </summary>
    /// <param name="edit">
    /// いまの設定（まだ保存していないときは null）を受け取り，変えた設定を返す関数．書き込みを握ったまま呼ばれるので，軽い処理だけにする．
    /// null を返したら，保存しない（<see cref="SaveOutcome.NotSaved"/>）．
    /// </param>
    SaveOutcome TryUpdate(Func<LockSettings?, LockSettings?> edit);
}
