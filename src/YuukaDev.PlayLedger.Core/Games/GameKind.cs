namespace YuukaDev.PlayLedger.Core.Games;

/// <summary>ゲームをどこから見つけたか．値はデータベースに保存するので変えない．</summary>
public enum GameKind
{
    /// <summary>Steam のライブラリにあるゲーム．</summary>
    Steam = 0,

    /// <summary>監視フォルダに置いたゲーム．</summary>
    Folder = 1,

    /// <summary>エミュレータで動かしたゲーム．</summary>
    Emulator = 2,
}
