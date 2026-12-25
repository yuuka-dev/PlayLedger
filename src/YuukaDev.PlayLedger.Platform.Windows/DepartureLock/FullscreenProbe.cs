using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Platform.Windows.DepartureLock;

/// <summary>前面が排他の全画面かを，Windows の「利用者の状態」で調べる．</summary>
public sealed class FullscreenProbe : IFullscreenProbe
{
    /// <inheritdoc />
    public bool IsExclusiveFullscreen() =>
        // 調べられなければ（HRESULT が失敗），全画面とは言わない．
        NativeMethods.SHQueryUserNotificationState(out var state) >= 0
        && state == NativeMethods.QunsRunningD3dFullScreen;
}
