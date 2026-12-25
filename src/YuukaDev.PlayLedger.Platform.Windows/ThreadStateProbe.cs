using System.ComponentModel;
using System.Diagnostics;
using YuukaDev.PlayLedger.Core.Detection;

namespace YuukaDev.PlayLedger.Platform.Windows;

/// <summary>
/// 全スレッドが一時停止しているプロセスを調べる．.NET が持つプロセスの一覧のスレッドの状態を見るだけで，
/// プロセスは開かない．
/// </summary>
public sealed class ThreadStateProbe : ISuspensionProbe
{
    /// <inheritdoc />
    public IReadOnlySet<int> FullySuspended(IReadOnlyCollection<int> pids)
    {
        var suspended = new HashSet<int>();
        if (pids.Count == 0)
        {
            return suspended;
        }

        var wanted = pids.ToHashSet();

        // 一覧は 1 回だけ取る（PID ごとに GetProcessById を呼ぶと，呼ぶたびに全部の一覧を取り直す）．
        var processes = Process.GetProcesses();
        try
        {
            foreach (var process in processes)
            {
                if (wanted.Contains(process.Id) && IsFullySuspended(process))
                {
                    suspended.Add(process.Id);
                }
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return suspended;
    }

    private static bool IsFullySuspended(Process process)
    {
        try
        {
            var threads = process.Threads;
            return threads.Count > 0
                && threads.Cast<ProcessThread>().All(thread =>
                    thread.ThreadState == System.Diagnostics.ThreadState.Wait
                    && thread.WaitReason == ThreadWaitReason.Suspended);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            // 調べている途中で終わったプロセスは，「止まっていない」とする．
            return false;
        }
    }
}
