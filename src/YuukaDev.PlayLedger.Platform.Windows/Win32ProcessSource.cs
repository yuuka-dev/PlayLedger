using System.Runtime.InteropServices;
using YuukaDev.PlayLedger.Core.Detection;

namespace YuukaDev.PlayLedger.Platform.Windows;

/// <summary>
/// Windows から，動いているプロセスの一覧（exe の場所と開始時刻）を取る．
/// 権限が足りないなどで読めないプロセスは，黙って飛ばす．
/// </summary>
public sealed class Win32ProcessSource : IProcessSource
{
    /// <summary>パスの長さの上限（拡張パスを含む）．</summary>
    private const int MaxExtendedPath = 32768;

    /// <inheritdoc />
    public IReadOnlyList<ProcessInfo> Snapshot()
    {
        var processIds = EnumerateProcessIds();
        var result = new List<ProcessInfo>(processIds.Count);
        var buffer = new char[1024];

        foreach (var processId in processIds)
        {
            // 0 は System Idle Process．開けない．
            if (processId == 0)
            {
                continue;
            }

            var handle = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, processId);
            if (handle == 0)
            {
                continue;
            }

            try
            {
                if (ReadPath(handle, ref buffer) is { Length: > 0 } path
                    && NativeMethods.GetProcessTimes(handle, out var creationTime, out _, out _, out _)
                    && creationTime > 0)
                {
                    result.Add(new ProcessInfo((int)processId, path, new DateTimeOffset(DateTime.FromFileTimeUtc(creationTime))));
                }
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        return result;
    }

    private static ArraySegment<uint> EnumerateProcessIds()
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

    private static string? ReadPath(nint handle, ref char[] buffer)
    {
        while (true)
        {
            var size = (uint)buffer.Length;
            if (NativeMethods.QueryFullProcessImageName(handle, 0, buffer, ref size))
            {
                return new string(buffer, 0, (int)size);
            }

            if (Marshal.GetLastPInvokeError() != NativeMethods.ErrorInsufficientBuffer || buffer.Length >= MaxExtendedPath)
            {
                return null;
            }

            buffer = new char[MaxExtendedPath];
        }
    }
}
