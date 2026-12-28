namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>テストで共有するタイムゾーン．</summary>
public static class TestZones
{
    /// <summary>3 月の第 2 日曜の 2:00 に 1 時間進み，11 月の第 1 日曜の 2:00 に戻る（基準は UTC-8）．2026 年は 3/8 と 11/1．</summary>
    public static readonly TimeZoneInfo Minus8WithDst = TimeZoneInfo.CreateCustomTimeZone(
        "test-8", TimeSpan.FromHours(-8), "test-8", "test-8", "test-8-dst",
        [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday))]);
}
