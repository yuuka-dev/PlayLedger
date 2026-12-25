namespace YuukaDev.PlayLedger.Core.Tests;

public class PathNormalizerTests
{
    // 作業フォルダのあるドライブの直下（C:\ の形）．作業フォルダは読むだけで，変えない．
    private static string CurrentDriveRoot => Path.GetPathRoot(Environment.CurrentDirectory)!;

    [Theory]
    [InlineData(@"E:\Games\", @"E:\Games")]
    [InlineData("E:/Games/Foo", @"E:\Games\Foo")]
    [InlineData(@"E:\Games\Foo\..\Bar", @"E:\Games\Bar")]
    [InlineData(@"E:\", "E:")]
    public void Normalize_UnifiesSeparatorsAndTrailingSlash(string input, string expected) =>
        Assert.Equal(expected, PathNormalizer.Normalize(input));

    [Theory]
    [InlineData(@"E:\Games\Foo\foo.exe", @"E:\Games", true)]
    [InlineData(@"e:\games\foo\foo.exe", @"E:\Games\", true)]
    [InlineData(@"E:\GamesBackup\foo.exe", @"E:\Games", false)]
    [InlineData(@"E:\Games", @"E:\Games", false)]
    [InlineData(@"E:\Foo\foo.exe", @"E:\", true)]
    [InlineData(@"D:\Foo\foo.exe", @"E:\", false)]
    public void IsUnder_MatchesWholeFolderNamesOnly(string path, string folder, bool expected) =>
        Assert.Equal(expected, PathNormalizer.IsUnder(path, folder));

    // 区切りのない「X:」は，ドライブの直下を指す（そのドライブの作業フォルダにしない）
    [Fact]
    public void Normalize_BareDriveOfWorkingDirectory_StaysTheDrive()
    {
        var drive = CurrentDriveRoot.TrimEnd('\\');
        Assert.Equal(drive, PathNormalizer.Normalize(drive));
    }

    // そろえた形を，もう一度そろえても，同じ場所のまま
    [Fact]
    public void Normalize_AppliedTwiceToDriveRoot_GivesTheSameResult()
    {
        var once = PathNormalizer.Normalize(CurrentDriveRoot);
        Assert.Equal(once, PathNormalizer.Normalize(once));
    }

    // 区切りなしのドライブをフォルダとして渡しても，そのドライブ全体が下になる
    [Fact]
    public void IsUnder_BareDriveOfWorkingDirectory_ContainsFilesUnderTheDriveRoot()
    {
        var exe = Path.Combine(CurrentDriveRoot, "PlayLedgerTestGames", "SomeGame", "game.exe");
        Assert.True(PathNormalizer.IsUnder(exe, CurrentDriveRoot.TrimEnd('\\')));
    }

    // 「同じ場所か」は，書き方の違いを除いて比べる．名前が前方一致するだけの別フォルダは，別の場所
    [Theory]
    [InlineData(@"D:\Games", @"d:\games", true)]
    [InlineData(@"D:\Games", @"D:\Games\", true)]
    [InlineData(@"D:\Games\Foo", "D:/Games/Foo", true)]
    [InlineData(@"D:\Games", @"E:\Games", false)]
    [InlineData(@"D:\Games", @"D:\GamesBackup", false)]
    public void IsSamePlace_ComparesNormalizedPlaces(string a, string b, bool expected) =>
        Assert.Equal(expected, PathNormalizer.IsSamePlace(a, b));

    // 空やおかしな設定値で，例外を出したり何でも一致したりしない
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("E:\\Ga\0mes")]
    public void IsUnder_InvalidFolder_ReturnsFalseWithoutThrowing(string folder)
    {
        Assert.False(PathNormalizer.IsUnder(@"E:\Games\Foo\foo.exe", folder));
        Assert.False(PathNormalizer.IsUnder(@"\\server\share\foo.exe", folder));
    }
}
