namespace YuukaDev.PlayLedger.Core.Tests;

/// <summary>
/// テスト用の一時フォルダ（<c>%TEMP%\PlayLedgerTests\&lt;guid&gt;</c>）．作るのはフォルダだけで，Dispose で中身ごと消す．
/// <c>using</c> で使えば，テストが途中で落ちても（例外になっても），フォルダが残らない．
/// </summary>
public sealed class TempFolder : IDisposable
{
    /// <summary>一時フォルダを作る．</summary>
    public TempFolder()
    {
        // このクラスの Path と File が System.IO の同名の型を隠すので，System.IO を明示して書く．
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PlayLedgerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    /// <summary>一時フォルダの場所．</summary>
    public string Path { get; }

    /// <summary>一時フォルダの中のファイルの場所（ファイルは作らない）．</summary>
    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 消せなくても，テストの結果には関係しない（ここで例外にすると，もとのテストの失敗が隠れる）．
        }
    }
}
