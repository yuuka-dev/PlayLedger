using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Platform.Windows;

namespace YuukaDev.PlayLedger.Viewer.Settings;

/// <summary>
/// 本物の，出発ロックの止める役と，その自動起動への窓口（<see cref="ILockControl"/>）．
/// 作りは，記録係の窓口（<see cref="WindowsRecorderControl"/>）と同じ（自動起動は，Windows 専用の部品 <see cref="AutostartRegistrar"/> を直接使う．理由も同じ）．
/// 止める役への依頼（終わる）は，依頼のファイルを置くだけで，止める役が取り込む．画面と止める役は，互いを直接呼ばない
/// （画面が exe を起こすのは，非常口と「起こす」だけ）．
/// どの呼び出しも，Windows のプログラムを起こしたり，ファイルを見たりするので，UI のスレッドから呼ばない．
/// </summary>
/// <param name="lockExePath">止める役の exe の場所（画面と同じフォルダ）．</param>
/// <param name="registrar">自動起動の登録・解除・確認の部品（出発ロックのタスクの名前と説明で作ったもの）．</param>
/// <param name="requests">止める役への依頼を置くファイル．</param>
/// <param name="declarations">宣言を置くファイル（依頼とは別のファイル）．</param>
/// <param name="time">依頼を作った時刻を取る時計．</param>
/// <param name="log">ログに 1 行書く関数．</param>
/// <param name="mutexName">止める役が持つ，多重起動の印の名前．テストが，本物の印に触れないよう，別の名前を渡す．</param>
public sealed class WindowsLockControl(
    string lockExePath, AutostartRegistrar registrar, LockRequestFile requests, LockRequestFile declarations, TimeProvider time, Action<string> log,
    string mutexName = LockInstance.MutexName) : ILockControl
{
    /// <summary>非常口で起こすときの引数．</summary>
    private const string ReleaseArgument = "--release";

    /// <summary>自動起動の登録・解除・確認ができなかったときの，ログの 1 行の頭．あとに，例外の型と内容が続く．</summary>
    private const string AutostartLogHead = "error lock autostart:";

    /// <summary>止める役を起こせなかったときの，ログの 1 行の頭．</summary>
    private const string StartLogHead = "error start lock:";

    /// <summary>止める役への依頼を置けなかったときの，ログの 1 行の頭．</summary>
    private const string RequestLogHead = "error lock request:";

    /// <inheritdoc />
    public bool LockExeExists() => File.Exists(lockExePath);

    /// <summary>
    /// 自動起動が登録されているか．Windows のプログラム（schtasks.exe）を起こせない（<see cref="Win32Exception"/>，<see cref="InvalidOperationException"/>），
    /// 時間内に終わらない（<see cref="InvalidOperationException"/>）ときは，調べられなかったものとして，理由をログに残して null．
    /// </summary>
    public bool? IsAutostartInstalled()
    {
        try
        {
            return registrar.IsInstalled();
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            log($"{AutostartLogHead} {ReadFailure.Describe(e)}");
            return null;
        }
    }

    /// <summary>
    /// 自動起動を登録する．できなければ，理由をログに残して false（受ける例外は，<see cref="WindowsRecorderControl.TryInstallAutostart"/> と同じ）．
    /// </summary>
    public bool TryInstallAutostart()
    {
        try
        {
            registrar.Install(lockExePath);
            return true;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception or IOException or UnauthorizedAccessException)
        {
            log($"{AutostartLogHead} {ReadFailure.Describe(e)}");
            return false;
        }
    }

    /// <summary>自動起動を解除する．できなければ，理由をログに残して false．</summary>
    public bool TryUninstallAutostart()
    {
        try
        {
            registrar.Uninstall();
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            log($"{AutostartLogHead} {ReadFailure.Describe(e)}");
            return false;
        }
    }

    /// <summary>
    /// 止める役が動いているか．多重起動の印（名前つきの Mutex）が開ければ，動いている（開けたら，すぐ離す）．
    /// 印はあるが，開く権限がないときも，動いているものとして扱う．
    /// </summary>
    public bool IsRunning()
    {
        try
        {
            if (!Mutex.TryOpenExisting(mutexName, out var mutex))
            {
                return false;
            }

            mutex.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <inheritdoc />
    public bool TryStart() => TryRun([]);

    /// <inheritdoc />
    public bool TryRequestQuit()
    {
        var request = new LockRequest(Guid.NewGuid().ToString("N"), LockRequestKind.Quit, time.GetUtcNow());
        if (requests.TryWrite(request))
        {
            return true;
        }

        log($"{RequestLogHead} {requests.LastError}");
        return false;
    }

    /// <inheritdoc />
    public bool TryStartRelease() => TryRun([ReleaseArgument]);

    /// <inheritdoc />
    public bool TryDeclare(string requestId, DateTimeOffset departureUtc)
    {
        var request = new LockRequest(requestId, LockRequestKind.Declare, time.GetUtcNow(), departureUtc);
        if (declarations.TryWrite(request))
        {
            return true;
        }

        log($"{RequestLogHead} {declarations.LastError}");
        return false;
    }

    /// <inheritdoc />
    public bool TryWithdrawDeclare(string requestId)
    {
        var request = declarations.TryRead();
        if (request is null)
        {
            // 読めなかったのが，「もうない」のか，「いま開けない」のかは，ファイルがあるかで分ける．
            if (!declarations.Exists)
            {
                return true;
            }
        }
        else if (request.Id != requestId || declarations.TryDelete())
        {
            return true;
        }

        log($"{RequestLogHead} the declaration could not be withdrawn");
        return false;
    }

    // 止める役の exe を起こす（作業フォルダは，exe のフォルダ）．終了は待たない．exe がなければ，起こさずに，ログに残して false．
    private bool TryRun(IReadOnlyList<string> arguments)
    {
        if (!File.Exists(lockExePath))
        {
            log($"{StartLogHead} the lock exe was not found: {lockExePath}");
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo(lockExePath, arguments)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(lockExePath) ?? string.Empty,
            };

            // 閉じるのは，こちらの Process の入れ物だけで，起こした止める役は止まらない．
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("止める役を起動できません．");
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            log($"{StartLogHead} {ReadFailure.Describe(e)}");
            return false;
        }
    }
}
