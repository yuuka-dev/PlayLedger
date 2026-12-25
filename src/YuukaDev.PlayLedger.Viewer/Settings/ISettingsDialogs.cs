namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// Windows の，選ぶ窓と確認の窓．UI のスレッドから呼ぶ（窓を出している間，呼んだスレッドは止まる）．
/// 窓は本物を出すので，節の裏側のテストでは，この窓口の代役に差し替える．
/// </summary>
public interface ISettingsDialogs
{
    /// <summary>フォルダを選ぶ窓を出す．取り消したら null．</summary>
    string? PickFolder();

    /// <summary>exe を選ぶ窓を出す．取り消したら null．</summary>
    /// <param name="filterLabel">ファイルの種類の欄に出す名前（「実行ファイル」）．</param>
    string? PickExe(string filterLabel);

    /// <summary>はい・いいえを聞く窓を出す．「はい」なら true．</summary>
    /// <param name="message">聞く文．</param>
    bool Confirm(string message);
}
