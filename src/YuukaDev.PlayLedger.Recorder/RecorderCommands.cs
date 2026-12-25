using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Platform.Windows;

namespace YuukaDev.PlayLedger.Recorder;

/// <summary>
/// 1 回で終わるコマンドの中身．結果と注意を返すだけで，ダイアログは出さない
/// （入口の <see cref="Program"/> から切り離して，テストから直接呼べるようにしてある）．
/// </summary>
internal static class RecorderCommands
{
    /// <summary>
    /// 記録の設定を JSON から入れる（画面にない設定（自作のエミュレータの種類）を入れる道）．
    /// 動いている記録係は，次の周期でこの設定を読み直す．
    /// </summary>
    /// <param name="databasePath">データベースの場所．</param>
    /// <param name="json">設定の JSON．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    /// <param name="text">注意の文言．</param>
    public static CommandResult ApplySettings(string databasePath, string json, DateTimeOffset nowUtc, Localizer text)
    {
        using var db = PlayLedgerDatabase.Open(databasePath);
        var imported = new SettingsRepository(db).ImportRecorderSettings(json, nowUtc);
        var applied = imported.Settings;

        // 保存はしたうえで，書いたとおりには記録されないものを伝える．
        // 取り込むときに読み飛ばした書きかけの項目と，保存した設定のうち記録されないもの（種類の打ち間違い，見つからない場所）．
        return new CommandResult(
            $"WatchFolders: {applied.WatchFolders.Count}\nExcludedFolders: {applied.ExcludedFolders.Count}\nEmulators: {applied.Emulators.Count}",
            imported.Skipped.Concat(RecorderSettingsValidator.Validate(applied)).Select(warning => warning.Describe(text)).ToList());
    }

    /// <summary>自動起動に登録する．</summary>
    /// <param name="exePath">登録する exe（この記録係）の場所．</param>
    /// <param name="register">登録する処理．exe の場所を受け取る．</param>
    /// <param name="text">注意の文言．</param>
    public static CommandResult InstallAutostart(string exePath, Action<string> register, Localizer text)
    {
        register(exePath);

        // ビルドの出力先でも登録はする（開発中に試すことがある）．消えやすい場所だということは伝える．
        return new CommandResult(
            exePath,
            AutostartRegistrar.IsBuildOutputPath(exePath) ? [text["autostart.warning.build_output"]] : []);
    }

    /// <summary>
    /// 設定してある言語の文言を読む．データベースがまだない・開けないときは日本語にする．
    /// <para>
    /// 記録係は，これを起動のときの文言に使う．起動のあとも，設定の版の番号が変わるたびに，記録係が設定の言語を読み直し，
    /// 替わっていればトレイの文言を入れ替える．ここで読めなくても，読めるようになった周期で，設定の言語に直る．
    /// 開けない・読めないときは，原因を確かめられるように，ログに残す．
    /// </para>
    /// </summary>
    /// <param name="databasePath">データベースの場所．</param>
    /// <param name="log">ログに 1 行書く関数．</param>
    public static Localizer LoadText(string databasePath, Action<string> log)
    {
        try
        {
            // 言語を読むためだけにデータベースを作らない．まだなければ，言語の設定もない．
            if (!File.Exists(databasePath))
            {
                return Localizer.Load(Languages.Japanese);
            }

            using var db = PlayLedgerDatabase.Open(databasePath);
            return Localizer.Load(new SettingsRepository(db).GetLanguage());
        }
        catch (Exception e)
        {
            log($"error could not read the language setting; using Japanese: {e.Message}");
            return Localizer.Load(Languages.Japanese);
        }
    }
}
