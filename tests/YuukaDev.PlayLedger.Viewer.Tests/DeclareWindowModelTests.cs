using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Localization;
using YuukaDev.PlayLedger.Viewer.Declare;
using static YuukaDev.PlayLedger.Viewer.Tests.SettingsTestData;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 宣言の確認の窓の裏側のテスト．時刻は日本時間（<c>Jst</c>）で書く．2026-12-31 は木曜，2027-01-01 は金曜．
/// ロックの長さは 60 分（指定しなければ）．
/// </summary>
public sealed class DeclareWindowModelTests
{
    private static readonly TimeZoneInfo Tokyo = TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time");

    private static DateTimeOffset Jst(int day, int hour, int minute, int second = 0) =>
        new DateTimeOffset(2026, 12, day, hour, minute, second, TimeSpan.FromHours(9)).ToUniversalTime();

    /// <summary>テストから進められる「いま」．</summary>
    private sealed class Clock(DateTimeOffset now)
    {
        public DateTimeOffset Now { get; set; } = now;
    }

    /// <summary>窓に渡すもの．終わりの時刻は，ボタンの裏側と同じに，日本時間の時差で持たせる．</summary>
    private static DeclareDialogRequest Request(Clock clock, TimeOnly? defaultDeparture = null, int lockMinutes = 60)
    {
        var settings = LockSettings.Empty(Tokyo.Id) with { LockMinutes = lockMinutes };
        return new DeclareDialogRequest(defaultDeparture, ["フー"], departure =>
        {
            var preview = DeclarePreviews.For(settings, departure, clock.Now);
            return preview with { EndUtc = TimeZoneInfo.ConvertTime(preview.EndUtc, Tokyo) };
        });
    }

    private static DeclareWindowModel Model(DeclareDialogRequest request) => new(request, Ja, new DisplayFormat(Ja));

    // 全角で打った時刻も読めて，終わりの日付と時刻と長さが出る
    [Fact]
    public void TimeText_FullWidth_IsRead_As1730()
    {
        var model = Model(Request(new Clock(Jst(31, 9, 10))));

        model.TimeText = "１７：３０";

        Assert.Equal(new TimeOnly(17, 30), model.Departure);
        Assert.True(model.CanConfirm);
        Assert.False(model.EndsTomorrow);
        Assert.Equal("いまから 2026-12-31（木） 18:30 まで（これから 9 時間 20 分），次のゲームを始められません．", model.PreviewText);
    }

    // 読めない文字の間は，宣言できず，終わりの文も出さない
    [Theory]
    [InlineData("abc")]
    [InlineData("24:00")]
    [InlineData("17:")]
    public void TimeText_Unreadable_CannotConfirm_NoPreview(string text)
    {
        var model = Model(Request(new Clock(Jst(31, 9, 10)), new TimeOnly(17, 30)));

        model.TimeText = text;

        Assert.False(model.CanConfirm);
        Assert.Null(model.Departure);
        Assert.Null(model.PreviewText);
        Assert.False(model.EndsTomorrow);
    }

    // 空の欄では，宣言できない（既定の時刻がなければ，はじめから空）
    [Fact]
    public void TimeText_Empty_CannotConfirm()
    {
        var model = Model(Request(new Clock(Jst(31, 9, 10))));

        Assert.Equal(string.Empty, model.TimeText);
        Assert.False(model.CanConfirm);
        Assert.Null(model.Departure);
        Assert.Null(model.PreviewText);
    }

    // 既定の出発の時刻は，HH:mm で欄に入り，はじめから宣言できる．選んだゲームの名前も渡る
    [Fact]
    public void Default_IsShownAsHHmm()
    {
        var model = Model(Request(new Clock(Jst(31, 6, 0)), new TimeOnly(7, 5)));

        Assert.Equal("07:05", model.TimeText);
        Assert.Equal(new TimeOnly(7, 5), model.Departure);
        Assert.True(model.CanConfirm);
        Assert.Equal(["フー"], model.GameNames);
    }

    // 過ぎた時刻は，あすのその時刻として読み，「あす」の文にして，目立たせる印を立てる
    [Fact]
    public void Preview_Tomorrow_UsesTomorrowText_AndFlag()
    {
        var model = Model(Request(new Clock(Jst(31, 9, 10))));

        model.TimeText = "9:00";

        Assert.True(model.EndsTomorrow);
        Assert.Equal("いまから，あす 2027-01-01（金） 10:00 まで（これから 24 時間 50 分），次のゲームを始められません．", model.PreviewText);
    }

    // 終わりが，あすよりも先の日になるときは，「あす」とは書かない（日付はそのまま出し，目立たせる）
    [Fact]
    public void Preview_EndsTheDayAfterTomorrow_DoesNotSayTomorrow()
    {
        var model = Model(Request(new Clock(Jst(31, 23, 0)), lockMinutes: 180));

        model.TimeText = "22:00";

        Assert.True(model.EndsTomorrow);
        Assert.Equal("いまから 2027-01-02（土） 01:00 まで（これから 26 時間 0 分），次のゲームを始められません．", model.PreviewText);
    }

    // 長さは，分を切り上げる（設定の節の「残り」とそろえる）
    [Fact]
    public void Preview_Length_RoundsUpToMinutes()
    {
        var model = Model(Request(new Clock(Jst(31, 9, 10, 30))));

        model.TimeText = "17:30";

        Assert.Contains("これから 9 時間 20 分", model.PreviewText, StringComparison.Ordinal);
    }

    // 欄を打ち替えると，終わりの文，目立たせる印，宣言できるかが，変わったことを知らせる
    [Fact]
    public void TimeText_Changed_RaisesTheDependentProperties()
    {
        var model = Model(Request(new Clock(Jst(31, 9, 10))));
        var raised = new List<string?>();
        model.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        model.TimeText = "9:00";

        Assert.Contains(nameof(DeclareWindowModel.PreviewText), raised);
        Assert.Contains(nameof(DeclareWindowModel.EndsTomorrow), raised);
        Assert.Contains(nameof(DeclareWindowModel.CanConfirm), raised);
        Assert.Contains(nameof(DeclareWindowModel.Departure), raised);
    }

    // 窓を開いている間に打った時刻が過ぎて，出発があすに替わったら，1 回目の「宣言する」では決めずに，新しい終わりを見せる
    [Fact]
    public void Confirm_DepartureMovedToTheNextDay_DoesNotConfirm_AndShowsTheNewPreview()
    {
        var clock = new Clock(Jst(31, 17, 29, 59));
        var model = Model(Request(clock, new TimeOnly(17, 30)));
        Assert.False(model.EndsTomorrow);

        clock.Now = Jst(31, 17, 30);

        Assert.False(model.Confirm());
        Assert.True(model.EndsTomorrow);
        Assert.Contains("あす 2027-01-01（金） 18:30", model.PreviewText, StringComparison.Ordinal);
        Assert.True(model.Confirm());
    }

    // 出発の瞬間が変わらなければ，時間がたっていても決まる
    [Fact]
    public void Confirm_SameDeparture_Confirms()
    {
        var clock = new Clock(Jst(31, 9, 10));
        var model = Model(Request(clock, new TimeOnly(17, 30)));

        clock.Now = Jst(31, 9, 40);

        Assert.True(model.Confirm());
        Assert.Contains("これから 8 時間 50 分", model.PreviewText, StringComparison.Ordinal);
    }

    // 時刻を読めない間は，決まらない
    [Fact]
    public void Confirm_Unreadable_DoesNotConfirm()
    {
        var model = Model(Request(new Clock(Jst(31, 9, 10))));

        Assert.False(model.Confirm());
    }
}
