namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 記録係と，自動起動への窓口．どの呼び出しも，Windows のプログラムを起こしたり，ファイルを見たりするので，UI のスレッドから呼ばない．
/// 「起動」の節の裏側（<see cref="StartupSectionViewModel"/>）が使う．本物は <see cref="WindowsRecorderControl"/>，テストは代役を使う
/// （テストから，本物の自動起動のタスクや，記録係に触らないため）．
/// </summary>
public interface IRecorderControl
{
    /// <summary>記録係の exe が，画面と同じフォルダにあるか．</summary>
    bool RecorderExeExists();

    /// <summary>その exe が，ビルドの出力先（<c>bin</c> や <c>obj</c> の下の <c>Debug</c>／<c>Release</c>）にあるか．</summary>
    bool IsBuildOutput();

    /// <summary>
    /// 自動起動が登録されているか．登録されている → true，登録されていない → false．
    /// 調べられなかった（Windows のプログラム（schtasks）を起こせない，時間内に終わらない）ときは null（理由はログに残す）．
    /// </summary>
    bool? IsAutostartInstalled();

    /// <summary>自動起動を登録する．できなければ false（理由はログに残す）．</summary>
    bool TryInstallAutostart();

    /// <summary>自動起動を解除する．できなければ false（理由はログに残す）．</summary>
    bool TryUninstallAutostart();

    /// <summary>記録係が動いているか（多重起動の印があるか）．</summary>
    bool IsRecorderRunning();

    /// <summary>記録係を，引数なしで起こす．できなければ false（理由はログに残す）．起こしたプロセスの終了は待たない．</summary>
    bool TryStartRecorder();
}
