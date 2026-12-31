using System.IO;
using System.Runtime.ExceptionServices;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 出発ロックの設定を，データベースから読み，データベースへ保存する．状態は，止める役の状態のファイルから読む（書くのは，止める役だけ）．
/// データベースは，読むときも保存するときも，そのたびに開いて閉じる（記録の設定の入口 <see cref="DatabaseRecorderSettingsStore"/> と同じ）．
/// </summary>
/// <param name="databasePath">データベースの場所．</param>
/// <param name="statePath">止める役の状態のファイルの場所．</param>
/// <param name="time">保存する時刻を取る時計．</param>
/// <param name="log">ログに 1 行書く関数．</param>
public sealed class DatabaseLockStore(string databasePath, string statePath, TimeProvider time, Action<string> log) : ILockStore
{
    /// <summary>設定の表を読み書きできなかったときの，ログの 1 行の頭．あとに，例外の型と内容が続く．</summary>
    private const string LogHead = "error lock settings:";

    /// <summary>状態のファイルを読めなかったときの，ログの 1 行の頭．</summary>
    private const string StateLogHead = "error lock state:";

    /// <summary>
    /// 読む．データベースのファイルがなければ（スキーマがまだなければ），まだ設定がないものとして返す．
    /// データベースを読めなければ，<see cref="LockStoreRead.DatabaseUnreadable"/> を立てて返す．どちらでも，状態のファイルは読んで返す．
    /// 読めなかったことは，ログに残す．
    /// </summary>
    public LockStoreRead Read()
    {
        // 状態のファイルは，先に読む．データベースの調子が悪くても，非常口を出せるように．
        var state = new LockStateFile(statePath).Load();
        if (state is LockStateRead.Broken broken)
        {
            log($"{StateLogHead} {broken.Reason}");
        }

        try
        {
            using var db = PlayLedgerDatabase.OpenReadOnly(databasePath);
            if (db is null)
            {
                return new LockStoreRead(null, state, []);
            }

            var repository = new SettingsRepository(db);
            var settings = repository.LoadLockSettings();
            if (settings is LockSettingsRead.Broken brokenSettings)
            {
                log($"{LogHead} {brokenSettings.Reason}");
            }

            var recorder = repository.LoadRecorderSettings();
            return new LockStoreRead(
                (settings as LockSettingsRead.Loaded)?.Settings, state, new GameRepository(db).GetAll(),
                Emulators: recorder.Emulators, EmulatorKinds: recorder.CustomEmulatorKinds);
        }
        catch (Exception e) when (ReadFailure.Is(e))
        {
            log($"{LogHead} {ReadFailure.Describe(e)}");
            return new LockStoreRead(null, state, [], DatabaseUnreadable: true);
        }
    }

    /// <inheritdoc />
    public SaveOutcome TryUpdate(Func<LockSettings?, LockSettings?> edit)
    {
        // 当たらない変更で，まだないデータベースのファイルやフォルダを作らない．
        if (!File.Exists(databasePath) && edit(null) is null)
        {
            return SaveOutcome.NotSaved;
        }

        ExceptionDispatchInfo? editFailure = null;
        var saved = false;

        var written = SettingsWriter.TryWrite(
            databasePath,
            log,
            LogHead,
            repository => saved = repository.UpdateLockSettings(
                current =>
                {
                    // 変更を当てる関数の例外は，データベースの側の失敗ではないので，SettingsWriter に受けさせず，
                    // ここで取っておいて書き込みを捨て，データベースを閉じたあとで投げ直す（DatabaseRecorderSettingsStore と同じ）．
                    try
                    {
                        return edit(current);
                    }
                    catch (Exception e)
                    {
                        editFailure = ExceptionDispatchInfo.Capture(e);
                        return null;
                    }
                },
                time.GetUtcNow()));

        editFailure?.Throw();

        if (!written)
        {
            return SaveOutcome.Failed;
        }

        return saved ? SaveOutcome.Saved : SaveOutcome.NotSaved;
    }
}
