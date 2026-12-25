using System.Globalization;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>フォルダの一覧の 1 行．</summary>
/// <param name="Path">場所．</param>
/// <param name="Warning">行の下に出す注意．なければ null．</param>
/// <param name="RemoveCommand">この行を消す命令．</param>
public sealed record FolderRow(string Path, string? Warning, RelayCommand RemoveCommand);

/// <summary>除外する exe の一覧の 1 行．</summary>
/// <param name="Pattern">ファイル名のパターン．</param>
/// <param name="RemoveCommand">この行を消す命令．</param>
public sealed record PatternRow(string Pattern, RelayCommand RemoveCommand);

/// <summary>
/// 「記録するもの」の節の裏側．監視フォルダ，除外フォルダ，除外する exe のパターンを一覧で出し，足す・消す・初期値に戻すと，その場で保存する（保存のボタンはない）．
/// 変更を当てる決まりは <see cref="RecorderSettingsEditor"/>，読み書きは <see cref="IRecorderSettingsStore"/>（画面が持っている古い内容ではなく，保存するときに読んだ内容へ当てる）．
/// 読む・保存する・知らせる流れは，土台（<see cref="RecorderSettingsSectionViewModel"/>）が受け持つ．
/// 一覧は，読み直し（<see cref="IRefreshable"/>）のたびに，読んだ中身で出し直す
/// （別の入口から変わった設定や，見つかるようになったフォルダが出る．中身が同じなら，行を入れ替えない）．
/// </summary>
public sealed class RecordingSectionViewModel : RecorderSettingsSectionViewModel
{
    private readonly ISettingsDialogs _dialogs;
    private readonly BroadFolderRoots _roots;

    private IReadOnlyList<FolderRow> _watchFolders = [];
    private IReadOnlyList<FolderRow> _excludedFolders = [];
    private IReadOnlyList<PatternRow> _patterns = [];
    private bool _hasNoWatchFolders;
    private string _patternInput = string.Empty;
    private string? _patternError;

    /// <summary>作る．何も読まず，何も保存しない（読むのは，読み直しの知らせが来てから）．</summary>
    /// <param name="store">記録の設定の入口．</param>
    /// <param name="dialogs">フォルダを選ぶ窓と，確認の窓．</param>
    /// <param name="text">画面に出す文言（注意の文，確認の文，足せなかった理由，知らせ）．</param>
    /// <param name="roots">監視フォルダにするには広すぎる，PC ごとの場所（足す前の確認に使う）．</param>
    public RecordingSectionViewModel(IRecorderSettingsStore store, ISettingsDialogs dialogs, Localizer text, BroadFolderRoots roots)
        : base(store, text)
    {
        _dialogs = dialogs;
        _roots = roots;

        // コマンドの処理は戻り値のない Action なので，async の例外は握りつぶさずに UI の文脈へ流す
        // （画面全体の，未処理の例外の扱いに任せる．DisplaySectionViewModel のコマンドと同じ書き方）．
        AddWatchFolderCommand = new RelayCommand(async () => await AddWatchFolderAsync());
        AddExcludedFolderCommand = new RelayCommand(async () => await AddExcludedFolderAsync());
        AddPatternCommand = new RelayCommand(async () => await AddPatternAsync());
        ResetPatternsCommand = new RelayCommand(async () => await ResetPatternsAsync());
    }

    /// <summary>監視フォルダの行．保存されている順．変わったら通知する．</summary>
    public IReadOnlyList<FolderRow> WatchFolders
    {
        get => _watchFolders;
        private set => Set(ref _watchFolders, value);
    }

    /// <summary>
    /// 読めていて，監視フォルダが 1 つもないとき真．まだ 1 回も読めていない間は偽（読めていないのに，「監視フォルダがありません」と出さない）．
    /// 変わったら通知する．
    /// </summary>
    public bool HasNoWatchFolders
    {
        get => _hasNoWatchFolders;
        private set => Set(ref _hasNoWatchFolders, value);
    }

    /// <summary>除外フォルダの行．保存されている順．変わったら通知する．</summary>
    public IReadOnlyList<FolderRow> ExcludedFolders
    {
        get => _excludedFolders;
        private set => Set(ref _excludedFolders, value);
    }

    /// <summary>除外する exe のパターンの行．保存されている順．変わったら通知する．</summary>
    public IReadOnlyList<PatternRow> Patterns
    {
        get => _patterns;
        private set => Set(ref _patterns, value);
    }

    /// <summary>
    /// 入力欄の文字．足せたら空になり，足せなかったら残る（読み直しは変えない）．
    /// 書き換えたら，足せなかった理由（<see cref="PatternError"/>）を消す（書き換えた入力への理由ではなくなるため）．変わったら通知する．
    /// </summary>
    public string PatternInput
    {
        get => _patternInput;
        set
        {
            if (Set(ref _patternInput, value))
            {
                PatternError = null;
            }
        }
    }

    /// <summary>
    /// 入力欄の下に出す，パターンを足せなかった理由．なければ null．変わったら通知する．
    /// 入力欄を書き換える，足せる，パターンの行を消し始める，初期値に戻し始めると，消える．
    /// </summary>
    public string? PatternError
    {
        get => _patternError;
        private set => Set(ref _patternError, value);
    }

    /// <summary>フォルダを選んで，監視フォルダに足す．<see cref="AddWatchFolderAsync"/> を呼ぶ．</summary>
    public RelayCommand AddWatchFolderCommand { get; }

    /// <summary>フォルダを選んで，除外フォルダに足す．<see cref="AddExcludedFolderAsync"/> を呼ぶ．</summary>
    public RelayCommand AddExcludedFolderCommand { get; }

    /// <summary>入力欄のパターンを足す．<see cref="AddPatternAsync"/> を呼ぶ．</summary>
    public RelayCommand AddPatternCommand { get; }

    /// <summary>除外する exe を初期値に戻す．<see cref="ResetPatternsAsync"/> を呼ぶ．</summary>
    public RelayCommand ResetPatternsCommand { get; }

    /// <summary>
    /// フォルダを選ぶ窓を出して，選んだフォルダを監視フォルダに足す．取り消したら何もしない．
    /// 広すぎる場所（<see cref="BroadFolders.IsTooBroad"/>）は，足す前に確認を挟み，「いいえ」なら何もしない．
    /// 見つからない場所でも足す（外付けドライブをつないでいないだけ，ということがある．注意は行に出る）．
    /// 保存している間は，窓も出さずに受け付けない．
    /// </summary>
    public Task AddWatchFolderAsync()
    {
        // 窓は，最初の await より前に，UI のスレッドで出す．保存している間は，窓を出さずに断る．
        if (IsBusy)
        {
            return Task.CompletedTask;
        }

        var path = _dialogs.PickFolder();
        if (path is null)
        {
            return Task.CompletedTask;
        }

        if (BroadFolders.IsTooBroad(path, _roots)
            && !_dialogs.Confirm(string.Format(CultureInfo.InvariantCulture, Text["viewer.settings.recording.broad_folder_confirm"], path)))
        {
            return Task.CompletedTask;
        }

        return ChangeAsync(settings => RecorderSettingsEditor.AddWatchFolder(settings, path));
    }

    /// <summary>監視フォルダを消す．確認は挟まない（消えるのは設定の 1 行だけで，足し直せば戻る）．</summary>
    /// <param name="path">消す場所（行の場所）．</param>
    public Task RemoveWatchFolderAsync(string path) =>
        ChangeAsync(settings => RecorderSettingsEditor.RemoveWatchFolder(settings, path));

    /// <summary>
    /// フォルダを選ぶ窓を出して，選んだフォルダを除外フォルダに足す．取り消したら何もしない．
    /// 除外フォルダは，広すぎる場所でも，確認を挟まない．保存している間は，窓も出さずに受け付けない．
    /// </summary>
    public Task AddExcludedFolderAsync()
    {
        if (IsBusy)
        {
            return Task.CompletedTask;
        }

        var path = _dialogs.PickFolder();
        return path is null
            ? Task.CompletedTask
            : ChangeAsync(settings => RecorderSettingsEditor.AddExcludedFolder(settings, path));
    }

    /// <summary>除外フォルダを消す．確認は挟まない．</summary>
    /// <param name="path">消す場所（行の場所）．</param>
    public Task RemoveExcludedFolderAsync(string path) =>
        ChangeAsync(settings => RecorderSettingsEditor.RemoveExcludedFolder(settings, path));

    /// <summary>
    /// 入力欄のパターンを，除外する exe に足す．足せたら，入力欄を空にして，足せなかった理由を消す．
    /// 足せなかったら（空，もうある，フォルダの区切りを含む），入力欄は残して，理由を <see cref="PatternError"/> に出す．
    /// </summary>
    public Task AddPatternAsync()
    {
        // 入力は，保存へ渡す前に控える（保存は別のスレッドで動く）．
        var input = PatternInput;
        return ChangeAsync(
            settings => RecorderSettingsEditor.AddExcludedExePattern(settings, input),
            whenSaved: () =>
            {
                PatternInput = string.Empty;
                PatternError = null;
            },
            whenRejected: rejection => PatternError = PatternErrorOf(rejection));
    }

    /// <summary>
    /// 除外する exe のパターンを消す．確認は挟まない．始めるときに，足せなかった理由（<see cref="PatternError"/>）を消す．
    /// 保存している間は受け付けない．
    /// </summary>
    /// <param name="pattern">消すパターン（行のパターン）．</param>
    public Task RemovePatternAsync(string pattern)
    {
        if (IsBusy)
        {
            return Task.CompletedTask;
        }

        // 一覧が変わると，足せなかった理由（もうある，など）は，当てはまらなくなることがある
        PatternError = null;
        return ChangeAsync(settings => RecorderSettingsEditor.RemoveExcludedExePattern(settings, pattern));
    }

    /// <summary>
    /// 除外する exe を初期値の一覧に戻す．自分で足した分が消えるので，確認を挟み，「はい」のときだけ戻す．
    /// 戻し始めるときに，足せなかった理由（<see cref="PatternError"/>）を消す（「いいえ」なら，何も始めないので，残す）．
    /// 保存している間は，窓も出さずに受け付けない．
    /// </summary>
    public Task ResetPatternsAsync()
    {
        if (IsBusy || !_dialogs.Confirm(Text["viewer.settings.recording.reset_patterns_confirm"]))
        {
            return Task.CompletedTask;
        }

        PatternError = null;
        return ChangeAsync(RecorderSettingsEditor.ResetExcludedExePatterns);
    }

    /// <summary>読んだ設定と注意を，一覧に出す．中身が同じ一覧は，入れ替えない（最初の 1 回は，必ず出す）．</summary>
    protected override void Show(RecorderSettingsRead.Loaded loaded, bool isFirst)
    {
        // 監視フォルダの行の注意は，その場所についての注意（見つからない，絶対パスでない）．除外フォルダの行は，絶対パスでない注意だけ．
        var watch = loaded.Settings.WatchFolders
            .Select(folder => (Path: folder, Warning: WarningOf(
                loaded.Warnings, folder, SettingsWarningKind.WatchFolderNotFound, SettingsWarningKind.PathNotAbsolute)))
            .ToArray();
        var excluded = loaded.Settings.ExcludedFolders
            .Select(folder => (Path: folder, Warning: WarningOf(loaded.Warnings, folder, SettingsWarningKind.PathNotAbsolute)))
            .ToArray();
        var patterns = loaded.Settings.ExcludedExePatterns;

        // 同じ中身かは，中身（場所，注意の文，パターン，並び）で比べる．行は命令を持つので，行どうしの等しさや，一覧の実体では比べない
        // （読むたびに，一覧の実体は別になる）．
        if (isFirst || !IsSame(_watchFolders, watch))
        {
            WatchFolders = [.. watch.Select(entry => new FolderRow(
                entry.Path, entry.Warning, new RelayCommand(async () => await RemoveWatchFolderAsync(entry.Path))))];
        }

        if (isFirst || !IsSame(_excludedFolders, excluded))
        {
            ExcludedFolders = [.. excluded.Select(entry => new FolderRow(
                entry.Path, entry.Warning, new RelayCommand(async () => await RemoveExcludedFolderAsync(entry.Path))))];
        }

        if (isFirst || !_patterns.Select(row => row.Pattern).SequenceEqual(patterns))
        {
            Patterns = [.. patterns.Select(pattern => new PatternRow(
                pattern, new RelayCommand(async () => await RemovePatternAsync(pattern))))];
        }

        HasNoWatchFolders = _watchFolders.Count == 0;
    }

    /// <summary>出している行が，読んだ中身（場所と注意の文）と同じか．</summary>
    private static bool IsSame(IReadOnlyList<FolderRow> shown, (string Path, string? Warning)[] read) =>
        shown.Select(row => (row.Path, row.Warning)).SequenceEqual(read);

    /// <summary>その場所についての注意（<paramref name="kinds"/> のどれかで，値がその場所のもの）を，文にする．なければ null．</summary>
    private string? WarningOf(IReadOnlyList<SettingsWarning> warnings, string folder, params SettingsWarningKind[] kinds)
    {
        foreach (var warning in warnings)
        {
            if (warning.Value == folder && kinds.Contains(warning.Kind))
            {
                return warning.Describe(Text);
            }
        }

        return null;
    }

    /// <summary>パターンを足せなかった理由の文．理由を出さないもの（パターンでは起きないもの）は null．</summary>
    private string? PatternErrorOf(EditRejection rejection) => rejection switch
    {
        EditRejection.Empty => Text["viewer.settings.recording.pattern_empty"],
        EditRejection.AlreadyExists => Text["viewer.settings.recording.pattern_exists"],
        EditRejection.HasSeparator => Text["viewer.settings.recording.pattern_has_separator"],
        _ => null,
    };
}
