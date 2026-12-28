using YuukaDev.PlayLedger.Core.Reports;
using YuukaDev.PlayLedger.Viewer.Periods;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>テスト用の読み元．呼ばれた期間と「いま」を順に覚え，返す結果は <see cref="OnLoad"/> で決める．</summary>
public sealed class FakePeriodReportSource : IPeriodReportSource
{
    /// <summary>読むときに呼ぶ関数（期間と，渡された「いま」を受け取り，結果を返す）．何も決めなければ「データベースがない」を返す．</summary>
    public Func<Period, DateTimeOffset, PeriodLoadResult> OnLoad { get; set; } = (_, _) => new PeriodLoadResult.NoDatabase();

    /// <summary>呼ばれた期間と「いま」．呼ばれた順．</summary>
    public List<(Period Period, DateTimeOffset NowUtc)> Calls { get; } = [];

    /// <inheritdoc />
    public PeriodLoadResult Load(Period period, DateTimeOffset nowUtc)
    {
        Calls.Add((period, nowUtc));
        return OnLoad(period, nowUtc);
    }
}
