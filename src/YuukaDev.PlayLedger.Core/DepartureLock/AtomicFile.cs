using System.Text.Json;

namespace YuukaDev.PlayLedger.Core.DepartureLock;

/// <summary>
/// ファイルの置き換え．同じフォルダの一時ファイル（&lt;名前&gt;.tmp）に書き切ってから改名するので，
/// 途中で落ちても，前の中身は壊れない．
/// </summary>
internal static class AtomicFile
{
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
