namespace YuukaDev.PlayLedger.Core.Tests;

public class FileLogTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"), "logs");

    [Fact]
    public void Write_AppendsLinesToFileNamedByDate()
    {
        var dir = TempDir();
        var time = new FakeTimeProvider(T("10:00:00"));
        var log = new FileLog(dir, time);
        log.Write("opened Foo");
        time.Advance(TimeSpan.FromSeconds(5));
        log.Write("closed Foo");
        var lines = File.ReadAllLines(Path.Combine(dir, "recorder-20261222.log"));
        Assert.Equal(["2026-12-22T10:00:00Z opened Foo", "2026-12-22T10:00:05Z closed Foo"], lines);
    }

    [Fact]
    public void Write_NextDay_UsesNewFile()
    {
        var dir = TempDir();
        var time = new FakeTimeProvider(T("23:59:59"));
        var log = new FileLog(dir, time);
        log.Write("a");
        time.Advance(TimeSpan.FromSeconds(2));
        log.Write("b");
        Assert.True(File.Exists(Path.Combine(dir, "recorder-20261222.log")));
        Assert.True(File.Exists(Path.Combine(dir, "recorder-20261223.log")));
    }

    // 改行を含む文言（例外の内容など）で，行の形を崩さない
    [Fact]
    public void Write_MessageWithNewlines_StaysOnOneLine()
    {
        var dir = TempDir();
        var log = new FileLog(dir, new FakeTimeProvider(T("10:00:00")));
        log.Write("error A\r\nB\nC");
        Assert.Single(File.ReadAllLines(Path.Combine(dir, "recorder-20261222.log")));
    }

    // ログを書けなくても，記録係は止めない
    [Fact]
    public void Write_UnwritableDirectory_DoesNotThrow()
    {
        // ファイルを「フォルダ」として使う場所には，どの環境でも書けない（実在しないドライブ名に頼らない）．
        var parent = TempDir();
        Directory.CreateDirectory(parent);
        var blocker = Path.Combine(parent, "blocker");
        File.WriteAllText(blocker, "x");

        new FileLog(Path.Combine(blocker, "logs"), new FakeTimeProvider(T("10:00:00"))).Write("x");

        Assert.Equal("x", File.ReadAllText(blocker));
    }

    // 画面のログは，記録係のログと別のファイルに書く
    [Fact]
    public void Write_WithAName_UsesThatNameInTheFileName()
    {
        using var folder = new TempFolder();
        var directory = Path.Combine(folder.Path, "logs");
        var time = new FakeTimeProvider(T("10:00:00"));

        new FileLog(directory, time, "viewer").Write("hello");

        Assert.Equal(["viewer-20261222.log"], Directory.EnumerateFiles(directory).Select(Path.GetFileName));
    }

    [Fact]
    public void DeleteOld_RemovesOnlyOldRecorderLogs()
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        var time = new FakeTimeProvider(T("10:00:00"));
        string Make(string name, int ageDays)
        {
            var path = Path.Combine(dir, name);
            File.WriteAllText(path, "x");
            File.SetLastWriteTimeUtc(path, time.GetUtcNow().UtcDateTime.AddDays(-ageDays));
            return path;
        }

        var oldLog = Make("recorder-20261101.log", 51);
        var recentLog = Make("recorder-20261201.log", 21);
        var otherOldFile = Make("notes.txt", 400);
        var otherOldLog = Make("viewer-20250101.log", 400);

        new FileLog(dir, time).DeleteOld();

        Assert.False(File.Exists(oldLog));
        Assert.True(File.Exists(recentLog));
        Assert.True(File.Exists(otherOldFile));
        Assert.True(File.Exists(otherOldLog));
    }

    // 名前が似ているだけのファイルは消さない
    [Fact]
    public void DeleteOld_KeepsFilesThatOnlyLookSimilar()
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        var time = new FakeTimeProvider(T("10:00:00"));
        var names = new[] { "recorder-20200101.log1", "recorder-20200101.log.bak", "recorder-notes.log", "my-recorder-20200101.log" };
        foreach (var name in names)
        {
            var path = Path.Combine(dir, name);
            File.WriteAllText(path, "x");
            File.SetLastWriteTimeUtc(path, time.GetUtcNow().UtcDateTime.AddDays(-400));
        }

        new FileLog(dir, time).DeleteOld();

        Assert.All(names, name => Assert.True(File.Exists(Path.Combine(dir, name)), name));
    }

    [Fact]
    public void DeleteOld_MissingDirectory_DoesNotThrow()
    {
        new FileLog(TempDir(), new FakeTimeProvider(T("10:00:00"))).DeleteOld();
    }

    // 古いログを消すとき，ほかの名前のログには触らない
    [Fact]
    public void DeleteOld_WithAName_DeletesOnlyItsOwnOldFiles()
    {
        using var folder = new TempFolder();
        var directory = Path.Combine(folder.Path, "logs");
        var time = new FakeTimeProvider(T("10:00:00"));
        Directory.CreateDirectory(directory);
        foreach (var file in new[] { "viewer-20261101.log", "recorder-20261101.log" })
        {
            File.WriteAllText(Path.Combine(directory, file), "x");
            File.SetLastWriteTimeUtc(Path.Combine(directory, file), time.GetUtcNow().UtcDateTime.AddDays(-31));
        }

        new FileLog(directory, time, "viewer").DeleteOld();

        Assert.Equal(["recorder-20261101.log"], Directory.EnumerateFiles(directory).Select(Path.GetFileName));
    }
}
