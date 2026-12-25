using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.DepartureLock.Tests;

/// <summary>知らせの出し方のテスト．音と窓は，記録するだけのものに差し替える（コンテキストは作らない）．</summary>
public class LockApplicationContextTests
{
    private static readonly Localizer Japanese = Localizer.Load(Languages.Japanese);
    private static readonly TimeZoneInfo Tokyo = TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time");
    private static readonly DateTimeOffset Start = new(2026, 12, 23, 11, 0, 0, TimeSpan.Zero);

    private readonly List<string> _events = [];
    private readonly List<string> _logs = [];

    // 出発の知らせは，音を鳴らして，上の端の窓を出す
    [Fact]
    public void Announce_Departure_PlaysSound_AndShowsTheBanner()
    {
        Announce([new LockNotice.Departure(false, 30, Start, false)]);

        Assert.Equal(["sound", "banner 出発まで 30 分．20:00 にゲームが止まります"], _events);
    }

    // 排他の全画面の最中は，音だけ
    [Fact]
    public void Announce_SoundOnly_PlaysSoundWithoutBanner()
    {
        Announce([new LockNotice.Departure(true, 10, Start, true)]);

        Assert.Equal(["sound"], _events);
    }

    // 排他の全画面で止められない間の音は，音だけ
    [Fact]
    public void Announce_Beep_PlaysSoundOnly()
    {
        Announce([new LockNotice.Beep()]);

        Assert.Equal(["sound"], _events);
    }

    // 終了・触らない・ほかのアプリの知らせは，閉じられる窓に出す
    [Fact]
    public void Announce_OtherNotices_ShowMessageWindows_WithoutSound()
    {
        Announce([new LockNotice.Terminated("Foo", Start.AddHours(1)), new LockNotice.OtherHolder("Bar")]);

        Assert.Equal(
            [
                "message ロック中のため，Foo を終了しました．21:00 まで，ゲームを起動できません",
                "message ほかのアプリも，Bar を止めています．そちらを解除してから，もう一度押してください",
            ],
            _events);
    }

    // 窓を出せなくても，音は鳴らし，ほかの知らせは続け，失敗はログに残す
    [Fact]
    public void Announce_WindowFails_StillPlaysSound_AndContinues()
    {
        LockApplicationContext.Announce(
            [new LockNotice.Departure(false, 30, Start, false), new LockNotice.Beep()],
            Tokyo,
            Japanese,
            () => _events.Add("sound"),
            _ => throw new InvalidOperationException("no screen"),
            text => _events.Add($"message {text}"),
            _logs.Add);

        Assert.Equal(["sound", "sound"], _events);
        Assert.Contains("no screen", Assert.Single(_logs));
    }

    private void Announce(IReadOnlyList<LockNotice> notices) => LockApplicationContext.Announce(
        notices,
        Tokyo,
        Japanese,
        () => _events.Add("sound"),
        text => _events.Add($"banner {text}"),
        text => _events.Add($"message {text}"),
        _logs.Add);
}
