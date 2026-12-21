using System.Collections.Frozen;

namespace YuukaDev.PlayLedger.Core.Steam;

/// <summary>Steam まわりの既定値．</summary>
public static class SteamDefaults
{
    /// <summary>
    /// ゲームではないので記録しない appid．
    /// 228980 は Steamworks Common Redistributables（ゲームの起動時に走るランタイムのインストーラー）．
    /// </summary>
    public static IReadOnlySet<string> IgnoredAppIds { get; } = new[] { "228980" }.ToFrozenSet();
}
