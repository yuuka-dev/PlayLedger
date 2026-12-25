using YuukaDev.PlayLedger.Core.Detection;

namespace YuukaDev.PlayLedger.Platform.Windows;

/// <summary>
/// Windows から，動いているプロセスの一覧（exe の場所と開始時刻）を取る．
/// 権限が足りないなどで読めないプロセスは，黙って飛ばす．
/// </summary>
public sealed class Win32ProcessSource : IProcessSource
{
    /// <inheritdoc />
    public IReadOnlyList<ProcessInfo> Snapshot()
    {
        var processIds = EnumerateProcessIds();
        var result = new List<ProcessInfo>(processIds.Count);
        var buffer = new char[1024];

        foreach (var processId in processIds)
        {
            if (Read(processId, ref buffer) is { } info)
            {
                result.Add(info);
            }
        }

        return result;
    }

    /// <summary>いま動いているプロセスの PID．取れなければ空．</summary>
    internal static ArraySegment<uint> EnumerateProcessIds()
    {
        var ids = new uint[2048];
        while (true)
        {
            var sizeInBytes = (uint)(ids.Length * sizeof(uint));
            if (!NativeMethods.EnumProcesses(ids, sizeInBytes, out var bytesReturned))
            {
                return ArraySegment<uint>.Empty;
            }

            // 配列がいっぱいなら，入りきっていないかもしれないので広げてやり直す．
            if (bytesReturned < sizeInBytes)
            {
                return new ArraySegment<uint>(ids, 0, (int)(bytesReturned / sizeof(uint)));
            }

            ids = new uint[ids.Length * 2];
        }
    }

    /// <summary>1 つのプロセスを，問い合わせ（限定）の権限で開いて読む．開けない・読めないときは null．</summary>
    internal static ProcessInfo? Read(uint processId, ref char[] buffer)
    {
        // 0 は System Idle Process．開けない．
        if (processId == 0)
        {
            return null;
        }

        var handle = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, processId);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            return ProcessReader.TryRead(handle, ref buffer, out var path, out var startUtc)
                ? new ProcessInfo((int)processId, path, startUtc)
                : null;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }
}
