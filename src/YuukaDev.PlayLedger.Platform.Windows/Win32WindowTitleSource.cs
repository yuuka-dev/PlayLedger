using YuukaDev.PlayLedger.Core.Detection;

namespace YuukaDev.PlayLedger.Platform.Windows;

/// <summary>
/// Windows から，プロセスが持つウィンドウのタイトルを読む．
/// メインウィンドウだけでなく，見えているトップレベルウィンドウをすべて見る
/// （Dolphin や RPCS3 は，ゲームを別のウィンドウに出すため）．
/// </summary>
public sealed class Win32WindowTitleSource : IWindowTitleSource
{
    /// <inheritdoc />
    public IReadOnlyList<string>? GetTitles(int pid)
    {
        var titles = new List<string>();

        // ネイティブ側から呼び戻される．例外を外へ出さないよう，失敗しうる処理は置かない．
        NativeMethods.EnumWindowsProc callback = (hwnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out var owner);
            if (owner == (uint)pid && NativeMethods.IsWindowVisible(hwnd))
            {
                var length = NativeMethods.GetWindowTextLength(hwnd);
                if (length > 0)
                {
                    var buffer = new char[length + 1];
                    var copied = NativeMethods.GetWindowText(hwnd, buffer, buffer.Length);
                    if (copied > 0)
                    {
                        titles.Add(new string(buffer, 0, copied));
                    }
                }
            }

            return true;
        };

        var succeeded = NativeMethods.EnumWindows(callback, 0);
        GC.KeepAlive(callback);
        return succeeded ? titles : null;
    }
}
