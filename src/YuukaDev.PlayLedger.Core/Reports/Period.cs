namespace YuukaDev.PlayLedger.Core.Reports;

/// <summary>週・月の画面の，期間の単位．</summary>
public enum PeriodUnit
{
    /// <summary>週（月曜から日曜）．</summary>
    Week = 0,

    /// <summary>月（1 日から末日）．</summary>
    Month = 1,
}

/// <summary>見る期間．<paramref name="First"/> から <paramref name="Last"/> までの日（両端を含む）．</summary>
/// <param name="Unit">期間の単位．</param>
/// <param name="First">期間の最初の日．</param>
/// <param name="Last">期間の最後の日．</param>
public readonly record struct Period(PeriodUnit Unit, DateOnly First, DateOnly Last)
{
    /// <summary><paramref name="anchor"/> を含む期間．週は月曜から日曜，月は 1 日から末日．</summary>
    public static Period Containing(PeriodUnit unit, DateOnly anchor)
    {
        switch (unit)
        {
            case PeriodUnit.Week:
                // DayOfWeek は日曜が 0．月曜を 0 にずらした番号の分だけ戻ると，その週の月曜になる
                var monday = anchor.AddDays(-(((int)anchor.DayOfWeek + 6) % 7));
                return new Period(unit, monday, monday.AddDays(6));

            case PeriodUnit.Month:
                var lastDay = DateTime.DaysInMonth(anchor.Year, anchor.Month);
                return new Period(unit, new DateOnly(anchor.Year, anchor.Month, 1), new DateOnly(anchor.Year, anchor.Month, lastDay));

            default:
                throw new ArgumentOutOfRangeException(nameof(unit), unit, "期間の単位が違います．");
        }
    }

    /// <summary>基準の日を，<paramref name="steps"/> だけ動かす（週は 7 日ずつ，月は 1 か月ずつ．負なら前へ）．1 か月動かした先に同じ日がなければ，その月の末日．</summary>
    public static DateOnly Shift(PeriodUnit unit, DateOnly anchor, int steps) => unit switch
    {
        PeriodUnit.Week => anchor.AddDays(7 * steps),
        PeriodUnit.Month => anchor.AddMonths(steps),     // AddMonths は，同じ日がない月では末日にする
        _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "期間の単位が違います．"),
    };

    /// <summary>その日が，この期間に入るか（両端を含む）．</summary>
    public bool Contains(DateOnly date) => date >= First && date <= Last;

    /// <summary>期間の日を，早い順に並べる．</summary>
    public IReadOnlyList<DateOnly> Dates()
    {
        // 構造体の中のラムダ式は this を参照できないので，写しを使う
        var first = First;
        return Enumerable.Range(0, Last.DayNumber - first.DayNumber + 1).Select(offset => first.AddDays(offset)).ToArray();
    }
}
