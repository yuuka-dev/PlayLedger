namespace YuukaDev.PlayLedger.Core.Tests;

public class SessionCountingTests
{
    // 順位は，時間の多い順．同じなら始まりの早い順．それも同じなら ID の小さい順
    [Fact]
    public void Rank_OrdersByTimeThenEarlierStartThenId()
    {
        (long Id, TimeSpan Time, DateTimeOffset Start)[] rows =
        [
            (6, TimeSpan.FromHours(1), T("10:00:00")),     // ID だけが違う組
            (5, TimeSpan.FromHours(1), T("10:00:00")),
            (4, TimeSpan.FromHours(2), T("11:00:00")),     // 時間が同じで，始まりが違う組
            (3, TimeSpan.FromHours(2), T("09:00:00")),
            (1, TimeSpan.FromHours(3), T("08:00:00")),     // 時間が違う組（始まりと ID に関係なく，多いほうが上）
            (2, TimeSpan.FromHours(4), T("12:00:00")),
        ];

        var ranked = SessionCounting.Rank(rows, row => row.Time, row => row.Start, row => row.Id);

        Assert.Equal([2, 1, 3, 4, 5, 6], ranked.Select(row => row.Id));
    }
}
