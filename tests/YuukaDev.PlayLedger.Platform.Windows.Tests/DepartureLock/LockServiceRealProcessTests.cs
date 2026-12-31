using System.Diagnostics;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Steam;
using YuukaDev.PlayLedger.Core.Storage;
using YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

namespace YuukaDev.PlayLedger.Platform.Windows.Tests.DepartureLock;

/// <summary>
/// 1 周期ぶんの実行を，本物のプロセスで確かめるテスト．相手は，テストが一時フォルダに写して起こした試験用のプロセスだけ．
/// ほかのプロセスが相手にならないように，データベースには，一時の監視フォルダだけを入れる（Steam の索引は空）．
/// 環境変数 <c>PLAYLEDGER_REAL_PROCESS</c> が <c>1</c> でなければ，全部飛ばす．
/// </summary>
public class LockServiceRealProcessTests
{
    /// <summary>状態が変わるのを待つ上限．</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    /// <summary>状態を見る間隔．</summary>
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);

    /// <summary>全スレッドの調べは 2 秒ごとなので，少し長く待つ．</summary>
    private static readonly TimeSpan NextThreadCheck = LockDefaults.ThreadCheckInterval + TimeSpan.FromMilliseconds(100);

    // 回の最中に，動いている試験用のゲームを止め，非常口で戻す
    [Fact]
    public void Round_SuspendsTheRunningTestGame_AndReleaseResumesIt()
    {
        RealProcess.Require();
        using var world = new World(new ShiftedTime(TimeSpan.FromSeconds(60)));
        using var game = world.StartGame();

        world.Service.Tick();
        Assert.True(Within(() => IsSuspended(game)));

        world.Service.ReleaseNow("real-process-test");
        Assert.True(Within(() => !IsSuspended(game)));
    }

    // 外から戻されたら，また止める．台帳の回数は 2 になり，非常口でまとめて戻す
    [Fact]
    public void ExternalResume_IsSeen_AndSuspendedAgain()
    {
        RealProcess.Require();
        using var world = new World(new ShiftedTime(TimeSpan.FromSeconds(60)));
        using var game = world.StartGame();
        world.Service.Tick();
        Assert.True(Within(() => IsSuspended(game)));

        Assert.Equal(OperationOutcome.Done, new Win32ProcessController().Resume(game.Identity, 1));
        Thread.Sleep(NextThreadCheck);
        world.Service.Tick();

        Assert.True(Within(() => IsSuspended(game)));
        Assert.Equal(2, Assert.Single(world.Saved().Ledger).SuspendCount);

        world.Service.ReleaseNow("real-process-test");
        Assert.True(Within(() => !IsSuspended(game)));
    }

    // ロックの間に起動したゲームは，終了させる
    [Fact]
    public void GameLaunchedDuringTheRound_IsTerminated()
    {
        RealProcess.Require();
        using var world = new World(TimeProvider.System);
        world.Service.Tick();

        using var game = world.StartGame();
        world.Service.Tick();

        Assert.True(game.WaitForExit());
    }

    private static bool IsSuspended(TestGame game) =>
        new ThreadStateProbe().FullySuspended([game.Identity.Pid]).Contains(game.Identity.Pid);

    private static bool Within(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + (long)Limit.TotalMilliseconds;
        while (!condition())
        {
            if (Environment.TickCount64 >= deadline)
            {
                return false;
            }

            Thread.Sleep(Step);
        }

        return true;
    }

    /// <summary>
    /// 一時フォルダに，ゲーム（試験用のプロセスの exe 一式の写し）とデータベースを作り，本物の部品で作った止める役．
    /// 回は，「その日だけ」の時刻に時計の 2 分前を入れて作るので，すぐ確定して，もう始まっている．
    /// </summary>
    private sealed class World : IDisposable
    {
        private const string TargetName = "YuukaDev.PlayLedger.Lock.TestTarget";

        /// <summary>起動してから，止め始めるまで待つ時間（起動の途中で止めると，あとからできるスレッドが動いたままになる）．</summary>
        private static readonly TimeSpan StartSettle = TimeSpan.FromMilliseconds(500);

        private readonly string _root = Path.Combine(Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));
        private readonly string _gameFolder;

        public World(TimeProvider time)
        {
            var games = Path.Combine(_root, "Games");
            _gameFolder = Path.Combine(games, "TestGame");
            Directory.CreateDirectory(_gameFolder);
            foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, TargetName + ".*"))
            {
                File.Copy(file, Path.Combine(_gameFolder, Path.GetFileName(file)));
            }

            var database = Path.Combine(_root, "playledger.db");
            WriteSettings(database, games, time);
            Service = new LockService(
                new IncrementalProcessSource(time),
                new Win32WindowTitleSource(),
                new Win32ProcessController(),
                new ThreadStateProbe(),
                new NoFullscreen(),
                new CleanMarks(),
                () => PlayLedgerDatabase.OpenReadOnly(database),
                () => SteamLibraryIndex.Empty,
                new LockServiceOptions(
                    StatePath, Path.Combine(_root, "lock-request.json"), [], Path.Combine(_root, "lock-declare.json")),
                time,
                _ => { });
        }

        public LockService Service { get; }

        private string StatePath => Path.Combine(_root, "lock-state.json");

        public LockState Saved() => Assert.IsType<LockStateRead.Loaded>(new LockStateFile(StatePath).Load()).State;

        public TestGame StartGame()
        {
            var process = Process.Start(new ProcessStartInfo(Path.Combine(_gameFolder, TargetName + ".exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            }) ?? throw new InvalidOperationException($"{TargetName} を起動できません．");
            try
            {
                Thread.Sleep(StartSettle);

                // 作成時刻は，本番の一覧と同じ読み方で取る．
                var info = new Win32ProcessSource().Snapshot().Single(p => p.Pid == process.Id);
                return new TestGame(process, new ProcessIdentity(process.Id, info.StartUtc));
            }
            catch
            {
                process.Kill();
                process.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // 終わった直後の exe は，少しの間消せないことがある．テストの結果には関係しない．
            }
        }

        private static void WriteSettings(string database, string games, TimeProvider time)
        {
            var now = time.GetUtcNow();
            var departure = now.AddMinutes(-2).UtcDateTime;
            using var db = PlayLedgerDatabase.Open(database);
            var settings = new SettingsRepository(db);
            settings.SaveRecorderSettings(RecorderSettings.Default with { WatchFolders = [games] }, now);
            settings.UpdateLockSettings(
                _ => LockSettings.Empty("UTC") with
                {
                    Overrides = [new DateOverride(DateOnly.FromDateTime(departure), new TimeOnly(departure.Hour, departure.Minute))],
                },
                now);
        }
    }

    /// <summary>起こした試験用のゲーム．<c>using</c> で使えば，テストが途中で落ちても（止めたままでも），後始末で終了させる．</summary>
    private sealed class TestGame(Process process, ProcessIdentity identity) : IDisposable
    {
        public ProcessIdentity Identity => identity;

        /// <summary>終わるのを待つ．時間内に終われば true．</summary>
        public bool WaitForExit() => process.WaitForExit(TimeSpan.FromSeconds(5));

        public void Dispose()
        {
            process.Kill();
            WaitForExit();
            process.Dispose();
        }
    }

    /// <summary>本物より進んだ時計（試験用のプロセスが，作られてから 30 秒を超えたことになる）．</summary>
    private sealed class ShiftedTime(TimeSpan shift) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + shift;
    }

    private sealed class NoFullscreen : IFullscreenProbe
    {
        public bool IsExclusiveFullscreen() => false;
    }

    private sealed class CleanMarks : IAntiCheatMarkSource
    {
        public MarkState Check(string rootPath) => MarkState.Clean;
    }
}
