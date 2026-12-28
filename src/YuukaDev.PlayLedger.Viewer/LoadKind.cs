namespace YuukaDev.PlayLedger.Viewer;

/// <summary>読んだ結果の種類．</summary>
public enum LoadKind
{
    /// <summary>読めた．</summary>
    Loaded,

    /// <summary>データベースがまだない．</summary>
    NoDatabase,

    /// <summary>データベースのスキーマの版が，この画面の扱える版と違う．</summary>
    VersionMismatch,

    /// <summary>読めなかった．</summary>
    Failed,
}
