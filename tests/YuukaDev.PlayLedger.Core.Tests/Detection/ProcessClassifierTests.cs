namespace YuukaDev.PlayLedger.Core.Tests;

public class ProcessClassifierTests
{
    private static RecorderSettings S => RecorderSettings.Default with
    {
        WatchFolders = [@"E:\Games"],
        ExcludedFolders = [@"E:\Games\_notGame"],
        Emulators = [new(@"E:\Games\PCSX2\pcsx2-qt.exe", "pcsx2-qt"), new(@"E:\Games\X\tool.exe", "no-such-kind")],
    };

    private static ProcessClassifier C(RecorderSettings? s = null) => new(s ?? S, SteamLibraryIndex.Empty);

    [Fact]
    public void GameInSubfolder_UsesTopFolderName()
    {
        Assert.Equal(new Classification.Folder("Foo"), C().Classify(@"E:\Games\Foo\bin\x64\foo.exe"));
    }

    [Fact]
    public void ExeDirectlyUnderWatchFolder_UsesFileNameWithoutExtension()
    {
        Assert.Equal(new Classification.Folder("solo"), C().Classify(@"E:\Games\solo.exe"));
    }

    [Fact]
    public void RegisteredEmulator_WinsOverWatchFolder()
    {
        var r = Assert.IsType<Classification.Emulator>(C().Classify(@"E:\Games\PCSX2\pcsx2-qt.exe"));
        Assert.Equal("pcsx2-qt", r.Kind.Id);
    }

    [Fact]
    public void RegisteredEmulator_PathIsComparedCaseInsensitively()
    {
        Assert.IsType<Classification.Emulator>(C().Classify("e:/games/pcsx2/PCSX2-QT.EXE"));
    }

    [Fact]
    public void RegisteredEmulator_WithUnknownKind_IsIgnored()
    {
        Assert.IsType<Classification.Ignored>(C().Classify(@"E:\Games\X\tool.exe"));
    }

    // 除外パターンに合う名前でも，ユーザーが登録したエミュレータなら記録する
    [Fact]
    public void RegisteredEmulator_WinsOverExcludedPatternAndFolder()
    {
        var s = S with { Emulators = [new(@"E:\Games\_notGame\MyUpdater.exe", "vbam")] };
        Assert.IsType<Classification.Emulator>(C(s).Classify(@"E:\Games\_notGame\MyUpdater.exe"));
    }

    [Fact]
    public void OtherExeInEmulatorFolder_IsExcludedByPattern()
    {
        Assert.IsType<Classification.Ignored>(C().Classify(@"E:\Games\PCSX2\updater.exe"));
    }

    [Fact]
    public void ExcludedFolder_IsIgnored()
    {
        Assert.IsType<Classification.Ignored>(C().Classify(@"E:\Games\_notGame\App\app.exe"));
    }

    // Review Focus 3
    [Fact]
    public void FolderWhoseNameOnlyStartsWithExcludedName_IsNotExcluded()
    {
        Assert.Equal(new Classification.Folder("_notGameX"), C().Classify(@"E:\Games\_notGameX\a.exe"));
    }

    // Review Focus 3
    [Fact]
    public void FolderWhoseNameOnlyStartsWithWatchFolder_IsIgnored()
    {
        Assert.IsType<Classification.Ignored>(C().Classify(@"E:\GamesBackup\Foo\foo.exe"));
    }

    // Review Focus 3
    [Theory]
    [InlineData(@"e:\games\foo\FOO.EXE")]
    [InlineData("E:/Games/Foo/foo.exe")]
    [InlineData(@"E:\Games\Foo\..\Foo\foo.exe")]
    public void PathVariants_ClassifyTheSame(string path)
        => Assert.Equal("Foo", Assert.IsType<Classification.Folder>(C().Classify(path)).GameName, ignoreCase: true);

    // Review Focus 3
    [Fact]
    public void WatchFolderWithTrailingSeparator_Works()
    {
        Assert.Equal(new Classification.Folder("Foo"), C(S with { WatchFolders = [@"E:\Games\"] }).Classify(@"E:\Games\Foo\foo.exe"));
    }

    // Review Focus 3
    [Fact]
    public void WatchFolderIsDriveRoot_Works()
    {
        Assert.Equal(new Classification.Folder("Foo"), C(S with { WatchFolders = [@"E:\"], ExcludedFolders = [] }).Classify(@"E:\Foo\foo.exe"));
    }

    // 作業フォルダのあるドライブの直下を監視しても，作業フォルダの下だけにはならない
    [Fact]
    public void WatchFolderIsRootOfTheWorkingDrive_WatchesTheWholeDrive()
    {
        var root = Path.GetPathRoot(Environment.CurrentDirectory)!;
        var c = C(S with { WatchFolders = [root], ExcludedFolders = [] });
        var exe = Path.Combine(root, "PlayLedgerTestGames", "SomeGame", "game.exe");

        Assert.Equal(new Classification.Folder("PlayLedgerTestGames"), c.Classify(exe));
    }

    // 監視フォルダが入れ子のときは，内側のフォルダを基準にゲーム名を決める
    [Fact]
    public void NestedWatchFolders_UseTheMostSpecific()
    {
        var c = C(S with { WatchFolders = [@"E:\Games", @"E:\Games\Indie"] });
        Assert.Equal(new Classification.Folder("Bar"), c.Classify(@"E:\Games\Indie\Bar\bar.exe"));
    }

    [Fact]
    public void ExcludedPattern_MatchesFileNameCaseInsensitively()
    {
        Assert.IsType<Classification.Ignored>(C().Classify(@"E:\Games\Foo\UNINS000.EXE"));
    }

    [Fact]
    public void OutsideEverything_IsIgnored()
    {
        Assert.IsType<Classification.Ignored>(C().Classify(@"C:\Windows\explorer.exe"));
    }

    // 空の設定値が混ざっていても，何でも拾ったり落ちたりしない
    [Fact]
    public void BlankFolderEntries_AreHarmless()
    {
        var c = C(S with { WatchFolders = ["", @"E:\Games"], ExcludedFolders = ["  "] });
        Assert.Equal(new Classification.Folder("Foo"), c.Classify(@"E:\Games\Foo\foo.exe"));
        Assert.IsType<Classification.Ignored>(c.Classify(@"C:\Windows\explorer.exe"));
    }

    // PlayLedger 自身の exe は，監視フォルダの下にあっても記録しない
    // （常駐するので，記録すると 24 時間遊んだゲームになってしまう）
    [Fact]
    public void OwnExe_UnderWatchFolder_IsIgnored()
    {
        var c = new ProcessClassifier(S, SteamLibraryIndex.Empty, [@"E:\Games\PlayLedger\YuukaDev.PlayLedger.Recorder.exe"]);
        Assert.IsType<Classification.Ignored>(c.Classify("e:/games/playledger/YUUKADEV.PLAYLEDGER.RECORDER.EXE"));
    }

    // 除外するのは exe そのものだけ．同じフォルダにある別の exe まで巻き込まない
    // （記録係をゲームと同じフォルダに置いても，そのゲームの記録を止めないため）
    [Fact]
    public void OwnExe_DoesNotHideOtherExesInTheSameFolder()
    {
        var c = new ProcessClassifier(S, SteamLibraryIndex.Empty, [@"E:\Games\PlayLedger\YuukaDev.PlayLedger.Recorder.exe"]);
        Assert.Equal(new Classification.Folder("PlayLedger"), c.Classify(@"E:\Games\PlayLedger\game.exe"));
    }

    // 監視フォルダの中に Steam のライブラリがある場合
    [Fact]
    public void SteamGame_WinsOverWatchFolder()
    {
        using var s = SteamFixture.Create();
        var c = new ProcessClassifier(RecorderSettings.Default with { WatchFolders = [s.Root] }, SteamLibraryIndex.Load(s.SteamPath));
        var r = Assert.IsType<Classification.Steam>(c.Classify(Path.Combine(s.Library2, @"steamapps\common\Factorio\bin\factorio.exe")));
        Assert.Equal("427520", r.App.AppId);
    }
}
