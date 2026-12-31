using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

public class DeclaredSetTests
{
    private const string Pcsx2 = @"E:\Emu\pcsx2-qt.exe";

    private static GameKey Folder(string value) => new(GameKind.Folder, value);

    private static GameKey Steam(string value) => new(GameKind.Steam, value);

    private static GameKey Emulator(string value) => new(GameKind.Emulator, value);

    private static Game Row(long id, GameKey key, long? mergedInto = null) =>
        new(id, key, key.Value, null, false, mergedInto, null);

    // 統合でつながったゲームのどれかを選ぶと（統合元でも統合先でも），つながった全部の鍵が入る
    [Theory]
    [InlineData("Target")]
    [InlineData("Source")]
    [InlineData("Other")]
    public void Build_MergedGames_AllKeysAreIn(string selected)
    {
        var set = DeclaredSet.Build(
            [Folder(selected)], [],
            [
                Row(1, Folder("Target")),
                Row(2, Folder("Source"), mergedInto: 1),
                Row(3, Folder("Other"), mergedInto: 2),
                Row(4, Folder("Apart")),
            ]);

        Assert.True(set.Contains(Folder("Target")));
        Assert.True(set.Contains(Folder("Source")));
        Assert.True(set.Contains(Folder("Other")));
        Assert.False(set.Contains(Folder("Apart")));
        Assert.Equal(3, set.Games.Count);
    }

    // 統合が輪になっていても，1 つの組になる
    [Fact]
    public void Build_MergeCycle_IsOneGroup()
    {
        var set = DeclaredSet.Build(
            [Folder("A")], [], [Row(1, Folder("A"), mergedInto: 2), Row(2, Folder("B"), mergedInto: 1)]);

        Assert.True(set.Contains(Folder("B")));
        Assert.Equal(2, set.Games.Count);
    }

    // games 表にない鍵は，その鍵だけが入る
    [Fact]
    public void Build_KeyNotInGamesTable_IsKept()
    {
        var set = DeclaredSet.Build([Steam("1234560")], [], [Row(1, Folder("Foo"))]);

        Assert.Equal([Steam("1234560")], set.Games);
        Assert.False(set.IsEmpty);
    }

    // 何も選んでいなければ，空
    [Fact]
    public void Build_NothingSelected_IsEmpty()
    {
        var set = DeclaredSet.Build([], [], [Row(1, Folder("Foo"))]);

        Assert.True(set.IsEmpty);
        Assert.False(set.Contains(Folder("Foo")));
    }

    // エミュレータの exe の場所は，そろえて持つ
    [Fact]
    public void Build_NormalizesEmulatorPaths()
    {
        var set = DeclaredSet.Build([], ["E:/Emu/pcsx2-qt.exe", Pcsx2], []);

        Assert.Equal([Pcsx2], set.EmulatorExes);
        Assert.False(set.IsEmpty);
    }

    // エミュレータは，exe の場所で当てる（大文字小文字は区別しない）
    [Fact]
    public void Contains_Emulator_MatchesByExePath_IgnoringCase()
    {
        var set = DeclaredSet.Build([], [Pcsx2], []);

        Assert.True(set.Contains(Emulator(@"e:\emu\PCSX2-QT.EXE")));
        Assert.False(set.Contains(Emulator(@"E:\Emu\dolphin.exe")));
        Assert.False(set.Contains(Folder(Pcsx2)));
    }

    // タイトルから作ったエミュレータのゲームの鍵は，選んだゲームに入っていても当たらない
    [Fact]
    public void Contains_EmulatorGameKeyOfTitle_IsFalse()
    {
        var title = Emulator("PS2|Foo");
        var set = DeclaredSet.Build([Folder("Foo")], [Pcsx2], [Row(1, Folder("Foo")), Row(2, title, mergedInto: 1)]);

        Assert.False(set.Contains(title));
    }

    // 合わせた集合は両方を持ち，重ならない（大文字小文字は区別しない）
    [Fact]
    public void Union_HasBoth_NoDuplicates()
    {
        var first = new DeclaredSet([Folder("Foo"), Steam("1")], [Pcsx2]);
        var second = new DeclaredSet([Folder("FOO"), Folder("Bar")], [@"e:\emu\pcsx2-qt.exe", @"E:\Emu\dolphin.exe"]);

        var union = first.Union(second);

        Assert.Equal([Folder("Foo"), Steam("1"), Folder("Bar")], union.Games);
        Assert.Equal([Pcsx2, @"E:\Emu\dolphin.exe"], union.EmulatorExes);
    }
}
