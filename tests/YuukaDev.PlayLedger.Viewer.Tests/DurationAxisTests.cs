using System.Globalization;
using YuukaDev.PlayLedger.Viewer.Charts;

namespace YuukaDev.PlayLedger.Viewer.Tests;

public sealed class DurationAxisTests
{
    /// <summary>目盛りの間隔の候補（細かい順）．軸の決まりそのものなので，テストにも同じ一覧を書いて，抜けや打ち間違いを見つける．</summary>
    private static readonly TimeSpan[] Steps =
    [
        .. new[] { 1, 2, 5, 10, 15, 30 }.Select(minutes => TimeSpan.FromMinutes(minutes)),
        .. new[] { 1, 2, 3, 4, 6, 8, 12, 24, 48 }.Select(hours => TimeSpan.FromHours(hours)),
        .. new[] { 100, 200, 500, 1000, 2000, 5000, 10000, 20000, 50000, 100000 }.Select(hours => TimeSpan.FromHours(hours)),
    ];

    // 線が 5 本以下になる，いちばん細かい間隔を選ぶ
    [Theory]
    [InlineData("08:30:00", "02:00:00", 5)]
    [InlineData("03:30:00", "01:00:00", 4)]
    [InlineData("05:00:00", "01:00:00", 5)]
    [InlineData("05:00:01", "02:00:00", 3)]
    [InlineData("00:45:00", "00:10:00", 5)]
    [InlineData("00:00:30", "00:01:00", 1)]
    [InlineData("1.02:00:00", "06:00:00", 5)]       // 26 時間（同時に動いたゲームがあると，1 日でも 24 時間を超える）
    [InlineData("2.13:00:00", "1.00:00:00", 3)]     // 61 時間 → 24 時間ごと
    [InlineData("12.12:00:00", "4.04:00:00", 3)]    // 300 時間 → 100 時間ごと
    [InlineData("00:00:00", "00:01:00", 1)]
    [InlineData("-00:01:00", "00:01:00", 1)]        // 負の値も，0 と同じ扱い
    public void For_PicksTheFinestStepWithAtMostFiveLines(string max, string step, int lines) =>
        Assert.Equal(
            (TimeSpan.Parse(step, CultureInfo.InvariantCulture), lines),
            DurationAxis.For(TimeSpan.Parse(max, CultureInfo.InvariantCulture)));

    // どの候補も，その 5 倍ちょうどまでは，その候補を使う（線は 5 本）
    [Fact]
    public void For_ExactlyFiveStepsOfEachCandidate_KeepsThatCandidate() =>
        Assert.All(Steps, step => Assert.Equal((step, 5), DurationAxis.For(TimeSpan.FromTicks(step.Ticks * 5))));

    // 5 倍を 1 ティックでも超えたら，次の（粗い）候補に移る
    [Fact]
    public void For_OneTickOverFiveSteps_MovesToTheNextCandidate()
    {
        for (var i = 0; i < Steps.Length - 1; i++)
        {
            var max = TimeSpan.FromTicks((Steps[i].Ticks * 5) + 1);
            var next = Steps[i + 1];
            var lines = (int)((max.Ticks + next.Ticks - 1) / next.Ticks);

            Assert.Equal((next, lines), DurationAxis.For(max));
        }
    }

    // いちばん粗い候補でも 5 本に収まらないほど大きい値（約 57 年ぶんを超える）は，いちばん粗い候補のまま，線を増やす（例外にしない）
    [Fact]
    public void For_BeyondTheCoarsestCandidate_UsesItWithMoreLines() =>
        Assert.Equal((TimeSpan.FromHours(100_000), 10), DurationAxis.For(TimeSpan.FromHours(1_000_000)));
}
