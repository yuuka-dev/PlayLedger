namespace YuukaDev.PlayLedger.Core.Tests;

public class HighlightColorsTests
{
    // 候補が 7 本以下: 最初に上位に入った月の早い順に，番号を振る．同じ月なら，その月の 1 位が先
    [Fact]
    public void Assign_SevenOrFewerCandidates_NumbersThemInOrderOfAppearance()
    {
        // 1 月の上位は（位置 2，位置 0），2 月は（位置 0，位置 1）．位置 3 は，どの月の上位にも入らない
        var colors = HighlightColors.Assign([[2, 0], [0, 1]], gameCount: 4, seriesCount: 7);

        Assert.Equal(new int?[] { 1, 2, 0, null }, colors);
    }

    // 候補が 7 本以下の間は，月が進んでも，過ぎた月のゲームの番号は変わらない
    [Fact]
    public void Assign_AddingALaterBucket_KeepsTheEarlierNumbers()
    {
        var before = HighlightColors.Assign([[2, 3], [3, 4]], gameCount: 5, seriesCount: 7);
        var after = HighlightColors.Assign([[2, 3], [3, 4], [0, 1]], gameCount: 5, seriesCount: 7);

        Assert.Equal(new int?[] { null, null, 0, 1, 2 }, before);
        Assert.Equal(new int?[] { 3, 4, 0, 1, 2 }, after);
    }

    // 候補がちょうど 7 本なら，全部が色を持つ
    [Fact]
    public void Assign_SevenCandidates_ColorsAll()
    {
        var colors = HighlightColors.Assign([[6, 5], [4, 3], [2, 1], [0]], gameCount: 7, seriesCount: 7);

        Assert.Equal(new int?[] { 6, 5, 4, 3, 2, 1, 0 }, colors);
    }

    // 候補が 8 本なら，順位の高い 7 本だけが色を持つ．番号は，色を持つ 7 本の，登場した順
    [Fact]
    public void Assign_EightCandidates_ColorsTheSevenHighestRanked()
    {
        var colors = HighlightColors.Assign([[7, 6], [5, 4], [3, 2], [1, 0]], gameCount: 8, seriesCount: 7);

        Assert.Equal(new int?[] { 6, 5, 4, 3, 2, 1, 0, null }, colors);
    }

    // 上位に入ったゲームがなければ，色はどれにもない
    [Fact]
    public void Assign_NoCandidates_ColorsNothing()
    {
        var colors = HighlightColors.Assign([[], []], gameCount: 3, seriesCount: 7);

        Assert.Equal(new int?[] { null, null, null }, colors);
    }
}
