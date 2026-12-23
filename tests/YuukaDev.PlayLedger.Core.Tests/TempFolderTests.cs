namespace YuukaDev.PlayLedger.Core.Tests;

public class TempFolderTests
{
    // 中にファイルやフォルダがあっても，Dispose で中身ごと消える
    [Fact]
    public void Dispose_FolderWithContents_RemovesTheWholeFolder()
    {
        string path;
        using (var folder = new TempFolder())
        {
            path = folder.Path;
            Assert.True(Directory.Exists(path));
            File.WriteAllText(folder.File("a.txt"), "x");
            Directory.CreateDirectory(Path.Combine(path, "sub"));
            File.WriteAllText(Path.Combine(path, "sub", "b.txt"), "y");
        }

        Assert.False(Directory.Exists(path));
    }

    // 使っている途中で例外になっても（テストが途中で落ちても），一時フォルダは残らない
    [Fact]
    public void Dispose_BodyThrows_StillRemovesTheFolder()
    {
        string? path = null;
        Action body = () =>
        {
            using var folder = new TempFolder();
            path = folder.Path;
            File.WriteAllText(folder.File("a.txt"), "x");
            throw new InvalidOperationException("テストの途中で落ちた");
        };

        Assert.Throws<InvalidOperationException>(body);

        Assert.NotNull(path);
        Assert.False(Directory.Exists(path));
    }
}
