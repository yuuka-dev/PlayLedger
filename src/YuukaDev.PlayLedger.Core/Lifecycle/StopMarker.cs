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

    /// <summary>止めた時刻を印として書く．</summary>
    public static void Write(string path, DateTimeOffset stoppedAtUtc)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, stoppedAtUtc.ToString("O", CultureInfo.InvariantCulture));
    }

    /// <summary>印を消す．なくても何もしない．</summary>
    public static void Clear(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (DirectoryNotFoundException)
        {
            // フォルダごとないなら，印もない．
        }
    }

    /// <summary>止めたままにするべきか．印が，いまのログオン以後に書かれたものなら true．</summary>
    public static bool ShouldStayStopped(DateTimeOffset? stoppedAtUtc, DateTimeOffset logonUtc) =>
        stoppedAtUtc is { } stoppedAt && stoppedAt >= logonUtc;
}
