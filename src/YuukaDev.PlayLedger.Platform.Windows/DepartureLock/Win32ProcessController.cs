using System.Runtime.InteropServices;
using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

/// <summary>
/// プロセスを一時停止・再開・終了させる．開くのは，その操作に要る権限と，問い合わせ（限定）の権限だけ．
/// <para>
/// どの操作も，開いたプロセスの作成時刻が渡されたものと同じことと，まだ終わっていないことを確かめてから行う
/// （PID は使い回されるので，別のプロセスに手を出さない）．
/// </para>
/// </summary>
public sealed class Win32ProcessController : IProcessController
{
    /// <summary>終了させたプロセスの終了コード．</summary>
    private const uint TerminateExitCode = 1;

    /// <inheritdoc />
    public OperationOutcome Suspend(ProcessIdentity process) =>
        Operate(process, NativeMethods.ProcessSuspendResume, handle => FromStatus(NativeMethods.NtSuspendProcess(handle)));

    /// <inheritdoc />
    public OperationOutcome Resume(ProcessIdentity process, int count) =>
        Operate(process, NativeMethods.ProcessSuspendResume, handle =>
        {
            for (var i = 0; i < count; i++)
            {
                var outcome = FromStatus(NativeMethods.NtResumeProcess(handle));
                if (outcome != OperationOutcome.Done)
                {
                    return outcome;
                }
            }

            return OperationOutcome.Done;
        });

    /// <inheritdoc />
    public OperationOutcome Terminate(ProcessIdentity process) =>
        Operate(process, NativeMethods.ProcessTerminate, handle =>
        {
            if (NativeMethods.TerminateProcess(handle, TerminateExitCode))
            {
                return OperationOutcome.Done;
            }

            // 確かめたあとに自分で終わったプロセスは，終了させられなくても「もうない」．
            return HasExited(handle) ? OperationOutcome.Gone : OperationOutcome.Failed;
        });

    private static OperationOutcome Operate(ProcessIdentity process, uint right, Func<nint, OperationOutcome> operate)
    {
        var handle = NativeMethods.OpenProcess(
            right | NativeMethods.ProcessQueryLimitedInformation, false, (uint)process.Pid);
        if (handle == 0)
        {
            // その PID のプロセスがないときは「もうない」．それ以外（権限がないなど）は「開けない」．
            return Marshal.GetLastPInvokeError() == NativeMethods.ErrorInvalidParameter
                ? OperationOutcome.Gone
                : OperationOutcome.Failed;
        }

        try
        {
            // 作成時刻や終了コードを読めなければ，同じ，動いているプロセスか分からないので，何もしない．
            if (!ProcessReader.TryReadStart(handle, out var startUtc))
            {
                return OperationOutcome.Failed;
            }

            if (startUtc != process.StartUtc)
            {
                return OperationOutcome.Gone;
            }

            if (!NativeMethods.GetExitCodeProcess(handle, out var exitCode))
            {
                return OperationOutcome.Failed;
            }

            return exitCode == NativeMethods.StillActive ? operate(handle) : OperationOutcome.Gone;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    /// <summary>終了コードが読めて，「まだ動いている」でなければ，終わっている．</summary>
    private static bool HasExited(nint handle) =>
        NativeMethods.GetExitCodeProcess(handle, out var exitCode) && exitCode != NativeMethods.StillActive;

    private static OperationOutcome FromStatus(int status) => status switch
    {
        >= 0 => OperationOutcome.Done,
        NativeMethods.StatusProcessIsTerminating => OperationOutcome.Gone,
        _ => OperationOutcome.Failed,
    };
}
