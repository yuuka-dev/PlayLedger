namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>宣言する前に，確認の窓に出すもの．</summary>
/// <param name="DepartureUtc">出発の時刻．</param>
/// <param name="EndUtc">ロックの終わり（出発の時刻＋ロックの長さ）．</param>
/// <param name="EndsTomorrow">終わりの日付（設定のタイムゾーン）が，今日より後か．</param>
/// <param name="Length">いまから終わりまで．</param>
public sealed record DeclarePreview(DateTimeOffset DepartureUtc, DateTimeOffset EndUtc, bool EndsTomorrow, TimeSpan Length);

/// <summary>打たれた出発の時刻から，<see cref="DeclarePreview"/> を作る．</summary>
public static class DeclarePreviews
{
    /// <summary>
    /// <paramref name="departure"/> を，「いまより後で，いちばん近いその時刻」として読む（設定のタイムゾーン．今日のその時刻がいま以前なら，次の日）．
    /// 夏時間で，ない時刻・2 回ある時刻は，曜日の回（<see cref="LockSchedule"/>）と同じ直し方をする．
    /// </summary>
    /// <param name="settings">出発ロックの設定（タイムゾーンと，ロックの長さを使う）．</param>
    /// <param name="departure">出発の時刻．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    public static DeclarePreview For(LockSettings settings, TimeOnly departure, DateTimeOffset nowUtc)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, zone).DateTime);
        var departureUtc = LockSchedule.ToUtc(today.ToDateTime(departure), zone);
        if (departureUtc <= nowUtc)
        {
            departureUtc = LockSchedule.ToUtc(today.AddDays(1).ToDateTime(departure), zone);
        }

        var endUtc = departureUtc + settings.LockLength;
        var endDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(endUtc, zone).DateTime);
        return new DeclarePreview(departureUtc, endUtc, endDate > today, endUtc - nowUtc);
    }
}
