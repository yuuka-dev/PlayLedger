using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Settings;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>宣言で止めるゲーム・エミュレータの候補のテスト．ゲームと exe の場所は作りもの．</summary>
public class DeclaredGameCandidatesTests
{
    private const string Pcsx2 = @"E:\Emu\pcsx2-qt.exe";

    private static Game Stored(
        long id, string value, string? name = null, GameKind kind = GameKind.Folder, string? platform = null,
        bool ignored = false, long? mergedInto = null) =>
        new(id, new GameKey(kind, value), name ?? value, platform, ignored, mergedInto, null);

    private static GameKey Folder(string value) => new(GameKind.Folder, value);

    private static LockSettings Settings() => LockSettings.Empty("Tokyo Standard Time");

    private static IReadOnlyList<string> Names(IEnumerable<DeclaredCandidate> candidates) =>
        [.. candidates.Select(candidate => candidate.DisplayName)];

    // 統合元，今後記録しないもの，エミュレータのゲームは，候補にしない．Steam と監視フォルダのゲームは出す
    [Fact]
    public void From_ExcludesMergedSources_Ignored_EmulatorGames()
    {
        Game[] games =
        [
            Stored(1, "Foo"),
            Stored(2, "FooOld", mergedInto: 1),
            Stored(3, "Muted", ignored: true),
            Stored(4, "PS2|SLPS-12345", "エミュのゲーム", GameKind.Emulator, "PS2"),
            Stored(5, "620", "Steam のゲーム", GameKind.Steam),
        ];

        var candidates = DeclaredGameCandidates.From(games, [], Settings());

        Assert.Equal(["Foo", "Steam のゲーム"], Names(candidates).Order(StringComparer.Ordinal));
        Assert.All(candidates, candidate => Assert.Null(candidate.EmulatorExe));
        Assert.Contains(candidates, candidate => candidate.Game == new GameKey(GameKind.Steam, "620"));
    }

    // もう選んであるもの（統合でつながったゲームを選んであるものを含む）は，出さない．大文字小文字は区別しない
    [Fact]
    public void From_ExcludesAlreadyDeclared_IncludingMerged()
    {
        Game[] games = [Stored(1, "Foo"), Stored(2, "FooOld", mergedInto: 1), Stored(3, "Bar"), Stored(4, "Baz")];
        var settings = Settings() with { DeclaredGames = [Folder("fooold"), Folder("BAR")] };

        Assert.Equal(["Baz"], Names(DeclaredGameCandidates.From(games, [], settings)));
    }

    // AI 用の印があるもの（統合でつながったゲームに印があるものを含む）は，出さない
    [Fact]
    public void From_ExcludesAiMarked_IncludingMerged()
    {
        Game[] games = [Stored(1, "Foo"), Stored(2, "FooOld", mergedInto: 1), Stored(3, "Bar"), Stored(4, "Baz")];
        var settings = Settings() with { AiGames = [Folder("FooOld"), Folder("Bar")] };

        Assert.Equal(["Baz"], Names(DeclaredGameCandidates.From(games, [], settings)));
    }

    // 登録したエミュレータのうち，まだ選んでいないものを出す．名前は，種類の表示名と exe の名前．場所は，そろえて持つ
    [Fact]
    public void From_ListsRegisteredEmulators_NotYetDeclared()
    {
        EmulatorRegistration[] emulators =
        [
            new("E:/Emu/pcsx2-qt.exe", "pcsx2-qt"),
            new(@"E:\Emu\ppsspp.exe", "ppsspp"),
            new(@"E:\Emu\my.exe", "mine"),
        ];
        var settings = Settings() with { DeclaredEmulators = [@"E:\EMU\PPSSPP.exe"] };
        EmulatorKind[] custom = [new("mine", "自作エミュ", "MY", "(?<title>.+)")];

        var candidates = DeclaredGameCandidates.From([], emulators, settings, custom);

        Assert.Equal(
            [
                new DeclaredCandidate(null, Pcsx2, "PCSX2（Qt 版）（pcsx2-qt.exe）", "PS2"),
                new DeclaredCandidate(null, @"E:\Emu\my.exe", "自作エミュ（my.exe）", "MY"),
            ],
            candidates.OrderBy(candidate => candidate.EmulatorExe == Pcsx2 ? 0 : 1));
    }

    // 種類が分からない登録と，絶対パスでない登録は，出さない．同じ exe の登録は 1 つにまとめ，あとの登録の種類で見る（記録係と同じ）
    [Fact]
    public void From_Emulators_UnknownKind_Duplicate_Relative()
    {
        EmulatorRegistration[] emulators =
        [
            new(@"E:\Emu\unknown.exe", "nazo"),
            new(@"E:\Emu\x.exe", "nazo"),
            new(@"E:\Emu\x.exe", "ppsspp"),
            new(@"E:\Emu\y.exe", "ppsspp"),
            new(@"e:\emu\Y.exe", "nazo"),
            new(@"emu\relative.exe", "ppsspp"),
        ];

        var candidate = Assert.Single(DeclaredGameCandidates.From([], emulators, Settings()));

        Assert.Equal("PPSSPP（x.exe）", candidate.DisplayName);
        Assert.Equal(@"E:\Emu\x.exe", candidate.EmulatorExe);
    }

    // ゲームが先，エミュレータが後．それぞれ名前の順
    [Fact]
    public void From_OrdersGamesThenEmulators_ByName()
    {
        Game[] games = [Stored(1, "cherry"), Stored(2, "apple"), Stored(3, "Banana")];
        EmulatorRegistration[] emulators = [new(@"E:\Emu\ppsspp.exe", "ppsspp"), new(@"E:\Emu\desmume.exe", "desmume")];

        var candidates = DeclaredGameCandidates.From(games, emulators, Settings());

        Assert.Equal(
            ["apple", "Banana", "cherry", "DeSmuME（desmume.exe）", "PPSSPP（ppsspp.exe）"], Names(candidates));
    }

    // 選んだものの名前は，ゲーム，エミュレータの順．統合でつながったゲームは，統合先の名前 1 つにまとめる
    [Fact]
    public void SelectedNames_MergedGames_ShowTheRepresentativeOnce()
    {
        Game[] games = [Stored(1, "Foo", "フー"), Stored(2, "FooOld", "昔のフー", mergedInto: 1), Stored(3, "Bar", "バー")];
        var settings = Settings() with
        {
            DeclaredGames = [Folder("FooOld"), Folder("Bar"), Folder("Foo")],
            DeclaredEmulators = ["E:/Emu/pcsx2-qt.exe"],
        };

        var names = DeclaredGameCandidates.SelectedNames(games, [new(Pcsx2, "pcsx2-qt")], settings);

        Assert.Equal(["フー", "バー", "PCSX2（Qt 版）（pcsx2-qt.exe）"], names);
    }

    // games 表にないゲームは鍵の値で，登録していないエミュレータは exe の場所で出す
    [Fact]
    public void SelectedNames_UnknownGameAndUnregisteredEmulator_ShowTheStoredValue()
    {
        var settings = Settings() with { DeclaredGames = [Folder("Gone")], DeclaredEmulators = [Pcsx2] };

        Assert.Equal(["Gone", Pcsx2], DeclaredGameCandidates.SelectedNames([], [], settings));
    }
}
