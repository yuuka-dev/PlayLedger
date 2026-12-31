using System.IO;
using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Platform.Windows;
using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 本物の窓口（<see cref="WindowsLockControl"/>）のテスト．
/// 本物の自動起動のタスク（schtasks），止める役の exe，本物の多重起動の印（<c>LockInstance.MutexName</c>），いつもの依頼のファイルには触らない．
/// 確かめるのは，一時フォルダの exe があるか，テストごとに作った名前の印，ない exe を渡したときの「起こす」「非常口」「登録」
/// （どれも Windows のプログラムを起こす前に断る），一時フォルダの依頼のファイル．登録の確認・解除は呼ばない．
/// </summary>
public sealed class WindowsLockControlTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    private static string UniqueMutexName() => $@"Local\PlayLedgerTests.{Guid.NewGuid():N}";

    /// <summary>窓口と，ログに書かれた行と，依頼のファイル．印の名前とタスクの名前は，必ず，ほかと重ならないものにする．</summary>
    private static (WindowsLockControl Control, List<string> Log, LockRequestFile Requests) Make(
        string exePath, string requestPath, string? mutexName = null, string? declarePath = null)
    {
        var log = new List<string>();
        var registrar = new AutostartRegistrar($"PlayLedger Lock Tests {Guid.NewGuid():N}", "テスト用");
        var requests = new LockRequestFile(requestPath);

        // 宣言のファイルは，言わなければ，依頼のファイルと同じ一時フォルダの中に作る名前にする．
        var declarations = new LockRequestFile(declarePath ?? requestPath + ".declare");
        var control = new WindowsLockControl(
            exePath, registrar, requests, declarations, new FakeTimeProvider(Now), log.Add, mutexName ?? UniqueMutexName());
        return (control, log, requests);
    }

    // 止める役の exe が，その場所にあれば true，なければ false（起こさない）
    [Fact]
    public void LockExeExists_FollowsTheFile()
    {
        using var folder = new TempFolder();
        var exe = folder.File(ViewerDefaults.LockExeName);
        var (control, log, _) = Make(exe, folder.File("lock-request.json"));

        Assert.False(control.LockExeExists());
        File.WriteAllBytes(exe, []);
        Assert.True(control.LockExeExists());
        Assert.Empty(log);
    }

    // 印（名前つきの Mutex）を，テストが持っている間だけ，動いているものとする
    [Fact]
    public void IsRunning_FollowsTheMutex()
    {
        using var folder = new TempFolder();
        var name = UniqueMutexName();
        var (control, _, _) = Make(folder.File(ViewerDefaults.LockExeName), folder.File("lock-request.json"), name);

        Assert.False(control.IsRunning());
        using (new Mutex(initiallyOwned: false, name))
        {
            Assert.True(control.IsRunning());
        }

        Assert.False(control.IsRunning());
    }

    // exe がなければ，起こさずに false で，ログに残す（起こす，非常口のどちらも）
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryStart_NoExe_IsFalseAndLogs(bool release)
    {
        using var folder = new TempFolder();
        var (control, log, _) = Make(folder.File(ViewerDefaults.LockExeName), folder.File("lock-request.json"));

        Assert.False(release ? control.TryStartRelease() : control.TryStart());
        Assert.StartsWith("error start lock:", Assert.Single(log), StringComparison.Ordinal);
    }

    // exe がなければ，自動起動は登録せず（schtasks を起こす前に断る），false で，ログに残す
    [Fact]
    public void TryInstallAutostart_NoExe_IsFalseAndLogs()
    {
        using var folder = new TempFolder();
        var (control, log, _) = Make(folder.File(ViewerDefaults.LockExeName), folder.File("lock-request.json"));

        Assert.False(control.TryInstallAutostart());
        var line = Assert.Single(log);
        Assert.StartsWith("error lock autostart:", line, StringComparison.Ordinal);
        Assert.Contains(nameof(ArgumentException), line, StringComparison.Ordinal);
    }

    // 終わるよう頼むと，終了の依頼をいまの時刻で置く．頼むたびに ID は変わる
    [Fact]
    public void TryRequestQuit_WritesAQuitRequest()
    {
        using var folder = new TempFolder();
        var (control, log, requests) = Make(folder.File(ViewerDefaults.LockExeName), folder.File("data\\lock-request.json"));

        Assert.True(control.TryRequestQuit());
        var first = requests.TryRead();
        Assert.True(control.TryRequestQuit());
        var second = requests.TryRead();

        Assert.Equal(LockRequestKind.Quit, first?.Kind);
        Assert.Equal(Now, first?.CreatedUtc);
        Assert.NotEqual(first?.Id, second?.Id);
        Assert.Empty(log);
    }

    // 依頼を置けなければ false で，ログに残す（置き場所のフォルダの名前に，ファイルがある）
    [Fact]
    public void TryRequestQuit_CannotWrite_IsFalseAndLogs()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("blocker"), string.Empty);
        var (control, log, _) = Make(folder.File(ViewerDefaults.LockExeName), folder.File("blocker\\lock-request.json"));

        Assert.False(control.TryRequestQuit());
        Assert.StartsWith("error lock request:", Assert.Single(log), StringComparison.Ordinal);
    }

    // 宣言は，宣言のファイルに，出発の時刻と，いまの時刻で置く．非常口と終了の依頼のファイルには書かない
    [Fact]
    public void TryDeclare_WritesDeclareRequest_WithDepartureAndNow()
    {
        using var folder = new TempFolder();
        var declare = folder.File("data\\lock-declare.json");
        var (control, log, requests) = Make(
            folder.File(ViewerDefaults.LockExeName), folder.File("data\\lock-request.json"), declarePath: declare);
        var departure = Now.AddHours(8);

        Assert.True(control.TryDeclare("abc", departure));

        Assert.Equal(
            new LockRequest("abc", LockRequestKind.Declare, Now, departure), new LockRequestFile(declare).TryRead());
        Assert.Null(requests.TryRead());
        Assert.Empty(log);
    }

    // 置けなければ false で，ログに残す
    [Fact]
    public void TryDeclare_CannotWrite_IsFalseAndLogs()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("blocker"), string.Empty);
        var (control, log, _) = Make(
            folder.File(ViewerDefaults.LockExeName), folder.File("lock-request.json"),
            declarePath: folder.File("blocker\\lock-declare.json"));

        Assert.False(control.TryDeclare("abc", Now.AddHours(1)));
        Assert.StartsWith("error lock request:", Assert.Single(log), StringComparison.Ordinal);
    }

    // 同じ ID の宣言が残っていれば，消す
    [Fact]
    public void TryWithdrawDeclare_SameId_Deletes()
    {
        using var folder = new TempFolder();
        var declare = folder.File("lock-declare.json");
        var (control, _, _) = Make(folder.File(ViewerDefaults.LockExeName), folder.File("lock-request.json"), declarePath: declare);
        Assert.True(control.TryDeclare("abc", Now.AddHours(1)));

        Assert.True(control.TryWithdrawDeclare("abc"));

        Assert.False(File.Exists(declare));
    }

    // ほかの ID の宣言は，消さない（置いたものは，もうない）
    [Fact]
    public void TryWithdrawDeclare_OtherId_Keeps()
    {
        using var folder = new TempFolder();
        var declare = folder.File("lock-declare.json");
        var (control, _, _) = Make(folder.File(ViewerDefaults.LockExeName), folder.File("lock-request.json"), declarePath: declare);
        Assert.True(control.TryDeclare("abc", Now.AddHours(1)));

        Assert.True(control.TryWithdrawDeclare("other"));

        Assert.Equal("abc", new LockRequestFile(declare).TryRead()?.Id);
    }

    // ファイルがなければ（止める役が取り込んだあと），true
    [Fact]
    public void TryWithdrawDeclare_NoFile_IsTrue()
    {
        using var folder = new TempFolder();
        var (control, log, _) = Make(
            folder.File(ViewerDefaults.LockExeName), folder.File("lock-request.json"),
            declarePath: folder.File("not-yet\\lock-declare.json"));

        Assert.True(control.TryWithdrawDeclare("abc"));
        Assert.Empty(log);
    }

    // ほかのソフトがつかんでいて開けなければ，消せたことにしない
    [Fact]
    public void TryWithdrawDeclare_Locked_IsFalseAndLogs()
    {
        using var folder = new TempFolder();
        var declare = folder.File("lock-declare.json");
        var (control, log, _) = Make(folder.File(ViewerDefaults.LockExeName), folder.File("lock-request.json"), declarePath: declare);
        Assert.True(control.TryDeclare("abc", Now.AddHours(1)));
        using var holder = new FileStream(declare, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.False(control.TryWithdrawDeclare("abc"));
        Assert.StartsWith("error lock request:", Assert.Single(log), StringComparison.Ordinal);
    }
}
