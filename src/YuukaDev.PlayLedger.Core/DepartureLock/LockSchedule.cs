using System.Globalization;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>出発ロックの 1 回分．</summary>
/// <param name="Id">始まりの時刻（UTC）から作る ID．</param>
/// <param name="LocalDate">設定のタイムゾーンでの，始まりの日付．</param>
/// <param name="StartUtc">始まり（出発の時刻）．</param>
/// <param name="EndUtc">終わり．</param>
public sealed record LockRound(string Id, DateOnly LocalDate, DateTimeOffset StartUtc, DateTimeOffset EndUtc);

/// <summary>設定の予定から，回を出す．時刻の計算は，UTC と，設定のタイムゾーンだけで行う．</summary>
public static class LockSchedule
{
    /// <summary>その日（設定のタイムゾーンでの日付）の回．上書きが曜日より先．休みの上書き・時刻なしなら null．</summary>
    public static LockRound? RoundOn(LockSettings settings, DateOnly localDate)
    {
        if (DepartureOn(settings, localDate) is not { } departure)
        {
            return null;
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId);
        var startUtc = ToUtc(localDate.ToDateTime(departure), zone);
        return new LockRound(RoundId(startUtc), localDate, startUtc, startUtc + settings.LockLength);
    }

    /// <summary>まだ終わっていない回を，始まりの早い順に返す（設定のタイムゾーンで，きのうから days 日先まで）．</summary>
    public static IReadOnlyList<LockRound> Upcoming(LockSettings settings, DateTimeOffset nowUtc, int days = 8)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, zone).DateTime);
        var rounds = new List<LockRound>();

        // きのうから見るのは，日をまたいで，まだ続いている回があるため．
        for (var offset = -1; offset <= days; offset++)
        {
            if (RoundOn(settings, today.AddDays(offset)) is { } round && round.EndUtc > nowUtc)
            {
                rounds.Add(round);
            }
        }

        return [.. rounds.OrderBy(round => round.StartUtc)];
    }

    /// <summary>回の ID．始まりの時刻を UTC にして，分まで書く．</summary>
    public static string RoundId(DateTimeOffset startUtc) =>
        startUtc.UtcDateTime.ToString("yyyyMMdd'T'HHmm'Z'", CultureInfo.InvariantCulture);

    /// <summary>宣言の回の ID．受け取った時刻を UTC にして，秒まで書く（曜日の回の ID と，ぶつからない）．</summary>
    public static string DeclaredRoundId(DateTimeOffset receivedUtc) =>
        "D" + receivedUtc.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static TimeOnly? DepartureOn(LockSettings settings, DateOnly date)
    {
        if (settings.Overrides.FirstOrDefault(o => o.Date == date) is { } dayOverride)
        {
            return dayOverride.Departure;
        }

        return settings.Weekly.TryGetValue(date.DayOfWeek, out var weekly) ? weekly : null;
    }

    /// <summary>そのタイムゾーンの日時を，瞬間（UTC）にする．夏時間で，ない時刻と 2 回ある時刻を直す．</summary>
    internal static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo zone)
    {
        // 夏時間で飛ばされる時刻は，あとへ 1 分ずつ送って，最初に在る時刻にする．
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        // 2 回ある時刻は，早いほう（UTC との差が大きいほうが，早い瞬間になる）．
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
