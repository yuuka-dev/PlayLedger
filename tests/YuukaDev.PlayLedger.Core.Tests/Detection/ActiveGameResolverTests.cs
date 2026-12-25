namespace YuukaDev.PlayLedger.Core.Tests;

public class ActiveGameResolverTests
{
    private const string DolphinGameTitle = "Dolphin 2503 | JIT64 DC | OpenGL | HLE | マリオカートWii (RMCJ01)";

    private static ActiveGameResolver Resolver(out FakeTitles titles, ISuspensionProbe? probe = null)
    {
        var settings = RecorderSettings.Default with
        {
            WatchFolders = [@"E:\Games"],
            Emulators = [new(@"E:\Games\Dolphin\Dolphin.exe", "dolphin"), new(@"E:\Games\PCSX2\pcsx2-qt.exe", "pcsx2-qt")],
        };
        titles = new FakeTitles();
        return new ActiveGameResolver(new ProcessClassifier(settings, SteamLibraryIndex.Empty), titles, probe);
    }

    /// <summary>ランチャー（10:00:00 開始）と本体（10:00:20 開始）の，同じ 1 本のゲーム．</summary>
    private static readonly ProcessInfo[] TwoProcessGame =
        [new(1, @"E:\Games\Foo\launcher.exe", T("10:00:00")), new(2, @"E:\Games\Foo\bin\foo.exe", T("10:00:20"))];

    // 全部のプロセスの全スレッドが止まっているゲームは，動いているほうに入れず，止まっているほうに入れる
    [Fact]
    public void AllProcessesSuspended_GameIsInSuspended_NotActive()
    {
        var probe = new FakeSuspensionProbe { Stopped = { 1, 2 } };
        var result = Resolver(out _, probe).ResolveWithSuspension(TwoProcessGame);

        Assert.Empty(result.Active);
        var game = Assert.Single(result.Suspended);
        Assert.Equal(new GameKey(GameKind.Folder, "Foo"), game.Key);
        Assert.Equal(T("10:00:00"), game.ProcessStartUtc);
    }

    // 1 つでも動いていれば，動いているゲーム．中身はこれまでと同じ（開始は，止まっているプロセスも含めて最も早いもの）
    [Fact]
    public void OneOfTwoSuspended_GameIsActive()
    {
        var probe = new FakeSuspensionProbe { Stopped = { 1 } };
        var result = Resolver(out _, probe).ResolveWithSuspension(TwoProcessGame);

        Assert.Empty(result.Suspended);
        var game = Assert.Single(result.Active);
        Assert.Equal(T("10:00:00"), game.ProcessStartUtc);
    }

    // 調べ役がなければ，全部が動いているゲーム（これまでと同じ結果）
    [Fact]
    public void NoProbe_ResolveWithSuspension_HasNoSuspended()
    {
        var r = Resolver(out var titles);
        titles.Set(5, DolphinGameTitle);
        ProcessInfo[] snapshot = [.. TwoProcessGame, new(5, @"E:\Games\Dolphin\Dolphin.exe", T("09:00:00"))];

        var result = r.ResolveWithSuspension(snapshot);

        Assert.Empty(result.Suspended);
        Assert.Equal(r.Resolve(snapshot), result.Active);
    }

    // Resolve は，止まっているゲームも含めた，これまでの結果を返す．調べ役は呼ばない
    [Fact]
    public void Resolve_IsUnchanged()
    {
        var probe = new FakeSuspensionProbe { Stopped = { 1, 2 } };
        var games = Resolver(out _, probe).Resolve(TwoProcessGame);

        Assert.Equal(Resolver(out _).Resolve(TwoProcessGame), games);
        Assert.Single(games);
        Assert.Empty(probe.Calls);
    }

    // ゲームのプロセスがない周期は，調べ役を呼ばない（ゲームを読み込んでいないエミュレータもゲームではない）
    [Fact]
    public void NoGameProcesses_ProbeIsNotCalled()
    {
        var probe = new FakeSuspensionProbe();
        var r = Resolver(out var titles, probe);
        titles.Set(6, "PCSX2 v2.7.361");

        var result = r.ResolveWithSuspension(
            [new(9, @"C:\Windows\explorer.exe", T("08:00:00")), new(6, @"E:\Games\PCSX2\pcsx2-qt.exe", T("09:00:00"))]);

        Assert.Empty(result.Active);
        Assert.Empty(result.Suspended);
        Assert.Empty(probe.Calls);
    }

    // 調べ役に渡すのは，ゲームと分類されたプロセスの pid だけ
    [Fact]
    public void ResolveWithSuspension_MixedProcesses_ProbesOnlyGameProcesses()
    {
        var probe = new FakeSuspensionProbe();
        var r = Resolver(out var titles, probe);
        titles.Set(5, DolphinGameTitle);
        titles.Set(6, "PCSX2 v2.7.361");

        r.ResolveWithSuspension(
        [
            .. TwoProcessGame,
            new(9, @"C:\Windows\explorer.exe", T("08:00:00")),
            new(5, @"E:\Games\Dolphin\Dolphin.exe", T("09:00:00")),
            new(6, @"E:\Games\PCSX2\pcsx2-qt.exe", T("09:00:00")),
        ]);

        Assert.Equal([1, 2, 5], Assert.Single(probe.Calls));
    }

    // ゲームを読み込んだエミュレータが止まっていれば，その読み込んだゲームが止まっている
    [Fact]
    public void SuspendedEmulator_WithLoadedTitle_IsInSuspended()
    {
        var probe = new FakeSuspensionProbe { Stopped = { 5 } };
        var r = Resolver(out var titles, probe);
        titles.Set(5, DolphinGameTitle);

        var result = r.ResolveWithSuspension([new(5, @"E:\Games\Dolphin\Dolphin.exe", T("09:00:00"))]);

        Assert.Empty(result.Active);
        Assert.Equal(new GameKey(GameKind.Emulator, "Wii・GC|RMCJ01"), Assert.Single(result.Suspended).Key);
    }

    // 調べ役が失敗したときは，止まっているものはないとする（記録を止めないため）
    [Fact]
    public void ResolveWithSuspension_ProbeThrows_TreatsNothingAsSuspended()
    {
        var probe = new FakeSuspensionProbe { Stopped = { 1, 2 }, Error = new InvalidOperationException("調べられない") };
        var r = Resolver(out _, probe);

        var result = r.ResolveWithSuspension(TwoProcessGame);

        Assert.Empty(result.Suspended);
        Assert.Equal(r.Resolve(TwoProcessGame), result.Active);
    }

    [Fact]
    public void FolderGame_WithLauncherAndMainExe_IsOneGameWithEarliestStart()
    {
        var r = Resolver(out _);
        var a = Assert.Single(r.Resolve([new(1, @"E:\Games\Foo\launcher.exe", T("10:00:00")), new(2, @"E:\Games\Foo\bin\foo.exe", T("10:00:20"))]));
        Assert.Equal(new GameKey(GameKind.Folder, "Foo"), a.Key);
        Assert.Equal("Foo", a.DisplayName);
        Assert.Null(a.Platform);
        Assert.Equal(T("10:00:00"), a.ProcessStartUtc);
        Assert.True(a.StartsWithProcess);
    }

    // 同じフォルダを大文字小文字違いで指す 2 つのプロセスは，同じゲーム
    [Fact]
    public void FolderGame_PathsDifferingOnlyByCase_AreOneGame()
    {
        var r = Resolver(out _);
        var a = Assert.Single(r.Resolve([new(1, @"E:\Games\Foo\a.exe", T("10:00:20")), new(2, @"e:\games\FOO\b.exe", T("10:00:00"))]));
        Assert.Equal(T("10:00:00"), a.ProcessStartUtc);
    }

    [Fact]
    public void Emulator_WithMatchingTitle_UsesPlatformAndId()
    {
        var r = Resolver(out var titles);
        titles.Set(5, "Dolphin 2503", DolphinGameTitle);
        var a = Assert.Single(r.Resolve([new(5, @"E:\Games\Dolphin\Dolphin.exe", T("09:00:00"))]));
        Assert.Equal(new GameKey(GameKind.Emulator, "Wii・GC|RMCJ01"), a.Key);
        Assert.Equal("マリオカートWii", a.DisplayName);
        Assert.Equal("Wii・GC", a.Platform);
        Assert.False(a.StartsWithProcess);
    }

    [Fact]
    public void Emulator_WithoutId_UsesTitleInKey()
    {
        var r = Resolver(out var titles);
        titles.Set(6, "ラチェット&クランク");
        Assert.Equal("PS2|ラチェット&クランク", Assert.Single(r.Resolve([new(6, @"E:\Games\PCSX2\pcsx2-qt.exe", T("09:00:00"))])).Key.Value);
    }

    [Fact]
    public void Emulator_NoGameLoaded_ReturnsNothing()
    {
        var r = Resolver(out var titles);
        titles.Set(6, "PCSX2 v2.7.361");
        Assert.Empty(r.Resolve([new(6, @"E:\Games\PCSX2\pcsx2-qt.exe", T("09:00:00"))]));
    }

    [Fact]
    public void Emulator_NoWindowsYet_ReturnsNothing()
    {
        var r = Resolver(out _);
        Assert.Empty(r.Resolve([new(6, @"E:\Games\PCSX2\pcsx2-qt.exe", T("09:00:00"))]));
    }

    [Fact]
    public void Emulator_TitlesUnreadable_RecordsUnderEmulatorName()
    {
        var r = Resolver(out var titles);
        titles.Unreadable.Add(6);
        var a = Assert.Single(r.Resolve([new(6, @"E:\Games\PCSX2\pcsx2-qt.exe", T("09:00:00"))]));
        Assert.Equal("PS2|?pcsx2-qt", a.Key.Value);
        Assert.Equal("PCSX2（Qt 版）", a.DisplayName);
        Assert.Equal("PS2", a.Platform);
        Assert.False(a.StartsWithProcess);
    }

    [Fact]
    public void SteamApp_InDefaultIgnoreList_IsSkipped()
    {
        using var s = SteamFixture.Create();
        s.AddApp(s.Library2, "228980", "Steamworks Common Redistributables", "Steamworks Shared");
        var r = new ActiveGameResolver(new ProcessClassifier(RecorderSettings.Default, SteamLibraryIndex.Load(s.SteamPath)), new FakeTitles());
        Assert.Empty(r.Resolve([new(3, Path.Combine(s.Library2, @"steamapps\common\Steamworks Shared\_CommonRedist\vcredist.exe"), T("09:00:00"))]));
    }

    [Fact]
    public void SteamGame_UsesAppIdAndManifestName()
    {
        using var s = SteamFixture.Create();
        var r = new ActiveGameResolver(new ProcessClassifier(RecorderSettings.Default, SteamLibraryIndex.Load(s.SteamPath)), new FakeTitles());
        var a = Assert.Single(r.Resolve([new(4, Path.Combine(s.Library2, @"steamapps\common\Factorio\bin\factorio.exe"), T("09:00:00"))]));
        Assert.Equal(new GameKey(GameKind.Steam, "427520"), a.Key);
        Assert.Equal("Factorio", a.DisplayName);
        Assert.True(a.StartsWithProcess);
    }

    [Fact]
    public void IgnoredProcesses_ReturnNothing()
    {
        Assert.Empty(Resolver(out _).Resolve([new(9, @"C:\Windows\explorer.exe", T("08:00:00"))]));
    }

    [Fact]
    public void DifferentGames_AreAllReturned()
    {
        var r = Resolver(out var titles);
        titles.Set(5, DolphinGameTitle);
        var result = r.Resolve([new(1, @"E:\Games\Foo\foo.exe", T("10:00:00")), new(5, @"E:\Games\Dolphin\Dolphin.exe", T("09:00:00"))]);
        Assert.Equal(2, result.Count);
    }

    private static EmulatorKind Preset(string id) => EmulatorPresets.All.Single(kind => kind.Id == id);

    // 読み込んでいるゲームの鍵は，記録係が作るものと同じ（ID があれば ID，なければタイトル）
    [Fact]
    public void LoadedEmulatorGameKey_LoadedTitle_ReturnsKey()
    {
        Assert.Equal(
            new GameKey(GameKind.Emulator, "Wii・GC|RMCJ01"),
            ActiveGameResolver.LoadedEmulatorGameKey(Preset("dolphin"), ["Dolphin 2503", DolphinGameTitle]));
        Assert.Equal(
            new GameKey(GameKind.Emulator, "PS2|ラチェット&クランク"),
            ActiveGameResolver.LoadedEmulatorGameKey(Preset("pcsx2-qt"), ["ラチェット&クランク"]));
    }

    // 読み込んでいないときは，鍵がない
    [Fact]
    public void LoadedEmulatorGameKey_NothingLoaded_ReturnsNull()
    {
        Assert.Null(ActiveGameResolver.LoadedEmulatorGameKey(Preset("pcsx2-qt"), ["PCSX2 v2.7.361"]));
        Assert.Null(ActiveGameResolver.LoadedEmulatorGameKey(Preset("pcsx2-qt"), []));
    }
}
