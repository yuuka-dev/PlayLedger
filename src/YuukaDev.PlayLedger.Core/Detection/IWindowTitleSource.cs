namespace YuukaDev.PlayLedger.Core.Detection;

/// <summary>ウィンドウのタイトルの取得元．</summary>
public interface IWindowTitleSource
{
    /// <summary>
    /// そのプロセスが持つ，見えているトップレベルウィンドウのタイトルをすべて返す．
    /// ウィンドウがなければ空のリスト，読めなかったときは null を返す．
    /// </summary>
    IReadOnlyList<string>? GetTitles(int pid);
}
