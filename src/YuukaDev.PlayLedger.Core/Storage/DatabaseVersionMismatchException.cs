namespace YuukaDev.PlayLedger.Core.Storage;

/// <summary>
/// データベースのスキーマの版が，このプログラムの扱える版と違うときの例外．
/// 記録係と画面の版がずれている（どちらかが古い，または新しい）ことを表す．
/// </summary>
/// <param name="found">データベースに書かれていた版．</param>
/// <param name="expected">このプログラムの扱える版．</param>
public sealed class DatabaseVersionMismatchException(long found, int expected)
    : Exception($"データベースの版（{found}）が，このプログラムの扱える版（{expected}）と違うため開けません．")
{
    /// <summary>データベースに書かれていた版．</summary>
    public long Found { get; } = found;

    /// <summary>このプログラムの扱える版．</summary>
    public int Expected { get; } = expected;
}
