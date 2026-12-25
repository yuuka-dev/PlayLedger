using YuukaDev.PlayLedger.Viewer.Settings;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>画面に打った時刻と日付の読み方のテスト．</summary>
public sealed class TimeTextTests
{
    // 日本語入力の全角の数字とコロン，前後の全角の空白があっても読める
    [Theory]
    [InlineData("１７：３０", 17, 30)]
    [InlineData("　9:05　", 9, 5)]
    [InlineData("09:05", 9, 5)]
    [InlineData("0:00", 0, 0)]
    [InlineData("23:59", 23, 59)]
    public void TimeText_FullWidth_IsAccepted(string input, int hour, int minute)
    {
        Assert.True(TimeText.TryParseTime(input, out var time));
        Assert.Equal(new TimeOnly(hour, minute), time);
    }

    // 空（空白だけを含む）は，成功して「なし」
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("　")]
    public void TimeText_Empty_IsNone(string input)
    {
        Assert.True(TimeText.TryParseTime(input, out var time));
        Assert.Null(time);
    }

    // 時刻の形でないものは読まない
    [Theory]
    [InlineData("abc")]
    [InlineData("1730")]
    [InlineData("17:3")]
    [InlineData("17:30:00")]
    [InlineData("17時30分")]
    [InlineData("-1:00")]
    public void TimeText_Garbage_Fails(string input)
    {
        Assert.False(TimeText.TryParseTime(input, out var time));
        Assert.Null(time);
    }

    // 時刻の範囲の外は読まない（24:00 は 0:00 にしない）
    [Theory]
    [InlineData("25:00")]
    [InlineData("24:00")]
    [InlineData("12:60")]
    public void TimeText_25Hours_Fails(string input)
    {
        Assert.False(TimeText.TryParseTime(input, out var time));
        Assert.Null(time);
    }

    // 日付は，全角とスラッシュでも読める
    [Theory]
    [InlineData("２０２６／１２／２７", 2026, 12, 27)]
    [InlineData("2026-12-27", 2026, 12, 27)]
    [InlineData("2026/1/5", 2026, 1, 5)]
    [InlineData("　2026-12-27 ", 2026, 12, 27)]
    public void TimeText_Date_FullWidthAndSlashes(string input, int year, int month, int day)
    {
        Assert.True(TimeText.TryParseDate(input, out var date));
        Assert.Equal(new DateOnly(year, month, day), date);
    }

    // ない日付，空，日付の形でないものは読まない
    [Theory]
    [InlineData("2026-02-30")]
    [InlineData("")]
    [InlineData("12/27")]
    [InlineData("26-12-27")]
    [InlineData("きょう")]
    public void TimeText_Date_Invalid_Fails(string input) => Assert.False(TimeText.TryParseDate(input, out _));
}
