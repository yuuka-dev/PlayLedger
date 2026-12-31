using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

public class LockRequestFileTests
{
    private static readonly DateTimeOffset Created = new(2026, 12, 23, 11, 0, 0, TimeSpan.Zero);

    private static LockRequest Release => new("request-1", LockRequestKind.Release, Created);

    // 書いた依頼は，そのまま読める
    [Fact]
    public void Request_Write_ThenRead_RoundTrips()
    {
        using var folder = new TempFolder();
        var file = new LockRequestFile(folder.File("lock-request.json"));

        Assert.True(file.TryWrite(Release));

        Assert.Equal(Release, file.TryRead());
    }

    // 宣言は，出発の時刻も読み書きする（UTC にして書く）
    [Fact]
    public void RoundTrip_Declare_KeepsDepartureUtc()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-declare.json");
        var file = new LockRequestFile(path);
        var departure = Created.AddHours(3);

        Assert.True(file.TryWrite(new LockRequest(
            "declare-1", LockRequestKind.Declare, Created, departure.ToOffset(TimeSpan.FromHours(9)))));

        Assert.Equal(new LockRequest("declare-1", LockRequestKind.Declare, Created, departure), file.TryRead());
        Assert.Contains("\"DepartureUtc\":\"2026-12-23T14:00:00+00:00\"", File.ReadAllText(path), StringComparison.Ordinal);
    }

    // 出発の時刻のない，前の形の依頼も読める
    [Fact]
    public void Read_OldShapeWithoutDepartureUtc_IsRead()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-request.json");
        File.WriteAllText(path, """{"Id":"request-1","Kind":"Release","CreatedUtc":"2026-12-23T11:00:00+00:00"}""");

        Assert.Equal(Release, new LockRequestFile(path).TryRead());
    }

    // まだないフォルダは作り，一時ファイルは残さない．前の依頼は置き換える
    [Fact]
    public void Request_TryWrite_ReplacesTheOldRequest_AndLeavesNoTempFile()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "new", "lock-request.json");
        var file = new LockRequestFile(path);
        var quit = new LockRequest("request-2", LockRequestKind.Quit, Created);

        Assert.True(file.TryWrite(Release));
        Assert.True(file.TryWrite(quit));

        Assert.Equal(quit, file.TryRead());
        Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    // 時刻は，UTC にして書く
    [Fact]
    public void Request_TryWrite_StoresUtcTime()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-request.json");
        var file = new LockRequestFile(path);

        Assert.True(file.TryWrite(Release with { CreatedUtc = Created.ToOffset(TimeSpan.FromHours(9)) }));

        Assert.Contains("\"CreatedUtc\":\"2026-12-23T11:00:00+00:00\"", File.ReadAllText(path), StringComparison.Ordinal);
    }

    // ファイルがなければ null
    [Fact]
    public void Request_TryRead_NoFile_IsNull()
    {
        using var folder = new TempFolder();

        Assert.Null(new LockRequestFile(folder.File("lock-request.json")).TryRead());
        Assert.Null(new LockRequestFile(Path.Combine(folder.Path, "none", "lock-request.json")).TryRead());
    }

    // 読めないものは，消して null
    [Fact]
    public void Request_TryRead_Garbage_IsNull_AndDeletesTheFile()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-request.json");
        File.WriteAllText(path, "x");

        Assert.Null(new LockRequestFile(path).TryRead());

        Assert.False(File.Exists(path));
    }

    // 形が違うものも，消して null
    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"Id":"","Kind":"Release","CreatedUtc":"2026-12-23T11:00:00+00:00"}""")]
    [InlineData("""{"Id":null,"Kind":"Release","CreatedUtc":"2026-12-23T11:00:00+00:00"}""")]
    [InlineData("""{"Id":"a","Kind":"Stop","CreatedUtc":"2026-12-23T11:00:00+00:00"}""")]
    [InlineData("""{"Id":"a","Kind":0,"CreatedUtc":"2026-12-23T11:00:00+00:00"}""")]
    [InlineData("""{"Id":"a","Kind":"Release"}""")]
    [InlineData("""{"Id":"a","Kind":"Release","CreatedUtc":"2026-12-23T11:00:00+00:00","Extra":1}""")]
    public void Request_TryRead_WrongShape_IsNull_AndDeletesTheFile(string text)
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-request.json");
        File.WriteAllText(path, text);

        Assert.Null(new LockRequestFile(path).TryRead());

        Assert.False(File.Exists(path));
    }

    // ほかが開いたままの依頼も読める
    [Fact]
    public void Request_TryRead_WhileAnotherProcessHoldsTheFile_IsRead()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-request.json");
        var file = new LockRequestFile(path);
        Assert.True(file.TryWrite(Release));

        using var holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);

        Assert.Equal(Release, file.TryRead());
    }

    // いま開けないだけの依頼は，消さない（次の周期で読める）
    [Fact]
    public void Request_TryRead_FileLocked_IsNull_AndKeepsTheFile()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-request.json");
        var file = new LockRequestFile(path);
        Assert.True(file.TryWrite(Release));

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Null(file.TryRead());
        }

        Assert.Equal(Release, file.TryRead());
    }

    // 置き換えられないときは false で，前の依頼のまま
    [Fact]
    public void Request_TryWrite_TargetLocked_ReturnsFalse()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-request.json");
        var file = new LockRequestFile(path);
        Assert.True(file.TryWrite(Release));

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(file.TryWrite(new LockRequest("request-2", LockRequestKind.Quit, Created)));
        }

        Assert.Equal(Release, file.TryRead());
        Assert.Equal([path], Directory.GetFiles(folder.Path));
    }

    // 置けなかった理由は LastError で分かる．成功すると消える
    [Fact]
    public void Request_TryWrite_Failure_SetsLastError_AndSuccessClearsIt()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-request.json");
        Directory.CreateDirectory(path);
        var file = new LockRequestFile(path);
        Assert.Null(file.LastError);

        Assert.False(file.TryWrite(Release));
        Assert.Matches("^(UnauthorizedAccessException|IOException): .", file.LastError);

        Directory.Delete(path);
        Assert.True(file.TryWrite(Release));
        Assert.Null(file.LastError);
    }

    // 読み手と重なって置き換えが拒まれても，読み手が離せば，置き換え直して置ける（やり直しは合計 1 秒ほど．読み手は 0.1 秒で離す）
    [Fact]
    public void Request_TryWrite_WhileAReaderHoldsTheFile_SucceedsOnceTheReaderLetsGo()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-request.json");
        var file = new LockRequestFile(path, writeAttempts: 100, writeRetryDelay: TimeSpan.FromMilliseconds(10));
        Assert.True(file.TryWrite(Release));
        var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var release = new Thread(() =>
        {
            Thread.Sleep(100);
            reader.Dispose();
        });
        release.Start();
        var quit = new LockRequest("request-2", LockRequestKind.Quit, Created);

        var written = file.TryWrite(quit);

        release.Join();
        Assert.True(written);
        Assert.Equal(quit, file.TryRead());
    }

    // 消せたら true．もともとないときも true
    [Fact]
    public void Request_TryDelete_RemovesTheFile()
    {
        using var folder = new TempFolder();
        var path = folder.File("lock-request.json");
        var file = new LockRequestFile(path);
        Assert.True(file.TryWrite(Release));

        Assert.True(file.TryDelete());
        Assert.False(File.Exists(path));
        Assert.True(file.TryDelete());
        Assert.True(new LockRequestFile(Path.Combine(folder.Path, "none", "lock-request.json")).TryDelete());
    }
}
