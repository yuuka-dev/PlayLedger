using System.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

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

    // 読み方を切り出したあとも，exe の場所と，.NET が読むのと同じ開始時刻が取れる
    [Fact]
    public void Win32ProcessSource_StillListsThisProcess()
    {
        var me = new Win32ProcessSource().Snapshot().Single(p => p.Pid == Environment.ProcessId);
        using var current = Process.GetCurrentProcess();

        Assert.Equal(Environment.ProcessPath, me.ExePath, ignoreCase: true);
        Assert.Equal(current.StartTime.ToUniversalTime(), me.StartUtc.UtcDateTime);
    }

    // 周期ごとの一覧は，Win32ProcessSource と同じ値を返し，読み直しの番でなければ，読んだプロセスを開き直さない
    [Fact]
    public void IncrementalProcessSource_ListsThisProcess_AndReadsItOnlyOnce()
    {
        // 時間を止めて，読み直しの番（5 秒ごと）に当たらないようにする．
        var source = new IncrementalProcessSource(new FakeTimeProvider());

        var first = source.Snapshot().Single(p => p.Pid == Environment.ProcessId);
        var second = source.Snapshot().Single(p => p.Pid == Environment.ProcessId);

        Assert.Equal(new Win32ProcessSource().Snapshot().Single(p => p.Pid == Environment.ProcessId), first);
        Assert.Same(first, second);
    }

    // 調べる PID がなければ，空
    [Fact]
    public void ThreadStateProbe_NoPids_ReturnsEmpty() => Assert.Empty(new ThreadStateProbe().FullySuspended([]));

    // 動いているプロセスは，止まっていると言わない
    [Fact]
    public void ThreadStateProbe_OwnProcess_IsNotSuspended() =>
        Assert.Empty(new ThreadStateProbe().FullySuspended([Environment.ProcessId]));

    // 値は環境によるので，例外が出ないことだけを見る
    [Fact]
    public void FullscreenProbe_DoesNotThrow() => _ = new FullscreenProbe().IsExclusiveFullscreen();

    // 排他の全画面は，成功して，値が 3 のときだけ．失敗（負の HRESULT）なら，値が 3 でも，全画面とは言わない
    [Theory]
    [InlineData(0, 3, true)]
    [InlineData(0, 2, false)]
    [InlineData(0, 4, false)]
    [InlineData(0, 5, false)]
    [InlineData(unchecked((int)0x80004005), 3, false)]
    public void FullscreenProbe_IsExclusiveOnlyForRunningD3dFullScreen(int result, int state, bool expected) =>
        Assert.Equal(expected, new FullscreenProbe(() => (result, state), log: null).IsExclusiveFullscreen());

    // 返ってきた値は，変わったときだけ，ログに書く（毎周期は書かない）
    [Fact]
    public void FullscreenProbe_LogsOnlyWhenTheAnswerChanges()
    {
        var answers = new Queue<(int Result, int State)>([(0, 5), (0, 5), (0, 3), (0, 3), (0, 5)]);
        var lines = new List<string>();
        var probe = new FullscreenProbe(answers.Dequeue, lines.Add);

        for (var i = 0; i < 5; i++)
        {
            probe.IsExclusiveFullscreen();
        }

        Assert.Equal(
            [
                "fullscreen probe: hresult=0x00000000 state=5",
                "fullscreen probe: hresult=0x00000000 state=3",
                "fullscreen probe: hresult=0x00000000 state=5",
            ],
            lines);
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

    // 「記録を止めて終了」の印は，ログオン時刻が同じかどうかで判定する．
    // 同じログオンの間は，何度読んでも同じ値でなければならない（読むたびに計算し直す値だと，止めても 1 分で戻ってしまう）．
    [Fact]
    public void LogonTime_IsTheSameEveryTimeItIsRead()
    {
        var first = LogonSession.TryGetLogonTimeUtc();
        Thread.Sleep(20);
        Assert.Equal(first, LogonSession.TryGetLogonTimeUtc());
    }

    [Fact]
    public void SteamPath_IsNullOrAnExistingStylePath()
    {
        // Steam が入っていない PC（CI を含む）では null．入っていれば空でないパス．
        var path = SteamPathLocator.TryGetSteamPath();
        Assert.True(path is null || path.Trim().Length > 0);
    }
}
