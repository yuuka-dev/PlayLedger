using System.Globalization;

namespace YuukaDev.PlayLedger.Core.Lifecycle;

/// <summary>
/// 記録係のログ．日付（UTC）ごとのファイル <c>recorder-yyyyMMdd.log</c> に 1 行ずつ追記する．
/// ログを書けなくても例外は出さない（ログのために記録を止めない）．
/// </summary>
public sealed class FileLog(string directory, TimeProvider time)
{
    private const string Prefix = "recorder-";
    private const string Extension = ".log";

    /// <summary>ログを残す日数．これより古いファイルは <see cref="DeleteOld"/> で消す．</summary>
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    private readonly Lock _gate = new();

    /// <summary>1 行書く．</summary>
    public void Write(string message)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"{now:yyyy-MM-dd'T'HH:mm:ss'Z'} {message.ReplaceLineEndings(" | ")}{Environment.NewLine}");
        var path = Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"{Prefix}{now:yyyyMMdd}{Extension}"));

        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(directory);
                File.AppendAllText(path, line);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // 書けなくても続ける．
            }
        }
    }

    /// <summary>
    /// 古いログファイルを消す．対象はこのクラスが作ったファイル（<c>recorder-*.log</c>）だけ．
    /// 消すのはログであって，プレイの記録ではない．
    /// </summary>
    public void DeleteOld()
    {
        try
        {
            var threshold = time.GetUtcNow().UtcDateTime - Retention;
            foreach (var file in Directory.EnumerateFiles(directory, $"{Prefix}*{Extension}"))
            {
                // 名前が「recorder-（8 桁の日付）.log」のものだけを対象にする．似た名前のファイルは消さない．
                if (IsOwnLogFile(Path.GetFileName(file)) && File.GetLastWriteTimeUtc(file) < threshold)
                {
                    File.Delete(file);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // 消せなくても続ける．
        }
    }

    private static bool IsOwnLogFile(string fileName) =>
        fileName.Length == Prefix.Length + 8 + Extension.Length
        && fileName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
        && fileName.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
        && DateTime.TryParseExact(fileName.AsSpan(Prefix.Length, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
