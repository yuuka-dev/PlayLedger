using YuukaDev.PlayLedger.Core.Detection;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Settings;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>宣言で止めるものの候補 1 つ．ゲームなら <paramref name="Game"/>，エミュレータなら <paramref name="EmulatorExe"/> だけが入る．</summary>
/// <param name="Game">ゲームの鍵（Steam と監視フォルダ）．</param>
/// <param name="EmulatorExe">エミュレータの exe の場所（<c>PathNormalizer.Normalize</c> した形）．</param>
/// <param name="DisplayName">画面に出す名前．</param>
/// <param name="Platform">エミュレータの機種（PS2 など）．それ以外は null．</param>
public sealed record DeclaredCandidate(GameKey? Game, string? EmulatorExe, string DisplayName, string? Platform);

/// <summary>過去に遊んだゲームと，登録したエミュレータから，宣言で止めるものの候補を作る．</summary>
public static class DeclaredGameCandidates
{
    /// <summary>
    /// 候補を返す．ゲームが先，エミュレータが後で，それぞれ名前の順．
    /// ゲームは，Steam と監視フォルダのもの．統合元，「今後記録しない」にしたもの，もう選んであるもの，AI 用の印があるもの（後の 2 つは，
    /// 統合でつながったゲームを含む）は出さない．エミュレータは，登録したもののうち，まだ選んでいないもの．
    /// 絶対パスでない登録は，設定に保存できないので，出さない．種類が分からない登録は，止める役が対象にしない（選んでも止まらない）ので，出さない．
    /// 同じ exe を 2 つ以上登録してあれば，記録係と同じく，あとの登録の種類で見る．
    /// </summary>
    /// <param name="allGames">games 表の全部のゲーム．</param>
    /// <param name="emulators">記録の設定の，登録したエミュレータ．</param>
    /// <param name="settings">いまの出発ロックの設定．</param>
    /// <param name="customKinds">記録の設定の，足したエミュレータの種類（名前と機種を引く）．省けば，用意してある種類だけで引く．</param>
    public static IReadOnlyList<DeclaredCandidate> From(
        IReadOnlyList<Game> allGames, IReadOnlyList<EmulatorRegistration> emulators, LockSettings settings,
        IReadOnlyList<EmulatorKind>? customKinds = null)
    {
        // 印も選びも，統合でつながったゲームの全部に効くので，止める役と同じ集合で見る．
        var marked = UntouchedSet.Build(settings.AiGames, allGames);
        var declared = DeclaredSet.Build(settings.DeclaredGames, settings.DeclaredEmulators, allGames);

        var games = allGames
            .Where(game => game.Key.Kind is GameKind.Steam or GameKind.Folder
                && game.MergedIntoId is null
                && !game.Ignored
                && !marked.HasAi(game.Key)
                && !declared.Contains(game.Key))
            .Select(game => new DeclaredCandidate(game.Key, null, game.DisplayName, game.Platform))
            .OrderBy(candidate => candidate.DisplayName, StringComparer.CurrentCulture);

        // 種類の引き方は，記録係と同じ（用意してある種類が先）．
        var kinds = RecorderSettings.Default with { CustomEmulatorKinds = customKinds ?? [] };
        var exes = emulators
            .Where(emulator => Path.IsPathFullyQualified(emulator.ExePath))
            .Select(emulator => (Exe: PathNormalizer.Normalize(emulator.ExePath), Kind: kinds.FindKind(emulator.KindId)))
            .GroupBy(emulator => emulator.Exe, StringComparer.OrdinalIgnoreCase)
            .Select(sameExe => sameExe.Last())
            .Where(emulator => emulator.Kind is not null && !declared.EmulatorExes.Contains(emulator.Exe, StringComparer.OrdinalIgnoreCase))
            .Select(emulator => new DeclaredCandidate(
                null, emulator.Exe, EmulatorName(emulator.Kind!.DisplayName, emulator.Exe), emulator.Kind.Platform))
            .OrderBy(candidate => candidate.DisplayName, StringComparer.CurrentCulture);

        return [.. games, .. exes];
    }

    /// <summary>
    /// 宣言で止めるものに選んである，ゲームとエミュレータの名前（確認の窓に出す）．ゲームが先，エミュレータが後で，それぞれ保存されている順．
    /// 統合でつながったゲームは，統合先の名前 1 つにまとめる（games 表にない鍵は，鍵の値）．
    /// エミュレータの名前は候補と同じ作り方で，登録から名前を引けないものは，exe の場所．
    /// </summary>
    /// <param name="allGames">games 表の全部のゲーム．</param>
    /// <param name="emulators">記録の設定の，登録したエミュレータ．</param>
    /// <param name="settings">いまの出発ロックの設定．</param>
    /// <param name="customKinds">記録の設定の，足したエミュレータの種類．省けば，用意してある種類だけで引く．</param>
    public static IReadOnlyList<string> SelectedNames(
        IReadOnlyList<Game> allGames, IReadOnlyList<EmulatorRegistration> emulators, LockSettings settings,
        IReadOnlyList<EmulatorKind>? customKinds = null)
    {
        var byId = allGames.ToDictionary(game => game.Id);
        var games = settings.DeclaredGames
            .Select(key => allGames.FirstOrDefault(game => GameKeyComparer.Instance.Equals(game.Key, key)) is { } found
                ? GameMerge.Follow(found, byId)
                : new Game(0, key, key.Value, null, false, null, null))
            .DistinctBy(game => game.Key, GameKeyComparer.Instance)
            .Select(game => game.DisplayName);

        // 何も選んでいない設定で候補を作ると，登録の全部の名前が引ける．
        var names = From([], emulators, LockSettings.Empty(settings.TimeZoneId), customKinds)
            .ToDictionary(candidate => candidate.EmulatorExe!, candidate => candidate.DisplayName, StringComparer.OrdinalIgnoreCase);
        var exes = settings.DeclaredEmulators
            .Select(exe => names.GetValueOrDefault(PathNormalizer.Normalize(exe), exe));

        return [.. games, .. exes];
    }

    /// <summary>エミュレータの名前．種類の名前と，exe のファイル名（同じ種類を 2 つ登録していても，見分けられるように）．</summary>
    /// <param name="kindName">種類の表示名．</param>
    /// <param name="exePath">exe の場所．</param>
    public static string EmulatorName(string kindName, string exePath) => $"{kindName}（{Path.GetFileName(exePath)}）";
}
