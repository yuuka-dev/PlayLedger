using YuukaDev.PlayLedger.Viewer.Highlights;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>テスト用の読み元．呼ばれた年と「いま」を順に覚え，返す結果は <see cref="OnLoad"/> で決める．</summary>
public sealed class FakeHighlightReportSource : IHighlightReportSource
{
    /// <summary>読むときに呼ぶ関数（年（通算は null）と，渡された「いま」を受け取り，結果を返す）．何も決めなければ「データベースがない」を返す．</summary>
    public Func<int?, DateTimeOffset, HighlightLoadResult> OnLoad { get; set; } = (_, _) => new HighlightLoadResult.NoDatabase();

    /// <summary>呼ばれた年と「いま」．呼ばれた順．</summary>
    public List<(int? Year, DateTimeOffset NowUtc)> Calls { get; } = [];

    /// <inheritdoc />
    public HighlightLoadResult Load(int? year, DateTimeOffset nowUtc)
    {
        Calls.Add((year, nowUtc));
        return OnLoad(year, nowUtc);
    }
}
