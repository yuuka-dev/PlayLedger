namespace YuukaDev.PlayLedger.Core.Tests;

public class StreaksTests
{
    // 日が 1 つもなければ，長さ 0
    [Fact]
    public void Longest_Empty_IsZero() => Assert.Equal((0, 0), Streaks.Longest([]));

    // 遊んだ日がなければ，長さ 0
    [Fact]
    public void Longest_AllFalse_IsZero() => Assert.Equal((0, 0), Streaks.Longest([false, false, false]));

    // 遊んだ日が 1 日だけなら，長さ 1 と，その位置
    [Fact]
    public void Longest_SingleTrue_IsOne() => Assert.Equal((1, 1), Streaks.Longest([false, true, false]));

    // 同じ長さの並びが 2 つあれば，先のもの
    [Fact]
    public void Longest_TwoRunsOfTheSameLength_PicksTheEarlier() =>
        Assert.Equal((2, 1), Streaks.Longest([false, true, true, false, true, true]));

    // 列の終わりまで続く並びも，数える
    [Fact]
    public void Longest_RunAtTheEnd_IsFound() => Assert.Equal((3, 2), Streaks.Longest([true, false, true, true, true]));
}
