namespace YuukaDev.PlayLedger.Viewer;

/// <summary>画面の既定値．</summary>
public static class ViewerDefaults
{
    /// <summary>画面を読み直す間隔．</summary>
    public static TimeSpan RefreshInterval { get; } = TimeSpan.FromSeconds(5);

    /// <summary>週・月の画面が，今日を含む期間を読み直す間隔．</summary>
    public static TimeSpan PeriodRefreshInterval { get; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// 系列の色（日の画面の帯と，週・月の画面の棒の色）の数．テーマ（<c>Themes/</c> の下の，テーマごとのファイル）の
    /// <c>Series1Brush</c> から <c>Series{SeriesCount}Brush</c> までと合わせる．
    /// 日の画面は，行の番号をこの数で割った余りを色の番号にするので，行がこの数を超えたら 1 番目の色に戻る．
    /// 週・月の画面は，色を持つゲームの数の上限にする（期間の順位で，この数まで．それより下は，色を持たず，「その他」にまとめる）．
    /// </summary>
    public const int SeriesCount = 7;

    /// <summary>年間ハイライトの表が，最初に出すゲームの数．それより多ければ，「ほか N 本を表示」を出す．</summary>
    public const int HighlightTopGames = 6;

    /// <summary>ログのファイル名の頭（<c>viewer-yyyyMMdd.log</c>）．同じフォルダに書く記録係の <c>recorder</c> と分ける．</summary>
    public const string LogName = "viewer";

    /// <summary>このアプリを見分ける名前．二重に起動しないための名前つきの Mutex と，すでにあるウィンドウへの合図の名前のもとになる．</summary>
    public const string InstanceName = "YuukaDev.PlayLedger.Viewer";

    /// <summary>節の中身の幅が，これ以上なら，枠を 2 列に並べる（設計書 5.2）．ちょうどこの幅は 2 列．これより狭ければ，枠を縦に 1 列に重ねる．</summary>
    public const double TwoColumnMinWidth = 640;

    /// <summary>記録係の exe の名前．画面と同じフォルダにある．</summary>
    public const string RecorderExeName = "YuukaDev.PlayLedger.Recorder.exe";

    /// <summary>出発ロックの止める役の exe の名前．画面と同じフォルダにある．</summary>
    public const string LockExeName = "YuukaDev.PlayLedger.Lock.exe";
}
