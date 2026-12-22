namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>ある日の区間（その日の 0:00 から，次の日の 0:00 の手前まで）．</summary>
/// <param name="Date">その日．タイムゾーンで見た日付．</param>
/// <param name="StartUtc">区間の始まり．この瞬間を含む．</param>
/// <param name="EndUtc">区間の終わり．次の日の始まりと同じ瞬間で，この瞬間は含まない．</param>
public readonly record struct DayRange(DateOnly Date, DateTimeOffset StartUtc, DateTimeOffset EndUtc)
{
    /// <summary>
    /// そのタイムゾーンでの，その日の区間．夏時間の切り替えがある日は，23 時間や 25 時間になる．
    /// 0:00 が存在しない日は，その日で最初に存在する時刻から始める（前の日は，同じ瞬間で終わる）．
    /// 0 時台が 2 回ある日は，早いほうの 0:00 から始める．
    /// </summary>
    public static DayRange For(DateOnly date, TimeZoneInfo zone) =>
        new(date, StartOf(date, zone), StartOf(date.AddDays(1), zone));

    /// <summary>その時刻が，そのタイムゾーンで何日に当たるか．</summary>
    public static DateOnly DateOf(DateTimeOffset instant, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    /// <summary>
    /// その時刻が，区間のどの位置にあるか（0〜1．区間の外は端に寄せる）．
    /// 長さが 0 の区間では，始まり以前を 0，それより後を 1 とする．
    /// </summary>
    public double Fraction(DateTimeOffset instant)
    {
        if (instant <= StartUtc)
        {
            return 0.0;
        }

        if (instant >= EndUtc)
        {
            return 1.0;
        }

        // ここに来るのは StartUtc < instant < EndUtc のときだけなので，割る長さは必ず正になる．
        return (instant - StartUtc) / (EndUtc - StartUtc);
    }

    /// <summary>その日の始まり（UTC）．</summary>
    private static DateTimeOffset StartOf(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);

        // 0:00 が存在しない日は，その日で最初に存在する時刻から始める．
        // 実在する切り替えの幅（30 分や 1 時間）に合わせて，15 分刻みで探す．
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(15);
        }

        // 0 時台が 2 回ある日は，早いほう（UTC との差が大きいほう）から始める．
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
