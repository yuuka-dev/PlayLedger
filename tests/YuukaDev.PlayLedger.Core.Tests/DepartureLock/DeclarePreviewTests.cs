using YuukaDev.PlayLedger.Core.DepartureLock;

namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>
/// 宣言の確認の窓に出す，出発と終わりの時刻の計算のテスト．設定は東京（日本時間は UTC より 9 時間進んでいる）で，ロックは 60 分．
/// </summary>
public class DeclarePreviewTests
{
    private const string Eastern = "Eastern Standard Time";

    /// <summary>2026 年 12 月の，日本の時刻．</summary>
    private static DateTimeOffset Jst(int day, int hour, int minute) =>
        new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(9)).ToUniversalTime();

    private static LockSettings Tokyo() => LockSettings.Empty("Tokyo Standard Time");

    // いまより後の時刻は，今日のその時刻
    [Fact]
    public void For_TimeLaterToday_IsToday()
    {
        var preview = DeclarePreviews.For(Tokyo(), new TimeOnly(17, 30), Jst(23, 10, 0));

        Assert.Equal(Jst(23, 17, 30), preview.DepartureUtc);
        Assert.Equal(Jst(23, 18, 30), preview.EndUtc);
        Assert.False(preview.EndsTomorrow);
        Assert.Equal(new TimeSpan(8, 30, 0), preview.Length);
    }

    // もう過ぎた時刻は，あすのその時刻
    [Fact]
    public void For_TimeAlreadyPassed_IsTomorrow()
    {
        var preview = DeclarePreviews.For(Tokyo(), new TimeOnly(17, 30), Jst(23, 17, 40));

        Assert.Equal(Jst(24, 17, 30), preview.DepartureUtc);
        Assert.Equal(Jst(24, 18, 30), preview.EndUtc);
        Assert.True(preview.EndsTomorrow);
    }

    // いまちょうどの時刻は，「いまより後」ではないので，あす
    [Fact]
    public void For_TimeEqualsNow_IsTomorrow()
    {
        var preview = DeclarePreviews.For(Tokyo(), new TimeOnly(17, 30), Jst(23, 17, 30));

        Assert.Equal(Jst(24, 17, 30), preview.DepartureUtc);
        Assert.Equal(new TimeSpan(25, 0, 0), preview.Length);
    }

    // 出発は今日でも，終わりが日をまたげば，「あす」に終わる
    [Fact]
    public void For_EndCrossesMidnight_EndsTomorrow()
    {
        var preview = DeclarePreviews.For(Tokyo(), new TimeOnly(23, 30), Jst(23, 22, 0));

        Assert.Equal(Jst(23, 23, 30), preview.DepartureUtc);
        Assert.Equal(Jst(24, 0, 30), preview.EndUtc);
        Assert.True(preview.EndsTomorrow);
    }

    // 終わりがちょうど 0:00 でも，日付は次の日
    [Fact]
    public void For_EndAtMidnight_EndsTomorrow() =>
        Assert.True(DeclarePreviews.For(Tokyo(), new TimeOnly(23, 0), Jst(23, 22, 0)).EndsTomorrow);

    // 夏時間で飛ばされる時刻（2027-03-14 の 02:30）は，あとの，最初に在る時刻（03:00 EDT = 07:00Z）
    [Fact]
    public void For_DaylightSavingGap_MovesForward()
    {
        var settings = LockSettings.Empty(Eastern);
        var now = new DateTimeOffset(2027, 3, 14, 5, 0, 0, TimeSpan.Zero);

        var preview = DeclarePreviews.For(settings, new TimeOnly(2, 30), now);

        Assert.Equal(new DateTimeOffset(2027, 3, 14, 7, 0, 0, TimeSpan.Zero), preview.DepartureUtc);
    }

    // 2 回ある時刻（2027-11-07 の 01:30）は，同じ日の曜日の回の始まりと，同じ瞬間（早いほう）
    [Fact]
    public void For_DaylightSavingOverlap_SameInstantAsSchedule()
    {
        var settings = LockSettings.Empty(Eastern) with
        {
            Weekly = new Dictionary<DayOfWeek, TimeOnly> { [DayOfWeek.Sunday] = new(1, 30) },
        };
        var now = new DateTimeOffset(2027, 11, 7, 4, 0, 0, TimeSpan.Zero);

        var preview = DeclarePreviews.For(settings, new TimeOnly(1, 30), now);

        Assert.Equal(LockSchedule.RoundOn(settings, new DateOnly(2027, 11, 7))!.StartUtc, preview.DepartureUtc);
        Assert.Equal(new DateTimeOffset(2027, 11, 7, 5, 30, 0, TimeSpan.Zero), preview.DepartureUtc);
    }

    // 長さは，設定のロックの長さ
    [Fact]
    public void For_UsesTheLockLength() =>
        Assert.Equal(
            Jst(23, 19, 0),
            DeclarePreviews.For(Tokyo() with { LockMinutes = 90 }, new TimeOnly(17, 30), Jst(23, 10, 0)).EndUtc);
}
