using System.Globalization;

namespace YuukaDev.PlayLedger.Core.Lifecycle;

/// <summary>
/// 「ユーザーが記録を止めた」ことを残す印．
/// タスクスケジューラは 1 分ごとに記録係を起動しようとするので，
/// ユーザーが止めたあとは，次のログオンまで起動し直さないために使う．
/// <para>
/// 印は「止めたときのログオン時刻」を書いたファイルで，いまのログオン時刻と同じ間だけ有効とする．
/// 止めた時刻といまの時刻の大小では比べない．時計がずれると（デュアルブート，電池切れ，手での変更），
/// 止めたままが解けなくなったり，止めたのに戻ってきたりするため．
/// </para>
/// </summary>
public static class StopMarker
{
    /// <summary>印に書いてあるログオン時刻を読む．印がない・壊れているときは null．</summary>
    public static DateTimeOffset? Read(string path)
    {
        try
        {
            return DateTimeOffset.TryParse(File.ReadAllText(path).Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value)
                ? value
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 「このログオンの間は記録を止める」という印を書く．書けなかったら false．
    /// ログオン時刻がわからないとき（null）も，何も書かずに false を返す
    /// （書いても，次の起動で同じログオンかどうかを確かめられないため）．
    /// </summary>
    public static bool TryWrite(string path, DateTimeOffset? logonUtc)
    {
        if (logonUtc is not { } logon)
        {
            return false;
        }

        try
        {
            if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, logon.ToString("O", CultureInfo.InvariantCulture));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>印を消す．印がない状態になったら true（もともとない場合を含む）．消せなかったら false．</summary>
    public static bool TryClear(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            // フォルダごとないなら，印もない．
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// 止めたままにするべきか．印が，いまのログオンの間に書かれたもの（ログオン時刻が同じ）なら true．
    /// いまのログオン時刻がわからないときは false（印を無効として扱う）．
    /// 記録が黙って止まったままになるより，止めたはずの記録係が戻ってくるほうが気づけるため．
    /// </summary>
    /// <param name="markedLogonUtc">印に書いてあるログオン時刻（<see cref="Read"/> の結果）．</param>
    /// <param name="currentLogonUtc">いまのログオン時刻．</param>
    public static bool ShouldStayStopped(DateTimeOffset? markedLogonUtc, DateTimeOffset? currentLogonUtc) =>
        markedLogonUtc is { } marked && currentLogonUtc is { } current && marked == current;
}
