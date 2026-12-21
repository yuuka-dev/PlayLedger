namespace YuukaDev.PlayLedger.Core.Tests;

public class StopMarkerTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"), "stopped-at.txt");

    [Fact]
    public void WriteThenRead_RoundTrips()
    {
        var p = TempFile();
        Assert.True(StopMarker.TryWrite(p, T("20:00:00")));
        Assert.Equal(T("20:00:00"), StopMarker.Read(p));
    }

    // 印を書けないときは，例外ではなく偽を返す（呼び出し側が「止められなかった」と伝えられるように）
    [Fact]
    public void TryWrite_UnwritablePath_ReturnsFalse()
    {
        // ファイルを「フォルダ」として使う場所には，どの環境でも書けない（実在しないドライブ名に頼らない）．
        var blocker = TempFile();
        Assert.True(StopMarker.TryWrite(blocker, T("19:00:00")));
        Assert.False(StopMarker.TryWrite(Path.Combine(blocker, "sub", "stopped-at.txt"), T("20:00:00")));
    }

    [Fact]
    public void TryWrite_ReadOnlyFile_ReturnsFalse()
    {
        var p = TempFile();
        Assert.True(StopMarker.TryWrite(p, T("19:00:00")));
        File.SetAttributes(p, FileAttributes.ReadOnly);
        try
        {
            Assert.False(StopMarker.TryWrite(p, T("20:00:00")));
        }
        finally
        {
            File.SetAttributes(p, FileAttributes.Normal);
        }
    }

    [Fact]
    public void Read_MissingFile_ReturnsNull() => Assert.Null(StopMarker.Read(@"Z:\no\such\file.txt"));

    [Fact]
    public void Read_Garbage_ReturnsNull()
    {
        var p = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "???");
        Assert.Null(StopMarker.Read(p));
    }

    [Fact]
    public void StoppedAfterLogon_StaysStopped() => Assert.True(StopMarker.ShouldStayStopped(T("20:00:00"), T("08:00:00")));

    [Fact]
    public void StoppedBeforeLogon_IsIgnored() => Assert.False(StopMarker.ShouldStayStopped(T("07:00:00"), T("08:00:00")));

    [Fact]
    public void NoMarker_DoesNotStop() => Assert.False(StopMarker.ShouldStayStopped(null, T("08:00:00")));

    // ログオン時刻がわからないときは，印を無効として扱う（記録が黙って止まったままになるほうが困る）
    [Fact]
    public void UnknownLogonTime_DoesNotStayStopped() => Assert.False(StopMarker.ShouldStayStopped(T("20:00:00"), null));

    [Fact]
    public void TryClear_RemovesFile_AndIsSafeWhenMissing()
    {
        var p = TempFile();
        StopMarker.TryWrite(p, T("20:00:00"));
        Assert.True(StopMarker.TryClear(p));
        Assert.True(StopMarker.TryClear(p));
        Assert.False(File.Exists(p));
    }

    [Fact]
    public void TryClear_MissingDirectory_ReturnsTrue() => Assert.True(StopMarker.TryClear(@"Z:\no\such\dir\stopped-at.txt"));

    // 消せないときも例外を出さない（手動の起動を止めない）
    [Fact]
    public void TryClear_ReadOnlyFile_ReturnsFalseWithoutThrowing()
    {
        var p = TempFile();
        StopMarker.TryWrite(p, T("20:00:00"));
        File.SetAttributes(p, FileAttributes.ReadOnly);
        try
        {
            Assert.False(StopMarker.TryClear(p));
        }
        finally
        {
            File.SetAttributes(p, FileAttributes.Normal);
        }
    }
}
