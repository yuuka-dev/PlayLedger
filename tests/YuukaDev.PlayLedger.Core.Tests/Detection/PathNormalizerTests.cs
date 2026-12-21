namespace YuukaDev.PlayLedger.Core.Tests;

public class PathNormalizerTests
{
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
