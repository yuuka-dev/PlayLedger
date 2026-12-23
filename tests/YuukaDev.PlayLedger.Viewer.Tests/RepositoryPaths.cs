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
}
