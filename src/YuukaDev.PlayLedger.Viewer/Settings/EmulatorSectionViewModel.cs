using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Mvvm;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>「種類」の選択肢 1 つ．</summary>
/// <param name="Id">設定に保存する種類の ID．</param>
/// <param name="DisplayName">選択肢に出す名前．</param>
/// <param name="Platform">機種（PS2 など）．</param>
public sealed record KindChoice(string Id, string DisplayName, string Platform);

/// <summary>
/// エミュレータの表の 1 行．登録済みの行と，種類を選ぶ前の行（exe だけ選んで，まだ保存していない行）がある．
/// 選んでいる種類（<see cref="SelectedKind"/>）と，それで決まる機種（<see cref="Platform"/>）は，変わったら通知する．
/// </summary>
public sealed class EmulatorRow : ObservableObject
{
    private readonly Action<EmulatorRow, KindChoice> _select;

    private IReadOnlyList<KindChoice> _kinds;
    private KindChoice? _selectedKind;

    /// <summary>作る．行を並べるのは <see cref="EmulatorSectionViewModel"/>．</summary>
    /// <param name="exePath">exe の場所．</param>
    /// <param name="kindId">設定に入っている種類の ID（読んだとおり）．種類を選ぶ前の行は空．</param>
    /// <param name="kinds">種類の選択肢．</param>
    /// <param name="selectedKind">選んでいる種類．種類を選ぶ前と，選択肢にない種類のときは null．</param>
    /// <param name="warnings">行の下に出す注意（文にしたもの）．</param>
    /// <param name="isPending">種類を選ぶ前（まだ保存していない行）か．</param>
    /// <param name="select">種類を選んだときの処理（<see cref="EmulatorSectionViewModel.SelectKindAsync"/>）．</param>
    /// <param name="remove">「削除」「やめる」を押したときの処理（<see cref="EmulatorSectionViewModel.RemoveAsync"/>）．</param>
    internal EmulatorRow(
        string exePath,
        string kindId,
        IReadOnlyList<KindChoice> kinds,
        KindChoice? selectedKind,
        IReadOnlyList<string> warnings,
        bool isPending,
        Action<EmulatorRow, KindChoice> select,
        Func<EmulatorRow, Task> remove)
    {
        ExePath = exePath;
        KindId = kindId;
        _kinds = kinds;
        _selectedKind = selectedKind;
        Warnings = warnings;
        IsPending = isPending;
        _select = select;

        // コマンドの処理は戻り値のない Action なので，async の例外は握りつぶさずに UI の文脈へ流す
        // （画面全体の，未処理の例外の扱いに任せる．DisplaySectionViewModel のコマンドと同じ書き方）．
        RemoveCommand = new RelayCommand(async () => await remove(this));
    }

    /// <summary>exe の場所．</summary>
    public string ExePath { get; }

    /// <summary>
    /// 種類の選択肢．用意してある種類と，設定にある自作の種類．
    /// 種類を選ぶ前の行は，読み直しで，実体を替えずに，選択肢だけが最新になる（変わったら通知する）．
    /// </summary>
    public IReadOnlyList<KindChoice> Kinds => _kinds;

    /// <summary>
    /// 選んでいる種類．種類を選ぶ前の行と，選択肢にない種類のときは null．変わったら通知する．
    /// 入れると保存する（<see cref="EmulatorSectionViewModel.SelectKindAsync"/>）．保存できなければ，前の種類へ戻す．
    /// null（選択が外れたとき）は受け付けない（無視する）．いまと同じ値も，何もしない．
    /// </summary>
    public KindChoice? SelectedKind
    {
        get => _selectedKind;
        set
        {
            if (value is not null && value != _selectedKind)
            {
                _select(this, value);
            }
        }
    }

    /// <summary>選んだ種類の機種（PS2 など）．見るだけ．選んだ種類がなければ空．変わったら通知する．</summary>
    public string Platform => _selectedKind?.Platform ?? string.Empty;

    /// <summary>行の下に出す注意（文にしたもの）．なければ空．この行の exe と種類についての注意だけ．</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>種類を選ぶ前（まだ保存していない行）か．</summary>
    public bool IsPending { get; }

    /// <summary>登録済みの行は消す．種類を選ぶ前の行は，保存せずに，行をやめる．</summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>設定に入っている種類の ID（読んだとおり）．種類を選ぶ前の行は空．読んだ中身が同じかを比べるために使う．</summary>
    internal string KindId { get; }

    /// <summary>選んだ種類を，見せる．選んだとき（保存している間も，選んだものが見える）と，保存できなかったとき（前の種類へ戻す）に使う．</summary>
    /// <param name="kind">見せる種類．</param>
    internal void ShowKind(KindChoice? kind)
    {
        if (Set(ref _selectedKind, kind, nameof(SelectedKind)))
        {
            Raise(nameof(Platform));
        }
    }

    /// <summary>種類の選択肢を，最新にする．同じ中身なら，何もしない．</summary>
    /// <param name="kinds">最新の選択肢．</param>
    internal void UseKinds(IReadOnlyList<KindChoice> kinds)
    {
        if (!_kinds.SequenceEqual(kinds))
        {
            Set(ref _kinds, kinds, nameof(Kinds));
        }
    }

    /// <summary>
    /// 読んだ中身（exe の場所，種類の ID，注意の文，選択肢）が，同じか．
    /// 行の実体や，一覧の実体は，読むたびに別になるので，それでは比べない．
    /// </summary>
    /// <param name="other">比べる行．</param>
    internal bool HasSameContentAs(EmulatorRow other) =>
        IsPending == other.IsPending
        && string.Equals(ExePath, other.ExePath, StringComparison.Ordinal)
        && string.Equals(KindId, other.KindId, StringComparison.Ordinal)
        && Warnings.SequenceEqual(other.Warnings)
        && _kinds.SequenceEqual(other._kinds);
}

/// <summary>
/// 「エミュレータ」の節の裏側．登録したエミュレータ（exe と種類）を表で出し，exe を足す・種類を選ぶ・消すと，その場で保存する（保存のボタンはない）．
/// 変更を当てる決まりは <see cref="RecorderSettingsEditor"/>，読み書きは <see cref="IRecorderSettingsStore"/>（画面が持っている古い内容ではなく，保存するときに読んだ内容へ当てる）．
/// 読む・保存する・知らせる流れは，土台（<see cref="RecorderSettingsSectionViewModel"/>）が受け持つ．
/// exe を選んだだけでは保存せず，末尾に，種類を選ぶ前の行を足す．種類を選んだときに保存する（登録済みの行の種類を選び直したときも同じ）．
/// 種類を選ぶ前の行は，読み直しでは消さない（登録済みの行が入れ替わっても，同じ実体のまま，末尾に残す）．
/// ただし，その exe が，読んだ設定に登録されていたら（JSON の入口など，別の入口から入った），種類を選ぶ前の行のほうを消す．
/// </summary>
public sealed class EmulatorSectionViewModel : RecorderSettingsSectionViewModel
{
    /// <summary>もう登録されている exe を選んだときの知らせの，文言のキー．</summary>
    private const string AlreadyRegisteredKey = "viewer.settings.emulators.already_registered";

    private readonly ISettingsDialogs _dialogs;

    /// <summary>種類の選択肢．最後に読めたときのもの（まだ読めていない間は，用意してある種類だけ）．</summary>
    private IReadOnlyList<KindChoice> _kinds = ChoicesOf([]);

    /// <summary>登録済みの行．最後に読めた設定の，保存されている順．</summary>
    private IReadOnlyList<EmulatorRow> _registered = [];

    /// <summary>種類を選ぶ前の行．足した順．</summary>
    private List<EmulatorRow> _pending = [];

    private IReadOnlyList<EmulatorRow> _rows = [];
    private bool _hasNoRows;

    /// <summary>作る．何も読まず，何も保存しない（読むのは，読み直しの知らせが来てから）．</summary>
    /// <param name="store">記録の設定の入口．</param>
    /// <param name="dialogs">exe を選ぶ窓．</param>
    /// <param name="text">画面に出す文言（注意の文，知らせ）．</param>
    public EmulatorSectionViewModel(IRecorderSettingsStore store, ISettingsDialogs dialogs, Localizer text)
        : base(store, text)
    {
        _dialogs = dialogs;

        // コマンドの処理は戻り値のない Action なので，async の例外は握りつぶさずに UI の文脈へ流す
        // （画面全体の，未処理の例外の扱いに任せる．DisplaySectionViewModel のコマンドと同じ書き方）．
        AddExeCommand = new RelayCommand(async () => await AddExeAsync());
    }

    /// <summary>表の行．登録済みの行（保存されている順）のあとに，種類を選ぶ前の行．変わったら通知する．</summary>
    public IReadOnlyList<EmulatorRow> Rows
    {
        get => _rows;
        private set => Set(ref _rows, value);
    }

    /// <summary>
    /// 読めていて，行が 1 つもないとき真．まだ 1 回も読めていない間は偽（読めていないのに，「登録がありません」と出さない）．
    /// 種類を選ぶ前の行があるときも偽．変わったら通知する．
    /// </summary>
    public bool HasNoRows
    {
        get => _hasNoRows;
        private set => Set(ref _hasNoRows, value);
    }

    /// <summary>exe を選んで，表に足す．<see cref="AddExeAsync"/> を呼ぶ．</summary>
    public RelayCommand AddExeCommand { get; }

    /// <summary>
    /// exe を選ぶ窓を出して，選んだ exe の，種類を選ぶ前の行を，表の末尾に足す．取り消したら何もしない．
    /// この時点では，保存しない（種類を選んだときに保存する．<see cref="SelectKindAsync"/>）．
    /// その exe が，もう登録されている（大文字小文字などの書き方の違いを除いて，同じ場所）ときは，行を足さずに，知らせる．
    /// 種類を選ぶ前の行に，同じ exe がもうあるときも，足さない．
    /// 保存している間は，窓も出さずに受け付けない．
    /// </summary>
    public Task AddExeAsync()
    {
        // 窓は，UI のスレッドで出す．保存している間は，窓を出さずに断る．
        if (IsBusy)
        {
            return Task.CompletedTask;
        }

        var path = _dialogs.PickExe(Text["viewer.settings.emulators.exe_filter"]);
        if (path is null)
        {
            return Task.CompletedTask;
        }

        // 新しい操作を始めたので，前の操作の結果の知らせは消す（足せなければ，また出る）．
        ClearNotice();

        if (_registered.Any(row => IsSamePlace(row.ExePath, path)))
        {
            Tell(AlreadyRegisteredKey);
            return Task.CompletedTask;
        }

        if (_pending.Any(row => IsSamePlace(row.ExePath, path)))
        {
            return Task.CompletedTask;
        }

        _pending.Add(NewRow(path, kindId: string.Empty, _kinds, selectedKind: null, warnings: [], isPending: true));
        PublishRows();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 行の種類を選ぶ．種類を選ぶ前の行なら登録し（<see cref="RecorderSettingsEditor.AddEmulator"/>），
    /// 登録済みの行なら種類を替えて（<see cref="RecorderSettingsEditor.ChangeEmulatorKind"/>），保存する．保存できたら，続けて読み直す．
    /// 選んだ種類は，保存している間も，行に見える．保存できなければ，前の種類（種類を選ぶ前の行は，なし）へ戻す（行は残る）．
    /// 保存できなかったとき（開けない・書けない）は，知らせも出す．
    /// 選択肢にない ID，いま選んでいる種類と同じ ID（大文字小文字は区別しない），保存している最中は，何もしない（受け付けない）．
    /// </summary>
    /// <param name="row">種類を選ぶ行．</param>
    /// <param name="kindId">選ぶ種類の ID．</param>
    public Task SelectKindAsync(EmulatorRow row, string kindId)
    {
        var choice = row.Kinds.FirstOrDefault(kind => IsSameId(kind.Id, kindId));
        if (choice is null || choice == row.SelectedKind || IsBusy)
        {
            return Task.CompletedTask;
        }

        // 保存へ渡すものは，保存の前に控える（保存は別のスレッドで動く）．
        var isPending = row.IsPending;
        var exePath = row.ExePath;
        var previous = row.SelectedKind;

        // 選んだものを，見せる．戻すのは，保存のあと（結び付けの受け口の外）．
        row.ShowKind(choice);

        return ChangeAsync(
            settings => isPending
                ? RecorderSettingsEditor.AddEmulator(settings, exePath, choice.Id)
                : RecorderSettingsEditor.ChangeEmulatorKind(settings, exePath, choice.Id),
            whenRejected: _ => row.ShowKind(previous),
            whenFailed: () => row.ShowKind(previous));
    }

    /// <summary>
    /// 行を消す．登録済みの行は，確認を挟まずに，登録を消して保存する（消えるのは設定の 1 行だけで，登録し直せば戻る）．
    /// 種類を選ぶ前の行は，まだ保存していないので，保存せずに，行をやめるだけ．
    /// 保存している間は，受け付けない．
    /// </summary>
    /// <param name="row">消す行．</param>
    public Task RemoveAsync(EmulatorRow row)
    {
        if (!row.IsPending)
        {
            var exePath = row.ExePath;
            return ChangeAsync(settings => RecorderSettingsEditor.RemoveEmulator(settings, exePath));
        }

        if (!IsBusy && _pending.Remove(row))
        {
            // 新しい操作を始めたので，前の操作の結果の知らせは消す．
            ClearNotice();
            PublishRows();
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 読んだ設定と注意を，表に出す．登録済みの行が，いま出しているものと中身が同じなら，入れ替えない（最初の 1 回は，必ず出す）．
    /// 種類を選ぶ前の行は，消さない（入れ替えても，同じ実体のまま末尾に残す）．ただし，その exe が登録されていたら，その行は消す．
    /// </summary>
    protected override void Show(RecorderSettingsRead.Loaded loaded, bool isFirst)
    {
        var kinds = ChoicesOf(loaded.Settings.CustomEmulatorKinds);
        var read = loaded.Settings.Emulators
            .Select(emulator => NewRow(
                emulator.ExePath,
                emulator.KindId,
                kinds,
                FindChoice(kinds, emulator.KindId),
                [.. loaded.Warnings.Where(warning => IsAbout(warning, emulator)).Select(warning => warning.Describe(Text))],
                isPending: false))
            .ToArray();

        // 読んだ設定に登録されていた exe は，種類を選ぶ前の行から外す（別の入口から入った）．
        var pending = _pending.Where(row => !read.Any(registered => IsSamePlace(registered.ExePath, row.ExePath))).ToList();
        var dropsAPendingRow = pending.Count != _pending.Count;

        // 種類を選ぶ前の行は，実体を替えずに，選択肢だけを最新にする（選びかけの部品を，作り直さない）．
        foreach (var row in pending)
        {
            row.UseKinds(kinds);
        }

        _kinds = kinds;

        // 同じ中身かは，中身（exe の場所，種類の ID，注意の文，選択肢，並び）で比べる．行は命令を持つので，行どうしの等しさや，
        // 一覧の実体では比べない（読むたびに，一覧の実体は別になる）．
        if (isFirst || dropsAPendingRow || !IsSame(_registered, read))
        {
            _registered = read;
            _pending = pending;
            PublishRows();
        }
    }

    /// <summary>表の行（登録済みの行のあとに，種類を選ぶ前の行）と，「ない」の出し分けを，いまの状態から決め直す．</summary>
    private void PublishRows()
    {
        Rows = [.. _registered, .. _pending];
        HasNoRows = HasLoaded && _rows.Count == 0;
    }

    /// <summary>行を作る．</summary>
    private EmulatorRow NewRow(
        string exePath, string kindId, IReadOnlyList<KindChoice> kinds, KindChoice? selectedKind, IReadOnlyList<string> warnings, bool isPending) =>
        new(exePath, kindId, kinds, selectedKind, warnings, isPending, SelectFromRow, RemoveAsync);

    /// <summary>行の種類の部品から，種類を選ばれたとき．保存の流れ（<see cref="SelectKindAsync"/>）を，結果を待たずに走らせる．</summary>
    private void SelectFromRow(EmulatorRow row, KindChoice choice) => Forward(SelectKindAsync(row, choice.Id));

    /// <summary>出している登録済みの行が，読んだ行と中身が同じか．</summary>
    private static bool IsSame(IReadOnlyList<EmulatorRow> shown, EmulatorRow[] read) =>
        shown.Count == read.Length && shown.Zip(read).All(pair => pair.First.HasSameContentAs(pair.Second));

    /// <summary>
    /// 種類の選択肢．用意してある種類のあとに，設定にある自作の種類．同じ ID（大文字小文字は区別しない）は，先のものだけ
    /// （用意してある種類が，同じ ID の自作の種類より優先される．<see cref="RecorderSettings.FindKind"/> と同じ）．
    /// </summary>
    private static IReadOnlyList<KindChoice> ChoicesOf(IReadOnlyList<EmulatorKind> custom) =>
        [.. EmulatorPresets.All
            .Concat(custom)
            .DistinctBy(kind => kind.Id, StringComparer.OrdinalIgnoreCase)
            .Select(kind => new KindChoice(kind.Id, kind.DisplayName, kind.Platform))];

    /// <summary>ID から種類の選択肢を探す．なければ null．</summary>
    private static KindChoice? FindChoice(IReadOnlyList<KindChoice> kinds, string kindId) =>
        kinds.FirstOrDefault(kind => IsSameId(kind.Id, kindId));

    /// <summary>
    /// その注意は，その行についてのものか．exe についてのもの（exe が見つからない，絶対パスでない．値が exe の場所）と，
    /// 種類についてのもの（種類がない．値が，その行の種類の ID）．
    /// </summary>
    private static bool IsAbout(SettingsWarning warning, EmulatorRegistration emulator) => warning.Kind switch
    {
        SettingsWarningKind.EmulatorExeNotFound or SettingsWarningKind.PathNotAbsolute => warning.Value == emulator.ExePath,
        SettingsWarningKind.UnknownEmulatorKind => warning.Value == emulator.KindId,
        _ => false,
    };

    /// <summary>
    /// 同じ場所か．<see cref="PathNormalizer"/> でそろえた形（絶対パス，区切りは <c>\</c>，末尾の区切りなし）を，大文字小文字を区別せずに比べる．
    /// 変更の決まり（<see cref="RecorderSettingsEditor.AddEmulator"/> の「同じ exe」）と同じ見方で，足す前の確かめが，保存の決まりと食い違わないようにする．
    /// </summary>
    private static bool IsSamePlace(string a, string b) =>
        string.Equals(PathNormalizer.Normalize(a), PathNormalizer.Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>ID が同じか．設定に保存する種類の ID は，大文字小文字を区別しない（<see cref="RecorderSettings.FindKind"/> と同じ）．</summary>
    private static bool IsSameId(string id, string other) => string.Equals(id, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 結果を待たずに走らせる．例外は握りつぶさず，呼んだ側の文脈（UI のスレッド）へ流す
    /// （画面全体の，未処理の例外の扱いに任せる）．プロパティの setter から，非同期の処理を呼ぶときに使う．
    /// </summary>
    private static async void Forward(Task task) => await task;
}
