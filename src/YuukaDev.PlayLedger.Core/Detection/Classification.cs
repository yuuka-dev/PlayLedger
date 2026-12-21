using YuukaDev.PlayLedger.Core.Settings;
using YuukaDev.PlayLedger.Core.Steam;

namespace YuukaDev.PlayLedger.Core.Detection;

/// <summary>動いている exe を何として扱うか．</summary>
public abstract record Classification
{
    private Classification()
    {
    }

    /// <summary>記録しない．</summary>
    public sealed record Ignored : Classification;

    /// <summary>Steam のゲーム．</summary>
    public sealed record Steam(SteamApp App) : Classification;

    /// <summary>監視フォルダに置いたゲーム．</summary>
    public sealed record Folder(string GameName) : Classification;

    /// <summary>登録したエミュレータ．どのゲームかは，ウィンドウのタイトルから決める．</summary>
    public sealed record Emulator(EmulatorKind Kind) : Classification;
}
