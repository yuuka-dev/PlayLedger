using System.Runtime.InteropServices;

namespace YuukaDev.PlayLedger.Platform.Windows;

/// <summary>いまのログオンセッションの情報．</summary>
public static class LogonSession
{
    /// <summary>WTSINFOW の中の LogonTime の位置（バイト）．</summary>
    private const int LogonTimeOffset = 200;

    /// <summary>
    /// いまのセッションにログオンした時刻．取得できないときは null．
    /// 「記録を止めて終了」の印が，いまのログオンより前のものかどうかを見分けるのに使う．
    /// <para>
    /// 取得できないときに別の時刻（PC の起動時刻など）で代用しない．
    /// ログオンより前の時刻で代用すると，前のログオンで書いた印が有効のままになり，
    /// 記録係が黙って起動しなくなるため．
    /// </para>
    /// </summary>
    public static DateTimeOffset? TryGetLogonTimeUtc()
    {
        if (!NativeMethods.WtsQuerySessionInformation(0, NativeMethods.WtsCurrentSession, NativeMethods.WtsSessionInfo, out var buffer, out var bytesReturned))
        {
            return null;
        }

        try
        {
            if (bytesReturned < LogonTimeOffset + sizeof(long))
            {
                return null;
            }

            var fileTime = Marshal.ReadInt64(buffer, LogonTimeOffset);
            return fileTime > 0 ? new DateTimeOffset(DateTime.FromFileTimeUtc(fileTime)) : null;
        }
        catch (ArgumentOutOfRangeException)
        {
            // 時刻として解釈できない値だった．
            return null;
        }
        finally
        {
            NativeMethods.WtsFreeMemory(buffer);
        }
    }
}
