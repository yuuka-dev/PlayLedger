using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Settings;
using static YuukaDev.PlayLedger.Viewer.Tests.SettingsTestData;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class EmulatorSectionViewModelTests
{
    // exe の場所は，実際の PC の場所ではなく，作りものにする
    private const string Pcsx2 = @"E:\Emu\pcsx2-qt.exe";
    private const string Dolphin = @"E:\Emu\Dolphin.exe";
    private const string Ppsspp = @"E:\Emu\PPSSPPWindows64.exe";

    /// <summary>設定にある自作の種類．</summary>
    private static readonly EmulatorKind CustomKind = new("my-emu", "自作エミュレータ", "Switch", "^(?<title>.+)$");

    /// <summary>エミュレータを登録した設定．ほかは初期値．</summary>
    /// <param name="emulators">登録するエミュレータ．</param>
    private static RecorderSettings WithEmulators(params EmulatorRegistration[] emulators) =>
        RecorderSettings.Default with { Emulators = emulators };

    /// <summary>節の裏側と，その代役（記録の設定の入口，窓）を作る．日本語．</summary>
    private static (EmulatorSectionViewModel Vm, FakeRecorderSettingsStore Store, FakeSettingsDialogs Dialogs) Make(RecorderSettings? settings = null)
    {
        var store = new FakeRecorderSettingsStore(settings);
        var dialogs = new FakeSettingsDialogs();
        return (new EmulatorSectionViewModel(store, dialogs, Ja), store, dialogs);
    }

    /// <summary>条件がそろうまで待つ（上限 10 秒）．別のスレッドの呼び出しが，代役に入ったことを待つのに使う．</summary>
    private static void WaitUntil(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)), "上限の 10 秒までに，条件がそろいませんでした．");

    /// <summary>
    /// 次の読み込み 1 回だけを，門で止められる入口．読んだ中身は，止める前に決める（代役 <see cref="FakeRecorderSettingsStore"/> と同じ）．
    /// 代役の門は，読み込みと保存の両方を止めるので，保存は進めて，読み込みだけを止めたいときに使う．
    /// </summary>
    /// <param name="inner">中身を持つ代役．</param>
    private sealed class HoldableReadStore(FakeRecorderSettingsStore inner) : IRecorderSettingsStore
    {
        private ManualResetEventSlim? _holdNext;

        /// <summary>次の読み込み 1 回を，この門が開くまで止める．</summary>
        public void HoldNextRead(ManualResetEventSlim gate) => Volatile.Write(ref _holdNext, gate);

        public RecorderSettingsRead Read()
        {
            // 止めるかは，呼ばれたときに決める（読む前）．あとの読み込みが，この門を取らないようにする．
            var gate = Interlocked.Exchange(ref _holdNext, null);
            var result = inner.Read();
            if (gate is not null && !gate.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException("門が，上限の 10 秒までに開きませんでした．テストで，門を開け忘れていないか確かめてください．");
            }

            return result;
        }

        public UpdateResult TryUpdate(Func<RecorderSettings, EditResult> edit) => inner.TryUpdate(edit);
    }

    /// <summary>
    /// 次の読み込み・保存 1 回だけ，例外を投げる入口．そのほかは，代役 <see cref="FakeRecorderSettingsStore"/> に任せる．
    /// 本物の入口は，開けない・書けないときは，例外ではなく結果で返す．ここで投げるのは，想定していない例外（プログラムの誤り）で，
    /// 外へ出る決まり（保存できなかった，読めなかった，という知らせにしない）の道を確かめるためのもの．
    /// </summary>
    /// <param name="inner">中身を持つ代役．</param>
    private sealed class FaultyStore(FakeRecorderSettingsStore inner) : IRecorderSettingsStore
    {
        /// <summary>次の読み込み 1 回で投げる例外．投げたら，空に戻る．</summary>
        public Exception? NextReadFailure { get; set; }

        /// <summary>次の保存 1 回で投げる例外．投げたら，空に戻る．</summary>
        public Exception? NextUpdateFailure { get; set; }

        public RecorderSettingsRead Read()
        {
            if (NextReadFailure is { } failure)
            {
                NextReadFailure = null;
                throw failure;
            }

            return inner.Read();
        }

        public UpdateResult TryUpdate(Func<RecorderSettings, EditResult> edit)
        {
            if (NextUpdateFailure is { } failure)
            {
                NextUpdateFailure = null;
                throw failure;
            }

            return inner.TryUpdate(edit);
        }
    }

    // 作っただけでは，読みも保存もしない（見ているだけで保存しない．読むのは，読み直しの知らせが来てから）．最初は，何も出していない
    [Fact]
    public void Constructor_DoesNotReadOrSave()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));

        Assert.Equal(0, store.Reads);
        Assert.Equal(0, store.Updates);
        Assert.Equal(0, dialogs.PickExeCalls);
        Assert.Equal(0, dialogs.ConfirmCalls);
        Assert.Empty(vm.Rows);
        Assert.False(vm.HasNoRows);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Message);
    }

    // 設定の画面の枠が，この節を読み直し（IRefreshable）の相手と，知らせ（ISectionMessage）の持ち主として扱える
    [Fact]
    public void ViewModel_IsRefreshableAndHasASectionMessage()
    {
        var (vm, _, _) = Make();

        Assert.IsAssignableFrom<IRefreshable>(vm);
        Assert.IsAssignableFrom<ISectionMessage>(vm);
    }

    // 読めたら，登録が保存されている順に並ぶ．行の種類は，選択肢の名前（PCSX2（Qt 版））と機種（PS2）で出る．注意はなく，保存もしない
    [Fact]
    public async Task RefreshAsync_Loaded_ShowsTheRegistrationsWithKindAndPlatform()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));

        await vm.RefreshAsync();

        Assert.Equal([Pcsx2, Dolphin], vm.Rows.Select(row => row.ExePath));
        var first = vm.Rows[0];
        Assert.Equal("pcsx2-qt", first.SelectedKind?.Id);
        Assert.Equal("PCSX2（Qt 版）", first.SelectedKind?.DisplayName);
        Assert.Equal("PS2", first.Platform);
        Assert.Equal("dolphin", vm.Rows[1].SelectedKind?.Id);
        Assert.Equal("Wii・GC", vm.Rows[1].Platform);
        Assert.All(vm.Rows, row =>
        {
            Assert.False(row.IsPending);
            Assert.Empty(row.Warnings);
        });
        Assert.False(vm.HasNoRows);
        Assert.Null(vm.Message);
        Assert.Equal(0, store.Updates);
    }

    // 種類の選択肢は，用意してある 6 種（並びもそのまま）のあとに，設定にある自作の種類．どの行も，同じ選択肢を持つ
    [Fact]
    public async Task Rows_Kinds_AreThePresetsAndTheCustomKinds()
    {
        var (vm, _, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin"))
            with { CustomEmulatorKinds = [CustomKind] });

        await vm.RefreshAsync();

        foreach (var row in vm.Rows)
        {
            Assert.Equal(7, row.Kinds.Count);
            Assert.Equal(
                EmulatorPresets.All.Select(kind => new KindChoice(kind.Id, kind.DisplayName, kind.Platform)),
                row.Kinds.Take(6));
            Assert.Equal(new KindChoice("my-emu", "自作エミュレータ", "Switch"), row.Kinds[6]);
        }
    }

    // 用意してある種類と同じ ID の自作の種類（大文字小文字を除く）と，同じ ID の自作の種類の 2 つ目は，選択肢に出さない
    // （用意してある種類が優先される．ID で探す決まり（RecorderSettings.FindKind）と，選択肢が食い違わないように）
    [Fact]
    public async Task Rows_Kinds_DoNotListAShadowedCustomKind()
    {
        var shadowing = new EmulatorKind("PCSX2-QT", "上書きの自作", "X", "^(?<title>.+)$");
        var twin = new EmulatorKind("MY-EMU", "同じ ID の 2 つ目", "Y", "^(?<title>.+)$");
        var (vm, _, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "PCSX2-QT"))
            with { CustomEmulatorKinds = [shadowing, CustomKind, twin] });

        await vm.RefreshAsync();

        var row = Assert.Single(vm.Rows);
        Assert.Equal(7, row.Kinds.Count);
        Assert.Equal("自作エミュレータ", row.Kinds[6].DisplayName);
        Assert.DoesNotContain(row.Kinds, kind => kind.DisplayName is "上書きの自作" or "同じ ID の 2 つ目");

        // 登録の種類の ID が，用意してある種類と大文字小文字だけ違っても，用意してある種類を選んでいる
        Assert.Equal("pcsx2-qt", row.SelectedKind?.Id);
        Assert.Equal("PS2", row.Platform);
    }

    // 自作の種類を登録した行は，その種類（名前と機種）を選んでいる
    [Fact]
    public async Task RefreshAsync_CustomKind_IsSelectedWithItsPlatform()
    {
        var (vm, _, _) = Make(WithEmulators(new EmulatorRegistration(Ppsspp, "my-emu")) with { CustomEmulatorKinds = [CustomKind] });

        await vm.RefreshAsync();

        var row = Assert.Single(vm.Rows);
        Assert.Equal("自作エミュレータ", row.SelectedKind?.DisplayName);
        Assert.Equal("Switch", row.Platform);
    }

    // 種類が，選択肢にない（知らない）登録の行は，選んでいる種類も機種もなく，注意（「エミュレータの種類「nope」がありません…」）が出る．種類を選べば，その種類で保存される
    [Fact]
    public async Task RefreshAsync_UnknownKind_HasNoSelectionAndWarns()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "nope")));
        store.Warnings = [new SettingsWarning(SettingsWarningKind.UnknownEmulatorKind, "nope")];

        await vm.RefreshAsync();

        var row = Assert.Single(vm.Rows);
        Assert.False(row.IsPending);
        Assert.Null(row.SelectedKind);
        Assert.Equal(string.Empty, row.Platform);
        var warning = Assert.Single(row.Warnings);
        Assert.Equal(new SettingsWarning(SettingsWarningKind.UnknownEmulatorKind, "nope").Describe(Ja), warning);
        Assert.StartsWith("エミュレータの種類「nope」がありません", warning, StringComparison.Ordinal);

        await vm.SelectKindAsync(row, "dolphin");

        Assert.Equal([new EmulatorRegistration(Pcsx2, "dolphin")], store.Settings.Emulators);
    }

    // 知らない種類の ID を，2 つの登録が使うと（手で書いた設定ファイルを入れたとき），検査は同じ注意を 2 件出す．
    // 行は自分の種類の ID の注意を全部拾うので，それぞれの行には，同じ文を 1 つだけ出す
    [Fact]
    public async Task RefreshAsync_SameUnknownKindOnTwoRegistrations_ShowsTheWarningOnceOnEachRow()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "nope"), new EmulatorRegistration(Dolphin, "nope")));
        var warning = new SettingsWarning(SettingsWarningKind.UnknownEmulatorKind, "nope");
        store.Warnings = [warning, warning];

        await vm.RefreshAsync();

        Assert.Equal(2, vm.Rows.Count);
        Assert.All(vm.Rows, row => Assert.Equal([warning.Describe(Ja)], row.Warnings));
    }

    // exe が見つからない注意は，その行だけに出る（「エミュレータの exe が見つかりません: 場所」）．ほかの行は空
    [Fact]
    public async Task RefreshAsync_ExeNotFound_WarnsOnThatRow()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));
        store.Warnings = [new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, Pcsx2)];

        await vm.RefreshAsync();

        Assert.Equal([$"エミュレータの exe が見つかりません: {Pcsx2}"], vm.Rows[0].Warnings);
        Assert.Empty(vm.Rows[1].Warnings);
    }

    // 絶対パスでない exe の注意も，その行に出る（「ドライブから始まる絶対パスで書いてください: emu.exe」）
    [Fact]
    public async Task RefreshAsync_RelativeExe_WarnsOnThatRow()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration("emu.exe", "dolphin"), new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        store.Warnings = [new SettingsWarning(SettingsWarningKind.PathNotAbsolute, "emu.exe")];

        await vm.RefreshAsync();

        Assert.Equal(["ドライブから始まる絶対パスで書いてください: emu.exe"], vm.Rows[0].Warnings);
        Assert.Empty(vm.Rows[1].Warnings);
    }

    // 1 つの行に，exe の注意と種類の注意が両方あるときは，読んだ注意の順のまま並ぶ（検査は，exe，種類の順に出す）．
    // その行についてでない注意（別の種類の ID，値が同じでも別の種類の注意）は出ない
    [Fact]
    public async Task RefreshAsync_Warnings_ArePickedByTheRowTheyAreAbout()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "nope"), new EmulatorRegistration(Dolphin, "dolphin")));
        store.Warnings =
        [
            new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, Pcsx2),
            new SettingsWarning(SettingsWarningKind.UnknownEmulatorKind, "nope"),
            new SettingsWarning(SettingsWarningKind.UnknownEmulatorKind, "other"),
            new SettingsWarning(SettingsWarningKind.WatchFolderNotFound, Dolphin),
            new SettingsWarning(SettingsWarningKind.UnusableTitlePattern, "my-emu: x"),
        ];

        await vm.RefreshAsync();

        Assert.Equal(2, vm.Rows[0].Warnings.Count);
        Assert.Equal($"エミュレータの exe が見つかりません: {Pcsx2}", vm.Rows[0].Warnings[0]);
        Assert.StartsWith("エミュレータの種類「nope」", vm.Rows[0].Warnings[1], StringComparison.Ordinal);
        Assert.Empty(vm.Rows[1].Warnings);
    }

    // 読めていて，登録が 1 つもないときだけ，「ない」と言う（読む前は言わない）．読んだら，そのことを画面へ知らせる．
    // 種類を選ぶ前の行があるときは，行があるので言わない．その行をやめたら，また言う
    [Fact]
    public async Task RefreshAsync_NoRegistrations_SaysSo()
    {
        var (vm, _, dialogs) = Make();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.False(vm.HasNoRows);

        await vm.RefreshAsync();

        Assert.True(vm.HasNoRows);
        Assert.Empty(vm.Rows);
        Assert.Contains(nameof(EmulatorSectionViewModel.HasNoRows), raised);

        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        Assert.False(vm.HasNoRows);

        await vm.RemoveAsync(vm.Rows[0]);
        Assert.True(vm.HasNoRows);
    }

    // まだ 1 回も読めていない間は，種類を選ぶ前の行を足しても，やめても，「登録がありません」とは言わない（読めていないので）．
    // 最初に読めたとき，種類を選ぶ前の行は，同じ実体のまま，登録済みの行のあとに残る
    [Fact]
    public async Task RefreshAsync_FirstRead_KeepsAPendingRowAddedBeforeIt()
    {
        var (vm, _, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        Assert.False(vm.HasNoRows);
        var pending = Assert.Single(vm.Rows);

        await vm.RemoveAsync(pending);
        Assert.False(vm.HasNoRows);
        Assert.Empty(vm.Rows);

        await vm.AddExeAsync();
        pending = Assert.Single(vm.Rows);

        await vm.RefreshAsync();

        Assert.Equal([Pcsx2, Dolphin], vm.Rows.Select(row => row.ExePath));
        Assert.Same(pending, vm.Rows[1]);
        Assert.False(vm.HasNoRows);
    }

    // 最初の読み込みが失敗したときは，まだ読めていないので，「登録がありません」とは言わない．次に読めたら，実際のとおりに出す
    [Fact]
    public async Task RefreshAsync_FirstReadFails_DoesNotSayThereAreNoRows()
    {
        var (vm, store, _) = Make();
        store.FailNextRead = true;

        await vm.RefreshAsync();

        Assert.False(vm.HasNoRows);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);

        await vm.RefreshAsync();

        Assert.True(vm.HasNoRows);
        Assert.Null(vm.Message);
    }

    // 読めなかったら，行は前のまま残して（種類を選ぶ前の行も），読めなかったことを知らせる．そのあと読めたら，知らせは消える
    [Fact]
    public async Task RefreshAsync_ReadFails_KeepsTheRowsAndTells()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        var rows = vm.Rows;
        store.FailNextRead = true;

        await vm.RefreshAsync();

        Assert.Same(rows, vm.Rows);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);
        Assert.NotEqual("viewer.settings.read_failed", vm.Message);

        await vm.RefreshAsync();

        Assert.Null(vm.Message);
        Assert.Equal([Pcsx2, Dolphin], vm.Rows.Select(row => row.ExePath));
    }

    // exe を選んだら，末尾に，種類を選ぶ前の行（IsPending．種類は null）を足す．この時点では保存しない（読み直しもしない）．
    // 窓に渡したファイルの種類の欄の名前は「実行ファイル」．行の選択肢は，用意してある種類
    [Fact]
    public async Task AddExeAsync_Picked_AddsAPendingRowWithoutSaving()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        var before = store.Settings;
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        dialogs.NextExe = Dolphin;

        await vm.AddExeAsync();

        Assert.Equal([Pcsx2, Dolphin], vm.Rows.Select(row => row.ExePath));
        Assert.False(vm.Rows[0].IsPending);
        var pending = vm.Rows[1];
        Assert.True(pending.IsPending);
        Assert.Null(pending.SelectedKind);
        Assert.Equal(string.Empty, pending.Platform);
        Assert.Empty(pending.Warnings);
        Assert.Equal(6, pending.Kinds.Count);
        Assert.Equal(0, store.Updates);
        Assert.Equal(1, store.Reads);
        Assert.Same(before, store.Settings);
        Assert.Equal(["実行ファイル"], dialogs.ExeFilterLabels);
        Assert.Equal([Ja["viewer.settings.emulators.exe_filter"]], dialogs.ExeFilterLabels);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Message);
        Assert.Contains(nameof(EmulatorSectionViewModel.Rows), raised);
    }

    // 窓を取り消したら，何もしない（行を足さず，保存せず，知らせも変えない）
    [Fact]
    public async Task AddExeAsync_Cancelled_DoesNothing()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        var rows = vm.Rows;
        dialogs.NextExe = Pcsx2;
        await vm.AddExeAsync();
        var notice = vm.Message;
        Assert.NotNull(notice);
        dialogs.NextExe = null;

        await vm.AddExeAsync();

        Assert.Equal(2, dialogs.PickExeCalls);
        Assert.Same(rows, vm.Rows);
        Assert.Equal(0, store.Updates);
        Assert.Equal(notice, vm.Message);
        Assert.False(vm.IsBusy);
    }

    // 命令（「exe を追加…」のボタン）からも，同じように足せる（命令は，対応する処理を呼ぶだけ）
    [Fact]
    public void AddExeCommand_Execute_AddsAPendingRow()
    {
        var (vm, store, dialogs) = Make();
        dialogs.NextExe = Dolphin;

        vm.AddExeCommand.Execute(null);

        var pending = Assert.Single(vm.Rows);
        Assert.True(pending.IsPending);
        Assert.Equal(Dolphin, pending.ExePath);
        Assert.Equal(1, dialogs.PickExeCalls);
        Assert.Equal(0, store.Updates);
    }

    // もう登録されている exe（大文字小文字，区切りの書き方，.. を除いて同じ場所）を選んだら，行を足さずに知らせる（「その exe は，もう登録されています．」）．保存はしない．
    // 足すときの決まり（RecorderSettingsEditor.AddEmulator の「同じ exe」）と同じ見方
    [Theory]
    [InlineData(@"e:\emu\PCSX2-QT.EXE")]
    [InlineData("E:/Emu/pcsx2-qt.exe")]
    [InlineData(@"E:\Emu\..\Emu\pcsx2-qt.exe")]
    [InlineData(Pcsx2)]
    public async Task AddExeAsync_AlreadyRegistered_TellsInsteadOfAdding(string picked)
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        var rows = vm.Rows;
        dialogs.NextExe = picked;

        await vm.AddExeAsync();

        Assert.Same(rows, vm.Rows);
        Assert.Equal(Ja["viewer.settings.emulators.already_registered"], vm.Message);
        Assert.Equal("その exe は，もう登録されています．", vm.Message);
        Assert.Equal(0, store.Updates);
        Assert.False(vm.IsBusy);

        // 足すときの決まりも，同じ場所と見る（画面の確かめが，保存の決まりと食い違わない）
        var edited = RecorderSettingsEditor.AddEmulator(store.Settings, picked, "dolphin");
        Assert.Equal(EditRejection.AlreadyExists, edited.Rejection);
    }

    // 種類を選ぶ前の行に，同じ exe がもうあるときも，足さない（大文字小文字を除いて同じ場所）．行の実体は，そのまま．登録されているわけではないので，知らせは出さない
    [Theory]
    [InlineData(Dolphin)]
    [InlineData(@"e:\emu\DOLPHIN.EXE")]
    public async Task AddExeAsync_SamePendingExe_DoesNotAddTwice(string again)
    {
        var (vm, store, dialogs) = Make();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        var pending = Assert.Single(vm.Rows);
        dialogs.NextExe = again;

        await vm.AddExeAsync();

        Assert.Same(pending, Assert.Single(vm.Rows));
        Assert.Null(vm.Message);
        Assert.Equal(0, store.Updates);
    }

    // 続けて別の exe を選ぶと，種類を選ぶ前の行が，足した順に並ぶ．登録済みの行のあとに並ぶ
    [Fact]
    public async Task AddExeAsync_TwoExes_AddsTwoPendingRowsAfterTheRegisteredOnes()
    {
        var (vm, _, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();

        dialogs.NextExe = Ppsspp;
        await vm.AddExeAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();

        Assert.Equal([Pcsx2, Ppsspp, Dolphin], vm.Rows.Select(row => row.ExePath));
        Assert.Equal([false, true, true], vm.Rows.Select(row => row.IsPending));
    }

    // 新しい exe を足したら，前の「もう登録されています」の知らせは消える（新しい操作を始めたので）
    [Fact]
    public async Task AddExeAsync_NewExe_ClearsThePreviousNotice()
    {
        var (vm, _, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        dialogs.NextExe = Pcsx2;
        await vm.AddExeAsync();
        Assert.NotNull(vm.Message);

        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();

        Assert.Null(vm.Message);
        Assert.Equal(2, vm.Rows.Count);
    }

    // 種類を選ぶと，登録して保存する（代役に EmulatorRegistration が 1 つ入る）．保存のあとの読み直しで，行は登録済み（IsPending が偽）になり，種類と機種が出る．
    // 行は，同じ実体のまま，登録済みの行に切り替わる（IsPending の変わりは，行が通知する）．行の並びは変わらないので，一覧も同じ実体のまま（画面の部品は，作り直されない）
    [Fact]
    public async Task SelectKindAsync_PendingRow_SavesTheRegistration()
    {
        var (vm, store, dialogs) = Make();
        await vm.RefreshAsync();
        dialogs.NextExe = Pcsx2;
        await vm.AddExeAsync();
        var pending = vm.Rows[0];
        var rows = vm.Rows;
        var raisedByRow = new List<string?>();
        pending.PropertyChanged += (_, e) => raisedByRow.Add(e.PropertyName);
        var raisedByViewModel = new List<string?>();
        vm.PropertyChanged += (_, e) => raisedByViewModel.Add(e.PropertyName);

        await vm.SelectKindAsync(pending, "pcsx2-qt");

        Assert.Equal([new EmulatorRegistration(Pcsx2, "pcsx2-qt")], store.Settings.Emulators);
        var row = Assert.Single(vm.Rows);
        Assert.Same(pending, row);
        Assert.Same(rows, vm.Rows);
        Assert.Contains(nameof(EmulatorRow.IsPending), raisedByRow);
        Assert.DoesNotContain(nameof(EmulatorSectionViewModel.Rows), raisedByViewModel);
        Assert.False(row.IsPending);
        Assert.Equal("pcsx2-qt", row.SelectedKind?.Id);
        Assert.Equal("PS2", row.Platform);
        Assert.Equal(1, store.Updates);
        Assert.Equal(2, store.Reads);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Message);
        Assert.False(vm.HasNoRows);
    }

    // 結び付けから入る道: 行の SelectedKind に入れても，SelectKindAsync と同じに保存する（保存と続きは，画面のスレッドの代わりの文脈で待つ）
    [Fact]
    public void SelectedKind_Set_SavesLikeSelectKindAsync() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        pump.RunUntil(vm.RefreshAsync());
        dialogs.NextExe = Dolphin;
        pump.RunUntil(vm.AddExeAsync());
        var pending = vm.Rows[1];

        pending.SelectedKind = pending.Kinds.First(kind => kind.Id == "dolphin");
        Assert.True(vm.IsBusy);
        pump.RunUntil(() => !vm.IsBusy);

        // 保存のあとの読み直しでも，行は同じ実体のまま（種類を選ぶ前の行は，登録済みの行に切り替わる）．続けて，登録済みの行の種類を選び直す
        var registered = vm.Rows[0];
        registered.SelectedKind = registered.Kinds.First(kind => kind.Id == "ppsspp");
        Assert.True(vm.IsBusy);
        pump.RunUntil(() => !vm.IsBusy);

        Assert.Equal([new EmulatorRegistration(Pcsx2, "ppsspp"), new EmulatorRegistration(Dolphin, "dolphin")], store.Settings.Emulators);
        Assert.Equal(2, store.Updates);
        Assert.Equal(["ppsspp", "dolphin"], vm.Rows.Select(row => row.SelectedKind?.Id));
        Assert.All(vm.Rows, row => Assert.False(row.IsPending));
    });

    // null（選択が外れたとき）は受け付けない（無視する）．いまと同じ値を入れても，何もしない（結び付けが，いまの値を書き戻しても，保存しない）
    [Fact]
    public async Task SelectedKind_SetToNullOrTheSameValue_DoesNotSave()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        var registered = vm.Rows[0];
        var pending = vm.Rows[1];
        var chosen = registered.SelectedKind;

        registered.SelectedKind = null;
        registered.SelectedKind = chosen;
        registered.SelectedKind = registered.Kinds.First(kind => kind.Id == "pcsx2-qt");
        pending.SelectedKind = null;

        Assert.False(vm.IsBusy);
        Assert.Equal(0, store.Updates);
        Assert.Equal(1, store.Reads);
        Assert.Same(chosen, registered.SelectedKind);
        Assert.Null(pending.SelectedKind);
    }

    // 登録済みの行の種類を選び直すと，保存して，その行の種類が替わる．行の位置は変わらず，ほかの行の種類は，そのまま
    [Fact]
    public async Task SelectKindAsync_RegisteredRow_ChangesTheKind()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));
        await vm.RefreshAsync();

        await vm.SelectKindAsync(vm.Rows[0], "ppsspp");

        Assert.Equal([new EmulatorRegistration(Pcsx2, "ppsspp"), new EmulatorRegistration(Dolphin, "dolphin")], store.Settings.Emulators);
        Assert.Equal([Pcsx2, Dolphin], vm.Rows.Select(row => row.ExePath));
        Assert.Equal(["ppsspp", "dolphin"], vm.Rows.Select(row => row.SelectedKind?.Id));
        Assert.Equal("PSP", vm.Rows[0].Platform);
        Assert.Equal("Wii・GC", vm.Rows[1].Platform);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Message);
    }

    // いま選んでいる種類と同じ ID（大文字小文字は区別しない）を選んでも，何もしない（保存せず，読み直さず，処理中にもならない）
    [Theory]
    [InlineData("pcsx2-qt")]
    [InlineData("PCSX2-QT")]
    public async Task SelectKindAsync_SameKind_DoesNotSave(string kindId) => await AssertSelectingIsIgnored(kindId);

    // 選択肢にない ID（空も）は，受け付けない（保存せず，行も変えない）
    [Theory]
    [InlineData("nope")]
    [InlineData("")]
    public async Task SelectKindAsync_UnknownKindId_DoesNotSave(string kindId) => await AssertSelectingIsIgnored(kindId);

    /// <summary>登録済みの行（PCSX2）で，その種類の ID を選んでも，何も起きない（保存せず，読み直さず，行も通知も変わらない）．</summary>
    /// <param name="kindId">選ぶ種類の ID．</param>
    private static async Task AssertSelectingIsIgnored(string kindId)
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        var row = vm.Rows[0];
        var raised = new List<string?>();
        row.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.SelectKindAsync(row, kindId);

        Assert.Equal(0, store.Updates);
        Assert.Equal(1, store.Reads);
        Assert.Same(row, vm.Rows[0]);
        Assert.Equal("pcsx2-qt", row.SelectedKind?.Id);
        Assert.Empty(raised);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Message);
    }

    // 保存している間は，選んだ種類（と機種）が行に見える（保存が終わる前に，戻ったように見えない）．終わったら，読み直した行に，その種類が出る
    [Fact]
    public async Task SelectKindAsync_WhileSaving_ShowsTheChosenKind()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        var row = vm.Rows[0];
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;

        var change = vm.SelectKindAsync(row, "ppsspp");

        Assert.True(vm.IsBusy);
        Assert.Equal("ppsspp", row.SelectedKind?.Id);
        Assert.Equal("PSP", row.Platform);
        gate.Set();
        await change;

        Assert.False(vm.IsBusy);
        Assert.Equal("ppsspp", Assert.Single(vm.Rows).SelectedKind?.Id);
    }

    // 保存できなかったとき（開けない・書けない）: 登録済みの行は，前の種類（と機種）へ戻り，行は残る（読み直さない）．知らせは「保存できませんでした」
    [Fact]
    public async Task SelectKindAsync_SaveFails_RevertsTheSelectionAndTells()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        var row = vm.Rows[0];
        var before = store.Settings;
        store.FailNextUpdate = true;
        var raised = new List<string?>();
        row.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.SelectKindAsync(row, "ppsspp");

        Assert.Same(row, Assert.Single(vm.Rows));
        Assert.Equal("pcsx2-qt", row.SelectedKind?.Id);
        Assert.Equal("PS2", row.Platform);
        Assert.Contains(nameof(EmulatorRow.SelectedKind), raised);
        Assert.Contains(nameof(EmulatorRow.Platform), raised);
        Assert.Same(before, store.Settings);
        Assert.Equal(Ja["viewer.settings.save_failed"], vm.Message);
        Assert.NotEqual("viewer.settings.save_failed", vm.Message);
        Assert.False(vm.IsBusy);
        Assert.Equal(1, store.Reads);
    }

    // 種類を選ぶ前の行で，保存できなかったとき: 選択は null に戻り，行は残る（種類を選び直せる）．登録は入らない．知らせは「保存できませんでした」
    [Fact]
    public async Task SelectKindAsync_PendingRow_SaveFails_KeepsTheRowWithNoSelectionAndTells()
    {
        var (vm, store, dialogs) = Make();
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        var pending = vm.Rows[0];
        store.FailNextUpdate = true;

        await vm.SelectKindAsync(pending, "dolphin");

        Assert.Same(pending, Assert.Single(vm.Rows));
        Assert.True(pending.IsPending);
        Assert.Null(pending.SelectedKind);
        Assert.Equal(string.Empty, pending.Platform);
        Assert.Empty(store.Settings.Emulators);
        Assert.Equal(Ja["viewer.settings.save_failed"], vm.Message);
        Assert.False(vm.IsBusy);

        // 選び直せる．今度は保存できて，登録済みの行になる
        await vm.SelectKindAsync(pending, "dolphin");

        Assert.Equal([new EmulatorRegistration(Dolphin, "dolphin")], store.Settings.Emulators);
        Assert.False(Assert.Single(vm.Rows).IsPending);
        Assert.Null(vm.Message);
    }

    // 変更を当てなかったとき（保存していない）: 選択は，前の値へ戻る．行は残り，読み直さない．知らせは出さない．
    // 選んでいる間に，その exe が別の入口から登録されていた場合: 次の読み込みで，種類を選ぶ前の行が，同じ実体のまま，登録済みの行に切り替わる
    [Fact]
    public async Task SelectKindAsync_NotSaved_RevertsTheSelectionWithoutTelling()
    {
        var (vm, store, dialogs) = Make();
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        var pending = vm.Rows[0];
        var rows = vm.Rows;
        store.Settings = WithEmulators(new EmulatorRegistration(Dolphin, "ppsspp"));

        await vm.SelectKindAsync(pending, "dolphin");

        Assert.Equal([new EmulatorRegistration(Dolphin, "ppsspp")], store.Settings.Emulators);
        Assert.Same(rows, vm.Rows);
        Assert.Null(pending.SelectedKind);
        Assert.Null(vm.Message);
        Assert.False(vm.IsBusy);
        Assert.Equal(1, store.Reads);

        await vm.TickAsync();

        var row = Assert.Single(vm.Rows);
        Assert.Same(pending, row);
        Assert.Same(rows, vm.Rows);
        Assert.False(row.IsPending);
        Assert.Equal("ppsspp", row.SelectedKind?.Id);
    }

    // 登録済みの行を消す: 確認を挟まずに，保存して，行が消える．ほかの行は残る．窓は何も出ない
    [Fact]
    public async Task RemoveAsync_RegisteredRow_RemovesItWithoutAsking()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));
        await vm.RefreshAsync();

        await vm.RemoveAsync(vm.Rows[0]);

        Assert.Equal([new EmulatorRegistration(Dolphin, "dolphin")], store.Settings.Emulators);
        Assert.Equal([Dolphin], vm.Rows.Select(row => row.ExePath));
        Assert.Equal(1, store.Updates);
        Assert.Equal(0, dialogs.ConfirmCalls);
        Assert.Equal(0, dialogs.PickExeCalls);
        Assert.False(vm.IsBusy);
    }

    // 行の「削除」の命令からも，同じように消せる（登録済みの行は，確認を挟まずに消す．命令は，対応する処理を呼ぶだけ）
    [Fact]
    public void RemoveCommand_RegisteredRow_RemovesItWithoutAsking() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));
        pump.RunUntil(vm.RefreshAsync());

        vm.Rows[1].RemoveCommand.Execute(null);
        pump.RunUntil(() => !vm.IsBusy);

        Assert.Equal([new EmulatorRegistration(Pcsx2, "pcsx2-qt")], store.Settings.Emulators);
        Assert.Equal([Pcsx2], vm.Rows.Select(row => row.ExePath));
        Assert.Equal(0, dialogs.ConfirmCalls);
    });

    // 種類を選ぶ前の行の「やめる」: 保存せずに，行をやめるだけ（読み直しもしない．処理中にもならない）．ほかの行は，そのまま
    [Fact]
    public async Task RemoveCommand_PendingRow_DropsItWithoutSaving()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        var registered = vm.Rows[0];
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        dialogs.NextExe = Ppsspp;
        await vm.AddExeAsync();
        var kept = vm.Rows[2];

        vm.Rows[1].RemoveCommand.Execute(null);

        Assert.Equal([Pcsx2, Ppsspp], vm.Rows.Select(row => row.ExePath));
        Assert.Same(registered, vm.Rows[0]);
        Assert.Same(kept, vm.Rows[1]);
        Assert.Equal(0, store.Updates);
        Assert.Equal(1, store.Reads);
        Assert.Equal(0, dialogs.ConfirmCalls);
        Assert.False(vm.IsBusy);

        // 同じ exe を，もう一度選べる（やめた行は，もう残っていない）
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        Assert.Equal([Pcsx2, Ppsspp, Dolphin], vm.Rows.Select(row => row.ExePath));
    }

    // 登録済みの行を消したとき，種類を選ぶ前の行は，残る（同じ実体のまま，末尾に）
    [Fact]
    public async Task RemoveAsync_RegisteredRow_KeepsThePendingRow()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        var pending = vm.Rows[1];

        await vm.RemoveAsync(vm.Rows[0]);

        Assert.Empty(store.Settings.Emulators);
        Assert.Same(pending, Assert.Single(vm.Rows));
        Assert.False(vm.HasNoRows);
    }

    // 読み直しは，種類を選ぶ前の行を消さない（Review Focus 4）: 設定が変わっていないとき，一覧も行も同じ実体のまま
    [Fact]
    public async Task TickAsync_WithAPendingRow_KeepsIt()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        var rows = vm.Rows;
        var pending = vm.Rows[1];

        await vm.TickAsync();
        await vm.ActivatedAsync();
        await vm.RefreshAsync();

        Assert.Same(rows, vm.Rows);
        Assert.Same(pending, vm.Rows[1]);
        Assert.True(pending.IsPending);
        Assert.Equal(4, store.Reads);
        Assert.Equal(0, store.Updates);
    }

    // 登録済みの行が増えて，一覧が出し直されるときも，いままでの行は同じ実体のまま（中身だけが新しい）．種類を選ぶ前の行は，同じ実体のまま，末尾に残る．
    // （一覧が出し直されると，画面の部品は作り直される．行の中身だけが替わるときは，作り直されない．下の，種類だけが替わったとき，など）
    [Fact]
    public async Task TickAsync_RegisteredRowsChanged_KeepsThePendingRowAtTheEnd()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        var rows = vm.Rows;
        var registered = vm.Rows[0];
        var pending = vm.Rows[1];

        store.Settings = WithEmulators(new EmulatorRegistration(Pcsx2, "ppsspp"), new EmulatorRegistration(Ppsspp, "ppsspp"));
        await vm.TickAsync();

        Assert.NotSame(rows, vm.Rows);
        Assert.Equal([Pcsx2, Ppsspp, Dolphin], vm.Rows.Select(row => row.ExePath));
        Assert.Same(registered, vm.Rows[0]);
        Assert.Equal("ppsspp", vm.Rows[0].SelectedKind?.Id);
        Assert.Equal("PSP", vm.Rows[0].Platform);
        Assert.Same(pending, vm.Rows[2]);
        Assert.True(pending.IsPending);
        Assert.Null(pending.SelectedKind);
    }

    // 登録済みの行が減って，一覧が出し直されるときも，残る行は同じ実体のまま．種類を選ぶ前の行も，同じ実体のまま
    [Fact]
    public async Task TickAsync_RowRemovedElsewhere_KeepsTheRemainingRows()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));
        await vm.RefreshAsync();
        dialogs.NextExe = Ppsspp;
        await vm.AddExeAsync();
        var rows = vm.Rows;
        var second = vm.Rows[1];
        var pending = vm.Rows[2];

        store.Settings = WithEmulators(new EmulatorRegistration(Dolphin, "dolphin"));
        await vm.TickAsync();

        Assert.NotSame(rows, vm.Rows);
        Assert.Equal([Dolphin, Ppsspp], vm.Rows.Select(row => row.ExePath));
        Assert.Same(second, vm.Rows[0]);
        Assert.Same(pending, vm.Rows[1]);
        Assert.Equal("dolphin", second.SelectedKind?.Id);
    }

    // 種類を選ぶ前の行の exe が，別の入口（JSON の入口など）から登録されたら，次の読み込みで，同じ実体が，登録済みの行（登録の書き方，種類，機種つき）に切り替わる．
    // ほかの種類を選ぶ前の行は，そのまま．行の並びが変わらないので，一覧も同じ実体のまま
    [Fact]
    public async Task TickAsync_PendingExeGotRegisteredElsewhere_SwitchesTheSameRowToRegistered()
    {
        var (vm, store, dialogs) = Make();
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        dialogs.NextExe = Ppsspp;
        await vm.AddExeAsync();
        var rows = vm.Rows;
        var switched = vm.Rows[0];
        var kept = vm.Rows[1];
        var raised = new List<string?>();
        switched.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        // 大文字小文字の書き方が違っても，同じ場所
        store.Settings = WithEmulators(new EmulatorRegistration(@"e:\emu\dolphin.EXE", "dolphin"));
        await vm.TickAsync();

        Assert.Equal([@"e:\emu\dolphin.EXE", Ppsspp], vm.Rows.Select(row => row.ExePath));
        Assert.Equal([false, true], vm.Rows.Select(row => row.IsPending));
        Assert.Equal("dolphin", vm.Rows[0].SelectedKind?.Id);
        Assert.Equal("Wii・GC", vm.Rows[0].Platform);
        Assert.Same(rows, vm.Rows);
        Assert.Same(switched, vm.Rows[0]);
        Assert.Same(kept, vm.Rows[1]);
        Assert.Contains(nameof(EmulatorRow.IsPending), raised);
        Assert.Contains(nameof(EmulatorRow.ExePath), raised);
        Assert.Contains(nameof(EmulatorRow.SelectedKind), raised);
    }

    // 種類を選ぶ前の行の exe が登録されて，その行の並びの中の位置が替わるとき（2 つ目の行が登録された）は，一覧は新しくなるが，行はどれも同じ実体のまま
    [Fact]
    public async Task TickAsync_PendingExeGotRegisteredElsewhere_AtAnotherPosition_KeepsTheInstances()
    {
        var (vm, store, dialogs) = Make();
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        dialogs.NextExe = Ppsspp;
        await vm.AddExeAsync();
        var rows = vm.Rows;
        var first = vm.Rows[0];
        var second = vm.Rows[1];

        store.Settings = WithEmulators(new EmulatorRegistration(Ppsspp, "ppsspp"));
        await vm.TickAsync();

        Assert.NotSame(rows, vm.Rows);
        Assert.Equal([Ppsspp, Dolphin], vm.Rows.Select(row => row.ExePath));
        Assert.Equal([false, true], vm.Rows.Select(row => row.IsPending));
        Assert.Same(second, vm.Rows[0]);
        Assert.Same(first, vm.Rows[1]);
    }

    // 同じ exe の登録が 2 つあっても（書き方の違いを除いて同じ場所），行は 2 つで，読み直しても，それぞれ同じ実体のまま
    [Fact]
    public async Task TickAsync_TwoRegistrationsOfTheSameExe_KeepTwoRows()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(@"e:\emu\PCSX2-QT.EXE", "dolphin")));
        await vm.RefreshAsync();
        var rows = vm.Rows;
        var first = vm.Rows[0];
        var second = vm.Rows[1];
        Assert.Equal(2, rows.Count);

        await vm.TickAsync();

        Assert.Same(rows, vm.Rows);

        store.Settings = WithEmulators(new EmulatorRegistration(Pcsx2, "ppsspp"), new EmulatorRegistration(@"e:\emu\PCSX2-QT.EXE", "dolphin"));
        await vm.TickAsync();

        Assert.Same(rows, vm.Rows);
        Assert.Same(first, vm.Rows[0]);
        Assert.Same(second, vm.Rows[1]);
        Assert.Equal(["ppsspp", "dolphin"], vm.Rows.Select(row => row.SelectedKind?.Id));
    }

    // 読むたびに，一覧の実体は別でも，中身（exe の場所，種類の ID，注意の文，選択肢，並び）が同じなら，一覧も行も同じ実体のまま．画面へも知らせない（一覧からも，行からも）
    [Fact]
    public async Task TickAsync_NothingChanged_KeepsTheSameRows()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "nope")));
        store.Warnings =
        [
            new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, Pcsx2),
            new SettingsWarning(SettingsWarningKind.UnknownEmulatorKind, "nope"),
        ];
        await vm.RefreshAsync();
        var rows = vm.Rows;
        var first = vm.Rows[0];
        var second = vm.Rows[1];
        var warnings = first.Warnings;
        var kinds = first.Kinds;
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        first.PropertyChanged += (_, e) => raised.Add("first." + e.PropertyName);
        second.PropertyChanged += (_, e) => raised.Add("second." + e.PropertyName);

        await vm.TickAsync();
        await vm.ActivatedAsync();
        await vm.RefreshAsync();

        Assert.Equal(4, store.Reads);
        Assert.Equal(0, store.Updates);
        Assert.Same(rows, vm.Rows);
        Assert.Same(first, vm.Rows[0]);
        Assert.Same(second, vm.Rows[1]);
        Assert.Same(warnings, first.Warnings);
        Assert.Same(kinds, first.Kinds);
        Assert.Empty(raised);
    }

    // 画面を開いている間に，別の入口から設定が変わったら（登録が増えた，種類が替わった，並びだけが替わった），次の読み込みで，表に出る．
    // どの場合も，いままでの行は同じ実体のまま（登録が増えたとき，並びが替わったときは，一覧が新しくなる）
    [Fact]
    public async Task TickAsync_SettingsChangedElsewhere_ShowsTheChange()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        var rows = vm.Rows;
        var pcsx2 = vm.Rows[0];

        store.Settings = WithEmulators(new EmulatorRegistration(Pcsx2, "dolphin"), new EmulatorRegistration(Dolphin, "dolphin"));
        await vm.TickAsync();

        Assert.NotSame(rows, vm.Rows);
        Assert.Equal([Pcsx2, Dolphin], vm.Rows.Select(row => row.ExePath));
        Assert.Equal(["dolphin", "dolphin"], vm.Rows.Select(row => row.SelectedKind?.Id));
        Assert.Same(pcsx2, vm.Rows[0]);
        var dolphin = vm.Rows[1];

        // 中身は同じで，並びだけが替わったときも，一覧が新しくなる（行は同じ実体のまま，新しい並びに並ぶ）
        rows = vm.Rows;
        store.Settings = WithEmulators(new EmulatorRegistration(Dolphin, "dolphin"), new EmulatorRegistration(Pcsx2, "dolphin"));
        await vm.TickAsync();

        Assert.NotSame(rows, vm.Rows);
        Assert.Equal([Dolphin, Pcsx2], vm.Rows.Select(row => row.ExePath));
        Assert.Same(dolphin, vm.Rows[0]);
        Assert.Same(pcsx2, vm.Rows[1]);
    }

    // 別の入口から，種類だけが替わったとき（exe の数も並びも同じ）も，次の読み込みで，その行の種類と機種が替わる．
    // 一覧も行も同じ実体のまま，中身が新しい（替わった行が通知する．替わらない行は，通知しない）
    [Fact]
    public async Task TickAsync_OnlyTheKindChangedElsewhere_ShowsTheNewKind()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));
        await vm.RefreshAsync();
        var rows = vm.Rows;
        var changed = vm.Rows[0];
        var untouched = vm.Rows[1];
        var raisedByChanged = new List<string?>();
        changed.PropertyChanged += (_, e) => raisedByChanged.Add(e.PropertyName);
        var raisedByUntouched = new List<string?>();
        untouched.PropertyChanged += (_, e) => raisedByUntouched.Add(e.PropertyName);
        var raisedByViewModel = new List<string?>();
        vm.PropertyChanged += (_, e) => raisedByViewModel.Add(e.PropertyName);

        store.Settings = WithEmulators(new EmulatorRegistration(Pcsx2, "ppsspp"), new EmulatorRegistration(Dolphin, "dolphin"));
        await vm.TickAsync();

        Assert.Same(rows, vm.Rows);
        Assert.Same(changed, vm.Rows[0]);
        Assert.Same(untouched, vm.Rows[1]);
        Assert.Equal(["ppsspp", "dolphin"], vm.Rows.Select(row => row.SelectedKind?.Id));
        Assert.Equal(["PSP", "Wii・GC"], vm.Rows.Select(row => row.Platform));
        Assert.Contains(nameof(EmulatorRow.SelectedKind), raisedByChanged);
        Assert.Contains(nameof(EmulatorRow.Platform), raisedByChanged);
        Assert.Empty(raisedByUntouched);
        Assert.Empty(raisedByViewModel);
    }

    // 注意の文だけが替わったとき（見つからなかった exe が，見つかるようになった）も，一覧も行も同じ実体のまま，注意が消える（行が通知する）
    [Fact]
    public async Task TickAsync_OnlyTheWarningChanged_ChangesTheSameRow()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        store.Warnings = [new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, Pcsx2)];
        await vm.RefreshAsync();
        var rows = vm.Rows;
        var before = vm.Rows[0];
        Assert.Single(before.Warnings);
        var raised = new List<string?>();
        before.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        store.Warnings = [];
        await vm.TickAsync();

        Assert.Same(rows, vm.Rows);
        Assert.Same(before, vm.Rows[0]);
        Assert.Empty(before.Warnings);
        Assert.Equal([nameof(EmulatorRow.Warnings)], raised);
    }

    // 自作の種類が増えたら（選択肢が替わったら），登録済みの行も，種類を選ぶ前の行も，同じ実体のまま，選択肢だけが最新になる（選択肢の変わりは，行が通知する）．一覧も同じ実体のまま
    [Fact]
    public async Task TickAsync_CustomKindsChanged_UpdatesTheChoicesOfEveryRow()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        var rows = vm.Rows;
        var registered = vm.Rows[0];
        var pending = vm.Rows[1];
        Assert.Equal(6, pending.Kinds.Count);
        var raised = new List<string?>();
        pending.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        var raisedByRegistered = new List<string?>();
        registered.PropertyChanged += (_, e) => raisedByRegistered.Add(e.PropertyName);

        store.Settings = store.Settings with { CustomEmulatorKinds = [CustomKind] };
        await vm.TickAsync();

        Assert.Same(rows, vm.Rows);
        Assert.Same(registered, vm.Rows[0]);
        Assert.Equal(7, vm.Rows[0].Kinds.Count);
        Assert.Equal("pcsx2-qt", registered.SelectedKind?.Id);
        Assert.Contains(nameof(EmulatorRow.Kinds), raisedByRegistered);
        Assert.Same(pending, vm.Rows[1]);
        Assert.Equal(7, pending.Kinds.Count);
        Assert.Equal("my-emu", pending.Kinds[6].Id);
        Assert.Contains(nameof(EmulatorRow.Kinds), raised);

        // 最新になった選択肢で，自作の種類も選べる
        await vm.SelectKindAsync(pending, "my-emu");

        Assert.Equal([new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "my-emu")], store.Settings.Emulators);
        Assert.Equal([CustomKind], store.Settings.CustomEmulatorKinds);
    }

    // 前の番の読み込みが終わっていなければ，その番は飛ばす（読み込みを重ねない）．終わったあとは，また読む
    [Fact]
    public async Task TickAsync_WhileAReadIsRunning_SkipsThatTurn()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;

        var first = vm.RefreshAsync();
        WaitUntil(() => store.Reads == 1);

        // 飛ばした番は，読み込みを始めず，すぐ終わる（飛ばされていなければ，門で止まって，終わらない）
        var turns = new[] { vm.TickAsync(), vm.ActivatedAsync(), vm.RefreshAsync() };
        var skipped = turns.All(turn => turn.IsCompleted);
        gate.Set();
        await first;
        await Task.WhenAll(turns);

        Assert.True(skipped, "前の番の読み込みが終わっていないのに，読み込みを始めています．");
        Assert.Equal(1, store.Reads);

        await vm.TickAsync();

        Assert.Equal(2, store.Reads);
        Assert.Equal([Pcsx2], vm.Rows.Select(row => row.ExePath));
    }

    // 保存している間も，その番は飛ばす（保存のあとの読み直しが，保存した結果を出す．読み込みは，その 1 回だけ）
    [Fact]
    public async Task TickAsync_WhileSaving_SkipsThatTurn()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;

        var change = vm.SelectKindAsync(vm.Rows[1], "dolphin");
        WaitUntil(() => store.Updates == 1);

        // 飛ばした番は，読み込みを始めず，すぐ終わる（飛ばされていなければ，門で止まって，終わらない）
        var turns = new[] { vm.TickAsync(), vm.ActivatedAsync(), vm.RefreshAsync() };
        var skipped = turns.All(turn => turn.IsCompleted);
        gate.Set();
        await change;
        await Task.WhenAll(turns);

        Assert.True(skipped, "保存している間に，読み込みを始めています．");
        Assert.Equal(2, store.Reads);
        Assert.Equal([Pcsx2, Dolphin], vm.Rows.Select(row => row.ExePath));
        Assert.All(vm.Rows, row => Assert.False(row.IsPending));
    }

    // 保存している間は，次の変更を受け付けない（窓も出さない）．IsBusy は真．保存が終わったあとは，保存した 1 回だけが届いている
    [Fact]
    public async Task Change_WhileSaving_IsIgnored()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));
        await vm.RefreshAsync();
        var first = vm.Rows[0];
        var second = vm.Rows[1];
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;
        dialogs.NextExe = Ppsspp;

        var change = vm.SelectKindAsync(first, "ppsspp");
        WaitUntil(() => store.Updates == 1);
        Assert.True(vm.IsBusy);

        await vm.SelectKindAsync(second, "ppsspp");
        await vm.RemoveAsync(second);
        await vm.RemoveAsync(first);
        await vm.AddExeAsync();

        Assert.Equal(1, store.Updates);
        Assert.Equal(0, dialogs.PickExeCalls);
        Assert.Equal("dolphin", second.SelectedKind?.Id);

        gate.Set();
        await change;

        Assert.Equal(1, store.Updates);
        Assert.Equal([new EmulatorRegistration(Pcsx2, "ppsspp"), new EmulatorRegistration(Dolphin, "dolphin")], store.Settings.Emulators);
        Assert.False(vm.IsBusy);
    }

    // 保存している間は，種類を選ぶ前の行をやめることも受け付けない（行は残る）
    [Fact]
    public async Task RemoveAsync_PendingRow_WhileSaving_IsIgnored()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        var pending = vm.Rows[1];
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;

        var change = vm.SelectKindAsync(vm.Rows[0], "ppsspp");
        WaitUntil(() => store.Updates == 1);
        await vm.RemoveAsync(pending);
        gate.Set();
        await change;

        Assert.Same(pending, vm.Rows[1]);
        Assert.True(pending.IsPending);
    }

    // 保存のあとの読み直しが終わるまでは，処理中のまま（次の変更を受け付けない）．読み直しが終わって，行が登録済みに切り替わってから，処理中の印が戻る
    [Fact]
    public void Change_WhileRereadingAfterSaving_IsStillBusyAndIgnoresChanges() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var (vm, store, dialogs) = Make();
        pump.RunUntil(vm.RefreshAsync());
        dialogs.NextExe = Dolphin;
        pump.RunUntil(vm.AddExeAsync());
        var pending = vm.Rows[0];
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;

        var change = vm.SelectKindAsync(pending, "dolphin");
        WaitUntil(() => store.Updates == 1);

        // 保存だけを進める．保存のあとの続き（読み直し）は，画面のスレッド（このスレッド）が回すまで動かない．そのあいだに，門を閉じ直す
        gate.Set();
        WaitUntil(() => store.Settings.Emulators.Count == 1);
        gate.Reset();
        pump.RunUntil(() => store.Reads == 2);

        Assert.True(vm.IsBusy);
        Assert.True(Assert.Single(vm.Rows).IsPending);
        pump.RunUntil(vm.SelectKindAsync(pending, "ppsspp"));
        Assert.Equal(1, store.Updates);

        gate.Set();
        pump.RunUntil(change);

        Assert.False(vm.IsBusy);
        var row = Assert.Single(vm.Rows);
        Assert.False(row.IsPending);
        Assert.Equal("dolphin", row.SelectedKind?.Id);
    });

    // 保存のあとの読み直しは，別の読み込みが終わっていなくても，飛ばさずに読む．先に始まっていた読み込み（変更の前の中身）の結果は，あとから届いても，出さない
    [Fact]
    public async Task Change_AfterSaving_RereadsAndIgnoresAnOlderReadStillRunning()
    {
        var inner = new FakeRecorderSettingsStore(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        var store = new HoldableReadStore(inner);
        var vm = new EmulatorSectionViewModel(store, new FakeSettingsDialogs(), Ja);
        await vm.RefreshAsync();
        using var gate = new ManualResetEventSlim();
        store.HoldNextRead(gate);

        // 変更の前の中身を読んで，門で止まっている読み込み
        var olderRead = vm.TickAsync();
        WaitUntil(() => inner.Reads == 2);

        await vm.SelectKindAsync(vm.Rows[0], "ppsspp");

        Assert.Equal("ppsspp", Assert.Single(vm.Rows).SelectedKind?.Id);
        Assert.False(vm.IsBusy);

        gate.Set();
        await olderRead;

        Assert.Equal("ppsspp", Assert.Single(vm.Rows).SelectedKind?.Id);
    }

    // 保存できても，そのあとの読み直しで読めなかったら，行は前のまま．読めなかったことを知らせる（保存はできている）．処理中の印は戻る．次に読めたら，行が追いつく
    [Fact]
    public async Task Change_Saved_ButTheRereadFails_KeepsTheRowsAndTellsThatTheReadFailed()
    {
        var (vm, store, dialogs) = Make();
        await vm.RefreshAsync();
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        var pending = vm.Rows[0];
        store.FailNextRead = true;

        await vm.SelectKindAsync(pending, "dolphin");

        Assert.Equal([new EmulatorRegistration(Dolphin, "dolphin")], store.Settings.Emulators);
        Assert.Same(pending, Assert.Single(vm.Rows));
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);
        Assert.False(vm.IsBusy);

        await vm.TickAsync();

        var row = Assert.Single(vm.Rows);
        Assert.Same(pending, row);
        Assert.False(row.IsPending);
        Assert.Equal("dolphin", row.SelectedKind?.Id);
        Assert.Null(vm.Message);
    }

    // 保存できなかった知らせは，読み直しでは消えない（5 秒ごとに消えると，読む間がない）．次の変更を始めたときに消える
    [Fact]
    public async Task Message_SaveFailed_IsNotClearedByReadsButByTheNextChange()
    {
        var (vm, store, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        store.FailNextUpdate = true;
        await vm.SelectKindAsync(vm.Rows[0], "ppsspp");
        var failed = Ja["viewer.settings.save_failed"];
        Assert.Equal(failed, vm.Message);

        await vm.TickAsync();
        await vm.ActivatedAsync();
        await vm.RefreshAsync();

        Assert.Equal(failed, vm.Message);

        // 次の変更を始める（保存の途中で止めて，その間の知らせを見る）
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;
        var next = vm.SelectKindAsync(vm.Rows[0], "ppsspp");
        Assert.True(vm.IsBusy);
        Assert.Null(vm.Message);
        gate.Set();
        await next;

        Assert.Null(vm.Message);
        Assert.Equal("ppsspp", vm.Rows[0].SelectedKind?.Id);
    }

    // 「もう登録されています」の知らせも，保存できなかった知らせと同じ扱い: 読み直しでは消えず，次の変更を始めたときに消える
    [Fact]
    public async Task Message_AlreadyRegistered_IsNotClearedByReadsButByTheNextChange()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt"), new EmulatorRegistration(Dolphin, "dolphin")));
        await vm.RefreshAsync();
        dialogs.NextExe = Pcsx2;
        await vm.AddExeAsync();
        var told = Ja["viewer.settings.emulators.already_registered"];
        Assert.Equal(told, vm.Message);

        await vm.TickAsync();
        await vm.ActivatedAsync();
        await vm.RefreshAsync();

        Assert.Equal(told, vm.Message);

        await vm.RemoveAsync(vm.Rows[1]);

        Assert.Null(vm.Message);
        Assert.Equal([Pcsx2], vm.Rows.Select(row => row.ExePath));
    }

    // 操作の結果の知らせと，読めなかった知らせが両方あるときは，操作の結果の知らせを出す．操作の結果のほうが消えると，読めなかったほうが見える．読めたら，それも消える
    [Fact]
    public async Task Message_NoticeAndReadFailed_ShowsTheNoticeFirst()
    {
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        dialogs.NextExe = Pcsx2;
        await vm.AddExeAsync();
        store.FailNextRead = true;
        await vm.TickAsync();
        Assert.Equal(Ja["viewer.settings.emulators.already_registered"], vm.Message);

        // 新しい exe を選ぶと，操作の結果の知らせが消えて，読めなかった知らせが見える
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);

        await vm.TickAsync();

        Assert.Null(vm.Message);
    }

    // 変更を当てても，自作の種類（設定に入っているもの）は，そのまま残る（足す・種類を替える・消す，のどれでも）
    [Fact]
    public async Task Change_KeepsTheCustomKinds()
    {
        var custom = new EmulatorKind("my-emu", "自作エミュレータ", "Switch", "^(?<title>.+)$");
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")) with { CustomEmulatorKinds = [custom] });
        await vm.RefreshAsync();

        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        await vm.SelectKindAsync(vm.Rows[1], "my-emu");
        Assert.Equal([custom], store.Settings.CustomEmulatorKinds);
        Assert.Equal(2, store.Settings.Emulators.Count);

        await vm.SelectKindAsync(vm.Rows[0], "my-emu");
        Assert.Equal([custom], store.Settings.CustomEmulatorKinds);

        await vm.RemoveAsync(vm.Rows[0]);
        await vm.RemoveAsync(vm.Rows[0]);
        Assert.Equal([custom], store.Settings.CustomEmulatorKinds);
        Assert.Empty(store.Settings.Emulators);
    }

    // 変更が起こす通知（種類を選ぶ前の行を登録したとき）: 処理中の印は，裏側が通知する．行が登録済みに切り替わるのは，行が通知する．
    // 行の並びは変わらないので，一覧と「ない」の出し分けは通知しない．触っていない部品（知らせ）も通知しない．画面は，これで見た目を替える
    [Fact]
    public async Task Change_Saved_RaisesPropertyChangedForWhatTheViewShows()
    {
        var (vm, _, dialogs) = Make();
        await vm.RefreshAsync();
        Assert.True(vm.HasNoRows);
        dialogs.NextExe = Dolphin;
        await vm.AddExeAsync();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        var raisedByRow = new List<string?>();
        vm.Rows[0].PropertyChanged += (_, e) => raisedByRow.Add(e.PropertyName);

        await vm.SelectKindAsync(vm.Rows[0], "dolphin");

        Assert.Contains(nameof(EmulatorSectionViewModel.IsBusy), raised);
        Assert.DoesNotContain(nameof(EmulatorSectionViewModel.Rows), raised);
        Assert.DoesNotContain(nameof(EmulatorSectionViewModel.HasNoRows), raised);
        Assert.DoesNotContain(nameof(EmulatorSectionViewModel.Message), raised);
        Assert.Contains(nameof(EmulatorRow.IsPending), raisedByRow);
        Assert.False(vm.HasNoRows);
    }

    // 変更が起こす通知（行を消したとき）: 行の実体の並びが変わるので，一覧と「ない」の出し分けを通知する
    [Fact]
    public async Task Change_Saved_ThatChangesTheRows_RaisesRowsAndHasNoRows()
    {
        var (vm, _, _) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        await vm.RefreshAsync();
        Assert.False(vm.HasNoRows);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.RemoveAsync(vm.Rows[0]);

        Assert.Contains(nameof(EmulatorSectionViewModel.IsBusy), raised);
        Assert.Contains(nameof(EmulatorSectionViewModel.Rows), raised);
        Assert.Contains(nameof(EmulatorSectionViewModel.HasNoRows), raised);
        Assert.DoesNotContain(nameof(EmulatorSectionViewModel.Message), raised);
        Assert.True(vm.HasNoRows);
    }

    // 読み込みと保存は，呼んだスレッド（画面のスレッド）の外で動く．値の書き換えと通知は，呼んだスレッドで行う（画面の結び付けのため）
    [Fact]
    public void Change_RunsTheStoreOffTheCallingThread() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var (vm, store, dialogs) = Make(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        var caller = Environment.CurrentManagedThreadId;
        var raisedOn = new List<int>();
        vm.PropertyChanged += (_, _) => raisedOn.Add(Environment.CurrentManagedThreadId);
        dialogs.NextExe = Dolphin;

        pump.RunUntil(vm.TickAsync());
        pump.RunUntil(vm.AddExeAsync());
        pump.RunUntil(vm.SelectKindAsync(vm.Rows[1], "dolphin"));

        Assert.Equal(2, store.ReadThreadIds.Count);
        Assert.Single(store.UpdateThreadIds);
        Assert.DoesNotContain(caller, store.ReadThreadIds);
        Assert.DoesNotContain(caller, store.UpdateThreadIds);
        Assert.NotEmpty(raisedOn);
        Assert.All(raisedOn, thread => Assert.Equal(caller, thread));
    });

    // 保存の入口が，想定していない例外を投げたら，握りつぶさず，その例外が外へ出る（保存できなかった知らせにはしない）．
    // 処理中の印は，真のまま残らず，次の変更を受け付ける
    [Fact]
    public async Task Change_StoreThrows_PropagatesAndTheNextChangeIsAccepted()
    {
        var inner = new FakeRecorderSettingsStore();
        var store = new FaultyStore(inner);
        var dialogs = new FakeSettingsDialogs { NextExe = Dolphin };
        var vm = new EmulatorSectionViewModel(store, dialogs, Ja);
        await vm.AddExeAsync();
        var failure = new InvalidOperationException("保存の入口の誤り");
        store.NextUpdateFailure = failure;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.SelectKindAsync(vm.Rows[0], "dolphin"));

        Assert.Same(failure, thrown);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Message);
        Assert.Empty(inner.Settings.Emulators);

        await vm.SelectKindAsync(vm.Rows[0], "ppsspp");

        Assert.Equal([new EmulatorRegistration(Dolphin, "ppsspp")], inner.Settings.Emulators);
        Assert.Equal("ppsspp", Assert.Single(vm.Rows).SelectedKind?.Id);
        Assert.False(vm.IsBusy);
    }

    // 読み込みの入口が，想定していない例外を投げたら，その例外が外へ出る（読めなかった知らせにはせず，行は前のまま）．
    // 次の番は，飛ばされずに読む（読んでいる印が，残らない）
    [Fact]
    public async Task Read_StoreThrows_PropagatesAndTheNextTurnReads()
    {
        var inner = new FakeRecorderSettingsStore(WithEmulators(new EmulatorRegistration(Pcsx2, "pcsx2-qt")));
        var store = new FaultyStore(inner);
        var vm = new EmulatorSectionViewModel(store, new FakeSettingsDialogs(), Ja);
        var failure = new InvalidOperationException("読み込みの入口の誤り");
        store.NextReadFailure = failure;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.TickAsync());

        Assert.Same(failure, thrown);
        Assert.Empty(vm.Rows);
        Assert.False(vm.HasNoRows);
        Assert.Null(vm.Message);

        await vm.TickAsync();

        Assert.Equal([Pcsx2], vm.Rows.Select(row => row.ExePath));
        Assert.Equal(1, inner.Reads);
    }

    // 保存はできたが，そのあとの読み直しで入口が例外を投げたら，その例外が外へ出る．保存はできている．
    // 処理中の印は戻り，次の番は，飛ばされずに読んで，保存した内容が出る
    [Fact]
    public async Task Change_Saved_ButTheRereadThrows_PropagatesAfterSaving()
    {
        var inner = new FakeRecorderSettingsStore();
        var store = new FaultyStore(inner);
        var dialogs = new FakeSettingsDialogs { NextExe = Dolphin };
        var vm = new EmulatorSectionViewModel(store, dialogs, Ja);
        await vm.AddExeAsync();
        var failure = new InvalidOperationException("読み直しの入口の誤り");
        store.NextReadFailure = failure;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.SelectKindAsync(vm.Rows[0], "dolphin"));

        Assert.Same(failure, thrown);
        Assert.Equal([new EmulatorRegistration(Dolphin, "dolphin")], inner.Settings.Emulators);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Message);

        await vm.TickAsync();

        var row = Assert.Single(vm.Rows);
        Assert.False(row.IsPending);
        Assert.Equal("dolphin", row.SelectedKind?.Id);
    }
}
