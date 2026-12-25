using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 表示の設定をデータベースに保存する．保存のたびに開いて，閉じる（接続を持ち続けない）．データベースがなければ，作る．
/// 画面がデータベースへ書く入口の 1 つ（もう 1 つは，記録の設定の <see cref="DatabaseRecorderSettingsStore"/>．どちらも <see cref="SettingsWriter"/> を通る．
/// それ以外の読み元は，読み取り専用で開く）．
/// ほかの接続が書き込み中のときは，待ちの上限（5 秒）まで待ってから，保存できなかったものとして返す．
/// </summary>
/// <param name="databasePath">データベースの場所．</param>
/// <param name="time">保存する時刻を取る時計．</param>
/// <param name="log">ログに 1 行書く関数．</param>
public sealed class DatabaseDisplaySettingsStore(string databasePath, TimeProvider time, Action<string> log) : IDisplaySettingsStore
{
    /// <summary>ログの 1 行の頭．あとに，例外の型と内容が続く．</summary>
    private const string LogHead = "error display settings:";

    /// <inheritdoc />
    public bool TrySaveLanguage(string languageId) =>
        TrySave(settings => settings.SetLanguage(languageId, time.GetUtcNow()));

    /// <inheritdoc />
    public bool TrySaveTheme(string themeId) =>
        TrySave(settings => settings.SetTheme(themeId, time.GetUtcNow()));

    /// <summary>開いて，書いて，閉じる．開けない・書けないときは，落とさずに，理由をログに残して false を返す（<see cref="SettingsWriter"/>）．</summary>
    /// <param name="save">開いた設定に書く処理．</param>
    private bool TrySave(Action<SettingsRepository> save) => SettingsWriter.TryWrite(databasePath, log, LogHead, save);
}
