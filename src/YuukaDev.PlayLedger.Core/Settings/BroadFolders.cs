using YuukaDev.PlayLedger.Core.Detection;

namespace YuukaDev.PlayLedger.Core.Settings;

/// <summary>
/// 監視フォルダにするには広すぎる場所のうち，実際の場所が PC ごとに違うもの．
/// Core は環境を読まないので，呼ぶ側が渡す．分からない場所は null にする．
/// </summary>
/// <param name="Windows">Windows のフォルダ．分からなければ null．</param>
/// <param name="ProgramFiles"><c>Program Files</c> のフォルダ．分からなければ null．</param>
/// <param name="ProgramFilesX86"><c>Program Files (x86)</c> のフォルダ．分からなければ null．</param>
/// <param name="UserProfile">ユーザーのプロファイルのフォルダ．分からなければ null．</param>
public sealed record BroadFolderRoots(string? Windows, string? ProgramFiles, string? ProgramFilesX86, string? UserProfile);

/// <summary>監視フォルダにするには広すぎる場所の判定．</summary>
public static class BroadFolders
{
    /// <summary>
    /// 監視フォルダにするには広すぎる場所か（足す前に，確認を挟む場所）．
    /// 広すぎるのは，ドライブの直下（<c>D:\</c>），ネットワークの共有の直下（<c>\\server\share</c>），
    /// <paramref name="roots"/> の 4 つの場所そのもの．大文字小文字，区切りの書き方，末尾の区切りの違いは区別しない．
    /// その下のフォルダ（<c>C:\Program Files\Steam</c> など）は数えない．
    /// 空や絶対パスでないものは，どこを指すかが作業フォルダ次第で決まらないので，広すぎるとは答えない．
    /// </summary>
    /// <param name="folder">調べるフォルダ．</param>
    /// <param name="roots">PC ごとに違う広すぎる場所．</param>
    public static bool IsTooBroad(string folder, BroadFolderRoots roots)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return false;
        }

        var place = folder.Trim();
        if (!Path.IsPathFullyQualified(place))
        {
            return false;
        }

        // ドライブの直下と共有の直下は，パスの根（D:\ や \\server\share）そのもの．
        if (IsSamePlace(place, Path.GetPathRoot(place.AsSpan()).ToString()))
        {
            return true;
        }

        foreach (var known in new[] { roots.Windows, roots.ProgramFiles, roots.ProgramFilesX86, roots.UserProfile })
        {
            if (!string.IsNullOrWhiteSpace(known) && IsSamePlace(place, known))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>同じ場所か．<see cref="PathNormalizer"/> でそろえた形を，大文字小文字を区別せずに比べる．</summary>
    private static bool IsSamePlace(string a, string b) =>
        string.Equals(PathNormalizer.Normalize(a), PathNormalizer.Normalize(b), StringComparison.OrdinalIgnoreCase);
}
