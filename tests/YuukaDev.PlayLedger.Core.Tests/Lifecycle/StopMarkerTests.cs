namespace YuukaDev.PlayLedger.Core.Tests;

public class StopMarkerTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"), "stopped-at.txt");

    [Fact]
    public void WriteThenRead_RoundTrips()
    {
        var p = TempFile();
        StopMarker.Write(p, T("20:00:00"));
        Assert.Equal(T("20:00:00"), StopMarker.Read(p));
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

    [Fact]
    public void Clear_RemovesFile_AndIsSafeWhenMissing()
    {
        var p = TempFile();
        StopMarker.Write(p, T("20:00:00"));
        StopMarker.Clear(p);
        StopMarker.Clear(p);
        Assert.False(File.Exists(p));
    }

    [Fact]
    public void Clear_MissingDirectory_DoesNotThrow() => StopMarker.Clear(@"Z:\no\such\dir\stopped-at.txt");
}
