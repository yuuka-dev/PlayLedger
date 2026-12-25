using System.Runtime.InteropServices;

namespace YuukaDev.PlayLedger.Platform.Windows;

/// <summary>開いたプロセスから，exe の場所と開始時刻を読む（一覧と，出発ロックの部品で使う）．</summary>
internal static class ProcessReader
{
    /// <summary>パスの長さの上限（拡張パスを含む）．</summary>
    private const int MaxExtendedPath = 32768;

    /// <summary>exe の場所と開始時刻を読む．どちらかが読めなければ false．</summary>
    /// <param name="handle">問い合わせ（限定）の権限で開いたプロセス．</param>
    /// <param name="buffer">パスを受け取る作業用の配列．足りなければ広げる．</param>
    /// <param name="exePath">exe の場所．</param>
    /// <param name="startUtc">開始時刻（UTC）．</param>
    internal static bool TryRead(nint handle, ref char[] buffer, out string exePath, out DateTimeOffset startUtc)
    {
        exePath = ReadPath(handle, ref buffer) ?? "";
        startUtc = default;
        return exePath.Length > 0 && TryReadStart(handle, out startUtc);
    }

    /// <summary>開始時刻（作成の時刻）だけを読む．読めなければ false．</summary>
    internal static bool TryReadStart(nint handle, out DateTimeOffset startUtc)
    {
        if (NativeMethods.GetProcessTimes(handle, out var creationTime, out _, out _, out _) && creationTime > 0)
        {
            startUtc = new DateTimeOffset(DateTime.FromFileTimeUtc(creationTime));
            return true;
        }

        startUtc = default;
        return false;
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
