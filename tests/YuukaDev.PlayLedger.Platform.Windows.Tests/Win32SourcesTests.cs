namespace YuukaDev.PlayLedger.Platform.Windows.Tests;

public class Win32SourcesTests
{
    [Fact]
    public void Snapshot_ContainsCurrentProcess_WithPathAndStartTime()
    {
        var me = new Win32ProcessSource().Snapshot().Single(p => p.Pid == Environment.ProcessId);
        Assert.Equal(Environment.ProcessPath, me.ExePath, ignoreCase: true);
        Assert.InRange(me.StartUtc, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow);
    }

    [Fact]
    public void Snapshot_DoesNotThrowOnProtectedProcesses() => Assert.NotEmpty(new Win32ProcessSource().Snapshot());

    [Fact]
    public void Snapshot_HasNoEmptyPaths() => Assert.DoesNotContain(new Win32ProcessSource().Snapshot(), p => string.IsNullOrWhiteSpace(p.ExePath));

    [Fact]
    public void GetTitles_ForCurrentProcess_ReturnsListNotNull() => Assert.NotNull(new Win32WindowTitleSource().GetTitles(Environment.ProcessId));

    [Fact]
    public void GetTitles_ForNonexistentPid_ReturnsEmpty() => Assert.Empty(new Win32WindowTitleSource().GetTitles(int.MaxValue - 7)!);

    [Fact]
    public void LogonTime_IsInThePast()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("CI") == "true", "CI は対話セッションではないため");
        var logon = LogonSession.TryGetLogonTimeUtc();
        Assert.NotNull(logon);
        Assert.InRange(logon.Value, DateTimeOffset.UtcNow.AddDays(-400), DateTimeOffset.UtcNow);
    }

    // 取得できない環境でも例外は出さない（わからないときは null）
    [Fact]
    public void LogonTime_NeverThrows_AndIsNeverInTheFuture()
    {
        var logon = LogonSession.TryGetLogonTimeUtc();
        Assert.True(logon is null || logon <= DateTimeOffset.UtcNow);
    }

    [Fact]
    public void SteamPath_IsNullOrAnExistingStylePath()
    {
        // Steam が入っていない PC（CI を含む）では null．入っていれば空でないパス．
        var path = SteamPathLocator.TryGetSteamPath();
        Assert.True(path is null || path.Trim().Length > 0);
    }
}
