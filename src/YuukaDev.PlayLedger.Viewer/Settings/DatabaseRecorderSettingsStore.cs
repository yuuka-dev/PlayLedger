using System.IO;
using System.Runtime.ExceptionServices;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 記録の設定を，データベースから読み，データベースへ保存する．読むときも，保存するときも，そのたびに開いて，閉じる（接続を持ち続けない）．
/// 読むときは読み取り専用で開き，ファイルもフォルダも作らない．保存するときは，データベースがなければ作る（当たらない変更では，作らない）．
/// 画面がデータベースへ書く入口の 1 つ（もう 1 つは，表示の設定の <see cref="DatabaseDisplaySettingsStore"/>．どちらも <see cref="SettingsWriter"/> を通る）．
/// ほかの接続が書き込み中のときは，待ちの上限（5 秒）まで待ってから，保存できなかったものとして返す．
/// </summary>
/// <param name="databasePath">データベースの場所．</param>
/// <param name="time">保存する時刻を取る時計．</param>
/// <param name="log">ログに 1 行書く関数．</param>
/// <param name="validate">
/// 読んだ設定の注意点を作る関数．渡さなければ，実際のフォルダとファイルを見る <see cref="RecorderSettingsValidator.Validate(RecorderSettings)"/>．
/// 読んだあとに，データベースを閉じてから呼ぶ（保存のときは呼ばない）．
/// </param>
public sealed class DatabaseRecorderSettingsStore(
    string databasePath,
    TimeProvider time,
    Action<string> log,
    Func<RecorderSettings, IReadOnlyList<SettingsWarning>>? validate = null) : IRecorderSettingsStore
{
    /// <summary>ログの 1 行の頭．あとに，例外の型と内容が続く．</summary>
    private const string LogHead = "error recorder settings:";

    private readonly Func<RecorderSettings, IReadOnlyList<SettingsWarning>> _validate = validate ?? RecorderSettingsValidator.Validate;

    /// <inheritdoc />
    public RecorderSettingsRead Read()
    {
        RecorderSettings settings;
        try
        {
            // 握り続けない．記録係の入れ替えや，ファイルの差し替えを邪魔しないため，読むたびに開いて閉じる．
            using var db = PlayLedgerDatabase.OpenReadOnly(databasePath);
            settings = db is null ? RecorderSettings.Default : new SettingsRepository(db).LoadRecorderSettings();
        }
        catch (Exception e) when (ReadFailure.Is(e))
        {
            // 版の違うデータベース（OpenReadOnly が投げる専用の例外）も，ここに入る．
            // どの例外を「読めなかった」とするかは，日の画面の読み元と同じ（ReadFailure.Is）．それ以外の例外は，外へ出す．
            log($"{LogHead} {ReadFailure.Describe(e)}");
            return new RecorderSettingsRead.Failed();
        }

        // 注意づくりは，データベースを閉じたあとで行う．フォルダやファイルがあるかの確認は，
        // ネットワークの場所などで時間がかかることがあり，その間，ファイルを握らないようにする．
        return new RecorderSettingsRead.Loaded(settings, _validate(settings));
    }

    /// <inheritdoc />
    public UpdateResult TryUpdate(Func<RecorderSettings, EditResult> edit)
    {
        // データベースがまだないときは，当たらない変更でファイルやフォルダを作らないように，開く前に当ててみる．
        // 当てる相手は，そのとき Read が返すのと同じ既定の設定．当たるなら，下で，開いて読み直した設定に当て直して保存する
        // （当ててみた結果は使わない）．
        if (!File.Exists(databasePath))
        {
            var trial = edit(RecorderSettings.Default);
            if (!trial.Applied)
            {
                return new UpdateResult(SaveOutcome.NotSaved, trial.Rejection);
            }
        }

        EditResult? edited = null;
        ExceptionDispatchInfo? editFailure = null;
        var saved = false;

        var written = SettingsWriter.TryWrite(
            databasePath,
            log,
            LogHead,
            repository => saved = repository.UpdateRecorderSettings(
                current =>
                {
                    // 書き込みロックを持ったまま呼ばれる．記録係の書き込みを待たせるので，変更を当てるだけにする
                    // （ログ，フォルダやファイルの確認，注意づくりは，ここでしない）．
                    try
                    {
                        edited = edit(current);
                    }
                    catch (Exception e)
                    {
                        // 変更を当てる関数の例外は，データベースの側の失敗ではない．SettingsWriter に受けさせると，
                        // 受ける 4 つの型（InvalidOperationException など）が，保存できなかったことにされて隠れる．
                        // そのため，ここで取っておいて，書き込みを捨て（null を返す），データベースを閉じたあとで投げ直す．
                        editFailure = ExceptionDispatchInfo.Capture(e);
                        return null;
                    }

                    return edited.Applied ? edited.Settings : null;
                },
                time.GetUtcNow()));

        // プログラムの誤りは，保存できなかったこととは別に，そのまま外へ出す（元のスタックトレースを保つ）．
        editFailure?.Throw();

        if (!written)
        {
            return new UpdateResult(SaveOutcome.Failed, EditRejection.None);
        }

        return saved
            ? new UpdateResult(SaveOutcome.Saved, EditRejection.None)
            : new UpdateResult(SaveOutcome.NotSaved, edited?.Rejection ?? EditRejection.None);
    }
}
