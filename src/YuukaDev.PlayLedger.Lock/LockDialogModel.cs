using System.Globalization;
using YuukaDev.PlayLedger.Core.DepartureLock;
using YuukaDev.PlayLedger.Core.Games;
using YuukaDev.PlayLedger.Core.Localization;

namespace YuukaDev.PlayLedger.DepartureLock;

/// <summary>ダイアログに出す中身．値が同じなら，同じものとする（一覧も中身で比べる）．</summary>
/// <param name="Visible">ダイアログを出すか．</param>
/// <param name="TopMost">最前面にするか．</param>
/// <param name="Heading">見出し．</param>
/// <param name="GameNames">ゲームの名前．長いものは切ってある．</param>
/// <param name="RemainingText">ロックの残り時間．回の最中でなければ null．</param>
/// <param name="MinuteButtonText">「1 分」のボタンの文．ボタンを出さないときは null．</param>
/// <param name="MinuteNote">「1 分」のボタンの代わりに出す文．なければ null．</param>
/// <param name="ResumeButtons">「再開する」のボタン（ゲームの名前と同じ順）．</param>
/// <param name="Notes">注意書き．</param>
internal sealed record DialogContent(
    bool Visible,
    bool TopMost,
    string Heading,
    IReadOnlyList<string> GameNames,
    string? RemainingText,
    string? MinuteButtonText,
    string? MinuteNote,
    IReadOnlyList<(GameKey Group, string Text)> ResumeButtons,
    IReadOnlyList<string> Notes)
{
    /// <summary>何も出さない．</summary>
    public static DialogContent Hidden { get; } = new(false, false, string.Empty, [], null, null, null, [], []);

    /// <inheritdoc />
    public bool Equals(DialogContent? other) =>
        other is not null
        && Visible == other.Visible
        && TopMost == other.TopMost
        && Heading == other.Heading
        && GameNames.SequenceEqual(other.GameNames)
        && RemainingText == other.RemainingText
        && MinuteButtonText == other.MinuteButtonText
        && MinuteNote == other.MinuteNote
        && ResumeButtons.SequenceEqual(other.ResumeButtons)
        && Notes.SequenceEqual(other.Notes);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Visible, Heading, GameNames.Count, RemainingText, MinuteButtonText, MinuteNote);
}

/// <summary>いまの様子と知らせから，窓に出す文を作る．</summary>
internal static class LockDialogModel
{
    /// <summary>これより長いゲームの名前は，切って「…」を付ける．</summary>
    public const int MaxNameLength = 40;

    /// <summary>ダイアログに出す中身．残り時間は，<paramref name="nowUtc"/> から数える．</summary>
    public static DialogContent For(LockView view, DateTimeOffset nowUtc, Localizer text)
    {
        if (view.Mode == DialogMode.None)
        {
            return DialogContent.Hidden;
        }

        IReadOnlyList<string> names = [.. view.Games.Select(game => ShortName(game.DisplayName))];
        if (view.Mode == DialogMode.Ended)
        {
            // 終わったあとは，戻すかどうかを利用者が決めるので，最前面をやめる．
            return new DialogContent(
                true, false, text["lock.dialog.ended"], names, null, null, null,
                [.. view.Games.Select(game => (game.Group, text["lock.dialog.resume"]))], []);
        }

        var minute = view.Mode == DialogMode.MinuteGrace;
        var waiting = view.Fullscreen != FullscreenWait.None; // 排他の全画面が外れるのを待っている
        var heading = minute ? "lock.dialog.stopping"
            : view.Fullscreen == FullscreenWait.Blocked ? "lock.dialog.blocked"
            : waiting ? "lock.dialog.stopping"
            : "lock.dialog.stopped";
        var minuteButton = !minute && !waiting && view.CanUseMinute
            ? Format(text["lock.dialog.minute"], view.MinuteUsesLeft)
            : null;
        var minuteNote = minute ? Format(text["lock.dialog.minute_running"], Seconds((view.MinuteEndsUtc ?? nowUtc) - nowUtc))
            : !waiting && view.MinuteUsesLeft <= 0 ? text["lock.dialog.minute_used_up"]
            : null;
        var remaining = view.RoundEndUtc is { } end ? Format(text["lock.dialog.remaining"], Duration(end - nowUtc)) : null;

        return new DialogContent(
            true, true, text[heading], names, remaining, minuteButton, minuteNote, [],
            [text["lock.dialog.shutdown_note"], text["lock.dialog.save_note"]]);
    }

    /// <summary>知らせの文．音だけの知らせ（<see cref="LockNotice.Beep"/>）は，空．</summary>
    /// <param name="notice">知らせ．</param>
    /// <param name="zone">時刻を出すタイムゾーン．</param>
    /// <param name="text">文言．</param>
    public static string NoticeText(LockNotice notice, TimeZoneInfo zone, Localizer text) => notice switch
    {
        LockNotice.Departure { Final: true } final => Format(text["lock.notice.final"], final.MinutesLeft),
        LockNotice.Departure departure => Format(
            text["lock.notice.departure"], departure.MinutesLeft, Clock(departure.StartUtc, zone)),
        LockNotice.Terminated terminated => Format(
            text["lock.message.terminated"], ShortName(terminated.GameName), Clock(terminated.EndUtc, zone)),
        LockNotice.Skipped skipped => Format(
            text[skipped.Reason switch
            {
                HandsOffReason.AntiCheat => "lock.message.anticheat",
                HandsOffReason.ScanFailed => "lock.message.scan_failed",
                _ => "lock.message.open_failed",
            }],
            ShortName(skipped.GameName)),
        LockNotice.OtherHolder holder => Format(text["lock.message.other_holder"], ShortName(holder.GameName)),
        _ => string.Empty,
    };

    /// <summary>時刻を出すタイムゾーン．設定のものを引けなければ，PC のタイムゾーン．</summary>
    public static TimeZoneInfo ZoneOf(string? timeZoneId) =>
        timeZoneId is not null && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var zone) ? zone : TimeZoneInfo.Local;

    private static string ShortName(string name)
    {
        if (name.Length <= MaxNameLength)
        {
            return name;
        }

        // 2 つで 1 文字（サロゲートペア）の間では切らない．
        var length = char.IsHighSurrogate(name[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
        return name[..length] + "…";
    }

    // 端数の秒は切り上げる（0 になったら，ちょうど終わり）．
    private static long Seconds(TimeSpan left) => Math.Max(0, (long)Math.Ceiling(left.TotalSeconds));

    // 1 時間未満は「分:秒」，1 時間以上は「時:分:秒」．
    private static string Duration(TimeSpan left)
    {
        var seconds = Seconds(left);
        return seconds < 3600
            ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}");
    }

    private static string Clock(DateTimeOffset utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(utc, zone).ToString("HH:mm", CultureInfo.InvariantCulture);

    // 差し込む値（ゲームの名前など）は，書式として読まれない．
    private static string Format(string format, params object[] values) => string.Format(CultureInfo.InvariantCulture, format, values);
}
