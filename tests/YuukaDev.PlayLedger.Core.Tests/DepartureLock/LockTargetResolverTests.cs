using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LockTargetResolverTests
{
    private const string Emulator = @"E:\Emu\pcsx2-qt.exe";

    /// <summary>PCSX2 で，ゲームを読み込んでいるときのタイトル．</summary>
    private const string LoadedTitle = "ラチェット&クランク";

    /// <summary><see cref="LoadedTitle"/> を読み込んでいるときの，ゲームの鍵（記録係と同じ）．</summary>
    private static readonly GameKey LoadedKey = new(GameKind.Emulator, "PS2|ラチェット&クランク");

    private readonly FakeTitles _titles = new();
    private readonly FakeMarks _marks = new();

    private static RecorderSettings Settings => RecorderSettings.Default with
    {
        WatchFolders = [@"D:\Games"],
        ExcludedFolders = [@"D:\Games\_tools"],
        Emulators = [new(Emulator, "pcsx2-qt")],
    };

    private static ProcessInfo P(int pid, string exePath) => new(pid, exePath, T("09:00:00"));

    private static UntouchedSet Ai(params GameKey[] keys) => new(keys, []);

    private static ProcessIdentity Id(int pid, string start = "09:00:00") => new(pid, T(start));

    private LockTargetResolver Resolver(
        SteamLibraryIndex? steam = null, RecorderSettings? settings = null, IEnumerable<string>? ownExePaths = null) =>
        new(new ProcessClassifier(settings ?? Settings, steam ?? SteamLibraryIndex.Empty, ownExePaths), _titles, _marks);

    private ResolvedTargets Resolve(params ProcessInfo[] snapshot) => Resolve(UntouchedSet.Empty, snapshot);

    private ResolvedTargets Resolve(UntouchedSet untouched, params ProcessInfo[] snapshot) =>
        Resolver().Resolve(snapshot, untouched, [], decideEmulators: true);

    // Steam のゲームは (Steam, appid) の組で，名前はマニフェストの名前．止める
    [Fact]
    public void SteamGame_IsStop_WithGroupAndName()
    {
        using var s = SteamFixture.Create();
        var process = P(1, Path.Combine(s.Library2, @"steamapps\common\Factorio\bin\factorio.exe"));

        var target = Assert.Single(
            Resolver(SteamLibraryIndex.Load(s.SteamPath)).Resolve([process], UntouchedSet.Empty, [], true).Targets);

        Assert.Same(process, target.Process);
        Assert.Equal(new GameKey(GameKind.Steam, "427520"), target.Group);
        Assert.Equal("Factorio", target.DisplayName);
        Assert.Equal(TargetVerdict.Stop, target.Verdict);
        Assert.Equal(Id(1), target.Identity);
    }

    // Steam のランタイム（記録係が記録しないもの）は，一覧に入らない
    [Fact]
    public void SteamRuntime_IsNotATarget()
    {
        using var s = SteamFixture.Create();
        s.AddApp(s.Library2, "228980", "Steamworks Common Redistributables", "Steamworks Shared");
        var process = P(3, Path.Combine(s.Library2, @"steamapps\common\Steamworks Shared\_CommonRedist\vcredist.exe"));

        var resolved = Resolver(SteamLibraryIndex.Load(s.SteamPath)).Resolve([process], UntouchedSet.Empty, [], true);

        Assert.Empty(resolved.Targets);
    }

    // 同じゲームのフォルダのプロセスは，同じ組
    [Fact]
    public void TwoProcessesOfOneFolderGame_ShareTheGroup()
    {
        var targets = Resolve(P(1, @"D:\Games\Foo\launcher.exe"), P(2, @"D:\Games\Foo\bin\foo.exe")).Targets;

        Assert.Equal(2, targets.Count);
        Assert.All(targets, target => Assert.Equal(new GameKey(GameKind.Folder, "Foo"), target.Group));
        Assert.All(targets, target => Assert.Equal("Foo", target.DisplayName));
        Assert.All(targets, target => Assert.Equal(TargetVerdict.Stop, target.Verdict));
    }

    // 除外する exe のパターンに当たるものは，一覧に入らない
    [Fact]
    public void ExcludedExePattern_IsNotATarget()
    {
        Assert.Empty(Resolve(P(1, @"D:\Games\Foo\unins000.exe")).Targets);
    }

    // 除外フォルダの下は，一覧に入らない
    [Fact]
    public void ExcludedFolder_IsNotATarget()
    {
        Assert.Empty(Resolve(P(1, @"D:\Games\_tools\App\app.exe")).Targets);
    }

    // PlayLedger 自身の exe は，監視フォルダの下にあっても，一覧に入らない
    [Fact]
    public void OwnExe_IsNotATarget()
    {
        const string own = @"D:\Games\PlayLedger\YuukaDev.PlayLedger.Lock.exe";

        var resolved = Resolver(ownExePaths: [own]).Resolve([P(1, own)], UntouchedSet.Empty, [], true);

        Assert.Empty(resolved.Targets);
    }

    // ゲームと見ない場所のものは，一覧に入らない
    [Fact]
    public void Unclassified_IsNotATarget()
    {
        Assert.Empty(Resolve(P(1, @"C:\Windows\explorer.exe")).Targets);
    }

    // AI 用の印があるゲームは触らない（鍵は大文字小文字を区別しない）
    [Fact]
    public void AiMarkedGame_IsUntouched()
    {
        var target = Assert.Single(Resolve(Ai(new GameKey(GameKind.Folder, "FOO")), P(1, @"D:\Games\Foo\foo.exe")).Targets);

        Assert.Equal(TargetVerdict.Untouched, target.Verdict);
    }

    // 「今後記録しない」のゲームは触らない
    [Fact]
    public void IgnoredGame_IsUntouched()
    {
        var untouched = new UntouchedSet([], [new GameKey(GameKind.Folder, "Foo")]);

        var target = Assert.Single(Resolve(untouched, P(1, @"D:\Games\Foo\foo.exe")).Targets);

        Assert.Equal(TargetVerdict.Untouched, target.Verdict);
    }

    // 触らないゲームは，印も調べない（何もしない）
    [Fact]
    public void Untouched_DoesNotAskTheMarkSource()
    {
        var resolved = Resolve(Ai(new GameKey(GameKind.Folder, "Foo")), P(1, @"D:\Games\Foo\foo.exe"));

        Assert.Equal(TargetVerdict.Untouched, Assert.Single(resolved.Targets).Verdict);
        Assert.Empty(_marks.Checked);
    }

    // 根のフォルダに印があれば，組の全部がアンチチート
    [Fact]
    public void RootWithMark_IsAntiCheat_ForEveryProcessOfTheGroup()
    {
        _marks.Set(@"D:\Games\Foo", MarkState.Marked);

        var targets = Resolve(P(1, @"D:\Games\Foo\launcher.exe"), P(2, @"D:\Games\Foo\bin\foo.exe")).Targets;

        Assert.Equal(2, targets.Count);
        Assert.All(targets, target => Assert.Equal(TargetVerdict.AntiCheat, target.Verdict));
    }

    // 組のプロセスの名前が印に当たれば，根に印がなくても，組の全部がアンチチート
    [Fact]
    public void ProcessNameWithMark_IsAntiCheat_EvenIfRootIsClean()
    {
        var targets = Resolve(P(1, @"D:\Games\Foo\EasyAntiCheat_launcher.exe"), P(2, @"D:\Games\Foo\bin\foo.exe")).Targets;

        Assert.Equal(2, targets.Count);
        Assert.All(targets, target => Assert.Equal(TargetVerdict.AntiCheat, target.Verdict));
    }

    // 調べが済んでいない根は，待つ
    [Fact]
    public void RootScanUnknown_IsMarkPending()
    {
        _marks.Set(@"D:\Games\Foo", MarkState.Unknown);

        var targets = Resolve(P(1, @"D:\Games\Foo\launcher.exe"), P(2, @"D:\Games\Foo\bin\foo.exe")).Targets;

        Assert.Equal(2, targets.Count);
        Assert.All(targets, target => Assert.Equal(TargetVerdict.MarkPending, target.Verdict));
    }

    // 調べられなかった根の組は，全部が「調べられない」
    [Fact]
    public void RootScanFailed_IsMarkFailed()
    {
        _marks.Set(@"D:\Games\Foo", MarkState.Failed);

        var targets = Resolve(P(1, @"D:\Games\Foo\launcher.exe"), P(2, @"D:\Games\Foo\bin\foo.exe")).Targets;

        Assert.Equal(2, targets.Count);
        Assert.All(targets, target => Assert.Equal(TargetVerdict.MarkFailed, target.Verdict));
    }

    // 監視フォルダの直下の exe は，根が exe なので，フォルダを調べない
    [Fact]
    public void ExeDirectlyUnderWatchFolder_DoesNotScanAFolder()
    {
        var target = Assert.Single(Resolve(P(1, @"D:\Games\solo.exe")).Targets);

        Assert.Equal(TargetVerdict.Stop, target.Verdict);
        Assert.Empty(_marks.Checked);
    }

    // 別の監視フォルダに同じ名前のゲームがあると，組は 1 つになる．どの根も調べ，どれかに印があれば全部がアンチチート
    [Fact]
    public void SameGameNameUnderTwoWatchFolders_IsAntiCheat_IfEitherRootIsMarked()
    {
        _marks.Set(@"E:\Games\Foo", MarkState.Marked);
        var settings = Settings with { WatchFolders = [@"D:\Games", @"E:\Games"] };

        var targets = Resolver(settings: settings)
            .Resolve([P(1, @"D:\Games\Foo\foo.exe"), P(2, @"E:\Games\Foo\foo.exe")], UntouchedSet.Empty, [], true)
            .Targets;

        Assert.Equal(2, targets.Count);
        Assert.All(targets, target => Assert.Equal(TargetVerdict.AntiCheat, target.Verdict));
    }

    // エミュレータは exe 1 つが 1 つの組で，名前は種類の名前
    [Fact]
    public void Emulator_GroupIsTheNormalizedExePath()
    {
        var target = Assert.Single(Resolve(P(7, "E:/Emu/pcsx2-qt.exe")).Targets);

        Assert.Equal(new GameKey(GameKind.Emulator, Emulator), target.Group);
        Assert.Equal("PCSX2（Qt 版）", target.DisplayName);
        Assert.Empty(_marks.Checked);
    }

    // 初めて見たときに AI 用の印があるゲームを読み込んでいれば，触らないと決めて返す
    [Fact]
    public void Emulator_FirstSight_AiGameLoaded_IsUntouched_AndReturnsDecision()
    {
        _titles.Set(7, LoadedTitle);

        var resolved = Resolve(Ai(LoadedKey), P(7, Emulator));

        Assert.Equal(TargetVerdict.Untouched, Assert.Single(resolved.Targets).Verdict);
        Assert.Equal(new EmulatorDecision(Id(7), true), Assert.Single(resolved.NewDecisions));
    }

    // ゲームを読み込んでいなければ，印はないものとして止め，そう決めて返す
    [Fact]
    public void Emulator_FirstSight_NothingLoaded_IsStop_AndReturnsDecision()
    {
        _titles.Set(7, "PCSX2 v2.7.361");

        var resolved = Resolve(Ai(LoadedKey), P(7, Emulator));

        Assert.Equal(TargetVerdict.Stop, Assert.Single(resolved.Targets).Verdict);
        Assert.Equal(new EmulatorDecision(Id(7), false), Assert.Single(resolved.NewDecisions));
    }

    // タイトルを読めなければ，印はないものとして止める
    [Fact]
    public void Emulator_TitlesUnreadable_IsStop()
    {
        _titles.Unreadable.Add(7);

        var resolved = Resolve(Ai(LoadedKey), P(7, Emulator));

        Assert.Equal(TargetVerdict.Stop, Assert.Single(resolved.Targets).Verdict);
        Assert.Equal(new EmulatorDecision(Id(7), false), Assert.Single(resolved.NewDecisions));
    }

    // エミュレータは AI 用の印だけで見る．「今後記録しない」のゲームを読み込んでいても止める
    [Fact]
    public void Emulator_IgnoredGameLoaded_IsStillStop()
    {
        _titles.Set(7, LoadedTitle);

        var resolved = Resolve(new UntouchedSet([], [LoadedKey]), P(7, Emulator));

        Assert.Equal(TargetVerdict.Stop, Assert.Single(resolved.Targets).Verdict);
        Assert.Equal(new EmulatorDecision(Id(7), false), Assert.Single(resolved.NewDecisions));
    }

    // 決めたことは，タイトルが変わっても変えない
    [Fact]
    public void Emulator_DecisionIsKept_WhenTheTitleChanges()
    {
        _titles.Set(7, "別のゲーム");

        var resolved = Resolver().Resolve([P(7, Emulator)], Ai(LoadedKey), [new EmulatorDecision(Id(7), true)], true);

        Assert.Equal(TargetVerdict.Untouched, Assert.Single(resolved.Targets).Verdict);
        Assert.Empty(resolved.NewDecisions);
        Assert.Empty(_marks.Checked);
    }

    // 同じ PID でも，開始の時刻が違えば別のプロセス．決め直す
    [Fact]
    public void Emulator_DecisionOfAnotherStartTime_IsNotReused()
    {
        _titles.Set(7, "別のゲーム");

        var resolved = Resolver().Resolve([P(7, Emulator)], Ai(LoadedKey), [new EmulatorDecision(Id(7, "08:00:00"), true)], true);

        Assert.Equal(TargetVerdict.Stop, Assert.Single(resolved.Targets).Verdict);
        Assert.Equal(new EmulatorDecision(Id(7), false), Assert.Single(resolved.NewDecisions));
    }

    // 決めない周期は，読み込んでいるゲームを見ずに，止める側に進む
    [Fact]
    public void Emulator_NotDeciding_IsStop_WithoutDecision()
    {
        _titles.Set(7, LoadedTitle);

        var resolved = Resolver().Resolve([P(7, Emulator)], Ai(LoadedKey), [], decideEmulators: false);

        Assert.Equal(TargetVerdict.Stop, Assert.Single(resolved.Targets).Verdict);
        Assert.Empty(resolved.NewDecisions);
    }

    // 決めない周期でも，前に決めたことは使う
    [Fact]
    public void Emulator_NotDeciding_UsesTheKeptDecision()
    {
        var resolved = Resolver().Resolve([P(7, Emulator)], Ai(LoadedKey), [new EmulatorDecision(Id(7), true)], decideEmulators: false);

        Assert.Equal(TargetVerdict.Untouched, Assert.Single(resolved.Targets).Verdict);
        Assert.Empty(resolved.NewDecisions);
    }

    // エミュレータは，同じ組でも，プロセスごとに決める
    [Fact]
    public void Emulator_EachProcessIsDecidedSeparately()
    {
        _titles.Set(7, LoadedTitle);
        _titles.Set(8, "PCSX2 v2.7.361");

        var resolved = Resolve(Ai(LoadedKey), P(7, Emulator), P(8, Emulator));

        Assert.Equal([TargetVerdict.Untouched, TargetVerdict.Stop], resolved.Targets.Select(target => target.Verdict));
        Assert.Equal([new(Id(7), true), new EmulatorDecision(Id(8), false)], resolved.NewDecisions);
    }

    private static DeclaredSet Declared(params GameKey[] games) => new(games, []);

    private static readonly GameKey FooKey = new(GameKind.Folder, "Foo");

    private ResolvedTargets ResolveDeclared(DeclaredSet declared, UntouchedSet untouched, params ProcessInfo[] snapshot) =>
        Resolver().Resolve(snapshot, untouched, [], decideEmulators: true, declared);

    // 選んだゲームには，宣言の回から見た扱いが入る
    [Fact]
    public void Resolve_DeclaredGame_HasDeclaredVerdictStop()
    {
        var target = Assert.Single(
            ResolveDeclared(Declared(FooKey), UntouchedSet.Empty, P(1, @"D:\Games\Foo\foo.exe")).Targets);

        Assert.Equal(TargetVerdict.Stop, target.Verdict);
        Assert.Equal(TargetVerdict.Stop, target.DeclaredVerdict);
    }

    // 選んでいないゲームの，宣言の回から見た扱いは null
    [Fact]
    public void Resolve_NotDeclared_DeclaredVerdictIsNull()
    {
        var targets = ResolveDeclared(
            Declared(FooKey), UntouchedSet.Empty, P(1, @"D:\Games\Foo\foo.exe"), P(2, @"D:\Games\Bar\bar.exe")).Targets;

        Assert.Equal([TargetVerdict.Stop, null], targets.Select(target => target.DeclaredVerdict));
        Assert.Equal([TargetVerdict.Stop, TargetVerdict.Stop], targets.Select(target => target.Verdict));
    }

    // 選んだゲームでも，曜日の回から見た扱いは変わらない（AI 用の印があれば，曜日の回は触らない）
    [Fact]
    public void Resolve_DeclaredAndAiMarked_VerdictUntouched_DeclaredVerdictStop()
    {
        var target = Assert.Single(
            ResolveDeclared(Declared(FooKey), Ai(FooKey), P(1, @"D:\Games\Foo\foo.exe")).Targets);

        Assert.Equal(TargetVerdict.Untouched, target.Verdict);
        Assert.Equal(TargetVerdict.Stop, target.DeclaredVerdict);
    }

    // 「今後記録しない」のゲームでも，選んだゲームなら印を調べる
    [Fact]
    public void Resolve_DeclaredAndIgnored_StillScansMarks_DeclaredVerdictAntiCheat()
    {
        _marks.Set(@"D:\Games\Foo", MarkState.Marked);

        var target = Assert.Single(
            ResolveDeclared(Declared(FooKey), new UntouchedSet([], [FooKey]), P(1, @"D:\Games\Foo\foo.exe")).Targets);

        Assert.Equal(TargetVerdict.Untouched, target.Verdict);
        Assert.Equal(TargetVerdict.AntiCheat, target.DeclaredVerdict);
        Assert.Equal([@"D:\Games\Foo"], _marks.Checked);
    }

    // 選んだゲームでも，印の調べが済んでいない・調べられないときは，止めない扱い
    [Theory]
    [InlineData(MarkState.Unknown, TargetVerdict.MarkPending)]
    [InlineData(MarkState.Failed, TargetVerdict.MarkFailed)]
    public void Resolve_DeclaredGame_MarkNotClean_IsNotStop(MarkState state, TargetVerdict expected)
    {
        _marks.Set(@"D:\Games\Foo", state);

        var target = Assert.Single(
            ResolveDeclared(Declared(FooKey), UntouchedSet.Empty, P(1, @"D:\Games\Foo\foo.exe")).Targets);

        Assert.Equal(expected, target.Verdict);
        Assert.Equal(expected, target.DeclaredVerdict);
    }

    // 選んだエミュレータは exe だけで決める．AI 用のゲームを読み込んでいても止め，判断がなくても（決めない周期でも）止める
    [Fact]
    public void Resolve_DeclaredEmulator_WithAiGameLoaded_DeclaredVerdictStop_AndNoNewDecisionNeeded()
    {
        _titles.Set(7, LoadedTitle);
        var declared = new DeclaredSet([], [Emulator]);

        var undecided = Resolver().Resolve([P(7, Emulator)], Ai(LoadedKey), [], decideEmulators: false, declared);
        var exempt = Resolver().Resolve(
            [P(7, Emulator)], Ai(LoadedKey), [new EmulatorDecision(Id(7), true)], decideEmulators: false, declared);

        Assert.Equal(TargetVerdict.Stop, Assert.Single(undecided.Targets).DeclaredVerdict);
        Assert.Empty(undecided.NewDecisions);
        Assert.Equal(TargetVerdict.Untouched, Assert.Single(exempt.Targets).Verdict);
        Assert.Equal(TargetVerdict.Stop, Assert.Single(exempt.Targets).DeclaredVerdict);
        Assert.Empty(exempt.NewDecisions);
    }

    // 選んだゲームを渡さなければ（null でも空でも），これまでと同じ
    [Fact]
    public void Resolve_DeclaredNull_SameAsBefore()
    {
        ProcessInfo[] snapshot = [P(1, @"D:\Games\Foo\foo.exe"), P(2, @"D:\Games\Bar\bar.exe")];
        var untouched = Ai(FooKey);

        var before = Resolver().Resolve(snapshot, untouched, [], decideEmulators: true);
        var withNull = Resolver().Resolve(snapshot, untouched, [], decideEmulators: true, declared: null);
        var withEmpty = ResolveDeclared(DeclaredSet.Empty, untouched, snapshot);

        Assert.Equal([TargetVerdict.Untouched, TargetVerdict.Stop], before.Targets.Select(target => target.Verdict));
        Assert.All(before.Targets, target => Assert.Null(target.DeclaredVerdict));
        Assert.Equal(before.Targets, withNull.Targets);
        Assert.Equal(before.Targets, withEmpty.Targets);
        // 触らないゲーム（Foo）の印は，調べないまま
        Assert.DoesNotContain(@"D:\Games\Foo", _marks.Checked);
    }
}
