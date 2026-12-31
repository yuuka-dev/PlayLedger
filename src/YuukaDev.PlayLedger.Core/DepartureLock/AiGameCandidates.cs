using YuukaDev.PlayLedger.Core.Games;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>AI に遊ばせるゲームの候補 1 つ．</summary>
/// <param name="Key">ゲームの鍵．</param>
/// <param name="DisplayName">ゲームの名前．</param>
/// <param name="Platform">エミュレータの機種（PS2 など）．それ以外は null．</param>
/// <param name="IsEmulator">エミュレータのゲームか（出発の時刻の前に起動しておく必要がある）．</param>
public sealed record AiGameCandidate(GameKey Key, string DisplayName, string? Platform, bool IsEmulator);

/// <summary>過去に遊んだゲームから，AI に遊ばせるゲームの候補を作る．</summary>
public static class AiGameCandidates
{
    // エミュレータのタイトルを読めなかったときの仮のゲームの値に入る印（ActiveGameResolver が作る）．どのゲームか分からないので，候補にしない．
    private const string UnreadTitleMark = "|?";

    /// <summary>
    /// 候補を，名前の順に返す．統合元，「今後記録しない」にしたゲーム，もう選んであるゲーム（統合でつながったゲームを選んであるものを含む），
    /// 宣言で止めるゲームに選んだもの（同じく，つながったものを含む．両方は付けられない），エミュレータの仮のゲームは出さない．
    /// </summary>
    /// <param name="allGames">games 表の全部のゲーム．</param>
    /// <param name="chosen">いま AI 用の印があるゲームの鍵．</param>
    /// <param name="declared">宣言で止めるゲームに選んだ鍵．省けば，ない．</param>
    public static IReadOnlyList<AiGameCandidate> From(IReadOnlyList<Game> allGames, IReadOnlyList<GameKey> chosen, IReadOnlyList<GameKey>? declared = null)
    {
        // 印は統合でつながったゲームの全部に効くので，選んであるかは，止める役と同じ集合で見る．
        var marked = UntouchedSet.Build(chosen, allGames);
        var selected = DeclaredSet.Build(declared ?? [], [], allGames);

        return
        [
            .. allGames
                .Where(game => game.MergedIntoId is null && !game.Ignored && !marked.HasAi(game.Key)
                    && !selected.Games.Contains(game.Key, GameKeyComparer.Instance) && !IsUnreadTitle(game.Key))
                .Select(game => new AiGameCandidate(
                    game.Key, game.DisplayName, game.Platform, game.Key.Kind == GameKind.Emulator))
                .OrderBy(candidate => candidate.DisplayName, StringComparer.CurrentCulture),
        ];
    }

    private static bool IsUnreadTitle(GameKey key) =>
        key.Kind == GameKind.Emulator && key.Value.Contains(UnreadTitleMark, StringComparison.Ordinal);
}
