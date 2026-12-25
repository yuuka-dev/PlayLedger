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

    /// <summary><paramref name="write"/> が書いた内容に置き換える．書けなければ false（例外は投げない）．</summary>
    public static bool TryReplace(string path, Action<Stream> write)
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

            File.Move(temporary, path, overwrite: true);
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

            return false;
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
