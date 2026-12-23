using System.Globalization;

namespace YuukaDev.PlayLedger.Core.Lifecycle;

/// <summary>
/// 日付（UTC）ごとのファイル <c>name-yyyyMMdd.log</c> に 1 行ずつ追記するログ．
/// 記録係と画面は同じフォルダに書くので，<c>name</c> で書き手を分ける（記録係は <c>recorder</c>，画面は <c>viewer</c>）．
/// ログを書けなくても例外は出さない（ログのために記録を止めない）．
/// </summary>
/// <param name="directory">ログを置くフォルダ．</param>
/// <param name="time">時計．</param>
/// <param name="name">ファイル名の頭（<c>name-yyyyMMdd.log</c> の <c>name</c>）．省略すると記録係の <c>recorder</c>．</param>
public sealed class FileLog(string directory, TimeProvider time, string name = "recorder")
{
    private const string Extension = ".log";

    /// <summary>ログを残す日数．これより古いファイルは <see cref="DeleteOld"/> で消す．</summary>
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    /// <summary>ファイル名の頭（<c>name-</c>）．別の名前のログと混ざらないよう，<see cref="DeleteOld"/> もこれで対象を絞る．</summary>
    private readonly string _prefix = name + "-";

    private readonly Lock _gate = new();

    /// <summary>1 行書く．</summary>
    public void Write(string message)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"{now:yyyy-MM-dd'T'HH:mm:ss'Z'} {message.ReplaceLineEndings(" | ")}{Environment.NewLine}");
        var path = Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"{_prefix}{now:yyyyMMdd}{Extension}"));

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
    /// 古いログファイルを消す．対象は，自分の名前のファイル（<c>name-yyyyMMdd.log</c>）だけ．
    /// 同じフォルダにある別の名前のログ（たとえば，記録係が書く <c>recorder-*.log</c>）には触らない．
    /// 消すのはログであって，プレイの記録ではない．
    /// </summary>
    public void DeleteOld()
    {
        try
        {
            var threshold = time.GetUtcNow().UtcDateTime - Retention;
            foreach (var file in Directory.EnumerateFiles(directory, $"{_prefix}*{Extension}"))
            {
                // 名前が「name-（8 桁の日付）.log」のものだけを対象にする．似た名前のファイルは消さない．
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

    private bool IsOwnLogFile(string fileName) =>
        fileName.Length == _prefix.Length + 8 + Extension.Length
        && fileName.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase)
        && fileName.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
        && DateTime.TryParseExact(fileName.AsSpan(_prefix.Length, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
