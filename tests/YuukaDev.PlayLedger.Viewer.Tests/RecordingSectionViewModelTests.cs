using System.Globalization;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Viewer.Settings;
using static YuukaDev.PlayLedger.Viewer.Tests.SettingsTestData;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class RecordingSectionViewModelTests
{
    /// <summary>除外する exe の初期値（6 つ）．</summary>
    private static readonly string[] DefaultPatterns =
        ["unins*.exe", "*Updater*.exe", "UnityCrashHandler*.exe", "CrashReport*.exe", "DolphinTool.exe", "DSPTool.exe"];

    /// <summary>節の裏側と，その代役（記録の設定の入口，窓）を作る．日本語．</summary>
    private static (RecordingSectionViewModel Vm, FakeRecorderSettingsStore Store, FakeSettingsDialogs Dialogs) Make(RecorderSettings? settings = null)
    {
        var store = new FakeRecorderSettingsStore(settings);
        var dialogs = new FakeSettingsDialogs();
        return (new RecordingSectionViewModel(store, dialogs, Ja, Roots), store, dialogs);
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
        var (vm, store, dialogs) = Make(SettingsOf(watch: [@"D:\Games"]));

        Assert.Equal(0, store.Reads);
        Assert.Equal(0, store.Updates);
        Assert.Equal(0, dialogs.PickFolderCalls);
        Assert.Equal(0, dialogs.ConfirmCalls);
        Assert.Empty(vm.WatchFolders);
        Assert.Empty(vm.ExcludedFolders);
        Assert.Empty(vm.Patterns);
        Assert.False(vm.HasNoWatchFolders);
        Assert.False(vm.IsBusy);
        Assert.Equal(string.Empty, vm.PatternInput);
        Assert.Null(vm.PatternError);
        Assert.Null(vm.Message);
    }

    // 読めたら，監視フォルダ，除外フォルダ，除外する exe の行が，保存されている順に並ぶ．パターンは初期値の 6 つ
    [Fact]
    public async Task RefreshAsync_Loaded_ShowsTheFoldersAndPatterns()
    {
        var (vm, store, _) = Make(SettingsOf(watch: [@"D:\Games", @"E:\Games"], excluded: [@"D:\Games\Old"]));

        await vm.RefreshAsync();

        Assert.Equal([@"D:\Games", @"E:\Games"], vm.WatchFolders.Select(row => row.Path));
        Assert.Equal([@"D:\Games\Old"], vm.ExcludedFolders.Select(row => row.Path));
        Assert.Equal(DefaultPatterns, vm.Patterns.Select(row => row.Pattern));
        Assert.Equal(6, vm.Patterns.Count);
        Assert.All(vm.WatchFolders, row => Assert.Null(row.Warning));
        Assert.False(vm.HasNoWatchFolders);
        Assert.Null(vm.Message);
        Assert.Equal(0, store.Updates);
    }

    // 読めていて，監視フォルダが 1 つもないときだけ，「ない」と言う（読む前は言わない．読んだら，そのことを画面へ知らせる）
    [Fact]
    public async Task RefreshAsync_NoWatchFolders_SaysSo()
    {
        var (vm, _, _) = Make();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.False(vm.HasNoWatchFolders);

        await vm.RefreshAsync();

        Assert.True(vm.HasNoWatchFolders);
        Assert.Empty(vm.WatchFolders);
        Assert.Contains(nameof(RecordingSectionViewModel.HasNoWatchFolders), raised);
    }

    // 最初の読み込みが失敗したときは，まだ読めていないので，「監視フォルダがありません」とは言わない．次に読めたら，実際のとおりに出す
    [Fact]
    public async Task RefreshAsync_FirstReadFails_DoesNotSayThereAreNoWatchFolders()
    {
        var (vm, store, _) = Make();
        store.FailNextRead = true;

        await vm.RefreshAsync();

        Assert.False(vm.HasNoWatchFolders);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);

        await vm.RefreshAsync();

        Assert.True(vm.HasNoWatchFolders);
        Assert.Null(vm.Message);
    }

    // 注意は，その場所の行だけに出る（「監視フォルダが見つかりません: D:\Games」）．ほかの行は null
    [Fact]
    public async Task RefreshAsync_WatchFolderNotFound_ShowsTheWarningOnThatRow()
    {
        var (vm, store, _) = Make(SettingsOf(watch: [@"D:\Games", @"E:\Games"]));
        store.Warnings = [NotFound(@"D:\Games")];

        await vm.RefreshAsync();

        Assert.Equal(@"監視フォルダが見つかりません: D:\Games", vm.WatchFolders[0].Warning);
        Assert.Null(vm.WatchFolders[1].Warning);
    }

    // 絶対パスでない場所は，監視フォルダにも除外フォルダにも，その行に注意が出る
    [Fact]
    public async Task RefreshAsync_RelativePath_ShowsThePathNotAbsoluteWarningOnThatRow()
    {
        var (vm, store, _) = Make(SettingsOf(watch: ["games", @"D:\Games"], excluded: ["old"]));
        store.Warnings =
        [
            new SettingsWarning(SettingsWarningKind.PathNotAbsolute, "games"),
            new SettingsWarning(SettingsWarningKind.PathNotAbsolute, "old"),
        ];

        await vm.RefreshAsync();

        Assert.Equal("ドライブから始まる絶対パスで書いてください: games", vm.WatchFolders[0].Warning);
        Assert.Null(vm.WatchFolders[1].Warning);
        Assert.Equal("ドライブから始まる絶対パスで書いてください: old", Assert.Single(vm.ExcludedFolders).Warning);
    }

    // 除外フォルダの行には，絶対パスでない注意だけが出る（見つかるかは見ない）．フォルダの行には，ほかの種類の注意（エミュレータの exe など）は出ない
    [Fact]
    public async Task RefreshAsync_ExcludedFolderRow_ShowsOnlyThePathNotAbsoluteWarning()
    {
        var (vm, store, _) = Make(SettingsOf(watch: [@"D:\Games"], excluded: [@"D:\Games\Old", "old"]));
        store.Warnings =
        [
            NotFound(@"D:\Games\Old"),
            new SettingsWarning(SettingsWarningKind.PathNotAbsolute, "old"),
            new SettingsWarning(SettingsWarningKind.EmulatorExeNotFound, @"D:\Games"),
        ];

        await vm.RefreshAsync();

        Assert.Null(Assert.Single(vm.WatchFolders).Warning);
        Assert.Null(vm.ExcludedFolders[0].Warning);
        Assert.Equal("ドライブから始まる絶対パスで書いてください: old", vm.ExcludedFolders[1].Warning);
    }

    // 見つからなかった場所を，あとから見つけられるようになったら（外付けドライブをつないだ），次の読み込みで，その行の注意が消える
    [Fact]
    public async Task TickAsync_WarningGoesAway_ClearsItOnTheNextRead()
    {
        var (vm, store, _) = Make(SettingsOf(watch: [@"E:\Games"]));
        store.Warnings = [NotFound(@"E:\Games")];
        await vm.RefreshAsync();
        Assert.NotNull(Assert.Single(vm.WatchFolders).Warning);

        store.Warnings = [];
        await vm.TickAsync();

        Assert.Null(Assert.Single(vm.WatchFolders).Warning);
    }

    // 画面を開いている間に，別の入口（JSON の取り込みなど）から設定が変わったら，次の読み込みで，一覧に出る（並びだけが替わったときも）
    [Fact]
    public async Task TickAsync_SettingsChangedElsewhere_ShowsTheChange()
    {
        var (vm, store, _) = Make(SettingsOf(watch: [@"D:\Games"]));
        await vm.RefreshAsync();

        store.Settings = SettingsOf(watch: [@"D:\Games", @"F:\Other"], excluded: [@"F:\Other\Skip"]) with { ExcludedExePatterns = ["x.exe"] };
        await vm.TickAsync();

        Assert.Equal([@"D:\Games", @"F:\Other"], vm.WatchFolders.Select(row => row.Path));
        Assert.Equal([@"F:\Other\Skip"], vm.ExcludedFolders.Select(row => row.Path));
        Assert.Equal(["x.exe"], vm.Patterns.Select(row => row.Pattern));

        // 中身は同じで，並びだけが替わったときも，入れ替える
        store.Settings = store.Settings with { WatchFolders = [@"F:\Other", @"D:\Games"] };
        await vm.TickAsync();

        Assert.Equal([@"F:\Other", @"D:\Games"], vm.WatchFolders.Select(row => row.Path));
    }

    // 読むたびに，一覧の実体は別でも，中身（場所，注意の文，パターン，並び）が同じなら，一覧を入れ替えない（行の実体を替えると，フォーカスやスクロールが乱れる）．画面へも知らせない
    [Fact]
    public async Task TickAsync_NothingChanged_KeepsTheSameRows()
    {
        var (vm, store, _) = Make(SettingsOf(watch: [@"D:\Games", @"E:\Games"], excluded: [@"D:\Games\Old"]));
        store.Warnings = [NotFound(@"E:\Games")];
        await vm.RefreshAsync();
        var watch = vm.WatchFolders;
        var excluded = vm.ExcludedFolders;
        var patterns = vm.Patterns;
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.TickAsync();
        await vm.ActivatedAsync();
        await vm.RefreshAsync();

        Assert.Equal(4, store.Reads);
        Assert.Equal(0, store.Updates);
        Assert.Same(watch, vm.WatchFolders);
        Assert.Same(excluded, vm.ExcludedFolders);
        Assert.Same(patterns, vm.Patterns);
        Assert.Empty(raised);
    }

    // 変わったのが 1 つの一覧だけなら，入れ替えるのは，その一覧だけ（ほかの一覧の行は，そのまま）
    [Fact]
    public async Task TickAsync_OnlyOneListChanged_ReplacesOnlyThatList()
    {
        var (vm, store, _) = Make(SettingsOf(watch: [@"D:\Games"], excluded: [@"D:\Games\Old"]));
        await vm.RefreshAsync();
        var watch = vm.WatchFolders;
        var excluded = vm.ExcludedFolders;
        var patterns = vm.Patterns;

        store.Settings = store.Settings with { ExcludedExePatterns = [.. DefaultPatterns, "*Launcher*.exe"] };
        await vm.TickAsync();

        Assert.Same(watch, vm.WatchFolders);
        Assert.Same(excluded, vm.ExcludedFolders);
        Assert.NotSame(patterns, vm.Patterns);
        Assert.Equal(7, vm.Patterns.Count);
    }

    // 前の番の読み込みが終わっていなければ，その番は飛ばす（読み込みを重ねない）．終わったあとは，また読む
    [Fact]
    public async Task TickAsync_WhileAReadIsRunning_SkipsThatTurn()
    {
        var (vm, store, _) = Make(SettingsOf(watch: [@"D:\Games"]));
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
        Assert.Equal([@"D:\Games"], vm.WatchFolders.Select(row => row.Path));
    }

    // 保存している間も，その番は飛ばす（保存のあとの読み直しが，保存した結果を出す．読み込みは，その 1 回だけ）
    [Fact]
    public async Task TickAsync_WhileSaving_SkipsThatTurn()
    {
        var (vm, store, dialogs) = Make();
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;
        dialogs.NextFolder = @"D:\Games";

        var change = vm.AddWatchFolderAsync();
        WaitUntil(() => store.Updates == 1);

        // 飛ばした番は，読み込みを始めず，すぐ終わる（飛ばされていなければ，門で止まって，終わらない）
        var turns = new[] { vm.TickAsync(), vm.ActivatedAsync(), vm.RefreshAsync() };
        var skipped = turns.All(turn => turn.IsCompleted);
        gate.Set();
        await change;
        await Task.WhenAll(turns);

        Assert.True(skipped, "保存している間に，読み込みを始めています．");
        Assert.Equal(1, store.Reads);
        Assert.Equal([@"D:\Games"], vm.WatchFolders.Select(row => row.Path));
    }

    // 読めなかったら，一覧は前のまま残して，読めなかったことを知らせる．そのあと読めたら，知らせは消える
    [Fact]
    public async Task RefreshAsync_ReadFails_KeepsTheRowsAndTells()
    {
        var (vm, store, _) = Make(SettingsOf(watch: [@"D:\Games"]));
        await vm.RefreshAsync();
        var watch = vm.WatchFolders;
        var patterns = vm.Patterns;
        store.FailNextRead = true;

        await vm.RefreshAsync();

        Assert.Same(watch, vm.WatchFolders);
        Assert.Same(patterns, vm.Patterns);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);
        Assert.NotEqual("viewer.settings.read_failed", vm.Message);

        await vm.RefreshAsync();

        Assert.Null(vm.Message);
        Assert.Equal([@"D:\Games"], vm.WatchFolders.Select(row => row.Path));
    }

    // フォルダを選んだら，その場で保存して，保存のあとの読み直しで，一覧に出る．選ぶ窓は 1 回だけ，確認は挟まない
    [Fact]
    public async Task AddWatchFolderAsync_PickedFolder_SavesAndShowsIt()
    {
        var (vm, store, dialogs) = Make(SettingsOf(watch: [@"D:\Games"]));
        await vm.RefreshAsync();
        dialogs.NextFolder = @"E:\Games";

        await vm.AddWatchFolderAsync();

        Assert.Equal([@"D:\Games", @"E:\Games"], store.Settings.WatchFolders);
        Assert.Equal([@"D:\Games", @"E:\Games"], vm.WatchFolders.Select(row => row.Path));
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Message);
        Assert.Equal(1, store.Updates);
        Assert.Equal(2, store.Reads);
        Assert.Equal(1, dialogs.PickFolderCalls);
        Assert.Equal(0, dialogs.ConfirmCalls);
    }

    // 選ぶ窓を取り消したら，何もしない（保存も，読み直しもしない）
    [Fact]
    public async Task AddWatchFolderAsync_Cancelled_DoesNothing()
    {
        var (vm, store, dialogs) = Make();
        dialogs.NextFolder = null;

        await vm.AddWatchFolderAsync();

        Assert.Equal(1, dialogs.PickFolderCalls);
        Assert.Equal(0, store.Updates);
        Assert.Equal(0, store.Reads);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Message);
    }

    // ドライブの直下（D:\）のような広すぎる場所は，足す前に確認を挟む（確認の文に場所が入る）．「いいえ」なら保存しない．「はい」なら保存する．広くない場所は，聞かれない
    [Fact]
    public async Task AddWatchFolderAsync_BroadPlace_AsksFirst()
    {
        var (vm, store, dialogs) = Make();
        dialogs.NextFolder = @"D:\";

        dialogs.ConfirmAnswer = false;
        await vm.AddWatchFolderAsync();

        var asked = Assert.Single(dialogs.Confirmations);
        Assert.Contains(@"D:\", asked);
        Assert.Equal(string.Format(CultureInfo.InvariantCulture, Ja["viewer.settings.recording.broad_folder_confirm"], @"D:\"), asked);
        Assert.Equal(0, store.Updates);
        Assert.Empty(vm.WatchFolders);

        dialogs.ConfirmAnswer = true;
        await vm.AddWatchFolderAsync();

        Assert.Equal(2, dialogs.ConfirmCalls);
        Assert.Equal([@"D:\"], store.Settings.WatchFolders);
        Assert.Equal([@"D:\"], vm.WatchFolders.Select(row => row.Path));

        dialogs.NextFolder = @"D:\Games";
        await vm.AddWatchFolderAsync();

        Assert.Equal(2, dialogs.ConfirmCalls);
        Assert.Equal([@"D:\", @"D:\Games"], store.Settings.WatchFolders);
    }

    // 広すぎる場所は，ドライブの直下のほかに，共有の直下と，渡された 4 つの場所（Windows，Program Files の 2 つ，ユーザーのプロファイル）．どれも，足す前に聞く
    [Theory]
    [InlineData(@"\\nas\games")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Program Files (x86)")]
    [InlineData(@"C:\Users\someone")]
    public async Task AddWatchFolderAsync_PlaceFromTheRoots_AsksFirst(string place)
    {
        var (vm, store, dialogs) = Make();
        dialogs.NextFolder = place;
        dialogs.ConfirmAnswer = false;

        await vm.AddWatchFolderAsync();

        Assert.Contains(place, Assert.Single(dialogs.Confirmations));
        Assert.Equal(0, store.Updates);
    }

    // 除外フォルダは，広すぎる場所でも，確認を挟まずに足す
    [Fact]
    public async Task AddExcludedFolderAsync_BroadPlace_DoesNotAsk()
    {
        var (vm, store, dialogs) = Make();
        dialogs.NextFolder = @"D:\";
        dialogs.ConfirmAnswer = false;

        await vm.AddExcludedFolderAsync();

        Assert.Equal(0, dialogs.ConfirmCalls);
        Assert.Equal([@"D:\"], store.Settings.ExcludedFolders);
        Assert.Equal([@"D:\"], vm.ExcludedFolders.Select(row => row.Path));
        Assert.Empty(store.Settings.WatchFolders);
    }

    // 見つからない場所（つないでいない外付けドライブなど）でも，保存する．その行に注意が出る．見つかるようになったら，次の読み込みで消える
    [Fact]
    public async Task AddWatchFolderAsync_NotFoundFolder_IsSavedWithTheWarning()
    {
        var (vm, store, dialogs) = Make();
        store.Warnings = [NotFound(@"E:\Unplugged")];
        dialogs.NextFolder = @"E:\Unplugged";

        await vm.AddWatchFolderAsync();

        Assert.Equal([@"E:\Unplugged"], store.Settings.WatchFolders);
        Assert.Equal(@"監視フォルダが見つかりません: E:\Unplugged", Assert.Single(vm.WatchFolders).Warning);
        Assert.Null(vm.Message);

        store.Warnings = [];
        await vm.TickAsync();

        Assert.Null(Assert.Single(vm.WatchFolders).Warning);
    }

    // もう入っている場所を選んでも，何も変わらない（保存せず，読み直さず，知らせも出さない）
    [Fact]
    public async Task AddWatchFolderAsync_AlreadyListed_ChangesNothing()
    {
        var (vm, store, dialogs) = Make(SettingsOf(watch: [@"D:\Games"]));
        await vm.RefreshAsync();
        var before = store.Settings;
        dialogs.NextFolder = @"d:\games\";

        await vm.AddWatchFolderAsync();

        Assert.Same(before, store.Settings);
        Assert.Equal(1, store.Updates);
        Assert.Equal(1, store.Reads);
        Assert.Null(vm.Message);
        Assert.Null(vm.PatternError);
        Assert.False(vm.IsBusy);
    }

    // 行を消すのは，確認を挟まずに，その場で消す．窓は何も出ない
    [Fact]
    public async Task RemoveWatchFolderAsync_Row_RemovesItWithoutAsking()
    {
        var (vm, store, dialogs) = Make(SettingsOf(watch: [@"D:\Games", @"E:\Games"], excluded: [@"D:\Games\Old"]));
        await vm.RefreshAsync();

        await vm.RemoveWatchFolderAsync(@"D:\Games");
        await vm.RemoveExcludedFolderAsync(@"D:\Games\Old");
        await vm.RemovePatternAsync("unins*.exe");

        Assert.Equal([@"E:\Games"], store.Settings.WatchFolders);
        Assert.Empty(store.Settings.ExcludedFolders);
        Assert.Equal(DefaultPatterns[1..], store.Settings.ExcludedExePatterns);
        Assert.Equal([@"E:\Games"], vm.WatchFolders.Select(row => row.Path));
        Assert.Empty(vm.ExcludedFolders);
        Assert.Equal(DefaultPatterns[1..], vm.Patterns.Select(row => row.Pattern));
        Assert.Equal(0, dialogs.ConfirmCalls);
        Assert.Equal(0, dialogs.PickFolderCalls);
    }

    // 行の「削除」の命令からも，同じように消せる（命令は，対応する処理を呼ぶだけ）
    [Fact]
    public void RemoveCommand_Row_RemovesItWithoutAsking() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var (vm, store, dialogs) = Make(SettingsOf(watch: [@"D:\Games", @"E:\Games"], excluded: [@"D:\Games\Old"]));
        pump.RunUntil(vm.RefreshAsync());

        vm.WatchFolders[0].RemoveCommand.Execute(null);
        pump.RunUntil(() => !vm.IsBusy);
        Assert.Equal([@"E:\Games"], vm.WatchFolders.Select(row => row.Path));

        vm.ExcludedFolders[0].RemoveCommand.Execute(null);
        pump.RunUntil(() => !vm.IsBusy);
        Assert.Empty(vm.ExcludedFolders);

        vm.Patterns[0].RemoveCommand.Execute(null);
        pump.RunUntil(() => !vm.IsBusy);
        Assert.Equal(DefaultPatterns[1..], vm.Patterns.Select(row => row.Pattern));

        Assert.Equal([@"E:\Games"], store.Settings.WatchFolders);
        Assert.Empty(store.Settings.ExcludedFolders);
        Assert.Equal(0, dialogs.ConfirmCalls);
    });

    // 上の 4 つの命令（フォルダを追加，除外フォルダを追加，パターンを追加，初期値に戻す）は，対応する処理を呼ぶ
    [Fact]
    public void Commands_Execute_CallTheMatchingOperations() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var (vm, store, dialogs) = Make(SettingsOf() with { ExcludedExePatterns = ["a.exe"] });
        dialogs.ConfirmAnswer = true;

        dialogs.NextFolder = @"D:\Games";
        vm.AddWatchFolderCommand.Execute(null);
        pump.RunUntil(() => !vm.IsBusy);

        dialogs.NextFolder = @"D:\Games\Old";
        vm.AddExcludedFolderCommand.Execute(null);
        pump.RunUntil(() => !vm.IsBusy);

        vm.PatternInput = "b.exe";
        vm.AddPatternCommand.Execute(null);
        pump.RunUntil(() => !vm.IsBusy);

        Assert.Equal([@"D:\Games"], store.Settings.WatchFolders);
        Assert.Equal([@"D:\Games\Old"], store.Settings.ExcludedFolders);
        Assert.Equal(["a.exe", "b.exe"], store.Settings.ExcludedExePatterns);

        vm.ResetPatternsCommand.Execute(null);
        pump.RunUntil(() => !vm.IsBusy);

        Assert.Equal(DefaultPatterns, store.Settings.ExcludedExePatterns);
    });

    // パターンを足せたら，保存して，入力欄を空にして，一覧に出る．足せなかった理由は残らない
    [Fact]
    public async Task AddPatternAsync_Saved_ClearsTheInput()
    {
        var (vm, store, _) = Make();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.PatternInput = "*Launcher*.exe";

        await vm.AddPatternAsync();

        Assert.Equal([.. DefaultPatterns, "*Launcher*.exe"], store.Settings.ExcludedExePatterns);
        Assert.Equal(string.Empty, vm.PatternInput);
        Assert.Null(vm.PatternError);
        Assert.Equal("*Launcher*.exe", vm.Patterns[^1].Pattern);
        Assert.False(vm.IsBusy);
        Assert.Contains(nameof(RecordingSectionViewModel.PatternInput), raised);
    }

    // 足せないとき（空，もうある，フォルダの区切りを含む）は，入力欄を残して，足せない理由を出す．保存はしない（読み直しもしない）
    [Theory]
    [InlineData("", "viewer.settings.recording.pattern_empty")]
    [InlineData("   ", "viewer.settings.recording.pattern_empty")]
    [InlineData("UNINS*.EXE", "viewer.settings.recording.pattern_exists")]
    [InlineData(@"bin\game.exe", "viewer.settings.recording.pattern_has_separator")]
    [InlineData("bin/game.exe", "viewer.settings.recording.pattern_has_separator")]
    [InlineData("c:game.exe", "viewer.settings.recording.pattern_has_separator")]
    public async Task AddPatternAsync_Rejected_KeepsTheInputAndTellsWhy(string input, string expectedKey)
    {
        var (vm, store, _) = Make();
        var before = store.Settings;
        vm.PatternInput = input;

        await vm.AddPatternAsync();

        Assert.Equal(input, vm.PatternInput);
        Assert.Equal(Ja[expectedKey], vm.PatternError);
        Assert.NotEqual(expectedKey, vm.PatternError);
        Assert.Same(before, store.Settings);
        Assert.Equal(0, store.Reads);
        Assert.Null(vm.Message);
        Assert.False(vm.IsBusy);
    }

    // 理由が出ているときに，入力欄を書き換えたら，理由は消える（書き換えた入力への理由ではないので）
    [Fact]
    public async Task PatternInput_Edited_ClearsTheError()
    {
        var (vm, _, _) = Make();
        await vm.AddPatternAsync();
        Assert.NotNull(vm.PatternError);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.PatternInput = "a";

        Assert.Null(vm.PatternError);
        Assert.Contains(nameof(RecordingSectionViewModel.PatternError), raised);
    }

    // 同じ入力で足し直して，今度は足せたとき（もうあった一覧から，外で消えた）は，入力欄も理由も消える
    [Fact]
    public async Task AddPatternAsync_RetryAfterRejection_ClearsTheErrorAndTheInput()
    {
        var (vm, store, _) = Make();
        vm.PatternInput = "UNINS*.EXE";
        await vm.AddPatternAsync();
        Assert.NotNull(vm.PatternError);

        store.Settings = store.Settings with { ExcludedExePatterns = ["other.exe"] };
        await vm.AddPatternAsync();

        Assert.Equal(["other.exe", "UNINS*.EXE"], store.Settings.ExcludedExePatterns);
        Assert.Equal(string.Empty, vm.PatternInput);
        Assert.Null(vm.PatternError);
    }

    // 入力欄に書きかけがあり，足せない理由が出ていても，読み直し（一覧が入れ替わる読み直しも）は，入力欄と理由を変えない
    [Fact]
    public async Task TickAsync_WithTextInTheInput_KeepsIt()
    {
        var (vm, store, _) = Make();
        vm.PatternInput = "UNINS*.EXE";
        await vm.AddPatternAsync();
        var error = vm.PatternError;
        Assert.NotNull(error);

        store.Settings = store.Settings with { ExcludedExePatterns = ["other.exe"] };
        await vm.TickAsync();
        await vm.ActivatedAsync();
        await vm.RefreshAsync();

        Assert.Equal(["other.exe"], vm.Patterns.Select(row => row.Pattern));
        Assert.Equal("UNINS*.EXE", vm.PatternInput);
        Assert.Equal(error, vm.PatternError);
    }

    // 足せない理由が出ているときに，パターンの行を消す操作や，初期値に戻す操作（確認で「はい」）を始めたら，理由は消える
    // （一覧が変わるので，「もうあります」などが，当てはまらなくなる）．入力欄は変えない
    [Theory]
    [InlineData("remove")]
    [InlineData("reset")]
    public async Task PatternError_WhenRemovingOrResettingStarts_IsCleared(string operation)
    {
        var (vm, store, dialogs) = Make(SettingsOf() with { ExcludedExePatterns = ["a.exe", "b.exe"] });
        await vm.RefreshAsync();
        vm.PatternInput = "a.exe";
        await vm.AddPatternAsync();
        Assert.Equal(Ja["viewer.settings.recording.pattern_exists"], vm.PatternError);
        dialogs.ConfirmAnswer = true;
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;

        var change = operation == "remove" ? vm.RemovePatternAsync("a.exe") : vm.ResetPatternsAsync();

        Assert.True(vm.IsBusy);
        Assert.Null(vm.PatternError);
        gate.Set();
        await change;
        Assert.Null(vm.PatternError);
        Assert.Equal("a.exe", vm.PatternInput);
    }

    // 「初期値に戻す」の確認で「いいえ」なら（何も始めていない），足せない理由は残る
    [Fact]
    public async Task ResetPatternsAsync_Declined_KeepsTheError()
    {
        var (vm, store, dialogs) = Make(SettingsOf() with { ExcludedExePatterns = ["a.exe"] });
        await vm.RefreshAsync();
        vm.PatternInput = "a.exe";
        await vm.AddPatternAsync();
        var error = vm.PatternError;
        Assert.NotNull(error);
        dialogs.ConfirmAnswer = false;

        await vm.ResetPatternsAsync();

        Assert.Equal(error, vm.PatternError);
        Assert.Single(dialogs.Confirmations);
        Assert.Equal(["a.exe"], store.Settings.ExcludedExePatterns);
    }

    // 「初期値に戻す」は，確認を挟んで，「はい」なら，一覧を初期値の 6 つに置き換える
    [Fact]
    public async Task ResetPatternsAsync_Confirmed_RestoresTheSixDefaults()
    {
        var (vm, store, dialogs) = Make(SettingsOf() with { ExcludedExePatterns = ["a.exe", "b.exe"] });
        await vm.RefreshAsync();
        dialogs.ConfirmAnswer = true;

        await vm.ResetPatternsAsync();

        Assert.Equal(DefaultPatterns, store.Settings.ExcludedExePatterns);
        Assert.Equal(DefaultPatterns, vm.Patterns.Select(row => row.Pattern));
        Assert.Equal(6, vm.Patterns.Count);
        Assert.Equal([Ja["viewer.settings.recording.reset_patterns_confirm"]], dialogs.Confirmations);
    }

    // 「いいえ」なら，何もしない（保存しない）
    [Fact]
    public async Task ResetPatternsAsync_Declined_DoesNothing()
    {
        var (vm, store, dialogs) = Make(SettingsOf() with { ExcludedExePatterns = ["a.exe", "b.exe"] });
        await vm.RefreshAsync();
        dialogs.ConfirmAnswer = false;

        await vm.ResetPatternsAsync();

        Assert.Single(dialogs.Confirmations);
        Assert.Equal(0, store.Updates);
        Assert.Equal(["a.exe", "b.exe"], store.Settings.ExcludedExePatterns);
        Assert.Equal(["a.exe", "b.exe"], vm.Patterns.Select(row => row.Pattern));
    }

    // 保存できなかったら，一覧は前のまま．知らせを出す．処理中の印は戻る．保存できていないので，読み直しはしない
    [Fact]
    public async Task Change_SaveFails_KeepsTheRowsAndTells()
    {
        var (vm, store, dialogs) = Make(SettingsOf(watch: [@"D:\Games"]));
        await vm.RefreshAsync();
        var watch = vm.WatchFolders;
        var before = store.Settings;
        store.FailNextUpdate = true;
        dialogs.NextFolder = @"E:\Games";

        await vm.AddWatchFolderAsync();

        Assert.Same(watch, vm.WatchFolders);
        Assert.Same(before, store.Settings);
        Assert.Equal(Ja["viewer.settings.save_failed"], vm.Message);
        Assert.NotEqual("viewer.settings.save_failed", vm.Message);
        Assert.False(vm.IsBusy);
        Assert.Equal(1, store.Reads);
    }

    // 保存できても，そのあとの読み直しで読めなかったら，一覧は前のまま．読めなかったことを知らせる（保存はできている）．処理中の印は戻る．次に読めたら，一覧が追いつく
    [Fact]
    public async Task Change_Saved_ButTheRereadFails_KeepsTheRowsAndTellsThatTheReadFailed()
    {
        var (vm, store, dialogs) = Make(SettingsOf(watch: [@"D:\Games"]));
        await vm.RefreshAsync();
        var watch = vm.WatchFolders;
        store.FailNextRead = true;
        dialogs.NextFolder = @"E:\Games";

        await vm.AddWatchFolderAsync();

        Assert.Equal([@"D:\Games", @"E:\Games"], store.Settings.WatchFolders);
        Assert.Same(watch, vm.WatchFolders);
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);
        Assert.False(vm.IsBusy);

        await vm.TickAsync();

        Assert.Equal([@"D:\Games", @"E:\Games"], vm.WatchFolders.Select(row => row.Path));
        Assert.Null(vm.Message);
    }

    // パターンを足して，保存できなかったら，入力欄は残る（書いたものを失わない）．足せない理由は出ない（理由は，保存できなかったこと）
    [Fact]
    public async Task AddPatternAsync_SaveFails_KeepsTheInputAndTells()
    {
        var (vm, store, _) = Make();
        vm.PatternInput = "a.exe";
        store.FailNextUpdate = true;

        await vm.AddPatternAsync();

        Assert.Equal("a.exe", vm.PatternInput);
        Assert.Null(vm.PatternError);
        Assert.Equal(Ja["viewer.settings.save_failed"], vm.Message);
        Assert.False(vm.IsBusy);
    }

    // 保存できなかった知らせは，読み直しでは消えない（5 秒ごとに消えると，読む間がない）
    [Fact]
    public async Task Message_SaveFailed_IsNotClearedByReads()
    {
        var (vm, store, dialogs) = Make(SettingsOf(watch: [@"D:\Games"]));
        await vm.RefreshAsync();
        store.FailNextUpdate = true;
        dialogs.NextFolder = @"E:\Games";
        await vm.AddWatchFolderAsync();
        var failed = Ja["viewer.settings.save_failed"];
        Assert.Equal(failed, vm.Message);

        await vm.TickAsync();
        await vm.ActivatedAsync();
        await vm.RefreshAsync();

        Assert.Equal(failed, vm.Message);
    }

    // 保存できなかった知らせは，次の変更を始めたときに消える．そのあと，また保存できなければ，また出る
    [Fact]
    public async Task Message_SaveFailed_GoesAwayWhenTheNextChangeStarts()
    {
        var (vm, store, dialogs) = Make(SettingsOf(watch: [@"D:\Games"]));
        await vm.RefreshAsync();
        store.FailNextUpdate = true;
        dialogs.NextFolder = @"E:\Games";
        await vm.AddWatchFolderAsync();
        var failed = Ja["viewer.settings.save_failed"];
        Assert.Equal(failed, vm.Message);

        // 次の変更を始める（保存の途中で止めて，その間の知らせを見る）．この変更も，保存できない
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;
        store.FailNextUpdate = true;
        var second = vm.AddWatchFolderAsync();
        Assert.True(vm.IsBusy);
        Assert.Null(vm.Message);
        gate.Set();
        await second;

        Assert.Equal(failed, vm.Message);

        // 次は保存できる．始めたときに消え，保存できたあとも出ない
        await vm.AddWatchFolderAsync();

        Assert.Null(vm.Message);
        Assert.Equal([@"D:\Games", @"E:\Games"], vm.WatchFolders.Select(row => row.Path));
    }

    // 保存できなかった知らせと，読めなかった知らせが両方あるときは，保存できなかった知らせを出す．保存できなかったほうが消えると，読めなかったほうが見える．読めたら，それも消える
    [Fact]
    public async Task Message_SaveFailedAndReadFailed_ShowsTheSaveFailedOneFirst()
    {
        var (vm, store, dialogs) = Make(SettingsOf(watch: [@"D:\Games"]));
        await vm.RefreshAsync();
        store.FailNextUpdate = true;
        dialogs.NextFolder = @"E:\Games";
        await vm.AddWatchFolderAsync();
        store.FailNextRead = true;
        await vm.TickAsync();
        Assert.Equal(Ja["viewer.settings.save_failed"], vm.Message);

        // 次の変更を始めると，保存できなかった知らせが消えて，読めなかった知らせが見える
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;
        var next = vm.AddWatchFolderAsync();
        Assert.Equal(Ja["viewer.settings.read_failed"], vm.Message);
        gate.Set();
        await next;

        // 保存できて，保存のあとの読み直しで読めたので，知らせは消える
        Assert.Null(vm.Message);
        Assert.Equal([@"D:\Games", @"E:\Games"], vm.WatchFolders.Select(row => row.Path));
    }

    // 通知先（画面の結び付けなど）が，処理中の印を立てた通知で例外を投げても，処理中の印が真のまま残らない．例外は外へ出る（保存は始めない）．次の変更は受け付ける
    [Fact]
    public async Task Change_NotificationThrows_DoesNotLeaveItBusy()
    {
        var (vm, store, dialogs) = Make();
        var failure = new InvalidOperationException("通知先の誤り");
        var armed = true;
        vm.PropertyChanged += (_, e) =>
        {
            if (armed && e.PropertyName == nameof(RecordingSectionViewModel.IsBusy))
            {
                armed = false;
                throw failure;
            }
        };
        dialogs.NextFolder = @"D:\Games";

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.AddWatchFolderAsync());

        Assert.Same(failure, thrown);
        Assert.False(vm.IsBusy);
        Assert.Equal(0, store.Updates);

        await vm.AddWatchFolderAsync();

        Assert.Equal([@"D:\Games"], store.Settings.WatchFolders);
        Assert.False(vm.IsBusy);
    }

    // 保存している間は，次の変更を受け付けない（窓も出さない）．IsBusy は真．保存が終わったあとは，保存した 1 回だけが届いている
    [Fact]
    public async Task Change_WhileSaving_IsIgnored()
    {
        var (vm, store, dialogs) = Make(SettingsOf(watch: [@"D:\Games"], excluded: [@"D:\Games\Old"]));
        await vm.RefreshAsync();
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;
        dialogs.NextFolder = @"E:\Games";
        dialogs.ConfirmAnswer = true;

        var first = vm.AddWatchFolderAsync();
        WaitUntil(() => store.Updates == 1);
        Assert.True(vm.IsBusy);

        dialogs.NextFolder = @"F:\Games";
        await vm.AddWatchFolderAsync();
        await vm.RemoveWatchFolderAsync(@"D:\Games");
        await vm.AddExcludedFolderAsync();
        await vm.RemoveExcludedFolderAsync(@"D:\Games\Old");
        await vm.AddPatternAsync();
        await vm.RemovePatternAsync("unins*.exe");
        await vm.ResetPatternsAsync();

        Assert.Equal(1, store.Updates);
        Assert.Equal(1, dialogs.PickFolderCalls);
        Assert.Equal(0, dialogs.ConfirmCalls);
        Assert.Null(vm.PatternError);

        gate.Set();
        await first;

        Assert.Equal(1, store.Updates);
        Assert.Equal([@"D:\Games", @"E:\Games"], store.Settings.WatchFolders);
        Assert.False(vm.IsBusy);
    }

    // 保存のあとの読み直しが終わるまでは，処理中のまま（次の変更を受け付けない）．読み直しが終わって，一覧が入れ替わってから，処理中の印が戻る
    [Fact]
    public void Change_WhileRereadingAfterSaving_IsStillBusyAndIgnoresChanges() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var (vm, store, dialogs) = Make();
        using var gate = new ManualResetEventSlim();
        store.Gate = gate;
        dialogs.NextFolder = @"D:\Games";

        var change = vm.AddWatchFolderAsync();
        WaitUntil(() => store.Updates == 1);

        // 保存だけを進める．保存のあとの続き（読み直し）は，画面のスレッド（このスレッド）が回すまで動かない．そのあいだに，門を閉じ直す
        gate.Set();
        WaitUntil(() => store.Settings.WatchFolders.Count == 1);
        gate.Reset();
        pump.RunUntil(() => store.Reads == 1);

        Assert.True(vm.IsBusy);
        Assert.Empty(vm.WatchFolders);
        dialogs.NextFolder = @"E:\Games";
        pump.RunUntil(vm.AddWatchFolderAsync());
        Assert.Equal(1, store.Updates);
        Assert.Equal(1, dialogs.PickFolderCalls);

        gate.Set();
        pump.RunUntil(change);

        Assert.False(vm.IsBusy);
        Assert.Equal([@"D:\Games"], vm.WatchFolders.Select(row => row.Path));
    });

    // 保存のあとの読み直しは，別の読み込みが終わっていなくても，飛ばさずに読む．先に始まっていた読み込み（変更の前の中身）の結果は，あとから届いても，出さない
    [Fact]
    public async Task Change_AfterSaving_RereadsAndIgnoresAnOlderReadStillRunning()
    {
        var inner = new FakeRecorderSettingsStore(SettingsOf(watch: [@"D:\Games"]));
        var store = new HoldableReadStore(inner);
        var dialogs = new FakeSettingsDialogs();
        var vm = new RecordingSectionViewModel(store, dialogs, Ja, Roots);
        await vm.RefreshAsync();
        using var gate = new ManualResetEventSlim();
        store.HoldNextRead(gate);

        // 変更の前の中身を読んで，門で止まっている読み込み
        var olderRead = vm.TickAsync();
        WaitUntil(() => inner.Reads == 2);

        dialogs.NextFolder = @"E:\Games";
        await vm.AddWatchFolderAsync();

        Assert.Equal([@"D:\Games", @"E:\Games"], vm.WatchFolders.Select(row => row.Path));
        Assert.False(vm.IsBusy);

        gate.Set();
        await olderRead;

        Assert.Equal([@"D:\Games", @"E:\Games"], vm.WatchFolders.Select(row => row.Path));
    }

    // 変更が起こす通知: 処理中の印，一覧，「監視フォルダがありません」の出し分け．画面は，これで見た目を替える
    [Fact]
    public async Task Change_Saved_RaisesPropertyChangedForWhatTheViewShows()
    {
        var (vm, _, dialogs) = Make();
        await vm.RefreshAsync();
        Assert.True(vm.HasNoWatchFolders);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        dialogs.NextFolder = @"D:\Games";

        await vm.AddWatchFolderAsync();

        Assert.False(vm.HasNoWatchFolders);
        Assert.Contains(nameof(RecordingSectionViewModel.IsBusy), raised);
        Assert.Contains(nameof(RecordingSectionViewModel.WatchFolders), raised);
        Assert.Contains(nameof(RecordingSectionViewModel.HasNoWatchFolders), raised);
        Assert.DoesNotContain(nameof(RecordingSectionViewModel.ExcludedFolders), raised);
        Assert.DoesNotContain(nameof(RecordingSectionViewModel.Patterns), raised);
    }

    // 読み込みと保存は，呼んだスレッド（画面のスレッド）の外で動く．値の書き換えと通知は，呼んだスレッドで行う（画面の結び付けのため）
    [Fact]
    public void Change_RunsTheStoreOffTheCallingThread() => Sta.Run(() =>
    {
        var pump = PumpContext.Attach();
        var (vm, store, dialogs) = Make(SettingsOf(watch: [@"D:\Games"]));
        var caller = Environment.CurrentManagedThreadId;
        var raisedOn = new List<int>();
        vm.PropertyChanged += (_, _) => raisedOn.Add(Environment.CurrentManagedThreadId);
        dialogs.NextFolder = @"E:\Games";

        pump.RunUntil(vm.TickAsync());
        pump.RunUntil(vm.AddWatchFolderAsync());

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
        var dialogs = new FakeSettingsDialogs { NextFolder = @"D:\Games" };
        var vm = new RecordingSectionViewModel(store, dialogs, Ja, Roots);
        var failure = new InvalidOperationException("保存の入口の誤り");
        store.NextUpdateFailure = failure;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.AddWatchFolderAsync());

        Assert.Same(failure, thrown);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Message);
        Assert.Empty(inner.Settings.WatchFolders);

        await vm.AddWatchFolderAsync();

        Assert.Equal([@"D:\Games"], inner.Settings.WatchFolders);
        Assert.Equal([@"D:\Games"], vm.WatchFolders.Select(row => row.Path));
        Assert.False(vm.IsBusy);
    }

    // 読み込みの入口が，想定していない例外を投げたら，その例外が外へ出る（読めなかった知らせにはせず，一覧は前のまま）．
    // 次の番は，飛ばされずに読む（読んでいる印が，残らない）
    [Fact]
    public async Task Read_StoreThrows_PropagatesAndTheNextTurnReads()
    {
        var inner = new FakeRecorderSettingsStore(SettingsOf(watch: [@"D:\Games"]));
        var store = new FaultyStore(inner);
        var vm = new RecordingSectionViewModel(store, new FakeSettingsDialogs(), Ja, Roots);
        var failure = new InvalidOperationException("読み込みの入口の誤り");
        store.NextReadFailure = failure;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.TickAsync());

        Assert.Same(failure, thrown);
        Assert.Empty(vm.WatchFolders);
        Assert.False(vm.HasNoWatchFolders);
        Assert.Null(vm.Message);

        await vm.TickAsync();

        Assert.Equal([@"D:\Games"], vm.WatchFolders.Select(row => row.Path));
        Assert.Equal(1, inner.Reads);
    }

    // 保存はできたが，そのあとの読み直しで入口が例外を投げたら，その例外が外へ出る．保存はできている．
    // 処理中の印は戻り，次の番は，飛ばされずに読んで，保存した内容が出る
    [Fact]
    public async Task Change_Saved_ButTheRereadThrows_PropagatesAfterSaving()
    {
        var inner = new FakeRecorderSettingsStore();
        var store = new FaultyStore(inner);
        var dialogs = new FakeSettingsDialogs { NextFolder = @"D:\Games" };
        var vm = new RecordingSectionViewModel(store, dialogs, Ja, Roots);
        var failure = new InvalidOperationException("読み直しの入口の誤り");
        store.NextReadFailure = failure;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => vm.AddWatchFolderAsync());

        Assert.Same(failure, thrown);
        Assert.Equal([@"D:\Games"], inner.Settings.WatchFolders);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Message);

        await vm.TickAsync();

        Assert.Equal([@"D:\Games"], vm.WatchFolders.Select(row => row.Path));
    }
}
