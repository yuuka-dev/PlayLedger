using YuukaDev.PlayLedger.Core.Storage;

namespace YuukaDev.PlayLedger.Recorder;

/// <summary>
/// データベースを，最初に使うときに開く．開けなかったら例外を出し，次に使うときにもう一度試す．
/// 記録係は，起動時にデータベースを開けなくても終了せず，開けるようになるのを待つために使う．
/// <para>
/// <see cref="Get"/> は見張りのスレッドから，<see cref="Dispose"/> は記録を止めたあとに呼ぶ（同時には呼ばない）．
/// </para>
/// </summary>
internal sealed class LazyDatabase(string path) : IDisposable
{
    private PlayLedgerDatabase? _db;

    /// <summary>開いてあるデータベースを返す．まだなら開く．</summary>
    public PlayLedgerDatabase Get() => _db ??= PlayLedgerDatabase.Open(path);

    /// <summary>開いてあれば閉じる．</summary>
    public void Dispose() => _db?.Dispose();
}
