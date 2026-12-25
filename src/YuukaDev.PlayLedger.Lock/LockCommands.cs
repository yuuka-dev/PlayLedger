using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Lifecycle;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Platform.Windows;

namespace YuukaDev.PlayLedger.DepartureLock;

/// <summary>
/// 1 回で終わるコマンドの中身と，止める役を組み立てる小さな部品．ダイアログは出さない
/// （入口の <see cref="Program"/> から切り離して，テストから直接呼べるようにしてある）．
/// </summary>
internal static class LockCommands
{
    private const string RecorderExeName = "YuukaDev.PlayLedger.Recorder.exe";
    private const string ViewerExeName = "YuukaDev.PlayLedger.Viewer.exe";

    /// <summary>出発ロックの設定を JSON から入れる（画面を通さずに設定を入れる道）．動いている止める役は，5 秒以内に読み直す．</summary>
    /// <param name="databasePath">データベースの場所．</param>
    /// <param name="json">設定の JSON．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    /// <param name="text">注意の文言（いまは，注意はない）．</param>
    /// <exception cref="FormatException">読めない，または正しくない．この場合，いまの設定は変えない．</exception>
    public static CommandResult ApplySettings(string databasePath, string json, DateTimeOffset nowUtc, Localizer text)
    {
        using var db = PlayLedgerDatabase.Open(databasePath);
        var settings = new SettingsRepository(db);
        settings.ImportLockSettings(json, nowUtc);

        // 取り込めなければ，ここまで来ない（例外になる）．
        var applied = ((LockSettingsRead.Loaded)settings.LoadLockSettings()).Settings;
        return new CommandResult(
            $"Weekly: {applied.Weekly.Count}\nOverrides: {applied.Overrides.Count}\nAiGames: {applied.AiGames.Count}", []);
    }

    /// <summary>自動起動に登録する．</summary>
    /// <param name="exePath">登録する exe（この止める役）の場所．</param>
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

    /// <summary>設定してある言語の文言を読む（読み取り専用）．データベースがまだない・読めないときは日本語にする．</summary>
    /// <param name="databasePath">データベースの場所．</param>
    /// <param name="log">ログに 1 行書く関数．</param>
    public static Localizer LoadText(string databasePath, Action<string> log)
    {
        try
        {
            using var db = PlayLedgerDatabase.OpenReadOnly(databasePath);
            return Localizer.Load(db is null ? Languages.Japanese : new SettingsRepository(db).GetLanguage());
        }
        catch (Exception e)
        {
            log($"error could not read the language setting; using Japanese: {e.Message}");
            return Localizer.Load(Languages.Japanese);
        }
    }

    /// <summary>PlayLedger 自身の exe（この止める役と，同じフォルダに置く記録係と画面）．監視フォルダの下にあっても，止めない．</summary>
    public static IReadOnlyList<string> OwnExePaths()
    {
        var recorder = Path.Combine(AppContext.BaseDirectory, RecorderExeName);
        var viewer = Path.Combine(AppContext.BaseDirectory, ViewerExeName);
        return Environment.ProcessPath is { } own ? [own, recorder, viewer] : [recorder, viewer];
    }
}
