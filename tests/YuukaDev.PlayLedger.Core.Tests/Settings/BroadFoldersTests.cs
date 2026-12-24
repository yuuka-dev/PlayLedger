namespace YuukaDev.PlayLedger.Core.Tests;

public sealed class BroadFoldersTests
{
    private static readonly BroadFolderRoots Roots = new(
        Windows: @"C:\Windows", ProgramFiles: @"C:\Program Files", ProgramFilesX86: @"C:\Program Files (x86)", UserProfile: @"C:\Users\someone");

    // 広すぎる場所: ドライブの直下，共有の直下，Windows，Program Files（2 つ），ユーザーのプロファイル
    [Theory]
    [InlineData(@"D:\")]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\server\share\")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"c:\windows\")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Program Files (x86)\")]
    [InlineData(@"C:\Users\someone")]
    public void IsTooBroad_BroadPlace_IsTrue(string folder) => Assert.True(BroadFolders.IsTooBroad(folder, Roots));

    // その下のフォルダは，広すぎる場所に数えない
    [Theory]
    [InlineData(@"D:\Games")]
    [InlineData(@"\\server\share\games")]
    [InlineData(@"C:\Program Files\Steam")]
    [InlineData(@"C:\Users\someone\Games")]
    [InlineData(@"C:\Windows\System32")]
    public void IsTooBroad_FolderBelow_IsFalse(string folder) => Assert.False(BroadFolders.IsTooBroad(folder, Roots));

    // 分からない場所（null）は見ない．ドライブの直下は，それでも広すぎる
    [Fact]
    public void IsTooBroad_UnknownRoots_OnlyChecksTheDriveAndShareRoots()
    {
        var unknown = new BroadFolderRoots(null, null, null, null);

        Assert.False(BroadFolders.IsTooBroad(@"C:\Windows", unknown));
        Assert.True(BroadFolders.IsTooBroad(@"C:\", unknown));
    }

    // 書き方の違い（大文字小文字，区切りの種類，末尾の区切り，前後の空白，. と ..）があっても，同じ場所は同じ判定になる
    [Theory]
    [InlineData("d:/")]
    [InlineData(@"D:\\")]
    [InlineData(@"  D:\  ")]
    [InlineData(@"\\SERVER\Share\\")]
    [InlineData("C:/WINDOWS/")]
    [InlineData(@"C:\Windows\.")]
    [InlineData(@"C:\Program Files\..\Windows")]
    [InlineData(@"c:\USERS\Someone\")]
    public void IsTooBroad_DifferentSpelling_IsStillTrue(string folder) => Assert.True(BroadFolders.IsTooBroad(folder, Roots));

    // 絶対パスでないもの，空は，広すぎるかを答えない（false）．いま作業しているフォルダを基にして，別の場所に読み替えない
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Windows")]
    [InlineData(@"\Windows")]
    [InlineData("C:Windows")]
    [InlineData("D:")]
    public void IsTooBroad_NotAnAbsolutePath_IsFalse(string folder) => Assert.False(BroadFolders.IsTooBroad(folder, Roots));

    // 空や空白だけの項目は，null と同じに，ないものとして扱う（どの場所も，それで広すぎるとは言わない）．ドライブの直下は，それでも広すぎる
    [Fact]
    public void IsTooBroad_BlankRoots_AreIgnored()
    {
        var blank = new BroadFolderRoots("", "   ", " ", "");

        Assert.False(BroadFolders.IsTooBroad(@"C:\Windows", blank));
        Assert.False(BroadFolders.IsTooBroad(@"C:\Users\someone", blank));
        Assert.True(BroadFolders.IsTooBroad(@"C:\", blank));
    }
}
