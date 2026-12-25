using System.Diagnostics.CodeAnalysis;
using YuukaDev.PlayLedger.Core.Detection;

namespace YuukaDev.PlayLedger.Core.Steam;

/// <summary>
/// Steam のライブラリの索引．exe の場所から，それがどの Steam のゲームかを引く．
/// Steam が入っていない・ファイルが壊れている場合は，空の索引として動く．
/// </summary>
public sealed class SteamLibraryIndex
{
    private const string CommonSegment = @"\steamapps\common\";

    /// <summary>ライブラリごとの「<c>steamapps\common\</c> までのパス」と，その下のフォルダ名 → アプリ．</summary>
    private readonly IReadOnlyList<(string CommonPrefix, Dictionary<string, SteamApp> Apps)> _libraries;

    private SteamLibraryIndex(IReadOnlyList<string> libraryPaths, IReadOnlyList<(string, Dictionary<string, SteamApp>)> libraries)
    {
        LibraryPaths = libraryPaths;
        _libraries = libraries;
    }

    /// <summary>何も入っていない索引．</summary>
    public static SteamLibraryIndex Empty { get; } = new([], []);

    /// <summary>見つかったライブラリの場所．</summary>
    public IReadOnlyList<string> LibraryPaths { get; }

    /// <summary>
    /// Steam の場所からライブラリを読む．例外は投げない．
    /// 読めないライブラリやマニフェストは飛ばし，読めたものだけで索引を作る．
    /// </summary>
    public static SteamLibraryIndex Load(string steamPath)
    {
        List<string> libraryPaths;
        try
        {
            var root = VdfParser.Parse(File.ReadAllText(Path.Combine(steamPath, "steamapps", "libraryfolders.vdf")));
            libraryPaths = (root["libraryfolders"]?.Children.Values ?? [])
                .Select(library => library["path"]?.Value)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => PathNormalizer.Normalize(path!))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (IsReadFailure(e))
        {
            return Empty;
        }

        var libraries = new List<(string, Dictionary<string, SteamApp>)>();
        foreach (var libraryPath in libraryPaths)
        {
            libraries.Add((libraryPath + CommonSegment, ReadApps(libraryPath)));
        }

        return new SteamLibraryIndex(libraryPaths, libraries);
    }

    /// <summary>exe が Steam のゲームのインストール先の下にあれば，そのゲームを返す．</summary>
    public bool TryResolve(string exePath, [MaybeNullWhen(false)] out SteamApp app) => TryResolve(exePath, out app, out _);

    /// <summary>exe が Steam のゲームのインストール先の下にあれば，そのゲームと，インストール先のフォルダを返す．</summary>
    public bool TryResolve(string exePath, [MaybeNullWhen(false)] out SteamApp app, [MaybeNullWhen(false)] out string installPath)
    {
        var path = PathNormalizer.Normalize(exePath);
        foreach (var (commonPrefix, apps) in _libraries)
        {
            if (!path.StartsWith(commonPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // common の直下のフォルダ名を取り出す．その下にファイルがあるときだけ対象にする．
            var end = path.IndexOf('\\', commonPrefix.Length);
            if (end > commonPrefix.Length && apps.TryGetValue(path[commonPrefix.Length..end], out app))
            {
                // exe の書き方に左右されないように，マニフェストのフォルダ名で組み立てる．
                installPath = commonPrefix + app.InstallDir;
                return true;
            }
        }

        app = null;
        installPath = null;
        return false;
    }

    private static Dictionary<string, SteamApp> ReadApps(string libraryPath)
    {
        var apps = new Dictionary<string, SteamApp>(StringComparer.OrdinalIgnoreCase);
        string[] manifests;
        try
        {
            manifests = Directory.GetFiles(Path.Combine(libraryPath, "steamapps"), "appmanifest_*.acf");
        }
        catch (Exception e) when (IsReadFailure(e))
        {
            return apps;
        }

        foreach (var manifest in manifests)
        {
            try
            {
                var state = VdfParser.Parse(File.ReadAllText(manifest))["AppState"];
                var appId = state?["appid"]?.Value;
                var name = state?["name"]?.Value;
                var installDir = state?["installdir"]?.Value;
                if (!string.IsNullOrWhiteSpace(appId) && !string.IsNullOrWhiteSpace(installDir))
                {
                    apps[installDir] = new SteamApp(appId, string.IsNullOrWhiteSpace(name) ? installDir : name, installDir);
                }
            }
            catch (Exception e) when (IsReadFailure(e))
            {
                // 壊れたマニフェストは飛ばす．
            }
        }

        return apps;
    }

    private static bool IsReadFailure(Exception e) =>
        e is IOException or UnauthorizedAccessException or FormatException or ArgumentException or NotSupportedException;
}
