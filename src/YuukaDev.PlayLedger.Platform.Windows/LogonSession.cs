using System.Runtime.InteropServices;

namespace YuukaDev.PlayLedger.Platform.Windows;

/// <summary>いまのログオンセッションの情報．</summary>
public static class LogonSession
{
    /// <summary>WTSINFOW の中の LogonTime の位置（バイト）．</summary>
    private const int LogonTimeOffset = 200;

    /// <summary>
    /// いまのセッションにログオンした時刻．
    /// 「記録を止めて終了」の印が，いまのログオンより前のものかどうかを見分けるのに使う．
    /// 取得できないときは，PC の起動時刻を返す（ログオンはそれより後なので，印を早めに無効にする側に倒れる）．
    /// </summary>
    public static DateTimeOffset GetLogonTimeUtc()
    {
        if (NativeMethods.WtsQuerySessionInformation(0, NativeMethods.WtsCurrentSession, NativeMethods.WtsSessionInfo, out var buffer, out var bytesReturned))
        {
            try
            {
                if (bytesReturned >= LogonTimeOffset + sizeof(long))
                {
                    var fileTime = Marshal.ReadInt64(buffer, LogonTimeOffset);
                    if (fileTime > 0)
                    {
                        return new DateTimeOffset(DateTime.FromFileTimeUtc(fileTime));
                    }
                }
            }
            finally
            {
                NativeMethods.WtsFreeMemory(buffer);
            }
        }

        return DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
    }
}
