using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>AI に遊ばせるゲームの候補（過去に遊んだゲームから選ぶ一覧）のテスト．ゲームは作りもの．</summary>
public class AiGameCandidatesTests
{
    private static Game Stored(
        long id, string value, string? name = null, GameKind kind = GameKind.Folder, string? platform = null,
        bool ignored = false, long? mergedInto = null) =>
        new(id, new GameKey(kind, value), name ?? value, platform, ignored, mergedInto, null);

    private static GameKey Folder(string value) => new(GameKind.Folder, value);

    // 統合元，今後記録しないもの，もう選んであるもの，タイトルを読めなかった仮のゲームは，候補にしない
    [Fact]
    public void Candidates_HideMergedSource_Ignored_Chosen_AndEmulatorPlaceholder()
    {
        Game[] games =
        [
            Stored(1, "Foo"),
            Stored(2, "FooOld", mergedInto: 1),
            Stored(3, "Muted", ignored: true),
            Stored(4, "Picked"),
            Stored(5, "PS2|?pcsx2", "PCSX2", GameKind.Emulator, "PS2"),
        ];

        var candidates = AiGameCandidates.From(games, [Folder("picked")]);

        Assert.Equal("Foo", Assert.Single(candidates).DisplayName);
    }

    // 名前の順に並べる（大文字小文字は，いまの言語の並びに従う）．エミュレータのゲームには印を付ける
    [Fact]
    public void Candidates_AreSortedByName_AndFlagEmulators()
    {
        Game[] games =
        [
            Stored(1, "PS2|SLPS-12345", "cherry", GameKind.Emulator, "PS2"),
            Stored(2, "Banana"),
            Stored(3, "apple"),
        ];

        var candidates = AiGameCandidates.From(games, []);

        Assert.Equal(["apple", "Banana", "cherry"], candidates.Select(candidate => candidate.DisplayName));
        Assert.Equal([false, false, true], candidates.Select(candidate => candidate.IsEmulator));
        Assert.Equal([null, null, "PS2"], candidates.Select(candidate => candidate.Platform));
        Assert.Equal(new GameKey(GameKind.Emulator, "PS2|SLPS-12345"), candidates[2].Key);
    }

    // 印は，統合でつながったゲームの全部に効くので，統合元を選んであれば，統合先も出さない
    [Fact]
    public void Candidates_HideTheWholeMergedGroupWhenOneIsChosen()
    {
        Game[] games = [Stored(1, "Foo"), Stored(2, "FooOld", mergedInto: 1), Stored(3, "Bar")];

        var candidates = AiGameCandidates.From(games, [Folder("FooOld")]);

        Assert.Equal("Bar", Assert.Single(candidates).DisplayName);
    }

    // 宣言で止めるゲームに選んだもの（統合でつながったゲームを含む）は，AI 用の候補にしない
    [Fact]
    public void From_ExcludesDeclaredGames_IncludingMerged()
    {
        Game[] games = [Stored(1, "Foo"), Stored(2, "FooOld", mergedInto: 1), Stored(3, "Bar"), Stored(4, "Baz")];

        var candidates = AiGameCandidates.From(games, [], [Folder("FooOld"), Folder("bar")]);

        Assert.Equal("Baz", Assert.Single(candidates).DisplayName);
    }
}
