using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.Viewer;

/// <summary>ゲームの名前の横に出す札．日の画面と，週・月の画面が，同じ決まりで引く．</summary>
internal static class GameTag
{
    /// <summary>札の文字．Steam は「Steam」，エミュレータは機種，フォルダ置きは null（出さない）．</summary>
    /// <param name="game">札を引くゲーム．</param>
    /// <param name="text">画面に出す文言．</param>
    public static string? Of(Game game, Localizer text) => game.Key.Kind switch
    {
        GameKind.Steam => text["viewer.tag.steam"],
        GameKind.Emulator => game.Platform,
        _ => null,
    };
}
