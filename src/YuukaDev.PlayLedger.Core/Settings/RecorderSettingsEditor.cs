using YuukaDev.PlayLedger.Core.Detection;

namespace YuukaDev.PlayLedger.Core.Settings;

/// <summary>変更を当てなかった理由．</summary>
public enum EditRejection
{
    /// <summary>当てた（設定が変わった）．</summary>
    None,

    /// <summary>当てても変わらない（消すものがない，もう初期値，同じ種類）．</summary>
    NoChange,

    /// <summary>空，または空白だけ．</summary>
    Empty,

    /// <summary>ドライブや共有から始まる絶対パスではない．</summary>
    NotAbsolutePath,

    /// <summary>同じものが，もうある．</summary>
    AlreadyExists,

    /// <summary>ファイル名のパターンに，フォルダの区切り（<c>\</c> と <c>/</c>）か <c>:</c> がある．</summary>
    HasSeparator,

    /// <summary>用意してある種類にも，自作の種類にもない．</summary>
    UnknownKind,
}

/// <summary>記録の設定に変更を当てた結果．</summary>
/// <param name="Settings">変更を当てたあとの設定．当てなかったときは，渡された設定そのもの．</param>
/// <param name="Rejection">当てなかった理由．当てたときは <see cref="EditRejection.None"/>．</param>
public sealed record EditResult(RecorderSettings Settings, EditRejection Rejection)
{
    /// <summary>変更を当てた（設定が変わった）か．</summary>
    public bool Applied => Rejection == EditRejection.None;
}

/// <summary>
/// 記録の設定（監視フォルダ，除外フォルダ，除外する exe のパターン，エミュレータ）に当てる変更の決まり．
/// 入力と結果だけで決まり，ファイルにもデータベースにも触れない．渡された設定は書き換えず，
/// 当てたときは新しい設定を返す．触らない項目（とくに自作のエミュレータの種類）は，渡されたままにする．
/// 一覧の並びは渡された順で，足したものは末尾に付く．
/// </summary>
public static class RecorderSettingsEditor
{
    /// <summary>除外する exe のパターンに使えない文字．ファイル名のパターンなので，フォルダの区切りとドライブの区切りは使えない．</summary>
    private static readonly char[] PatternSeparators = ['\\', '/', ':'];

    /// <summary>
    /// 監視フォルダを足す．前後の空白と末尾の区切りを取った形で，一覧の末尾に足す（ドライブの直下 <c>D:\</c> は，そのまま）．
    /// 空，絶対パスでない，同じ場所がもうある（大文字小文字と区切りの書き方の違いを除く），ときは足さない．
    /// </summary>
    /// <param name="settings">変更前の設定．</param>
    /// <param name="path">足す場所（絶対パス）．</param>
    public static EditResult AddWatchFolder(RecorderSettings settings, string path) =>
        AddFolder(settings, settings.WatchFolders, path, static (s, folders) => s with { WatchFolders = folders });

    /// <summary>
    /// 監視フォルダを消す．書き方の違い（大文字小文字，区切り，末尾の区切り）を除いて同じ場所の行を，全部消す．
    /// 消すものがなければ，何も変えない．
    /// </summary>
    /// <param name="settings">変更前の設定．</param>
    /// <param name="path">消す場所．</param>
    public static EditResult RemoveWatchFolder(RecorderSettings settings, string path) =>
        RemoveMatching(
            settings, settings.WatchFolders, path, folder => Designates(folder, path), static (s, folders) => s with { WatchFolders = folders });

    /// <summary>除外フォルダを足す．監視フォルダと同じ決まりで，除外フォルダの一覧に足す．</summary>
    /// <param name="settings">変更前の設定．</param>
    /// <param name="path">足す場所（絶対パス）．</param>
    public static EditResult AddExcludedFolder(RecorderSettings settings, string path) =>
        AddFolder(settings, settings.ExcludedFolders, path, static (s, folders) => s with { ExcludedFolders = folders });

    /// <summary>除外フォルダを消す．監視フォルダと同じ見方で，除外フォルダの一覧から消す．</summary>
    /// <param name="settings">変更前の設定．</param>
    /// <param name="path">消す場所．</param>
    public static EditResult RemoveExcludedFolder(RecorderSettings settings, string path) =>
        RemoveMatching(
            settings, settings.ExcludedFolders, path, folder => Designates(folder, path), static (s, folders) => s with { ExcludedFolders = folders });

    /// <summary>
    /// 除外する exe のパターンを足す．前後の空白を取った形で，末尾に足す．
    /// 空，フォルダの区切り（<c>\</c> と <c>/</c>）や <c>:</c> を含む，大文字小文字を除いて同じものがもうある，ときは足さない．
    /// </summary>
    /// <param name="settings">変更前の設定．</param>
    /// <param name="pattern">足すパターン（<c>*</c> と <c>?</c> が使える）．</param>
    public static EditResult AddExcludedExePattern(RecorderSettings settings, string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return Unchanged(settings, EditRejection.Empty);
        }

        var trimmed = pattern.Trim();
        if (trimmed.IndexOfAny(PatternSeparators) >= 0)
        {
            return Unchanged(settings, EditRejection.HasSeparator);
        }

        if (settings.ExcludedExePatterns.Any(existing => IsSamePattern(existing, trimmed)))
        {
            return Unchanged(settings, EditRejection.AlreadyExists);
        }

        return Changed(settings with { ExcludedExePatterns = [.. settings.ExcludedExePatterns, trimmed] });
    }

    /// <summary>
    /// 除外する exe のパターンを消す．大文字小文字を区別せずに探す（<c>*</c> や <c>?</c> は，ワイルドカードとしては扱わない）．
    /// 消すものがなければ，何も変えない．
    /// </summary>
    /// <param name="settings">変更前の設定．</param>
    /// <param name="pattern">消すパターン．</param>
    public static EditResult RemoveExcludedExePattern(RecorderSettings settings, string pattern) =>
        RemoveMatching(
            settings,
            settings.ExcludedExePatterns,
            pattern,
            existing => IsSamePattern(existing, pattern) || IsSamePattern(existing, pattern.Trim()),
            static (s, patterns) => s with { ExcludedExePatterns = patterns });

    /// <summary>除外する exe のパターンの一覧を，初期値に置き換える．もう同じ並びなら，何も変えない．</summary>
    /// <param name="settings">変更前の設定．</param>
    public static EditResult ResetExcludedExePatterns(RecorderSettings settings)
    {
        var defaults = RecorderSettings.Default.ExcludedExePatterns;
        if (settings.ExcludedExePatterns.SequenceEqual(defaults))
        {
            return Unchanged(settings, EditRejection.NoChange);
        }

        return Changed(settings with { ExcludedExePatterns = [.. defaults] });
    }

    /// <summary>
    /// エミュレータを登録する．exe の場所は前後の空白を取った形で，種類と合わせて末尾に足す．
    /// exe の場所が空，絶対パスでない，種類が空，種類を知らない（用意してある種類にも自作の種類にもない），
    /// 同じ exe（大文字小文字を除いて同じ場所）がもうある，ときは足さない．
    /// </summary>
    /// <param name="settings">変更前の設定．</param>
    /// <param name="exePath">エミュレータの exe の場所（絶対パス）．</param>
    /// <param name="kindId">種類の ID．</param>
    public static EditResult AddEmulator(RecorderSettings settings, string exePath, string kindId)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return Unchanged(settings, EditRejection.Empty);
        }

        var exe = exePath.Trim();
        if (!Path.IsPathFullyQualified(exe))
        {
            return Unchanged(settings, EditRejection.NotAbsolutePath);
        }

        if (string.IsNullOrWhiteSpace(kindId))
        {
            return Unchanged(settings, EditRejection.Empty);
        }

        if (settings.FindKind(kindId) is null)
        {
            return Unchanged(settings, EditRejection.UnknownKind);
        }

        if (settings.Emulators.Any(emulator => IsSamePlace(emulator.ExePath, exe)))
        {
            return Unchanged(settings, EditRejection.AlreadyExists);
        }

        return Changed(settings with { Emulators = [.. settings.Emulators, new EmulatorRegistration(exe, kindId)] });
    }

    /// <summary>
    /// 登録したエミュレータの種類を替える．同じ exe の行の種類だけを替え，位置は変えない．
    /// 種類が空，種類を知らない，ときは替えない．行がない，または同じ種類（ID の大文字小文字は区別しない）なら，何も変えない．
    /// </summary>
    /// <param name="settings">変更前の設定．</param>
    /// <param name="exePath">替える行の exe の場所．</param>
    /// <param name="kindId">新しい種類の ID．</param>
    public static EditResult ChangeEmulatorKind(RecorderSettings settings, string exePath, string kindId)
    {
        if (string.IsNullOrWhiteSpace(kindId))
        {
            return Unchanged(settings, EditRejection.Empty);
        }

        if (settings.FindKind(kindId) is null)
        {
            return Unchanged(settings, EditRejection.UnknownKind);
        }

        if (string.IsNullOrWhiteSpace(exePath))
        {
            return Unchanged(settings, EditRejection.NoChange);
        }

        var changed = false;
        var emulators = new List<EmulatorRegistration>(settings.Emulators.Count);
        foreach (var emulator in settings.Emulators)
        {
            if (Designates(emulator.ExePath, exePath) && !string.Equals(emulator.KindId, kindId, StringComparison.OrdinalIgnoreCase))
            {
                emulators.Add(emulator with { KindId = kindId });
                changed = true;
            }
            else
            {
                emulators.Add(emulator);
            }
        }

        return changed ? Changed(settings with { Emulators = emulators }) : Unchanged(settings, EditRejection.NoChange);
    }

    /// <summary>登録したエミュレータを消す．同じ exe（大文字小文字を除いて同じ場所）の行を消す．なければ，何も変えない．</summary>
    /// <param name="settings">変更前の設定．</param>
    /// <param name="exePath">消す行の exe の場所．</param>
    public static EditResult RemoveEmulator(RecorderSettings settings, string exePath) =>
        RemoveMatching(
            settings, settings.Emulators, exePath, emulator => Designates(emulator.ExePath, exePath), static (s, emulators) => s with { Emulators = emulators });

    private static EditResult AddFolder(
        RecorderSettings settings,
        IReadOnlyList<string> folders,
        string path,
        Func<RecorderSettings, IReadOnlyList<string>, RecorderSettings> replace)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Unchanged(settings, EditRejection.Empty);
        }

        var trimmed = path.Trim();
        if (!Path.IsPathFullyQualified(trimmed))
        {
            return Unchanged(settings, EditRejection.NotAbsolutePath);
        }

        var folder = TrimEndingSeparators(trimmed);
        if (folders.Any(existing => IsSamePlace(existing, folder)))
        {
            return Unchanged(settings, EditRejection.AlreadyExists);
        }

        return Changed(replace(settings, [.. folders, folder]));
    }

    /// <summary>
    /// 一覧から，<paramref name="isTarget"/> に当たる行を全部消す．消す相手が空なら，探さずに何も変えない．
    /// </summary>
    private static EditResult RemoveMatching<T>(
        RecorderSettings settings,
        IReadOnlyList<T> items,
        string given,
        Func<T, bool> isTarget,
        Func<RecorderSettings, IReadOnlyList<T>, RecorderSettings> replace)
    {
        if (string.IsNullOrWhiteSpace(given))
        {
            return Unchanged(settings, EditRejection.NoChange);
        }

        var remaining = items.Where(item => !isTarget(item)).ToArray();
        return remaining.Length == items.Count ? Unchanged(settings, EditRejection.NoChange) : Changed(replace(settings, remaining));
    }

    /// <summary>
    /// 末尾の区切り（<c>\</c> と <c>/</c>）を，いくつ続いていても全部取る．
    /// <see cref="Path.TrimEndingDirectorySeparator(string)"/> は 1 回に 1 つしか取らないので，変わらなくなるまで繰り返す．
    /// ドライブの直下 <c>D:\</c> や共有の直下は，この関数が取らないので，そのまま残る．
    /// ほかの書き方（大文字小文字，区切りの種類，<c>..</c>）には触れない．
    /// </summary>
    private static string TrimEndingSeparators(string path)
    {
        while (true)
        {
            var trimmed = Path.TrimEndingDirectorySeparator(path);
            if (trimmed.Length == path.Length)
            {
                return path;
            }

            path = trimmed;
        }
    }

    /// <summary>
    /// 同じ場所か．<see cref="PathNormalizer"/> でそろえた形（絶対パス，区切りは <c>\</c>，末尾の区切りなし）を，
    /// 大文字小文字を区別せずに比べる．保存してある書き方は，記録係が読むのと同じように，そのまま比べる．
    /// </summary>
    private static bool IsSamePlace(string a, string b) =>
        string.Equals(PathNormalizer.Normalize(a), PathNormalizer.Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 保存してある場所を，消す（替える）相手として渡された場所が指しているか．
    /// 保存してある書き方そのままで渡されても，前後に空白のついた書き方で渡されても，同じ行を指せるようにする．
    /// </summary>
    private static bool Designates(string stored, string given) => IsSamePlace(stored, given) || IsSamePlace(stored, given.Trim());

    /// <summary>同じパターンか（大文字小文字を区別しない）．</summary>
    private static bool IsSamePattern(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static EditResult Changed(RecorderSettings changed) => new(changed, EditRejection.None);

    private static EditResult Unchanged(RecorderSettings unchanged, EditRejection reason) => new(unchanged, reason);
}
