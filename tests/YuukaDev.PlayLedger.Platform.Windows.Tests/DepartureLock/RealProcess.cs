using System.Diagnostics;
using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Platform.Windows.Tests.DepartureLock;

/// <summary>
/// 本物のプロセスを止める・戻す・終了させるテストの補助．相手は，テストが自分で起こした試験用のプロセスだけ．
/// <c>using</c> で使えば，テストが途中で落ちても（止めたままでも），後始末で終了させる．
/// </summary>
internal sealed class RealProcess : IDisposable
{
    private const string TargetExe = "YuukaDev.PlayLedger.Lock.TestTarget.exe";

    /// <summary>起動してから，止め始めるまで待つ時間（起動の途中で止めると，あとからできるスレッドが動いたままになる）．</summary>
    private static readonly TimeSpan StartSettle = TimeSpan.FromMilliseconds(500);

    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(5);

    private readonly Process _process;

    private RealProcess(Process process, ProcessIdentity identity)
    {
        _process = process;
        Identity = identity;
    }

    /// <summary>起こした試験用のプロセス．</summary>
    public ProcessIdentity Identity { get; }

    /// <summary>終わったか．</summary>
    public bool HasExited => _process.HasExited;

    /// <summary>環境変数を立てていなければ，テストを飛ばす．</summary>
    public static void Require() => Assert.SkipUnless(
        Environment.GetEnvironmentVariable("PLAYLEDGER_REAL_PROCESS") == "1",
        "本物のプロセスを止めるテスト．本体が，利用者に断ってから動かす");

    /// <summary>試験用のプロセスを起こす．</summary>
    public static RealProcess Start()
    {
        var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, TargetExe))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException($"{TargetExe} を起動できません．");
        try
        {
            Thread.Sleep(StartSettle);

            // 作成時刻は，本番の一覧と同じ読み方で取る．
            var info = new Win32ProcessSource().Snapshot().Single(p => p.Pid == process.Id);
            return new RealProcess(process, new ProcessIdentity(process.Id, info.StartUtc));
        }
        catch
        {
            process.Kill();
            process.Dispose();
            throw;
        }
    }

    /// <summary>終わるのを待つ．時間内に終われば true．</summary>
    public bool WaitForExit() => _process.WaitForExit(ExitTimeout);

    /// <summary>終了させて，終わるのを待つ．</summary>
    public void Kill()
    {
        _process.Kill();
        WaitForExit();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Kill();
        _process.Dispose();
    }
}
