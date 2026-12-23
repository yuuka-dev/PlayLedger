namespace YuukaDev.PlayLedger.Viewer.Day;

/// <summary>日の画面が使う，1 日ぶんの集計の読み元．</summary>
public interface IDayReportSource
{
    /// <summary>その日の集計を読む．読めなかったときは，例外ではなく結果として返す．</summary>
    /// <param name="date">集計する日．</param>
    /// <param name="nowUtc">いまの時刻．</param>
    DayLoadResult Load(DateOnly date, DateTimeOffset nowUtc);
}
