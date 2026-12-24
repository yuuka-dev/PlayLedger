using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 記録の設定の入口の代役（<see cref="FakeRecorderSettingsStore"/>）の決まり．
/// 節の裏側のテストが，この代役を通して多数書かれる．代役が本物と違う動きをすると，裏側の誤りと見分けにくくなったり，
/// 本物では起きない動きを確かめるテストになったりするので，代役の決まりを，ここで固定する．
/// </summary>
public sealed class FakeRecorderSettingsStoreTests
{
    /// <summary>保存した結果．</summary>
    private static readonly UpdateResult UpdateSaved = new(SaveOutcome.Saved, EditRejection.None);

    /// <summary>開けない・書けないので，保存できなかった結果．</summary>
    private static readonly UpdateResult UpdateFailed = new(SaveOutcome.Failed, EditRejection.None);

    /// <summary>5 つの一覧のどれにも，1 つ以上入っている設定．</summary>
    private static RecorderSettings Filled() => new(
        WatchFolders: [@"D:\Games", @"E:\Games"],
        ExcludedFolders: [@"D:\Games\Old"],
        ExcludedExePatterns: ["unins*.exe"],
        Emulators: [new EmulatorRegistration(@"E:\Emu\mine.exe", "mine")],
        CustomEmulatorKinds: [new EmulatorKind("mine", "Mine", "Mine", "^(?<title>.+) - Mine$")]);

    /// <summary>監視フォルダを足す変更．</summary>
    private static Func<RecorderSettings, EditResult> AddWatchFolder(string folder) =>
        current => RecorderSettingsEditor.AddWatchFolder(current, folder);

    private static RecorderSettingsRead.Loaded ReadLoaded(FakeRecorderSettingsStore store) =>
        Assert.IsType<RecorderSettingsRead.Loaded>(store.Read());

    /// <summary>条件がそろうまで待つ（上限 10 秒）．別のスレッドの呼び出しが，代役に入ったことを待つのに使う．</summary>
    private static void WaitUntil(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)), "上限の 10 秒までに，条件がそろいませんでした．");

    // 読むたびに，中身は同じで，一覧の実体は別のものが返る（本物は，読むたびに新しい一覧を作る）．
    // 実体が同じなら「変わっていない」と見なす書き方が，代役でだけ通ってしまわないようにする．空の一覧も，別の実体
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Read_Twice_ReturnsTheSameContentInSeparateLists(bool filled)
    {
        var store = filled ? new FakeRecorderSettingsStore(Filled()) : new FakeRecorderSettingsStore();
        if (filled)
        {
            store.Warnings = [new SettingsWarning(SettingsWarningKind.WatchFolderNotFound, @"D:\Games")];
        }

        var first = ReadLoaded(store);
        var second = ReadLoaded(store);

        Assert.Equal(first.Settings.WatchFolders, second.Settings.WatchFolders);
        Assert.Equal(first.Settings.ExcludedFolders, second.Settings.ExcludedFolders);
        Assert.Equal(first.Settings.ExcludedExePatterns, second.Settings.ExcludedExePatterns);
        Assert.Equal(first.Settings.Emulators, second.Settings.Emulators);
        Assert.Equal(first.Settings.CustomEmulatorKinds, second.Settings.CustomEmulatorKinds);
        Assert.Equal(first.Warnings, second.Warnings);

        Assert.NotSame(first.Settings, second.Settings);
        Assert.NotSame(first.Settings.WatchFolders, second.Settings.WatchFolders);
        Assert.NotSame(first.Settings.ExcludedFolders, second.Settings.ExcludedFolders);
        Assert.NotSame(first.Settings.ExcludedExePatterns, second.Settings.ExcludedExePatterns);
        Assert.NotSame(first.Settings.Emulators, second.Settings.Emulators);
        Assert.NotSame(first.Settings.CustomEmulatorKinds, second.Settings.CustomEmulatorKinds);
        Assert.NotSame(first.Warnings, second.Warnings);
    }

    // 外から入れた設定（別の入口から設定が変わったことの真似）は，入れた実体のまま読み書きできて，次の読み込みに，その中身が出る
    [Fact]
    public void Settings_PutInFromOutside_IsReadBackAsItIsAndSeenByTheNextRead()
    {
        var store = new FakeRecorderSettingsStore();
        var put = Filled();

        store.Settings = put;

        Assert.Same(put, store.Settings);
        Assert.Equal(put.WatchFolders, ReadLoaded(store).Settings.WatchFolders);
    }

    // 注意は，切り替えられる．最初は空
    [Fact]
    public void Warnings_Switched_AreReturnedByTheNextRead()
    {
        var store = new FakeRecorderSettingsStore();
        Assert.Empty(ReadLoaded(store).Warnings);
        var warning = new SettingsWarning(SettingsWarningKind.WatchFolderNotFound, @"D:\Games");

        store.Warnings = [warning];

        Assert.Equal([warning], ReadLoaded(store).Warnings);
    }

    // 「次の読み込みは失敗」は，1 回だけ効く（そのあとは読める）．失敗の呼び出しも，回数に数える．保存には，効かない
    [Fact]
    public void FailNextRead_FailsOnlyTheNextRead()
    {
        var store = new FakeRecorderSettingsStore();
        store.FailNextRead = true;

        Assert.Equal(UpdateSaved, store.TryUpdate(AddWatchFolder(@"D:\Games")));
        Assert.IsType<RecorderSettingsRead.Failed>(store.Read());
        Assert.False(store.FailNextRead);
        Assert.Equal([@"D:\Games"], ReadLoaded(store).Settings.WatchFolders);
        Assert.Equal(2, store.Reads);
    }

    // 「次の保存は失敗」は，1 回だけ効く（そのあとは保存できる）．失敗の呼び出しでは，変更を当てる関数を呼ばず，設定も変えない．読み込みには，効かない
    [Fact]
    public void FailNextUpdate_FailsOnlyTheNextUpdateAndDoesNotCallTheEdit()
    {
        var store = new FakeRecorderSettingsStore();
        var before = store.Settings;
        var editCalls = 0;
        store.FailNextUpdate = true;

        var failed = store.TryUpdate(current =>
        {
            editCalls++;
            return RecorderSettingsEditor.AddWatchFolder(current, @"D:\Games");
        });

        Assert.Equal(UpdateFailed, failed);
        Assert.Equal(0, editCalls);
        Assert.Same(before, store.Settings);
        Assert.False(store.FailNextUpdate);
        Assert.IsType<RecorderSettingsRead.Loaded>(store.Read());

        Assert.Equal(UpdateSaved, store.TryUpdate(AddWatchFolder(@"D:\Games")));
        Assert.Equal([@"D:\Games"], store.Settings.WatchFolders);
        Assert.Equal(2, store.Updates);
    }

    // 変更を当てなかったときは，保存せず，当てなかった理由を返す．設定は，前のまま
    [Fact]
    public void TryUpdate_Rejected_ReturnsNotSavedWithTheReasonAndKeepsTheSettings()
    {
        var store = new FakeRecorderSettingsStore(Filled());
        var before = store.Settings;

        var result = store.TryUpdate(AddWatchFolder(@"D:\Games"));

        Assert.Equal(new UpdateResult(SaveOutcome.NotSaved, EditRejection.AlreadyExists), result);
        Assert.Same(before, store.Settings);
    }

    // 変更を当てたら，保存して，設定が替わる．触っていない項目は，そのまま残る
    [Fact]
    public void TryUpdate_Applied_ReturnsSavedAndChangesTheSettings()
    {
        var store = new FakeRecorderSettingsStore(Filled());

        var result = store.TryUpdate(AddWatchFolder(@"F:\New"));

        Assert.Equal(UpdateSaved, result);
        Assert.Equal([@"D:\Games", @"E:\Games", @"F:\New"], store.Settings.WatchFolders);
        Assert.Equal([new EmulatorRegistration(@"E:\Emu\mine.exe", "mine")], store.Settings.Emulators);
    }

    // 変更を当てる関数が例外を投げたら，何も変えずに，その例外をそのまま外へ出す（保存できなかった結果にはしない）
    [Fact]
    public void TryUpdate_EditThrows_ThrowsAndChangesNothing()
    {
        var store = new FakeRecorderSettingsStore(Filled());
        var before = store.Settings;
        var thrown = new InvalidOperationException("変更を当てる関数の誤り");

        var caught = Assert.Throws<InvalidOperationException>(() => store.TryUpdate(_ => throw thrown));

        Assert.Same(thrown, caught);
        Assert.Same(before, store.Settings);
        Assert.Equal(1, store.Updates);
    }

    // 同時に呼ばれても，回数と，スレッドの ID の一覧と，設定が壊れない（読んでから保存するまでを，ほかの呼び出しと重ねないので，変更が消えない）
    [Fact]
    public void Calls_FromManyThreads_KeepTheCountsAndTheSettingsConsistent()
    {
        var store = new FakeRecorderSettingsStore();
        const int Calls = 32;

        Parallel.For(0, Calls, i =>
        {
            store.TryUpdate(current =>
            {
                // 読んでから保存するまでの間を広げる．重ねる作りなら，ほかの呼び出しの変更が消える．
                Thread.Sleep(1);
                return RecorderSettingsEditor.AddWatchFolder(current, $@"D:\G{i}");
            });
            store.Read();
        });

        Assert.Equal(Calls, store.Updates);
        Assert.Equal(Calls, store.Reads);
        Assert.Equal(Calls, store.UpdateThreadIds.Count);
        Assert.Equal(Calls, store.ReadThreadIds.Count);
        Assert.Equal(Calls, store.Settings.WatchFolders.Distinct().Count());
    }

    // 呼ばれたスレッドの ID を，呼ばれた順に覚える（別のスレッドで動かしたことを見るため）
    [Fact]
    public async Task Calls_RecordTheThreadsTheyRanOn_InOrder()
    {
        var store = new FakeRecorderSettingsStore();
        var (_, readThread) = await Task.Run(() => (store.Read(), Environment.CurrentManagedThreadId));
        var (_, updateThread) = await Task.Run(() => (store.TryUpdate(AddWatchFolder(@"D:\Games")), Environment.CurrentManagedThreadId));

        // await のあとは，呼び出し元のスレッドが変わりうるので，同期で呼ぶ直前に取る．
        var callerThread = Environment.CurrentManagedThreadId;
        store.Read();

        Assert.Equal([readThread, callerThread], store.ReadThreadIds);
        Assert.Equal([updateThread], store.UpdateThreadIds);
    }

    // 門で止めている間に，テストが設定を替えても，読み込みが返すのは，読んだ時点（待つ前）の中身（本物は，開いて読んだ時点の内容を返す）．
    // 呼ばれたことは，待っている間にも見える
    [Fact]
    public async Task Read_WhileHeldAtTheGate_ReturnsWhatWasReadBeforeWaiting()
    {
        var store = new FakeRecorderSettingsStore(Filled());
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;

        var reading = Task.Run(store.Read);
        WaitUntil(() => store.Reads == 1);
        store.Settings = RecorderSettings.Default with { WatchFolders = [@"F:\Other"] };
        gate.Set();

        var loaded = Assert.IsType<RecorderSettingsRead.Loaded>(await reading);
        Assert.Equal([@"D:\Games", @"E:\Games"], loaded.Settings.WatchFolders);
        Assert.Equal([@"F:\Other"], ReadLoaded(store).Settings.WatchFolders);
    }

    // 門で止めている間に，別の入口が設定を保存しても，保存の変更は，そのあとの設定に当たる（本物は，書き込みを取れるまで待ってから，いまの設定を読む）．
    // 別の入口の変更が消えない．待っている間は，まだ保存していない
    [Fact]
    public async Task TryUpdate_WhileHeldAtTheGate_AppliesTheEditToTheLatestSettings()
    {
        var store = new FakeRecorderSettingsStore();
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;

        var updating = Task.Run(() => store.TryUpdate(AddWatchFolder(@"D:\Games")));
        WaitUntil(() => store.Updates == 1);
        Assert.False(updating.IsCompleted);
        Assert.Empty(store.Settings.WatchFolders);
        store.Settings = RecorderSettings.Default with { WatchFolders = [@"F:\Other"] };
        gate.Set();

        Assert.Equal(UpdateSaved, await updating);
        Assert.Equal([@"F:\Other", @"D:\Games"], store.Settings.WatchFolders);
    }

    // 門が，待ちの上限までに開かなかったら，黙って進まずに，例外で知らせる（開け忘れが，遅いだけのテストにならないように）．呼ばれたことは，数えてある
    [Fact]
    public void Read_GateNeverOpened_ThrowsTimeoutException()
    {
        using var gate = new ManualResetEventSlim();
        var store = new FakeRecorderSettingsStore { Gate = gate, GateLimit = TimeSpan.FromMilliseconds(100) };

        Assert.Throws<TimeoutException>(() => store.Read());

        Assert.Equal(1, store.Reads);
    }

    // 保存の門も同じ．開かなかったら例外で知らせ，変更は当てない
    [Fact]
    public void TryUpdate_GateNeverOpened_ThrowsTimeoutExceptionAndChangesNothing()
    {
        using var gate = new ManualResetEventSlim();
        var store = new FakeRecorderSettingsStore { Gate = gate, GateLimit = TimeSpan.FromMilliseconds(100) };
        var before = store.Settings;
        var editCalls = 0;

        Assert.Throws<TimeoutException>(() => store.TryUpdate(current =>
        {
            editCalls++;
            return RecorderSettingsEditor.AddWatchFolder(current, @"D:\Games");
        }));

        Assert.Equal(1, store.Updates);
        Assert.Equal(0, editCalls);
        Assert.Same(before, store.Settings);
    }
}
