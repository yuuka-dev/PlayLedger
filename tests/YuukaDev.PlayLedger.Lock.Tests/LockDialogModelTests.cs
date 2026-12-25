using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.DepartureLock.Tests;

public class LockDialogModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 11, 0, 0, TimeSpan.Zero);
    private static readonly Localizer Japanese = Localizer.Load(Languages.Japanese);
    private static readonly TimeZoneInfo Tokyo = TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time");

    // 出すものがなければ，見えない
    [Fact]
    public void Model_None_IsNotVisible()
    {
        var content = LockDialogModel.For(View(DialogMode.None, games: []), Now, Japanese);

        Assert.False(content.Visible);
    }

    // ロック中は，止めたゲーム，残り時間，「1 分」のボタン，2 つの注意書きを出して，最前面にする
    [Fact]
    public void Model_Locked_ShowsGames_Remaining_AndMinuteButton()
    {
        var content = LockDialogModel.For(
            View(DialogMode.Locked, roundEnd: Now + new TimeSpan(0, 52, 10)), Now, Japanese);

        Assert.True(content.Visible);
        Assert.True(content.TopMost);
        Assert.Equal("出発の時刻です．ゲームを止めました．", content.Heading);
        Assert.Equal(["Foo"], content.GameNames);
        Assert.Equal("ロックの残り 52:10", content.RemainingText);
        Assert.Equal("1 分以内にセーブして終了する（残り 3 回）", content.MinuteButtonText);
        Assert.Null(content.MinuteNote);
        Assert.Empty(content.ResumeButtons);
        Assert.Equal(
            ["PC を終了するときは，いったん戻して，ふつうに終われるようにします．", "書き込みの途中だったセーブは，壊れることがあります．"],
            content.Notes);
    }

    // 残りが 1 時間以上なら，時も出す
    [Fact]
    public void Model_Remaining_OverAnHour_ShowsHours()
    {
        var content = LockDialogModel.For(
            View(DialogMode.Locked, roundEnd: Now + TimeSpan.FromMinutes(90)), Now, Japanese);

        Assert.Equal("ロックの残り 1:30:00", content.RemainingText);
    }

    // 「1 分」を使い切ったら，ボタンの代わりに，止めたままだと出す
    [Fact]
    public void Model_Locked_NoMinutesLeft_HasNoButton_ButTheNote()
    {
        var content = LockDialogModel.For(View(DialogMode.Locked, usesLeft: 0, canUseMinute: false), Now, Japanese);

        Assert.Null(content.MinuteButtonText);
        Assert.Equal("ロックが終わるまで止めたままです", content.MinuteNote);
    }

    // 排他の全画面が外れるのを待っている間は，これから止めると出して，ボタンは出さない
    [Fact]
    public void Model_FullscreenWaiting_ShowsStoppingHeading()
    {
        var content = LockDialogModel.For(View(DialogMode.Locked, fullscreen: FullscreenWait.Waiting), Now, Japanese);

        Assert.Equal("出発の時刻です．ゲームを止めます．", content.Heading);
        Assert.Equal(["Foo"], content.GameNames);
        Assert.Null(content.MinuteButtonText);
        Assert.Empty(content.ResumeButtons);
    }

    // 待っても外れなければ，止められなかったと出す
    [Fact]
    public void Model_FullscreenBlocked_ShowsBlockedHeading()
    {
        var content = LockDialogModel.For(View(DialogMode.Locked, fullscreen: FullscreenWait.Blocked), Now, Japanese);

        Assert.Equal("ゲームを止められませんでした．全画面を抜けると，止まります．", content.Heading);
        Assert.Null(content.MinuteButtonText);
        Assert.Empty(content.ResumeButtons);
    }

    // 「1 分」の最中は，もう一度止めるまでの秒を数えて，ボタンは出さない
    [Fact]
    public void Model_MinuteGrace_ShowsCountdown_WithoutButton()
    {
        var content = LockDialogModel.For(
            View(DialogMode.MinuteGrace, canUseMinute: false, minuteEnds: Now.AddSeconds(42)), Now, Japanese);

        Assert.True(content.TopMost);
        Assert.Equal("あと 42 秒で，もう一度止めます", content.MinuteNote);
        Assert.Null(content.MinuteButtonText);
    }

    // 回が終わったら，ゲームの数だけ「再開する」を出して，最前面をやめる
    [Fact]
    public void Model_Ended_HasResumeButtonPerGame_AndIsNotTopMost()
    {
        var bar = new GameKey(GameKind.Folder, "Bar");
        var content = LockDialogModel.For(
            View(DialogMode.Ended, games: [new(Foo, "Foo"), new(bar, "Bar")], canUseMinute: false), Now, Japanese);

        Assert.Equal("ロックは終わりました", content.Heading);
        Assert.False(content.TopMost);
        Assert.Equal([(Foo, "再開する"), (bar, "再開する")], content.ResumeButtons);
        Assert.Equal(["Foo", "Bar"], content.GameNames);
        Assert.Null(content.MinuteButtonText);
        Assert.Null(content.RemainingText);
    }

    // 長い名前は，40 文字で切って「…」を付ける
    [Fact]
    public void Model_LongGameName_IsCutTo40_WithEllipsis()
    {
        var content = LockDialogModel.For(View(DialogMode.Locked, games: [new(Foo, new string('a', 60))]), Now, Japanese);

        Assert.Equal(new string('a', 40) + "…", Assert.Single(content.GameNames));
    }

    // 切る所が，2 つで 1 文字の片方に当たったら，その文字ごと切る
    [Fact]
    public void Model_LongGameName_DoesNotSplitASurrogatePair()
    {
        var name = new string('a', 39) + "😀😀";
        var content = LockDialogModel.For(View(DialogMode.Locked, games: [new(Foo, name)]), Now, Japanese);

        Assert.Equal(new string('a', 39) + "…", Assert.Single(content.GameNames));
    }

    // 名前に波かっこがあっても，書式として読まない
    [Fact]
    public void Model_GameNameWithBraces_IsShownAsIs()
    {
        var content = LockDialogModel.For(View(DialogMode.Locked, games: [new(Foo, "{0}")]), Now, Japanese);

        Assert.Equal(["{0}"], content.GameNames);
        Assert.Equal(
            "ほかのアプリも，{0} を止めています．そちらを解除してから，もう一度押してください",
            LockDialogModel.NoticeText(new LockNotice.OtherHolder("{0}"), Tokyo, Japanese));
    }

    // 中身が同じなら，同じもの（UI に渡すかどうかを，これで決める）
    [Fact]
    public void Content_WithTheSameValues_IsEqual()
    {
        var content = LockDialogModel.For(View(DialogMode.Locked), Now, Japanese);

        Assert.Equal(content, LockDialogModel.For(View(DialogMode.Locked), Now, Japanese));
        Assert.NotEqual(content, LockDialogModel.For(View(DialogMode.Locked, games: [new(Foo, "Bar")]), Now, Japanese));
    }

    // 知らせの時刻は，設定のタイムゾーンで出す
    [Fact]
    public void NoticeText_Departure_UsesSettingsTimeZone()
    {
        var text = LockDialogModel.NoticeText(new LockNotice.Departure(false, 30, Now, false), Tokyo, Japanese);

        Assert.Equal("出発まで 30 分．20:00 にゲームが止まります", text);
    }

    [Fact]
    public void NoticeText_Final()
    {
        var text = LockDialogModel.NoticeText(new LockNotice.Departure(true, 10, Now, false), Tokyo, Japanese);

        Assert.Equal("最終警告．出発まで 10 分です", text);
    }

    [Fact]
    public void NoticeText_Terminated()
    {
        var text = LockDialogModel.NoticeText(new LockNotice.Terminated("Foo", Now.AddHours(1)), Tokyo, Japanese);

        Assert.Equal("ロック中のため，Foo を終了しました．21:00 まで，ゲームを起動できません", text);
    }

    [Theory]
    [InlineData(HandsOffReason.AntiCheat, "Foo は，アンチチートの印があるため，止めません")]
    [InlineData(HandsOffReason.ScanFailed, "Foo は，フォルダを調べられないため，止めません")]
    [InlineData(HandsOffReason.OpenFailed, "Foo を止められませんでした（管理者権限で動いているゲームは，止められません）")]
    public void NoticeText_Skipped(HandsOffReason reason, string expected) =>
        Assert.Equal(expected, LockDialogModel.NoticeText(new LockNotice.Skipped("Foo", reason), Tokyo, Japanese));

    [Fact]
    public void NoticeText_OtherHolder()
    {
        var text = LockDialogModel.NoticeText(new LockNotice.OtherHolder("Foo"), Tokyo, Japanese);

        Assert.Equal("ほかのアプリも，Foo を止めています．そちらを解除してから，もう一度押してください", text);
    }

    // 排他の全画面の音には，文はない
    [Fact]
    public void NoticeText_Beep_IsEmpty() =>
        Assert.Equal(string.Empty, LockDialogModel.NoticeText(new LockNotice.Beep(), Tokyo, Japanese));

    // 設定のタイムゾーンを引けなければ，PC のタイムゾーン
    [Fact]
    public void ZoneOf_UnknownOrMissing_IsTheLocalZone()
    {
        Assert.Equal(TimeZoneInfo.Local, LockDialogModel.ZoneOf(null));
        Assert.Equal(TimeZoneInfo.Local, LockDialogModel.ZoneOf("No/Such_Zone"));
        Assert.Equal(Tokyo, LockDialogModel.ZoneOf("Tokyo Standard Time"));
    }

    private static readonly GameKey Foo = new(GameKind.Folder, "Foo");

    private static LockView View(
        DialogMode mode,
        IReadOnlyList<StoppedGame>? games = null,
        DateTimeOffset? roundEnd = null,
        int usesLeft = 3,
        bool canUseMinute = true,
        DateTimeOffset? minuteEnds = null,
        FullscreenWait fullscreen = FullscreenWait.None) =>
        new(
            mode,
            games ?? [new StoppedGame(Foo, "Foo")],
            mode is DialogMode.Ended or DialogMode.None ? null : roundEnd ?? Now.AddHours(1),
            usesLeft,
            canUseMinute,
            minuteEnds,
            fullscreen);
}
