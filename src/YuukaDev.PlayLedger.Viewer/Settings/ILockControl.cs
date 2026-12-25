namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 出発ロックの止める役と，その自動起動への窓口．どの呼び出しも，Windows のプログラムを起こしたり，ファイルを見たりするので，UI のスレッドから呼ばない．
/// 「出発ロック」の節の裏側（<see cref="LockSectionViewModel"/>）が使う．テストは代役を使う（テストから，本物の自動起動のタスクや，止める役に触らないため）．
/// </summary>
public interface ILockControl
{
    /// <summary>止める役の exe が，画面と同じフォルダにあるか．</summary>
    bool LockExeExists();

    /// <summary>自動起動が登録されているか．調べられなかったときは null（理由はログに残す）．</summary>
    bool? IsAutostartInstalled();

    /// <summary>自動起動を登録する．できなければ false（理由はログに残す）．</summary>
    bool TryInstallAutostart();

    /// <summary>自動起動を解除する．できなければ false（理由はログに残す）．</summary>
    bool TryUninstallAutostart();

    /// <summary>止める役が動いているか（多重起動の印があるか）．</summary>
    bool IsRunning();

    /// <summary>止める役を，引数なしで起こす．できなければ false（理由はログに残す）．起こしたプロセスの終了は待たない．</summary>
    bool TryStart();

    /// <summary>
    /// 止める役に，終わるよう頼む（依頼のファイルを置く）．置けなければ false（理由はログに残す）．
    /// 止める役が終わるのは待たない．確定した回が終わっていないあいだは，止める役が断る．
    /// </summary>
    bool TryRequestQuit();

    /// <summary>非常口（<c>--release</c>）で，止める役の exe を起こす．できなければ false（理由はログに残す）．終了は待たない．</summary>
    bool TryStartRelease();
}
