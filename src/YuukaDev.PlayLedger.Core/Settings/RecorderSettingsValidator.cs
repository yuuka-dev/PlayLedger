using System.Globalization;
using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.Core.Settings;

/// <summary>設定の「このままでは記録されない」書き方の種類．</summary>
public enum SettingsWarningKind
{
    /// <summary>登録したエミュレータの種類（KindId）が，用意してある種類にも自作の種類にもない．</summary>
    UnknownEmulatorKind,

    /// <summary>自作の種類のタイトルのパターンが使えない（正規表現として誤り，または title グループがない）．</summary>
    UnusableTitlePattern,

    /// <summary>フォルダや exe の場所が，ドライブから始まる絶対パスではない．</summary>
    PathNotAbsolute,

    /// <summary>監視フォルダが見つからない．</summary>
    WatchFolderNotFound,

    /// <summary>エミュレータの exe が見つからない．</summary>
    EmulatorExeNotFound,

    /// <summary>エミュレータの登録が書きかけ（ExePath か KindId がない）．取り込むときに読み飛ばした．</summary>
    IncompleteEmulator,

    /// <summary>自作の種類が書きかけ（Id か TitlePattern がない）．取り込むときに読み飛ばした．</summary>
    IncompleteEmulatorKind,
}

/// <summary>設定の検査で見つけた注意点．</summary>
/// <param name="Kind">種類．</param>
/// <param name="Value">該当する値（種類の ID，パターン，パス）．</param>
public sealed record SettingsWarning(SettingsWarningKind Kind, string Value);

/// <summary>
/// 記録の設定に，「書いたとおりには記録されない」ものがないかを確かめる．
/// 設定は保存してから確かめる（外付けドライブをつないでいないだけ，ということがあるので，注意にとどめる）．
/// </summary>
public static class RecorderSettingsValidator
{
    /// <summary>設定を確かめる．フォルダと exe があるかは，実物のファイルシステムで見る．</summary>
    public static IReadOnlyList<SettingsWarning> Validate(RecorderSettings settings) =>
        Validate(settings, Directory.Exists, File.Exists);

    /// <summary>設定を確かめる．</summary>
    /// <param name="settings">確かめる設定．</param>
    /// <param name="directoryExists">フォルダがあるかを答える関数．</param>
    /// <param name="fileExists">ファイルがあるかを答える関数．</param>
    public static IReadOnlyList<SettingsWarning> Validate(
        RecorderSettings settings, Func<string, bool> directoryExists, Func<string, bool> fileExists)
    {
        var warnings = new List<SettingsWarning>();

        // 空の項目は記録係が読み飛ばすだけなので，どの検査でも数えない．
        foreach (var folder in settings.WatchFolders.Where(IsWritten))
        {
            if (!Path.IsPathFullyQualified(folder))
            {
                warnings.Add(new SettingsWarning(SettingsWarningKind.PathNotAbsolute, folder));
            }
            else if (!directoryExists(folder))
            {
                warnings.Add(new SettingsWarning(SettingsWarningKind.WatchFolderNotFound, folder));
            }
        }

        // 除外フォルダは，なくても記録が止まるわけではないので，あるかどうかは見ない．
        foreach (var folder in settings.ExcludedFolders.Where(IsWritten))
        {
            if (!Path.IsPathFullyQualified(folder))
            {
                warnings.Add(new SettingsWarning(SettingsWarningKind.PathNotAbsolute, folder));
            }
        }

        foreach (var emulator in settings.Emulators.Where(emulator => IsWritten(emulator.ExePath)))
        {
            if (!Path.IsPathFullyQualified(emulator.ExePath))
            {
                warnings.Add(new SettingsWarning(SettingsWarningKind.PathNotAbsolute, emulator.ExePath));
            }
            else if (!fileExists(emulator.ExePath))
            {
                warnings.Add(new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, emulator.ExePath));
            }

            if (settings.FindKind(emulator.KindId) is null)
            {
                warnings.Add(new SettingsWarning(SettingsWarningKind.UnknownEmulatorKind, emulator.KindId));
            }
        }

        foreach (var kind in settings.CustomEmulatorKinds)
        {
            if (!EmulatorTitleParser.IsUsablePattern(kind.TitlePattern))
            {
                warnings.Add(new SettingsWarning(SettingsWarningKind.UnusableTitlePattern, $"{kind.Id}: {kind.TitlePattern}"));
            }
        }

        return warnings;
    }

    private static bool IsWritten(string value) => !string.IsNullOrWhiteSpace(value);

    /// <summary>注意点を，選んだ言語の 1 行の文にする．</summary>
    public static string Describe(this SettingsWarning warning, Localizer text) =>
        string.Format(CultureInfo.InvariantCulture, text[KeyOf(warning.Kind)], warning.Value);

    private static string KeyOf(SettingsWarningKind kind) => kind switch
    {
        SettingsWarningKind.UnknownEmulatorKind => "settings.warning.unknown_emulator_kind",
        SettingsWarningKind.UnusableTitlePattern => "settings.warning.unusable_title_pattern",
        SettingsWarningKind.PathNotAbsolute => "settings.warning.path_not_absolute",
        SettingsWarningKind.WatchFolderNotFound => "settings.warning.watch_folder_not_found",
        SettingsWarningKind.EmulatorExeNotFound => "settings.warning.emulator_exe_not_found",
        SettingsWarningKind.IncompleteEmulator => "settings.warning.incomplete_emulator",
        SettingsWarningKind.IncompleteEmulatorKind => "settings.warning.incomplete_emulator_kind",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
