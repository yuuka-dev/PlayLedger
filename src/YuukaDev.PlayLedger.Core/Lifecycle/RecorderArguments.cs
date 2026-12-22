namespace YuukaDev.PlayLedger.Core.Lifecycle;

/// <summary>記録係の exe を何のために起動したか．</summary>
public enum RecorderMode
{
    /// <summary>引数の書き方が正しくない．</summary>
    Invalid,

    /// <summary>手動の起動．止めた印を消して，記録を始める．</summary>
    Run,

    /// <summary>タスクスケジューラからの起動．ユーザーが止めたあとなら，すぐ終わる．</summary>
    Scheduled,

    /// <summary>自動起動を登録する．</summary>
    InstallAutostart,

    /// <summary>自動起動を解除する．</summary>
    UninstallAutostart,

    /// <summary>記録の設定を JSON のファイルから入れる．値はファイルの場所．</summary>
    ApplySettings,

    /// <summary>調査用．ウィンドウのタイトルを書き出す．値は「exe のパスに含まれる文字列」と「出力ファイル」．</summary>
    DumpWindows,
}

/// <summary>記録係の起動引数．</summary>
/// <param name="Mode">何のための起動か．</param>
/// <param name="Values">コマンドに付けた値．</param>
/// <param name="Quiet">結果のダイアログを出さない（<c>--quiet</c>）．ほかのプログラムから呼ぶときに使う．</param>
public sealed record RecorderArguments(RecorderMode Mode, IReadOnlyList<string> Values, bool Quiet)
{
    private const string QuietFlag = "--quiet";

    /// <summary>
    /// 起動引数を読む．打ち間違いや値の数の違いは <see cref="RecorderMode.Invalid"/> にする
    /// （手動の起動として扱うと，止めた印を消して記録を始めてしまうため）．
    /// </summary>
    public static RecorderArguments Parse(IReadOnlyList<string> args)
    {
        var quiet = args.Any(IsQuiet);
        var rest = args.Where(a => !IsQuiet(a)).ToList();
        if (rest.Count == 0)
        {
            return new RecorderArguments(RecorderMode.Run, [], quiet);
        }

        var values = rest.Skip(1).ToList();
        (RecorderMode Mode, int ValueCount) command = rest[0].ToLowerInvariant() switch
        {
            "--scheduled" => (RecorderMode.Scheduled, 0),
            "--install-autostart" => (RecorderMode.InstallAutostart, 0),
            "--uninstall-autostart" => (RecorderMode.UninstallAutostart, 0),
            "--apply-settings" => (RecorderMode.ApplySettings, 1),
            "--dump-windows" => (RecorderMode.DumpWindows, 2),
            _ => (RecorderMode.Invalid, -1),
        };

        return command.ValueCount == values.Count
            ? new RecorderArguments(command.Mode, values, quiet)
            : new RecorderArguments(RecorderMode.Invalid, [], quiet);
    }

    private static bool IsQuiet(string argument) => string.Equals(argument, QuietFlag, StringComparison.OrdinalIgnoreCase);
}
