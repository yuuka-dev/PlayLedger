using System.IO;

namespace YuukaDev.PlayLedger.Viewer.Tests;

/// <summary>リポジトリの中のファイルの場所を探す補助．Core.Tests の <c>TestDb.RepositoryRoot</c> と同じ考え方．</summary>
public static class RepositoryPaths
{
    /// <summary>リポジトリの一番上のフォルダ（ソリューションのファイル <c>PlayLedger.slnx</c> がある場所）．テストの実行場所から，上へたどって探す．</summary>
    public static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PlayLedger.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("PlayLedger.slnx が見つからない．");
    }

    /// <summary>画面のアプリ（Viewer）のソースのフォルダ．</summary>
    public static string ViewerSource() => Path.Combine(Root(), "src", "YuukaDev.PlayLedger.Viewer");

    /// <summary>画面のアプリ（Viewer）のソースの下にある，指定した種類のファイル（<c>*.xaml</c> や <c>*.cs</c>）．ビルドの出力（<c>bin</c>，<c>obj</c>）の下は除く．</summary>
    /// <param name="searchPattern">ファイル名の絞り込み（<c>*.xaml</c> など）．</param>
    public static string[] ViewerFiles(string searchPattern)
    {
        var root = ViewerSource();
        return
        [
            .. Directory.EnumerateFiles(root, searchPattern, SearchOption.AllDirectories).Where(path =>
            {
                var topFolder = Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar)[0];
                return topFolder is not ("bin" or "obj");
            }),
        ];
    }
}
