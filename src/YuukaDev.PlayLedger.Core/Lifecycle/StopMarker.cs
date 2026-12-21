using System.Globalization;

namespace YuukaDev.PlayLedger.Core.Lifecycle;

/// <summary>
/// 「ユーザーが記録を止めた」ことを残す印．
/// タスクスケジューラは 1 分ごとに記録係を起動しようとするので，
/// ユーザーが止めたあとは，次のログオンまで起動し直さないために使う．
/// 印は止めた時刻を書いたファイルで，いまのログオンより前の印は無効として扱う．
/// </summary>
public static class StopMarker
{
    /// <summary>印を読む．ない・壊れているときは null．</summary>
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

    /// <summary>止めた時刻を印として書く．書けなかったら false．</summary>
    public static bool TryWrite(string path, DateTimeOffset stoppedAtUtc)
    {
        try
        {
            if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, stoppedAtUtc.ToString("O", CultureInfo.InvariantCulture));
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
    /// 止めたままにするべきか．印が，いまのログオン以後に書かれたものなら true．
    /// ログオン時刻がわからないときは false（印を無効として扱う）．
    /// 記録が黙って止まったままになるより，止めたはずの記録係が戻ってくるほうが気づけるため．
    /// </summary>
    public static bool ShouldStayStopped(DateTimeOffset? stoppedAtUtc, DateTimeOffset? logonUtc) =>
        stoppedAtUtc is { } stoppedAt && logonUtc is { } logon && stoppedAt >= logon;
}
