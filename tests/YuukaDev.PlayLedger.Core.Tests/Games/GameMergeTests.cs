namespace YuukaDev.PlayLedger.Core.Tests;

public class GameMergeTests
{
    private static Game Row(long id, long? mergedInto = null) =>
        new(id, new GameKey(GameKind.Folder, $"game-{id}"), $"game-{id}", null, false, mergedInto, null);

    /// <summary>一覧の中で，先頭のゲームから統合先をたどった先の ID．</summary>
    private static long Follow(params Game[] games) => GameMerge.Follow(games[0], games.ToDictionary(game => game.Id)).Id;

    // 統合していないゲームは，そのまま
    [Fact]
    public void Follow_NotMerged_ReturnsItself()
    {
        Assert.Equal(1, Follow(Row(1)));
    }

    // 1 段の統合は，統合先
    [Fact]
    public void Follow_OneStep_ReturnsTheTarget()
    {
        Assert.Equal(2, Follow(Row(1, mergedInto: 2), Row(2)));
    }

    // 2 段なら，いちばん先
    [Fact]
    public void Follow_TwoSteps_ReturnsTheLast()
    {
        Assert.Equal(3, Follow(Row(1, mergedInto: 2), Row(2, mergedInto: 3), Row(3)));
    }

    // 輪になっていても止まる（通ったゲームに戻る手前まで）
    [Fact]
    public void Follow_Cycle_Stops()
    {
        Assert.Equal(2, Follow(Row(1, mergedInto: 2), Row(2, mergedInto: 1)));
    }

    // 統合先の行がなければ，たどれたところまで
    [Fact]
    public void Follow_MissingTarget_StopsBeforeIt()
    {
        Assert.Equal(2, Follow(Row(1, mergedInto: 2), Row(2, mergedInto: 9)));
    }
}
