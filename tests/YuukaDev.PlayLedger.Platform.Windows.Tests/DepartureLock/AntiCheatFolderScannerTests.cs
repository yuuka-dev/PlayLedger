using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Time.Testing;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

namespace YuukaDev.PlayLedger.Platform.Windows.Tests.DepartureLock;

public sealed class AntiCheatFolderScannerTests : IDisposable
{
    /// <summary>裏の調べが終わるのを待つ上限．</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));

    /// <summary>テストが作った根のフォルダ（はじめは空）．</summary>
    private readonly string _root;

    public AntiCheatFolderScannerTests()
    {
        _root = Path.Combine(_temp, "root");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 消せなくても，テストの結果には関係しない．
        }
    }

    // 印のないフォルダは Clean
    [Fact]
    public void Scan_CleanFolder_IsClean()
    {
        CreateFile(@"game.exe");
        CreateFile(@"data\textures\a.bin");
        CreateFolder(@"saves");

        Assert.Equal(MarkState.Clean, Scan(_root));
    }

    // 根の直下の印を見つける
    [Fact]
    public void Scan_MarkAtLevel1_IsMarked()
    {
        CreateFolder(@"EasyAntiCheat");

        Assert.Equal(MarkState.Marked, Scan(_root));
    }

    // 3 階層目までは調べる．ファイルの名前も照らす
    [Fact]
    public void Scan_MarkAtLevel3_IsMarked()
    {
        CreateFile(@"a\b\GameGuard.des");

        Assert.Equal(MarkState.Marked, Scan(_root));
    }

    // 4 階層目より下は調べない
    [Fact]
    public void Scan_MarkAtLevel4_IsClean()
    {
        CreateFolder(@"a\b\c\BattlEye");

        Assert.Equal(MarkState.Clean, Scan(_root));
    }

    // 隠し属性の印も見つける（見落とすと，止めてはいけないゲームを止める）
    [Fact]
    public void Scan_HiddenMark_IsMarked()
    {
        var mark = CreateFolder(@"EasyAntiCheat");
        File.SetAttributes(mark, FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System);

        Assert.Equal(MarkState.Marked, Scan(_root));
    }

    // 根がなければ，「印はない」と言わない
    [Fact]
    public void Scan_MissingFolder_IsFailed() => Assert.Equal(MarkState.Failed, Scan(Path.Combine(_temp, "missing")));

    // リンクの先へは進まない（ゲームのフォルダの外にある印を，このゲームの印にしない）
    [Fact]
    public void Scan_DoesNotEnterJunction()
    {
        var outside = Path.Combine(_temp, "outside");
        Directory.CreateDirectory(Path.Combine(outside, "EasyAntiCheat"));
        var link = Path.Combine(_root, "link");
        Assert.SkipUnless(TryCreateJunction(link, outside), "ジャンクションを作れないため");
        try
        {
            Assert.Equal(MarkState.Clean, Scan(_root));
        }
        finally
        {
            // 先にリンクを消す（消えるのはリンクだけで，先の中身は残る）．
            Directory.Delete(link);
        }
    }

    // リンクの先へは進まないが，リンクの名前は照らす
    [Fact]
    public void Scan_JunctionNamedLikeMark_IsMarked()
    {
        var outside = Path.Combine(_temp, "outside");
        Directory.CreateDirectory(outside);
        var link = Path.Combine(_root, "BattlEye");
        Assert.SkipUnless(TryCreateJunction(link, outside), "ジャンクションを作れないため");
        try
        {
            Assert.Equal(MarkState.Marked, Scan(_root));
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    // 読めない下位のフォルダがあれば，「印はない」と言わない（中に印があるかもしれない）
    [Fact]
    public void Scan_UnreadableSubfolder_IsFailed()
    {
        using var denied = DeniedListing.TryCreate(CreateFolder(@"a"));
        Assert.SkipUnless(denied is not null, "読めないフォルダを作れないため");

        Assert.Equal(MarkState.Failed, Scan(_root));
    }

    // 読めない下位のフォルダがあっても，ほかの場所に印があれば Marked
    [Fact]
    public void Scan_UnreadableSubfolder_MarkElsewhere_IsMarked()
    {
        CreateFolder(@"b\EasyAntiCheat");
        using var denied = DeniedListing.TryCreate(CreateFolder(@"a"));
        Assert.SkipUnless(denied is not null, "読めないフォルダを作れないため");

        Assert.Equal(MarkState.Marked, Scan(_root));
    }

    // 読めないフォルダでも，名前が印なら Marked（名前は，親の一覧で分かる）
    [Fact]
    public void Scan_UnreadableFolderNamedLikeMark_IsMarked()
    {
        using var denied = DeniedListing.TryCreate(CreateFolder(@"BattlEye"));
        Assert.SkipUnless(denied is not null, "読めないフォルダを作れないため");

        Assert.Equal(MarkState.Marked, Scan(_root));
    }

    // 3 階層目のフォルダは，中を見ないので，読めなくても Clean
    [Fact]
    public void Scan_UnreadableFolderAtLevel3_IsClean()
    {
        using var denied = DeniedListing.TryCreate(CreateFolder(@"a\b\c"));
        Assert.SkipUnless(denied is not null, "読めないフォルダを作れないため");

        Assert.Equal(MarkState.Clean, Scan(_root));
    }

    // 取り消しは例外にする（結果にしない）
    [Fact]
    public void Scan_Cancelled_Throws_OperationCanceled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() => AntiCheatFolderScanner.Scan(_root, cancel.Token));
    }

    // 待たずに Unknown を返し，裏の調べが終われば結果を返す
    [Fact]
    public void Check_FirstCall_IsUnknown_ThenBecomesClean()
    {
        var scanner = NewScanner(TimeProvider.System);

        Assert.Equal(MarkState.Unknown, scanner.Check(_root));
        Assert.True(Becomes(scanner, MarkState.Clean));
    }

    // 時間内に終わらない調べは Failed．ログには，根のフォルダの名前だけを書く
    [Fact]
    public void Check_ScanTimeout_BecomesFailed_AndLogs()
    {
        var lines = new ConcurrentQueue<string>();
        var scanner = new AntiCheatFolderScanner(TimeSpan.FromHours(1), TimeSpan.Zero, TimeProvider.System, lines.Enqueue);

        scanner.Check(_root);

        Assert.True(Becomes(scanner, MarkState.Failed));
        var line = Assert.Single(lines);
        Assert.Contains("root", line);
        Assert.DoesNotContain(_temp, line);
    }

    // 思わぬ例外も「調べられなかった」にする．ログには根のフォルダの名前と例外の型の名前だけを書く（例外の文はフルパスを含みうる）
    [Fact]
    public void Check_UnexpectedException_BecomesFailed_AndLogsOnlyTheTypeName()
    {
        var lines = new ConcurrentQueue<string>();
        var scanner = new AntiCheatFolderScanner(
            TimeSpan.FromHours(1), TimeSpan.FromSeconds(30), new NoTimerTimeProvider(_temp), lines.Enqueue);

        scanner.Check(_root);

        Assert.True(Becomes(scanner, MarkState.Failed));
        var line = Assert.Single(lines);
        Assert.Contains("root", line);
        Assert.Contains(nameof(InvalidOperationException), line);
        Assert.DoesNotContain(_temp, line);
    }

    // 調べ直しに失敗しても，前の結果を残す
    [Fact]
    public void Check_RescanFailure_KeepsThePreviousResult()
    {
        var time = new FakeTimeProvider();
        var scanner = NewScanner(time);
        scanner.Check(_root);
        Assert.True(Becomes(scanner, MarkState.Clean));

        Directory.Delete(_root);
        time.Advance(TimeSpan.FromMinutes(2));

        // この呼び出しで調べ直しが始まる．5 秒たっても Clean のまま（Failed に変わらない）．
        var changed = SpinWait.SpinUntil(() => scanner.Check(_root) != MarkState.Clean, Limit);
        Assert.False(changed);
    }

    // 間隔を過ぎたら調べ直す．調べ直しの間は，前の結果を返す
    [Fact]
    public void Check_AfterRescanInterval_ReturnsThePreviousResult_ThenSeesTheNewMark()
    {
        var time = new FakeTimeProvider();
        var scanner = NewScanner(time);
        scanner.Check(_root);
        Assert.True(Becomes(scanner, MarkState.Clean));

        CreateFolder(@"EasyAntiCheat");
        time.Advance(TimeSpan.FromMinutes(2));

        Assert.Equal(MarkState.Clean, scanner.Check(_root));
        Assert.True(Becomes(scanner, MarkState.Marked));
    }

    /// <summary>時間切れのタイマーを作れない時間（思わぬ例外を起こすため）．例外の文にはフルパスを入れる．</summary>
    private sealed class NoTimerTimeProvider(string fullPath) : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            throw new InvalidOperationException(fullPath);
    }

    /// <summary>
    /// テストが作ったフォルダの，中身の一覧を，いまの利用者に対して拒む．Dispose で，拒むのをやめる（あとで消せるように）．
    /// </summary>
    private sealed class DeniedListing : IDisposable
    {
        private readonly DirectoryInfo _folder;
        private readonly FileSystemAccessRule _rule;

        private DeniedListing(DirectoryInfo folder, FileSystemAccessRule rule)
        {
            _folder = folder;
            _rule = rule;
        }

        /// <summary>拒めなかったとき（アクセス権のないファイルシステムなど）は null．</summary>
        public static DeniedListing? TryCreate(string path)
        {
            var folder = new DirectoryInfo(path);
            var rule = new FileSystemAccessRule(
                WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
            try
            {
                var security = folder.GetAccessControl();
                security.AddAccessRule(rule);
                folder.SetAccessControl(security);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            {
                return null;
            }

            var denied = new DeniedListing(folder, rule);
            if (!CanList(folder))
            {
                return denied;
            }

            denied.Dispose();
            return null;
        }

        public void Dispose()
        {
            var security = _folder.GetAccessControl();
            security.RemoveAccessRule(_rule);
            _folder.SetAccessControl(security);
        }

        private static bool CanList(DirectoryInfo folder)
        {
            try
            {
                using var entries = folder.EnumerateFileSystemInfos().GetEnumerator();
                entries.MoveNext();
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>1 分で調べ直す調べ．調べの時間切れは 30 秒．</summary>
    private static AntiCheatFolderScanner NewScanner(TimeProvider time) =>
        new(TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(30), time, _ => { });

    private static MarkState Scan(string root) => AntiCheatFolderScanner.Scan(root, TestContext.Current.CancellationToken);

    private static bool TryCreateJunction(string link, string target)
    {
        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in (string[])["/c", "mklink", "/J", link, target])
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo);
        return process is not null && process.WaitForExit(Limit) && process.ExitCode == 0;
    }

    private bool Becomes(AntiCheatFolderScanner scanner, MarkState expected) =>
        SpinWait.SpinUntil(() => scanner.Check(_root) == expected, Limit);

    private string CreateFolder(string relativePath) => Directory.CreateDirectory(Path.Combine(_root, relativePath)).FullName;

    private void CreateFile(string relativePath)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
    }
}
