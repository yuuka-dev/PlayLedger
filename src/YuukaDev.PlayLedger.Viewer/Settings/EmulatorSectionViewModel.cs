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
/// 行の実体は，読み直しでも使い回す（<see cref="EmulatorSectionViewModel"/>）．
/// 中身（exe の場所，選択肢，選んでいる種類と機種，注意，種類を選ぶ前か）が替わったら，行が通知する．
/// そのため，中身だけが替わるとき，画面の行の部品は作り直されない（キーボードのフォーカスも，部品に残る）．
/// </summary>
public sealed class EmulatorRow : ObservableObject
{
    private readonly Action<EmulatorRow, KindChoice> _select;

    private string _exePath;
    private IReadOnlyList<KindChoice> _kinds;
    private KindChoice? _selectedKind;
    private IReadOnlyList<string> _warnings;
    private bool _isPending;

    /// <summary>作る．行を作って並べるのは <see cref="EmulatorSectionViewModel"/>．</summary>
    /// <param name="exePath">exe の場所．</param>
    /// <param name="kinds">種類の選択肢．</param>
    /// <param name="selectedKind">選んでいる種類．種類を選ぶ前と，選択肢にない種類のときは null．</param>
    /// <param name="warnings">行の下に出す注意（文にしたもの）．</param>
    /// <param name="isPending">種類を選ぶ前（まだ保存していない行）か．</param>
    /// <param name="select">種類を選んだときの処理（<see cref="EmulatorSectionViewModel.SelectKindAsync"/>）．</param>
    /// <param name="remove">「削除」「やめる」を押したときの処理（<see cref="EmulatorSectionViewModel.RemoveAsync"/>）．</param>
    internal EmulatorRow(
        string exePath,
        IReadOnlyList<KindChoice> kinds,
        KindChoice? selectedKind,
        IReadOnlyList<string> warnings,
        bool isPending,
        Action<EmulatorRow, KindChoice> select,
        Func<EmulatorRow, Task> remove)
    {
        _exePath = exePath;
        _kinds = kinds;
        _selectedKind = selectedKind;
        _warnings = warnings;
        _isPending = isPending;
        _select = select;

        // コマンドの処理は戻り値のない Action なので，async の例外は握りつぶさずに UI の文脈へ流す
        // （画面全体の，未処理の例外の扱いに任せる．DisplaySectionViewModel のコマンドと同じ書き方）．
        RemoveCommand = new RelayCommand(async () => await remove(this));
    }

    /// <summary>exe の場所．読み直しで，設定に入っている書き方（大文字小文字など）が違っていたら，その書き方に替わる（変わったら通知する）．</summary>
    public string ExePath => _exePath;

    /// <summary>種類の選択肢．用意してある種類と，設定にある自作の種類．中身が替わったら（自作の種類が増減した）通知する．</summary>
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

    /// <summary>行の下に出す注意（文にしたもの）．なければ空．この行の exe と種類についての注意だけ．変わったら通知する．</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>
    /// 種類を選ぶ前（まだ保存していない行）か．変わったら通知する．
    /// 種類を選んで保存できたとき，または，その exe が別の入口から登録されたとき，同じ行が，登録済みの行に切り替わる（偽になる）．
    /// </summary>
    public bool IsPending => _isPending;

    /// <summary>登録済みの行は消す．種類を選ぶ前の行は，保存せずに，行をやめる．</summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>選んだ種類を，見せる．選んだとき（保存している間も，選んだものが見える）と，保存できなかったとき（前の種類へ戻す）に使う．</summary>
    /// <param name="kind">見せる種類．</param>
    internal void ShowKind(KindChoice? kind)
    {
        if (Set(ref _selectedKind, kind, nameof(SelectedKind)))
        {
            Raise(nameof(Platform));
        }
    }

    /// <summary>種類の選択肢を，最新にする．同じ中身なら，何もしない（実体も替えない）．</summary>
    /// <param name="kinds">最新の選択肢．</param>
    internal void UseKinds(IReadOnlyList<KindChoice> kinds) => Apply(_exePath, kinds, _selectedKind, _warnings, _isPending);

    /// <summary>
    /// 読んだ中身を，この行に当てる．替わったものだけ，通知する（全部同じなら，何も通知しない）．
    /// 選択肢は，中身が同じなら実体を替えない（部品に，選択肢を替えられたと見せない）．
    /// 中身が替わったとき，種類を選ぶ部品が選択を外し，null を書き戻すことがあるかは，ウィンドウなしのテストでは，起きなかった（本物のウィンドウでは，確かめていない）．
    /// 起きても，<see cref="SelectedKind"/> は null を無視するので，行の値は残る．
    /// </summary>
    /// <param name="exePath">設定に入っている exe の場所．</param>
    /// <param name="kinds">種類の選択肢．</param>
    /// <param name="selectedKind">選んでいる種類．選択肢にない種類のときは null．</param>
    /// <param name="warnings">行の下に出す注意．</param>
    /// <param name="isPending">種類を選ぶ前か．</param>
    internal void Apply(string exePath, IReadOnlyList<KindChoice> kinds, KindChoice? selectedKind, IReadOnlyList<string> warnings, bool isPending)
    {
        Set(ref _exePath, exePath, nameof(ExePath));

        if (!_kinds.SequenceEqual(kinds))
        {
            _kinds = kinds;
            Raise(nameof(Kinds));
        }

        if (Set(ref _selectedKind, selectedKind, nameof(SelectedKind)))
        {
            Raise(nameof(Platform));
        }

        if (!_warnings.SequenceEqual(warnings))
        {
            _warnings = warnings;
            Raise(nameof(Warnings));
        }

        Set(ref _isPending, isPending, nameof(IsPending));
    }
}

/// <summary>
/// 「エミュレータ」の節の裏側．登録したエミュレータ（exe と種類）を表で出し，exe を足す・種類を選ぶ・消すと，その場で保存する（保存のボタンはない）．
/// 変更を当てる決まりは <see cref="RecorderSettingsEditor"/>，読み書きは <see cref="IRecorderSettingsStore"/>（画面が持っている古い内容ではなく，保存するときに読んだ内容へ当てる）．
/// 読む・保存する・知らせる流れは，土台（<see cref="RecorderSettingsSectionViewModel"/>）が受け持つ．
/// exe を選んだだけでは保存せず，末尾に，種類を選ぶ前の行を足す．種類を選んだときに保存する（登録済みの行の種類を選び直したときも同じ）．
/// 読み直しでは，行の実体を使い回す: いまの行と，読んだ登録を，exe の場所（大文字小文字などを除いて同じ場所）で対応づけ，
/// 対応した行は，同じ実体のまま，中身（種類，機種，注意，選択肢，exe の書き方）だけを替える（替わった行が通知する）．
/// 種類を選ぶ前の行は，読んだ設定に登録がなければ，消さずに末尾に残す．登録されていたら（自分で種類を選んで保存できたとき，または，JSON の入口など，別の入口から登録されたとき），
/// その行の実体が，登録済みの行に切り替わる．
/// 一覧（<see cref="Rows"/>）が新しくなるのは，行の実体の並びが変わるとき（行が増える・減る，並びが替わる）だけ．
/// 一覧が新しくなると，画面は行の部品を作り直す．中身だけが替わるとき（種類を選んで保存できたとき，種類を選ぶ前の行が登録されて並びが替わらないとき，など）は，作り直さない．
/// </summary>
public sealed class EmulatorSectionViewModel : RecorderSettingsSectionViewModel
{
    /// <summary>もう登録されている exe を選んだときの知らせの，文言のキー．</summary>
    private const string AlreadyRegisteredKey = "viewer.settings.emulators.already_registered";

    private readonly ISettingsDialogs _dialogs;

    /// <summary>種類の選択肢．最後に読めたときのもの（まだ読めていない間は，用意してある種類だけ）．</summary>
    private IReadOnlyList<KindChoice> _kinds = ChoicesOf([]);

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

    /// <summary>
    /// 表の行．登録済みの行（保存されている順）のあとに，種類を選ぶ前の行．
    /// 行の実体の並びが変わったとき（行が増える・減る，並びが替わる）だけ，新しい一覧に替わり，通知する．
    /// 行の中身だけが替わるときは，一覧は同じ実体のまま，行が通知する（画面の部品は作り直されない）．
    /// </summary>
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

        if (_rows.Any(row => !row.IsPending && IsSamePlace(row.ExePath, path)))
        {
            Tell(AlreadyRegisteredKey);
            return Task.CompletedTask;
        }

        if (_rows.Any(row => row.IsPending && IsSamePlace(row.ExePath, path)))
        {
            return Task.CompletedTask;
        }

        // 種類を選ぶ前の行は，末尾に並ぶ（登録済みの行のあと）．いまの行は，同じ実体のまま．
        Rows = [.. _rows, NewRow(path, _kinds, selectedKind: null, warnings: [], isPending: true)];
        UpdateHasNoRows();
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

        if (!IsBusy && _rows.Contains(row))
        {
            // 新しい操作を始めたので，前の操作の結果の知らせは消す．
            ClearNotice();
            Rows = [.. _rows.Where(other => !ReferenceEquals(other, row))];
            UpdateHasNoRows();
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 読んだ設定と注意を，表に出す．読めた印（<see cref="RecorderSettingsSectionViewModel.HasLoaded"/>）は，この関数が呼ばれる時点で，もう立っている．
    /// 行の実体を使い回す: いまの行と，読んだ登録を，exe の場所で対応づける（登録済みの行を先に探し，なければ，種類を選ぶ前の行）．
    /// 対応した行は，同じ実体のまま，中身を替える（<see cref="EmulatorRow.Apply"/>）．対応する行がない登録は，行を作る．
    /// 読んだ登録に対応しなかった登録済みの行（別の入口で消された）は，表から外す．対応しなかった，種類を選ぶ前の行は，同じ実体のまま，末尾に残す．
    /// 一覧は，行の実体の並びが変わったときだけ，新しくする．
    /// </summary>
    protected override void Show(RecorderSettingsRead.Loaded loaded, bool isFirst)
    {
        var kinds = ChoicesOf(loaded.Settings.CustomEmulatorKinds);
        _kinds = kinds;

        // いまの行を，場所（そろえた形）で探せるようにする．読んだ登録 1 つにつき，行を 1 つ使う（同じ場所の登録が 2 つあれば，行も 2 つ）．
        var available = _rows.Select(row => (Row: row, Place: PlaceOf(row.ExePath))).ToList();
        var registered = new List<EmulatorRow>();
        foreach (var emulator in loaded.Settings.Emulators)
        {
            var selectedKind = FindChoice(kinds, emulator.KindId);
            // 文の重なりは除く: 同じ知らない種類の ID を，2 つの登録が使うと，検査は同じ注意を 2 件出し，どちらの行も，両方を拾う
            IReadOnlyList<string> warnings =
                [.. loaded.Warnings.Where(warning => IsAbout(warning, emulator)).Select(warning => warning.Describe(Text)).Distinct()];
            var place = PlaceOf(emulator.ExePath);

            // 登録済みの行から先に探す．なければ，種類を選ぶ前の行（登録された）を，登録済みの行に切り替える．
            var index = available.FindIndex(entry => !entry.Row.IsPending && SamePlace(entry.Place, place));
            if (index < 0)
            {
                index = available.FindIndex(entry => entry.Row.IsPending && SamePlace(entry.Place, place));
            }

            if (index < 0)
            {
                registered.Add(NewRow(emulator.ExePath, kinds, selectedKind, warnings, isPending: false));
                continue;
            }

            var row = available[index].Row;
            available.RemoveAt(index);
            row.Apply(emulator.ExePath, kinds, selectedKind, warnings, isPending: false);
            registered.Add(row);
        }

        // 登録されなかった，種類を選ぶ前の行は，同じ実体のまま，末尾に残す（足した順）．選択肢だけを最新にする．
        var pending = available.Where(entry => entry.Row.IsPending).Select(entry => entry.Row).ToList();
        foreach (var row in pending)
        {
            row.UseKinds(kinds);
        }

        // 行の実体の並びが変わったときだけ，新しい一覧にする（実体で比べる．行は，読むたびに作り直さない）．
        List<EmulatorRow> rows = [.. registered, .. pending];
        if (!rows.SequenceEqual(_rows))
        {
            Rows = rows;
        }

        UpdateHasNoRows();
    }

    /// <summary>「ない」の出し分けを，いまの行から決め直す．読めていて，行が 1 つもないときだけ真．</summary>
    private void UpdateHasNoRows() => HasNoRows = HasLoaded && _rows.Count == 0;

    /// <summary>行を作る．</summary>
    private EmulatorRow NewRow(string exePath, IReadOnlyList<KindChoice> kinds, KindChoice? selectedKind, IReadOnlyList<string> warnings, bool isPending) =>
        new(exePath, kinds, selectedKind, warnings, isPending, SelectFromRow, RemoveAsync);

    /// <summary>行の種類の部品から，種類を選ばれたとき．保存の流れ（<see cref="SelectKindAsync"/>）を，結果を待たずに走らせる．</summary>
    private void SelectFromRow(EmulatorRow row, KindChoice choice) => Forward(SelectKindAsync(row, choice.Id));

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

    /// <summary>場所を比べる形．<see cref="PathNormalizer"/> でそろえた形（絶対パス，区切りは <c>\</c>，末尾の区切りなし）．</summary>
    private static string PlaceOf(string path) => PathNormalizer.Normalize(path);

    /// <summary>そろえた場所（<see cref="PlaceOf"/>）が同じか．大文字小文字は区別しない．</summary>
    private static bool SamePlace(string placeA, string placeB) => string.Equals(placeA, placeB, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 同じ場所か．そろえた形を，大文字小文字を区別せずに比べる．
    /// 変更の決まり（<see cref="RecorderSettingsEditor.AddEmulator"/> の「同じ exe」）と同じ見方で，足す前の確かめと，読み直しの対応づけが，保存の決まりと食い違わないようにする．
    /// </summary>
    private static bool IsSamePlace(string a, string b) => SamePlace(PlaceOf(a), PlaceOf(b));

    /// <summary>ID が同じか．設定に保存する種類の ID は，大文字小文字を区別しない（<see cref="RecorderSettings.FindKind"/> と同じ）．</summary>
    private static bool IsSameId(string id, string other) => string.Equals(id, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 結果を待たずに走らせる．例外は握りつぶさず，呼んだ側の文脈（UI のスレッド）へ流す
    /// （画面全体の，未処理の例外の扱いに任せる）．プロパティの setter から，非同期の処理を呼ぶときに使う．
    /// </summary>
    private static async void Forward(Task task) => await task;
}
