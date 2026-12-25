namespace YuukaDev.PlayLedger.Core.Detection;

/// <summary>
/// パスの書き方の揺れ（大文字小文字，<c>/</c> 区切り，末尾の <c>\</c>，<c>..</c>）をそろえる．
/// 「同じ場所は同じ判定になり，別の場所を巻き込まない」ための土台．
/// </summary>
public static class PathNormalizer
{
    private const char Separator = '\\';

    /// <summary>
    /// 絶対パスに直し，区切りを <c>\</c> にそろえ，末尾の <c>\</c> を落とす．
    /// ドライブ直下の <c>E:\</c> は <c>E:</c> になる．<c>X:</c> は，ドライブの直下として解く（そのドライブの作業フォルダにはしない）ので，
    /// そろえた結果をもう一度通しても，同じ場所のままになる．解釈できないパスは，区切りと末尾だけそろえて返す．
    /// </summary>
    public static string Normalize(string path) => TryNormalize(path, out var normalized) ? normalized : Trim(path);

    /// <summary>
    /// <paramref name="path"/> が <paramref name="folder"/> の下にあるか．大文字小文字は区別しない．
    /// 名前が前方一致するだけの別フォルダ（<c>E:\Games</c> と <c>E:\GamesBackup</c>）は一致させない．
    /// 空や解釈できないフォルダは，どのパスとも一致させない．
    /// </summary>
    public static bool IsUnder(string path, string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !TryNormalize(folder, out var normalizedFolder))
        {
            return false;
        }

        return Normalize(path).StartsWith(normalizedFolder + Separator, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 同じ場所か．<see cref="Normalize"/> でそろえた形（絶対パス，区切りは <c>\</c>，末尾の区切りなし）を，
    /// 大文字小文字を区別せずに比べる．渡された書き方は，記録係が読むのと同じように，そのまま比べる．
    /// </summary>
    public static bool IsSamePlace(string a, string b) => string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static bool TryNormalize(string path, out string normalized)
    {
        try
        {
            // 区切りのない「X:」を GetFullPath にそのまま渡すと，そのドライブの作業フォルダになる．
            normalized = Trim(Path.GetFullPath(path is [var drive, ':'] && char.IsAsciiLetter(drive) ? path + Separator : path));
            return true;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException)
        {
            normalized = string.Empty;
            return false;
        }
    }

    private static string Trim(string path) => path.Replace('/', Separator).TrimEnd(Separator);
}
