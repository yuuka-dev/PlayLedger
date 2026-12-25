namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>止める役の exe を何のために起動したか．</summary>
public enum LockMode
{
    /// <summary>引数の書き方が正しくない．</summary>
    Invalid,

    /// <summary>止める役を動かす（手動の起動も，タスクスケジューラからの起動も）．</summary>
    Run,

    /// <summary>自動起動を登録する．</summary>
    InstallAutostart,

    /// <summary>自動起動を解除する．</summary>
    UninstallAutostart,

    /// <summary>非常口: 止めたゲームを戻す．</summary>
    Release,

    /// <summary>出発ロックの設定を JSON のファイルから入れる．値はファイルの場所．</summary>
    ApplySettings,
}

/// <summary>止める役の起動引数．</summary>
/// <param name="Mode">何のための起動か．</param>
/// <param name="Values">コマンドに付けた値．</param>
/// <param name="Quiet">結果のダイアログを出さない（<c>--quiet</c>）．ほかのプログラムから呼ぶときに使う．</param>
public sealed record LockArguments(LockMode Mode, IReadOnlyList<string> Values, bool Quiet)
{
    private const string QuietFlag = "--quiet";

    /// <summary>
    /// 起動引数を読む．引数なしと <c>--scheduled</c> は <see cref="LockMode.Run"/>．
    /// 打ち間違いや値の数の違いは <see cref="LockMode.Invalid"/>（打ち間違いで，常駐を始めないように）．
    /// </summary>
    public static LockArguments Parse(IReadOnlyList<string> args)
    {
        var quiet = args.Any(IsQuiet);
        var rest = args.Where(argument => !IsQuiet(argument)).ToList();
        if (rest.Count == 0)
        {
            return new LockArguments(LockMode.Run, [], quiet);
        }

        var values = rest.Skip(1).ToList();
        (LockMode Mode, int ValueCount) command = rest[0].ToLowerInvariant() switch
        {
            "--scheduled" => (LockMode.Run, 0),
            "--install-autostart" => (LockMode.InstallAutostart, 0),
            "--uninstall-autostart" => (LockMode.UninstallAutostart, 0),
            "--release" => (LockMode.Release, 0),
            "--apply-settings" => (LockMode.ApplySettings, 1),
            _ => (LockMode.Invalid, -1),
        };

        return command.ValueCount == values.Count
            ? new LockArguments(command.Mode, values, quiet)
            : new LockArguments(LockMode.Invalid, [], quiet);
    }

    private static bool IsQuiet(string argument) => string.Equals(argument, QuietFlag, StringComparison.OrdinalIgnoreCase);
}
