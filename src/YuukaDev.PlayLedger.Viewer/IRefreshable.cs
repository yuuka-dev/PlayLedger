namespace YuukaDev.PlayLedger.Viewer;

/// <summary>中身を読み直せる画面．ウィンドウが，選ばれている画面に対して呼ぶ．</summary>
public interface IRefreshable
{
    /// <summary>読み直す．</summary>
    Task RefreshAsync();

    /// <summary>一定の間隔で呼ばれる．</summary>
    Task TickAsync();

    /// <summary>ウィンドウが前に出たときに呼ばれる．</summary>
    Task ActivatedAsync();
}
