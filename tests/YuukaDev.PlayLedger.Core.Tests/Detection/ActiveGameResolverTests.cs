namespace YuukaDev.PlayLedger.Core.Tests;

public class ActiveGameResolverTests
{
    private const string DolphinGameTitle = "Dolphin 2503 | JIT64 DC | OpenGL | HLE | マリオカートWii (RMCJ01)";

    private static ActiveGameResolver Resolver(out FakeTitles titles)
    {
        var settings = RecorderSettings.Default with
        {
            WatchFolders = [@"E:\Games"],
            Emulators = [new(@"E:\Games\Dolphin\Dolphin.exe", "dolphin"), new(@"E:\Games\PCSX2\pcsx2-qt.exe", "pcsx2-qt")],
        };
        titles = new FakeTitles();
        return new ActiveGameResolver(new ProcessClassifier(settings, SteamLibraryIndex.Empty), titles);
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
