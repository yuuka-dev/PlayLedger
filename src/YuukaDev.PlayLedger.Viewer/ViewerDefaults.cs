namespace YuukaDev.PlayLedger.Viewer;

/// <summary>画面の既定値．</summary>
public static class ViewerDefaults
{
    /// <summary>画面を読み直す間隔．</summary>
    public static TimeSpan RefreshInterval { get; } = TimeSpan.FromSeconds(5);

    /// <summary>ログのファイル名の頭（<c>viewer-yyyyMMdd.log</c>）．同じフォルダに書く記録係の <c>recorder</c> と分ける．</summary>
    public const string LogName = "viewer";

    /// <summary>このアプリを見分ける名前．二重に起動しないための名前つきの Mutex と，すでにあるウィンドウへの合図の名前のもとになる．</summary>
    public const string InstanceName = "YuukaDev.PlayLedger.Viewer";
}
