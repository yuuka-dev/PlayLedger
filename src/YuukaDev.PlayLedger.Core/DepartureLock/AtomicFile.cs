using System.Text.Json;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>
/// 状態と依頼のファイルの，読み方と置き換え方．置き換えは，同じフォルダの一時ファイル（&lt;名前&gt;.tmp）に書き切ってから
/// 改名するので，途中で落ちても，前の中身は壊れない．
/// </summary>
internal static class AtomicFile
{
    /// <summary>全部を読む．ほかが開いていても読める開き方にする．例外は，そのまま外へ出す．</summary>
    public static string ReadText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// <paramref name="write"/> が書いた内容に置き換える．書けなければ false（例外は投げない）．
    /// 置き換えが拒まれたときは，<paramref name="moveRetryDelay"/> だけ待って，置き換えだけをやり直す（一時ファイルは書き直さない）．
    /// </summary>
    /// <param name="path">置き換えるファイル．</param>
    /// <param name="write">新しい中身を書く．</param>
    /// <param name="moveAttempts">置き換える回数の上限．</param>
    /// <param name="moveRetryDelay">やり直すまでの待ち．</param>
    /// <param name="error">書けなかったときの，例外の型の名前とメッセージ．書けたら null．</param>
    public static bool TryReplace(
        string path, Action<Stream> write, int moveAttempts, TimeSpan moveRetryDelay, out string? error)
    {
        var temporary = path + ".tmp";
        var opened = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                opened = true;
                write(stream);
                stream.Flush(flushToDisk: true);
            }

            Move(temporary, path, moveAttempts, moveRetryDelay);
            error = null;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or InvalidOperationException or JsonException)
        {
            // 自分が開けた一時ファイルだけを消す（ほかが書いている途中のものには，触らない）．
            if (opened)
            {
                DeleteQuietly(temporary);
            }

            error = $"{e.GetType().Name}: {e.Message}";
            return false;
        }
    }

    // 置き換え先をほかが開いている間は，FileShare.Delete で開いていても拒まれる．読むのは一瞬なので，少し待ってやり直す．
    private static void Move(string temporary, string path, int attempts, TimeSpan retryDelay)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temporary, path, overwrite: true);
                return;
            }
            catch (Exception e) when (attempt < attempts && e is UnauthorizedAccessException or IOException)
            {
                Thread.Sleep(retryDelay);
            }
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 残っても，次の書き込みで上書きする．
        }
    }
}
