using YuukaDev.PlayLedger.Viewer.Day;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>テスト用の読み元．呼ばれた日付を順に覚え，返す結果は <see cref="OnLoad"/> で決める．</summary>
public sealed class FakeDayReportSource : IDayReportSource
{
    /// <summary>読むときに呼ぶ関数（日付と，渡された「いま」を受け取り，結果を返す）．何も決めなければ「データベースがない」を返す．</summary>
    public Func<DateOnly, DateTimeOffset, DayLoadResult> OnLoad { get; set; } = (_, _) => new DayLoadResult.NoDatabase();

    /// <summary>呼ばれた日付．呼ばれた順．</summary>
    public List<DateOnly> Calls { get; } = [];

    /// <inheritdoc />
    public DayLoadResult Load(DateOnly date, DateTimeOffset nowUtc)
    {
        Calls.Add(date);
        return OnLoad(date, nowUtc);
    }
}
