namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>
/// 画面の既定値を，値として固定する．タイマーのテストは <c>ViewerDefaults</c> の値どうしを比べるので，値そのものが変わっても気づけない
/// （たとえば，5 秒を 50 ミリ秒に変えると，データベースを 50 ミリ秒ごとに読み直す）．
/// </summary>
public sealed class ViewerDefaultsTests
{
    // 画面を読み直す間隔は 5 秒（設計書 5.4）
    [Fact]
    public void RefreshInterval_IsFiveSeconds() =>
        Assert.Equal(TimeSpan.FromSeconds(5), ViewerDefaults.RefreshInterval);

    // 週・月の画面が，今日を含む期間を読み直す間隔は 60 秒（期間の集計は日より重いので，5 秒ごとには読まない）
    [Fact]
    public void PeriodRefreshInterval_Is60Seconds() =>
        Assert.Equal(TimeSpan.FromSeconds(60), ViewerDefaults.PeriodRefreshInterval);

    // 年間ハイライトの表が最初に出すのは，上位 6 本
    [Fact]
    public void HighlightTopGames_IsSix() =>
        Assert.Equal(6, ViewerDefaults.HighlightTopGames);

    // 画面のログは，記録係のログ（recorder-yyyyMMdd.log）とは別のファイル（viewer-yyyyMMdd.log）に書く
    [Fact]
    public void LogName_IsViewer() =>
        Assert.Equal("viewer", ViewerDefaults.LogName);

    // 二重起動を見分ける名前は，記録係のもの（YuukaDev.PlayLedger.Recorder）とは別にする．
    // 同じ名前の Mutex を作ると，画面が，記録係が動いているのを「画面がもう動いている」と取り違えて，開けなくなる
    [Fact]
    public void InstanceName_IsTheViewersOwnAndDiffersFromTheRecorders()
    {
        Assert.Equal("YuukaDev.PlayLedger.Viewer", ViewerDefaults.InstanceName);
        Assert.NotEqual("YuukaDev.PlayLedger.Recorder", ViewerDefaults.InstanceName);
    }
}
